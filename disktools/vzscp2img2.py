#!/usr/bin/env python3
"""
VZ200 / VZ300 DOS .scp (300 RPM capture) -> .dsk image decoder
Features:
  - Asymmetric FM pair-sum slicer with multi-pass threshold sweep
  - SCP index-seam revolution stitching
  - 32-bit fuzzy sync matching (FE E7 18 C3 / C3 18 E7 FE)
  - Write-gate turn-off handling on final checksum bit (0 or 1)
  - Bit-wise majority voting + contested-bit soft-decision recovery
  - Track 0 directory & 126+2 sector-chain integrity audit
"""

import sys
import struct
from collections import defaultdict

NUM_TRACKS = 40
SECTORS_PER_TRACK = 16
SECTOR_SIZE = 128

ID_SYNC_INT   = 0xFEE718C3
DATA_SYNC_INT = 0xC318E7FE


def parse_scp_tracks(scp_path):
    with open(scp_path, "rb") as f:
        data = f.read()

    if data[0:3] != b"SCP":
        raise ValueError("Not a valid SCP file.")

    num_revs = data[0x05]
    tracks = {}
    for trk_idx in range(168):
        trk_off = struct.unpack_from("<I", data, 0x10 + trk_idx * 4)[0]
        if trk_off == 0 or data[trk_off:trk_off + 3] != b"TRK":
            continue

        revs = []
        for r in range(num_revs):
            entry_off = trk_off + 4 + r * 12
            dur_ticks, n_cells, dat_off = struct.unpack_from("<III", data, entry_off)
            if n_cells == 0:
                continue

            cell_pos = trk_off + dat_off
            ticks = []
            accum = 0
            for c in range(n_cells):
                val = struct.unpack_from(">H", data, cell_pos + c * 2)[0]
                if val == 0:
                    accum += 0x10000
                else:
                    ticks.append(accum + val)
                    accum = 0
            revs.append((dur_ticks, ticks))
        tracks[trk_idx] = revs
    return tracks


def stitch_revolutions(revs):
    """Concatenates SCP revolutions while healing the flux interval split across the index pulse."""
    stitched = []
    for r_idx, (dur, ticks) in enumerate(revs):
        if not ticks:
            continue
        if r_idx > 0 and stitched:
            prev_dur, prev_ticks = revs[r_idx - 1]
            tail = prev_dur - sum(prev_ticks)
            if tail > 0:
                stitched.append(tail + ticks[0])
                stitched.extend(ticks[1:])
                continue
        stitched.extend(ticks)
    return stitched


def decode_vz_bits(ticks, dur_ticks, cc_scale=1.0, cd_ratio=0.58):
    native_rev_ticks = (60.0 / 85.0) / 25e-9
    speed_ratio = native_rev_ticks / float(dur_ticks) if dur_ticks > 0 else (294.4 / 85.0)
    cc_nom = ((32.2e-6 / 25e-9) / speed_ratio) * cc_scale

    cd_max     = cc_nom * cd_ratio
    single_min = cc_nom * 0.70
    single_max = cc_nom * 1.45
    pair_min   = cc_nom * 0.68
    pair_max   = cc_nom * 1.60

    bits = []
    idx = 0
    n = len(ticks)
    while idx < n:
        t = ticks[idx]
        if t < cd_max and (idx + 1) < n:
            t2 = ticks[idx + 1]
            if pair_min <= (t + t2) <= pair_max:
                bits.append(1)
                idx += 2
                continue
        if single_min <= t <= single_max:
            bits.append(0)
            idx += 1
            continue
        bits.append(-1)
        idx += 1
    return bits


def check_vz_checksum(payload, c_lo, c_hi, allow_last_bit_flip=False):
    calc_sum = sum(payload) & 0xFFFF
    candidates = [c_hi]
    if allow_last_bit_flip:
        candidates.append(c_hi ^ 1)
    for hi in candidates:
        if (c_lo | (hi << 8)) == calc_sum or ((c_lo << 8) | hi) == calc_sum:
            return True
    return False


def bits_to_sector(bit_slice):
    """Converts a 1040-bit slice (128 data + 2 checksum bytes) into (payload, c_lo, c_hi)."""
    raw = bytearray(SECTOR_SIZE + 2)
    for byte_idx in range(SECTOR_SIZE + 2):
        val = 0
        base = byte_idx * 8
        for k in range(8):
            val = (val << 1) | (1 if bit_slice[base + k] == 1 else 0)
        raw[byte_idx] = val
    return bytes(raw[:SECTOR_SIZE]), raw[SECTOR_SIZE], raw[SECTOR_SIZE + 1]


