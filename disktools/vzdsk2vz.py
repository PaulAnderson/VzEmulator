#!/usr/bin/env python3
"""
Extract all programs from a VZ200/300 .dsk image (81,920 bytes)
into individual .vz files with standard 24-byte VZ headers.

Usage:
  python vzdsk2vz.py <input.dsk> [output_dir]
"""

import os
import re
import sys
import struct

NUM_TRACKS = 40
SECTORS_PER_TRACK = 16
SECTOR_SIZE = 128
DATA_PER_SECTOR = 126


def sanitize_filename(name):
    cleaned = re.sub(r'[<>:"/\\|?*\x00-\x1f]', "_", name.strip())
    return cleaned if cleaned else "UNNAMED"


def extract_vz_files(dsk_path, out_dir):
    with open(dsk_path, "rb") as f:
        disk = f.read()

    if len(disk) < NUM_TRACKS * SECTORS_PER_TRACK * SECTOR_SIZE:
        raise ValueError(f"Expected at least 81,920 bytes, got {len(disk)}")

    os.makedirs(out_dir, exist_ok=True)
    used_names = {}
    extracted = 0

    for sec in range(15):
        sec_data = disk[sec * SECTOR_SIZE : (sec + 1) * SECTOR_SIZE]
        for off in range(0, SECTOR_SIZE, 16):
            ent = sec_data[off : off + 16]
            if ent[0] in (0x00, 0xE5) or ent[1] != ord(":"):
                continue

            ftype_char = chr(ent[0])
            raw_name = ent[2:10].decode("ascii", errors="replace").rstrip("\x00 ")
            start_trk = ent[10]
            start_sec = ent[11]
            start_addr = ent[12] | (ent[13] << 8)
            end_addr = ent[14] | (ent[15] << 8)
            size = (end_addr - start_addr) & 0xFFFF

            # Map VZ DOS type to VZ header type byte:
            # 0xF0 = BASIC (T:), 0xF1 = Binary/Machine Code (B:)
            if ftype_char == "T":
                vz_type = 0xF0
            elif ftype_char == "B":
                vz_type = 0xF1
            else:
                vz_type = 0xF0 if start_addr == 0x7AE9 else 0xF1

            # Walk the 126-byte data + 2-byte (next_trk, next_sec) chain
            payload = bytearray()
            visited = set()
            cur_t, cur_s = start_trk, start_sec
            expected_secs = (size + DATA_PER_SECTOR - 1) // DATA_PER_SECTOR

            while (
                len(visited) < expected_secs
                and 0 < cur_t < NUM_TRACKS
                and 0 <= cur_s < SECTORS_PER_TRACK
            ):
                if (cur_t, cur_s) in visited:
                    break
                visited.add((cur_t, cur_s))

                s_off = (cur_t * SECTORS_PER_TRACK + cur_s) * SECTOR_SIZE
                payload.extend(disk[s_off : s_off + DATA_PER_SECTOR])
                cur_t = disk[s_off + 126]
                cur_s = disk[s_off + 127]

            # Trim trailing slack bytes from the final sector
            data_bytes = bytes(payload[:size])

            # Build 24-byte VZ header:
            #   0..3   : "VZF0"
            #   4..20  : 17-byte null-padded ASCII filename
            #   21     : 0xF0 (BASIC) or 0xF1 (Binary)
            #   22..23 : 16-bit little-endian start address
            hdr_name = raw_name.encode("ascii", errors="replace")[:17].ljust(17, b"\x00")
            header = b"VZF0" + hdr_name + struct.pack("<BH", vz_type, start_addr)

            base_name = sanitize_filename(raw_name)
            if base_name.upper() in used_names:
                used_names[base_name.upper()] += 1
                out_name = f"{base_name}_{used_names[base_name.upper()]}.vz"
            else:
                used_names[base_name.upper()] = 0
                out_name = f"{base_name}.vz"

            out_path = os.path.join(out_dir, out_name)
            with open(out_path, "wb") as out_f:
                out_f.write(header)
                out_f.write(data_bytes)

            type_label = "BASIC" if vz_type == 0xF0 else "BIN  "
            print(
                f"  {out_name:<16s}  [{type_label}]  "
                f"0x{start_addr:04X}-0x{end_addr:04X}  ({len(data_bytes):5d} bytes)"
            )
            extracted += 1

    print(f"\nExtracted {extracted} .vz files to {out_dir}")


def main():
    if len(sys.argv) < 2:
        print("Usage: python vzdsk2vz.py <input.dsk> [output_dir]")
        sys.exit(1)

    dsk_path = sys.argv[1]
    out_dir = sys.argv[2] if len(sys.argv) >= 3 else os.path.splitext(dsk_path)[0] + "_vz"
    extract_vz_files(dsk_path, out_dir)


if __name__ == "__main__":
    main()