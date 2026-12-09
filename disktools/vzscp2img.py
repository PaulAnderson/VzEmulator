#!/usr/bin/env python3
"""
VZ200 / VZ300 DOS .scp (300 RPM capture) -> .dsk image decoder
Verified VZ DOS signatures:
  - ID Header:  FE E7 18 C3 <Track> <Sector> <Track+Sector>
  - Data Block: C3 18 E7 FE <128 Data Bytes> <Checksum_Lo> <Checksum_Hi>
"""

import sys
import struct

NUM_TRACKS = 40
SECTORS_PER_TRACK = 16
SECTOR_SIZE = 128

ID_SYNC_BITS = [(b >> (7 - k)) & 1 for b in (0xFE, 0xE7, 0x18, 0xC3) for k in range(8)]
DATA_SYNC_BITS = [(b >> (7 - k)) & 1 for b in (0xC3, 0x18, 0xE7, 0xFE) for k in range(8)]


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
                # Merge the leftover pre-index tail with the first post-index tick
                stitched.append(tail + ticks[0])
                stitched.extend(ticks[1:])
                continue
        stitched.extend(ticks)
    return stitched


ID_SYNC_INT   = 0xFEE718C3
DATA_SYNC_INT = 0xC318E7FE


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


def extract_vz_sectors(bits, expected_trk, max_sync_err=3):
    found = {}
    n = len(bits)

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
                # Fuzzy-scan forward up to 64 bytes for C3 18 E7 FE data sync
                d_win = 0
                scan_start = pos + 24
                scan_end = min(n - (SECTOR_SIZE + 2) * 8, scan_start + 64 * 8)
                for s in range(scan_start, scan_end):
                    d_win = ((d_win << 1) | (1 if bits[s] == 1 else 0)) & 0xFFFFFFFF
                    if (s - scan_start) >= 31 and (d_win ^ DATA_SYNC_INT).bit_count() <= max_sync_err:
                        d_pos = s + 1
                        payload = bytearray()
                        ok = True
                        for k in range(SECTOR_SIZE):
                            bv = read_byte(d_pos + k * 8)
                            if bv is None:
                                ok = False
                                break
                            payload.append(bv)

                        if ok:
                            c_lo = read_byte(d_pos + SECTOR_SIZE * 8)
                            c_hi_pos = d_pos + (SECTOR_SIZE + 1) * 8
                            c_hi = read_byte(c_hi_pos)

                            # Handle write-gate turn-off on the final bit of c_hi (trailing gap = 0)
                            if c_hi is None and c_hi_pos + 8 <= n:
                                hi_bits = bits[c_hi_pos : c_hi_pos + 8]
                                if all(b >= 0 for b in hi_bits[:7]) and hi_bits[7] < 0:
                                    c_hi = 0
                                    for b in hi_bits[:7]:
                                        c_hi = (c_hi << 1) | b
                                    c_hi <<= 1

                            if c_lo is not None and c_hi is not None:
                                disk_sum = c_lo | (c_hi << 8)
                                calc_sum = sum(payload) & 0xFFFF
                                crc_ok = (disk_sum == calc_sum) or (((c_lo << 8) | c_hi) == calc_sum)

                                if sec not in found or (crc_ok and not found[sec][1]):
                                    found[sec] = (bytes(payload), crc_ok)
                                if crc_ok:
                                    i = d_pos + (SECTOR_SIZE + 2) * 8
                                    win = 0
                                    break
        i += 1
    return found


