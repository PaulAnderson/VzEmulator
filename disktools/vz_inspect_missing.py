#!/usr/bin/env python3
"""
Inspects unclaimed regions (everything EXCEPT good sectors) on VZ200/300 tracks
to diagnose why specific sectors are missing or failing CRC.

Usage:
  python ..\vz_inspect_missing.py .\vz300Programs.scp          (list all missing sectors)
  python ..\vz_inspect_missing.py .\vz300Programs.scp 3 11 30  (deep-dive Tracks 3, 11, 30)
"""

import sys
sys.path.append("..")
import vzscp2img as vz

ID_SYNC_INT   = 0xFEE718C3
DATA_SYNC_INT = 0xC318E7FE


def decode_with_map(ticks, dur_ticks, cc_scale=1.0, cd_ratio=0.58):
    """Same slicer as vzscp2img, but also records which tick index produced each bit."""
    native_rev_ticks = (60.0 / 85.0) / 25e-9
    speed_ratio = native_rev_ticks / float(dur_ticks) if dur_ticks > 0 else (294.4 / 85.0)
    cc_nom = ((32.2e-6 / 25e-9) / speed_ratio) * cc_scale

    cd_max     = cc_nom * cd_ratio
    single_min = cc_nom * 0.70
    single_max = cc_nom * 1.45
    pair_min   = cc_nom * 0.68
    pair_max   = cc_nom * 1.60

    bits = []
    b2t = []
    idx, n = 0, len(ticks)
    while idx < n:
        t = ticks[idx]
        if t < cd_max and (idx + 1) < n:
            t2 = ticks[idx + 1]
            if pair_min <= (t + t2) <= pair_max:
                bits.append(1)
                b2t.append(idx)
                idx += 2
                continue
        if single_min <= t <= single_max:
            bits.append(0)
            b2t.append(idx)
            idx += 1
            continue
        bits.append(-1)
        b2t.append(idx)
        idx += 1
    return bits, b2t, cc_nom


def find_good_spans(bits, expected_trk, max_sync_err=3):
    """Returns list of (start_bit, end_bit, sec_num) for every CRC-valid sector."""
    spans = []
    n = len(bits)

    def rb(pos):
        if pos + 8 > n: return None
        v = 0
        for k in range(8):
            if bits[pos + k] < 0: return None
            v = (v << 1) | bits[pos + k]
        return v

    win = 0
    i = 0
    while i < n - 24:
        win = ((win << 1) | (1 if bits[i] == 1 else 0)) & 0xFFFFFFFF
        if i >= 31 and (win ^ ID_SYNC_INT).bit_count() <= max_sync_err:
            pos = i + 1
            trk, sec, chk = rb(pos), rb(pos + 8), rb(pos + 16)
            if trk == expected_trk and sec is not None and 0 <= sec < 16 and chk == ((trk + sec) & 0xFF):
                d_win = 0
                s_start = pos + 24
                s_end = min(n - 130 * 8, s_start + 64 * 8)
                for s in range(s_start, s_end):
                    d_win = ((d_win << 1) | (1 if bits[s] == 1 else 0)) & 0xFFFFFFFF
                    if (s - s_start) >= 31 and (d_win ^ DATA_SYNC_INT).bit_count() <= max_sync_err:
                        d_pos = s + 1
                        payload = [rb(d_pos + k * 8) for k in range(128)]
                        c_lo, c_hi = rb(d_pos + 128 * 8), rb(d_pos + 129 * 8)
                        if None not in payload and c_lo is not None and c_hi is not None:
                            calc = sum(payload) & 0xFFFF
                            disk = c_lo | (c_hi << 8)
                            if calc == disk or ((c_lo << 8) | c_hi) == calc:
                                end_bit = d_pos + 130 * 8
                                spans.append((i - 31, end_bit, sec))
                                i = end_bit
                                win = 0
                                break
        i += 1
    return spans


def best_sync_in_range(bits, start, end, target_int):
    """Finds the bit offset with minimum Hamming distance to target_int."""
    best_err, best_pos = 33, -1
    win = 0
    for i in range(start, min(end, len(bits))):
        win = ((win << 1) | (1 if bits[i] == 1 else 0)) & 0xFFFFFFFF
        if (i - start) >= 31:
            err = (win ^ target_int).bit_count()
            if err < best_err:
                best_err = err
                best_pos = i + 1
    return best_err, best_pos