def extract_vz_sectors(bits, expected_trk, max_sync_err=3):
    found = {}
    raw_candidates = defaultdict(list)
    n = len(bits)
    total_bits = (SECTOR_SIZE + 2) * 8  # 1040 bits

    def read_byte(pos):
        if pos + 8 > n:
            return None
        val = 0
        for k in range(8):
            b = bits[pos + k]
            if b < 0:
                return None
            val = (val << 1) | b
        return val

    win = 0
    i = 0
    while i < n - 24:
        win = ((win << 1) | (1 if bits[i] == 1 else 0)) & 0xFFFFFFFF
        if i >= 31 and (win ^ ID_SYNC_INT).bit_count() <= max_sync_err:
            pos = i + 1
            trk = read_byte(pos)
            sec = read_byte(pos + 8)
            hdr_chk = read_byte(pos + 16)

            if (trk == expected_trk and sec is not None and 0 <= sec < SECTORS_PER_TRACK
                    and hdr_chk == ((trk + sec) & 0xFF)):
                d_win = 0
                scan_start = pos + 24
                scan_end = min(n - total_bits, scan_start + 64 * 8)
                for s in range(scan_start, scan_end):
                    d_win = ((d_win << 1) | (1 if bits[s] == 1 else 0)) & 0xFFFFFFFF
                    if (s - scan_start) >= 31 and (d_win ^ DATA_SYNC_INT).bit_count() <= max_sync_err:
                        d_pos = s + 1
                        bit_slice = bits[d_pos : d_pos + total_bits]
                        if len(bit_slice) < total_bits:
                            break

                        # Check if payload is free of -1 gap pulses
                        payload_clean = all(b >= 0 for b in bit_slice[:SECTOR_SIZE * 8])
                        c_lo_clean = all(b >= 0 for b in bit_slice[SECTOR_SIZE * 8 : (SECTOR_SIZE + 1) * 8])
                        c_hi_bits = bit_slice[(SECTOR_SIZE + 1) * 8 : total_bits]
                        c_hi_clean = all(b >= 0 for b in c_hi_bits[:7])

                        if payload_clean and c_lo_clean and c_hi_clean:
                            payload, c_lo, c_hi = bits_to_sector(bit_slice)
                            wg_cutoff = (c_hi_bits[7] < 0)
                            crc_ok = check_vz_checksum(payload, c_lo, c_hi, allow_last_bit_flip=wg_cutoff)

                            if sec not in found or (crc_ok and not found[sec][1]):
                                found[sec] = (payload, crc_ok)
                            if crc_ok:
                                i = d_pos + total_bits
                                win = 0
                                break

                        # Save raw bit slice for majority voting if CRC did not pass
                        raw_candidates[sec].append(bit_slice)
                        break
        i += 1
    return found, raw_candidates


def majority_vote_sector(candidates):
    """
    Performs bit-wise majority voting across all captured revolutions of a sector,
    ignoring -1 gap/noise pulses. If CRC still fails, tries 1-bit soft-decision
    flips on contested (non-unanimous) bit positions.
    """
    if not candidates:
        return None, False

    total_bits = (SECTOR_SIZE + 2) * 8
    voted = [0] * total_bits
    contested = []  # (confidence_margin, bit_index)

    for b_idx in range(total_bits):
        ones = 0
        zeros = 0
        for cand in candidates:
            v = cand[b_idx]
            if v == 1:
                ones += 1
            elif v == 0:
                zeros += 1
        voted[b_idx] = 1 if ones >= zeros else 0
        if ones > 0 and zeros > 0:
            contested.append((abs(ones - zeros), b_idx))

    payload, c_lo, c_hi = bits_to_sector(voted)
    if check_vz_checksum(payload, c_lo, c_hi, allow_last_bit_flip=True):
        return payload, True

    # Soft-decision 1-bit recovery: test flipping contested bits (least confident first)
    contested.sort()
    for _, b_idx in contested[:64]:
        voted[b_idx] ^= 1
        p_try, lo_try, hi_try = bits_to_sector(voted)
        if check_vz_checksum(p_try, lo_try, hi_try, allow_last_bit_flip=True):
            return p_try, True
        voted[b_idx] ^= 1

    return payload, False


def audit_vz_files(disk_image, bad_sectors):
    """Walks every file's 126+2 sector chain from Track 0 and flags clean vs. affected files."""
    print("\n--- VZ200/300 File Integrity Audit ---", flush=True)
    for sec in range(15):
        sec_data = disk_image[sec * 128:(sec + 1) * 128]
        for off in range(0, 128, 16):
            ent = sec_data[off:off + 16]
            if ent[0] in (0x00, 0xE5) or ent[1] != ord(":"):
                continue

            ftype = chr(ent[0])
            fname = ent[2:10].decode("ascii", errors="replace").rstrip()
            trk, s_num = ent[10], ent[11]
            start_addr = ent[12] | (ent[13] << 8)
            end_addr = ent[14] | (ent[15] << 8)
            size = (end_addr - start_addr) & 0xFFFF
            expected_secs = (size + 125) // 126

            visited = []
            hit_bad = []
            cur_t, cur_s = trk, s_num

            while len(visited) < expected_secs and 0 < cur_t < NUM_TRACKS and 0 <= cur_s < SECTORS_PER_TRACK:
                if (cur_t, cur_s) in visited:
                    break
                visited.append((cur_t, cur_s))
                if (cur_t, cur_s) in bad_sectors:
                    hit_bad.append(f"T{cur_t:02d}:S{cur_s:02d}")

                s_off = (cur_t * SECTORS_PER_TRACK + cur_s) * SECTOR_SIZE
                cur_t = disk_image[s_off + 126]
                cur_s = disk_image[s_off + 127]

            if not hit_bad and len(visited) == expected_secs:
                status = "CLEAN"
            elif hit_bad:
                status = f"BAD ({', '.join(hit_bad)})"
            else:
                status = f"CHAIN SHORT ({len(visited)}/{expected_secs} secs)"

            print(f"  [{status:<22s}] {ftype}:{fname:<8s} ({size:5d} bytes, {len(visited)} secs)", flush=True)