def print_vz_directory(disk_image):
    print("\n--- VZ200/300 Disk Directory (Track 0) ---", flush=True)
    entries = 0
    for sec in range(15):
        sec_data = disk_image[sec * 128:(sec + 1) * 128]
        for off in range(0, 128, 16):
            ent = sec_data[off:off + 16]
            if ent[0] in (0x00, 0xE5) or ent[1] != ord(":"):
                continue
            ftype = chr(ent[0])
            fname = ent[2:10].decode("ascii", errors="replace").rstrip()
            start_trk, start_sec = ent[10], ent[11]
            start_addr = ent[12] | (ent[13] << 8)
            end_addr = ent[14] | (ent[15] << 8)
            size = (end_addr - start_addr) & 0xFFFF
            print(f"  {ftype}:{fname:<8s}  Trk {start_trk:02d} Sec {start_sec:02d}  "
                  f"Addr: 0x{start_addr:04X}-0x{end_addr:04X} ({size} bytes)", flush=True)
            entries += 1
    if entries == 0:
        print("  (No active directory entries found on Track 0)", flush=True)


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
    total_ok = total_bad = total_miss = 0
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

    bad_sectors = set()
    for logical_trk in range(NUM_TRACKS):
        scp_idx = logical_trk * step
        if scp_idx not in raw_tracks and (logical_trk * 2) in raw_tracks:
            scp_idx = logical_trk * 2

        revs = raw_tracks.get(scp_idx, [])
        trk_sectors = {}

        if revs:
            # Build list of streams: each individual rev + one concatenated stream for index-wrapped sectors
            avg_dur = sum(d for d, _ in revs) / len(revs)
            avg_dur = sum(d for d, _ in revs) / len(revs)
            all_ticks = stitch_revolutions(revs)
            streams = [(avg_dur, all_ticks)] + [(d, ticks) for d, ticks in revs]

            for cc_scale, cd_ratio in sweep_params:
                for dur, ticks in streams:
                    bits = decode_vz_bits(ticks, dur, cc_scale=cc_scale, cd_ratio=cd_ratio)
                    secs = extract_vz_sectors(bits, logical_trk)
                    for s_num, (payload, crc_ok) in secs.items():
                        if s_num not in trk_sectors or (crc_ok and not trk_sectors[s_num][1]):
                            trk_sectors[s_num] = (payload, crc_ok)
                    if sum(1 for _, ok in trk_sectors.values() if ok) == SECTORS_PER_TRACK:
                        break
                if sum(1 for _, ok in trk_sectors.values() if ok) == SECTORS_PER_TRACK:
                    break

        ok_c = sum(1 for _, ok in trk_sectors.values() if ok)
        bad_c = sum(1 for _, ok in trk_sectors.values() if not ok)
        miss_c = SECTORS_PER_TRACK - len(trk_sectors)
        total_ok += ok_c
        total_bad += bad_c
        total_miss += miss_c

        msg = f"Track {logical_trk:02d} (SCP {scp_idx:02d}): {ok_c:2d}/16 OK"
        if bad_c:
            msg += f", {bad_c} BAD CRC"
        if miss_c:
            msg += f", {miss_c} MISSING"
        print(msg, flush=True)

        for s_num in range(SECTORS_PER_TRACK):
            off = (logical_trk * SECTORS_PER_TRACK + s_num) * SECTOR_SIZE
            disk_image[off:off + SECTOR_SIZE] = trk_sectors[s_num][0] if s_num in trk_sectors else (b"\x00" * SECTOR_SIZE)
            if s_num not in trk_sectors or not trk_sectors[s_num][1]:
                bad_sectors.add((logical_trk, s_num))

    with open(dsk_path, "wb") as f:
        f.write(disk_image)

    print("-" * 50, flush=True)
    print(f"Saved {dsk_path} ({len(disk_image)} bytes)", flush=True)
    print(f"Summary: {total_ok}/640 OK, {total_bad} BAD CRC, {total_miss} MISSING", flush=True)
    print_vz_directory(disk_image)
    audit_vz_files(disk_image, bad_sectors)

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
                    break  # Prevent infinite loop if a chain pointer is corrupt
                visited.append((cur_t, cur_s))
                if (cur_t, cur_s) in bad_sectors:
                    hit_bad.append(f"T{cur_t:02d}:S{cur_s:02d}")

                # Follow the 2-byte next-sector link at bytes 126..127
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

if __name__ == "__main__":
    main()