def dump_bytes(bits, pos, count):
    out = []
    for k in range(count):
        p = pos + k * 8
        if p + 8 > len(bits):
            break
        if any(bits[p + j] < 0 for j in range(8)):
            out.append("??")
        else:
            v = 0
            for j in range(8):
                v = (v << 1) | bits[p + j]
            out.append(f"{v:02X}")
    return " ".join(out)


def inspect_track(raw_tracks, logical_trk):
    scp_idx = logical_trk * 2
    revs = raw_tracks.get(scp_idx, [])
    print(f"\n================ TRACK {logical_trk:02d} (SCP {scp_idx:02d}, {len(revs)} revs) ================")

    # Pick the revolution with the most good sectors so missing gaps are cleanly bracketed
    best_rev = None
    best_spans = []
    for r_idx, (dur, ticks) in enumerate(revs):
        bits, b2t, cc_nom = decode_with_map(ticks, dur)
        spans = find_good_spans(bits, logical_trk)
        if len(spans) > len(best_spans):
            best_spans = spans
            best_rev = (r_idx, dur, ticks, bits, b2t, cc_nom)

    r_idx, dur, ticks, bits, b2t, cc_nom = best_rev
    good_secs = {s for _, _, s in best_spans}
    missing = sorted(set(range(16)) - good_secs)
    print(f"Best single rev: Rev {r_idx} ({len(best_spans)}/16 OK, cc_nom={cc_nom*0.025:.2f} us)")
    print(f"Missing on Rev {r_idx}: {missing}")

    # Build unclaimed intervals between good sector spans (ignore small <400-bit inter-sector gaps)
    boundaries = [(0, 0, None)] + best_spans + [(len(bits), len(bits), None)]
    for k in range(len(boundaries) - 1):
        g_start = boundaries[k][1]
        g_end   = boundaries[k + 1][0]
        g_len   = g_end - g_start
        if g_len < 400:
            continue

        prev_s = boundaries[k][2]
        next_s = boundaries[k + 1][2]
        # VZ DOS uses +11 (mod 16) interleave, so we can predict the expected sector!
        pred_s = ((prev_s + 11) % 16) if prev_s is not None else "?"
        print(f"\n  --- Unclaimed Region: bits {g_start}..{g_end} ({g_len} bits) "
              f"[between Sec {prev_s} and Sec {next_s}, expected Sec {pred_s}] ---")

        # 1. Show rejected (-1) pulses and their raw microsecond widths
        bad_bits = [b_i for b_i in range(g_start, g_end) if bits[b_i] < 0]
        bad_us = [round(ticks[b2t[b_i]] * 0.025, 2) for b_i in bad_bits[:20]]
        print(f"    Rejected (-1) pulses: {len(bad_bits)} total | first 20 (us): {bad_us}")

        # 2. Closest ID sync match
        id_err, id_pos = best_sync_in_range(bits, g_start, g_end, ID_SYNC_INT)
        print(f"    Best ID sync (FE E7 18 C3):   {id_err} bit errs @ bit {id_pos} -> {dump_bytes(bits, id_pos, 10)}")

        # 3. Closest Data sync match (after ID sync if found)
        d_start = id_pos if id_pos > 0 else g_start
        d_err, d_pos = best_sync_in_range(bits, d_start, g_end, DATA_SYNC_INT)
        print(f"    Best DATA sync (C3 18 E7 FE): {d_err} bit errs @ bit {d_pos}")
        if d_pos > 0:
            print(f"    Data[0..31]:   {dump_bytes(bits, d_pos, 32)}")
            print(f"    Data[112..129]: {dump_bytes(bits, d_pos + 112 * 8, 18)}")


def main():
    if len(sys.argv) < 2:
        print("Usage: python vz_inspect_missing.py <input.scp> [track_num ...]")
        sys.exit(1)

    raw_tracks = vz.parse_scp_tracks(sys.argv[1])
    if len(sys.argv) > 2:
        for arg in sys.argv[2:]:
            inspect_track(raw_tracks, int(arg))
    else:
        # Quick summary of which exact sectors are missing across all 40 tracks
        print("Scanning all 40 tracks for missing sectors (nominal pass)...")
        for trk in range(40):
            revs = raw_tracks.get(trk * 2, [])
            ok_secs = set()
            for dur, ticks in revs:
                bits, _, _ = decode_with_map(ticks, dur)
                for _, _, s in find_good_spans(bits, trk):
                    ok_secs.add(s)
            miss = sorted(set(range(16)) - ok_secs)
            if miss:
                print(f"  Track {trk:02d}: missing {miss}")


if __name__ == "__main__":
    main()