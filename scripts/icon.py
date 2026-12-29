"""Extract the largest PNG frame from the project's multi-resolution icon."""
from pathlib import Path
import struct
import sys

data = Path("src/Blackout.ico").read_bytes()
count = struct.unpack_from("<H", data, 4)[0]
_, length, offset = max((data[p] or 256, *struct.unpack_from("<II", data, p + 8))
                        for p in range(6, 6 + 16 * count, 16))
png = data[offset:offset + length]
assert png.startswith(b"\x89PNG\r\n\x1a\n")
Path(sys.argv[1]).write_bytes(png)