def main():
    if len(sys.argv) < 3:
        print("Usage: python vzscp2img.py <input.scp> <output.dsk>", flush=True)
        sys.exit(1)

    scp_path, dsk_path = sys.argv[1], sys.argv[2]
    print(f"Loading {scp_path}...", flush=True)
    raw_tracks = parse_scp_tracks(scp_path)
    max_key = max(raw_tracks.keys())
    step = 2 if max_key >= 70 else 1

    disk_image = bytearray(NUM_TRACKS * SECTORS_PER_TRACK * SECTOR_SIZE)
    total_ok = total_bad = total_miss = total_voted = 0
    bad_sectors = set()

    sweep_params = [
        (1.00, 0.58),
        (1.00, 0.52),
        (1.00, 0.64),
        (0.96, 0.58),
        (1.04, 0.58),
        (0.93, 0.55),
        (1.07, 0.62),
    ]

    for logical_trk in range(NUM_TRACKS):
        scp_idx = logical_trk * step
        if scp_idx not in raw_tracks and (logical_trk * 2) in raw_tracks:
            scp_idx = logical_trk * 2

        revs = raw_tracks.get(scp_idx, [])
        trk_sectors = {}
        trk_candidates = defaultdict(list)

        if revs:
            avg_dur = sum(d for d, _ in revs) / len(revs)
            all_ticks = stitch_revolutions(revs)
            streams = [(avg_dur, all_ticks)] + [(d, ticks) for d, ticks in revs]

            for cc_scale, cd_ratio in sweep_params:
                for dur, ticks in streams:
                    bits = decode_vz_bits(ticks, dur, cc_scale=cc_scale, cd_ratio=cd_ratio)
                    secs, cands = extract_vz_sectors(bits, logical_trk)
                    for s_num, (payload, crc_ok) in secs.items():
                        if s_num not in trk_sectors or (crc_ok and not trk_sectors[s_num][1]):
                            trk_sectors[s_num] = (payload, crc_ok)
                    for s_num, c_list in cands.items():
                        if s_num not in trk_sectors or not trk_sectors[s_num][1]:
                            trk_candidates[s_num].extend(c_list)
                    if sum(1 for _, ok in trk_sectors.values() if ok) == SECTORS_PER_TRACK:
                        break
                if sum(1 for _, ok in trk_sectors.values() if ok) == SECTORS_PER_TRACK:
                    break

            # Run majority voting on any sector that still hasn't passed CRC
            voted_here = 0
            for s_num in range(SECTORS_PER_TRACK):
                if s_num not in trk_sectors or not trk_sectors[s_num][1]:
                    if trk_candidates[s_num]:
                        payload, crc_ok = majority_vote_sector(trk_candidates[s_num])
                        if payload is not None:
                            if crc_ok or s_num not in trk_sectors:
                                trk_sectors[s_num] = (payload, crc_ok)
                            if crc_ok:
                                voted_here += 1
                                total_voted += 1

        ok_c = sum(1 for _, ok in trk_sectors.values() if ok)
        bad_c = sum(1 for _, ok in trk_sectors.values() if not ok)
        miss_c = SECTORS_PER_TRACK - len(trk_sectors)
        total_ok += ok_c
        total_bad += bad_c
        total_miss += miss_c

        msg = f"Track {logical_trk:02d} (SCP {scp_idx:02d}): {ok_c:2d}/16 OK"
        if voted_here:
            msg += f" ({voted_here} voted)"
        if bad_c:
            msg += f", {bad_c} BAD CRC"
        if miss_c:
            msg += f", {miss_c} MISSING"
        print(msg, flush=True)

        for s_num in range(SECTORS_PER_TRACK):
            off = (logical_trk * SECTORS_PER_TRACK + s_num) * SECTOR_SIZE
            if s_num in trk_sectors:
                disk_image[off:off + SECTOR_SIZE] = trk_sectors[s_num][0]
                if not trk_sectors[s_num][1]:
                    bad_sectors.add((logical_trk, s_num))
            else:
                disk_image[off:off + SECTOR_SIZE] = b"\x00" * SECTOR_SIZE
                bad_sectors.add((logical_trk, s_num))

    with open(dsk_path, "wb") as f:
        f.write(disk_image)

    print("-" * 50, flush=True)
    print(f"Saved {dsk_path} ({len(disk_image)} bytes)", flush=True)
    print(f"Summary: {total_ok}/640 OK ({total_voted} via voting), {total_bad} BAD CRC, {total_miss} MISSING", flush=True)
    audit_vz_files(disk_image, bad_sectors)


if __name__ == "__main__":
    main()