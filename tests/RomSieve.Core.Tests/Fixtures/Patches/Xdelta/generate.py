"""Writes the xdelta fixtures of this folder with a given xdelta3 executable.

usage: python generate.py <path of xdelta3> [work folder]

The source and the target are synthetic and deterministic: XdeltaFixtureData (C#) computes the same bytes, so that
only the patches are kept in the repository. The work folder (a temporary one by default) receives the two files.
"""

import os
import subprocess
import sys
import tempfile
import zlib

SOURCE_NAME = "Game (Japan).bin"
TARGET_NAME = "Game (Japan) (T-En).bin"


def xorshift(seed: int, count: int):
    """The states of xorshift32 after each of count steps."""
    x = seed
    for _ in range(count):
        x ^= (x << 13) & 0xFFFFFFFF
        x ^= x >> 17
        x ^= (x << 5) & 0xFFFFFFFF
        yield x


def source() -> bytes:
    # A byte per step of xorshift32, then a repeated text the target copies from
    data = bytearray(x & 0xFF for x in xorshift(0x12345678, 200_000))
    repeated = (b"RomSieve " * 2300)[:20_000]
    data[40_000:60_000] = repeated
    return bytes(data)


def target(src: bytes) -> bytes:
    data = bytearray(src)
    for offset in range(0, len(data), 10_000):
        data[offset:offset + 8] = b"\xee" * 8
    data[70_000:70_000] = b"inserted " * 100
    del data[120_000:130_000]
    data += b"English translation " * 50
    # New data of 16 values with no repetition to copy: the secondary compressors (LZMA, DJW) compress it
    data += bytes(0x40 | (x & 0x0F) for x in xorshift(0x9E3779B9, 12_000))
    return bytes(data)


# File name of the patch, options of xdelta3 (-e -f -s source target patch is added)
PATCHES = [
    ("lzma.xdelta", ["-9", "-W", "16384"]),
    ("none.xdelta", ["-S", "none", "-W", "16384"]),
    ("bare.xdelta", ["-S", "none", "-n", "-A", "-a"]),
    ("djw.xdelta", ["-S", "djw", "-W", "16384"]),
]


def main() -> None:
    xdelta3 = sys.argv[1]
    work = sys.argv[2] if len(sys.argv) > 2 else tempfile.mkdtemp()
    here = os.path.dirname(os.path.abspath(__file__))
    src = source()
    tgt = target(src)
    source_path = os.path.join(work, SOURCE_NAME)
    target_path = os.path.join(work, TARGET_NAME)
    with open(source_path, "wb") as f:
        f.write(src)
    with open(target_path, "wb") as f:
        f.write(tgt)
    print(f"source {len(src)} bytes, CRC32 {zlib.crc32(src):08x}; target {len(tgt)} bytes, CRC32 {zlib.crc32(tgt):08x}")
    for name, options in PATCHES:
        patch = os.path.join(here, name)
        # Run from the work folder, so that the application header names the files without their folder
        subprocess.run([xdelta3, "-e", "-f", *options, "-s", SOURCE_NAME, TARGET_NAME, patch], cwd=work, check=True)
        print(f"{name}: {os.path.getsize(patch)} bytes")


if __name__ == "__main__":
    main()
