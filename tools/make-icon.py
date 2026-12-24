"""Draws the game's icon (a spruce on a green tile) and writes ForesTycoon/Assets/UI/forestycoon.ico. No dependencies."""
import struct, zlib, sys

def inside_triangle(x, y, a, b, c):
    def side(p, q): return (x - q[0]) * (p[1] - q[1]) - (p[0] - q[0]) * (y - q[1])
    d1, d2, d3 = side(a, b), side(b, c), side(c, a)
    return not ((d1 < 0 or d2 < 0 or d3 < 0) and (d1 > 0 or d2 > 0 or d3 > 0))

def colour(u, v):
    """Colour at (u, v) in 0..1, or None outside the rounded tile."""
    r, cx, cy = .2, min(max(u, .2), .8), min(max(v, .2), .8)
    if (u - cx) ** 2 + (v - cy) ** 2 > r * r: return None
    for top, bottom, half, shade in ((.14, .46, .17, (126, 176, 96)), (.28, .64, .24, (96, 150, 78)), (.44, .82, .31, (70, 124, 62))):
        if inside_triangle(u, v, (.5, top), (.5 - half, bottom), (.5 + half, bottom)): return shade
    if abs(u - .5) < .045 and .82 <= v < .92: return (112, 78, 48)
    return (38, 64, 46)

def picture(size, samples=4):
    rows = bytearray()
    for y in range(size):
        rows.append(0)
        for x in range(size):
            total, alpha = [0, 0, 0], 0
            for sy in range(samples):
                for sx in range(samples):
                    c = colour((x + (sx + .5) / samples) / size, (y + (sy + .5) / samples) / size)
                    if c: total = [t + k for t, k in zip(total, c)]; alpha += 1
            rows += bytes([t // alpha if alpha else 0 for t in total] + [255 * alpha // samples ** 2])
    def chunk(kind, data): return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(bytes(rows), 9)) + chunk(b"IEND", b"")

sizes = [16, 32, 48, 256]
pictures = [picture(size) for size in sizes]
offset, entries = 6 + 16 * len(sizes), b""
for size, data in zip(sizes, pictures):
    entries += struct.pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(data), offset); offset += len(data)
with open(sys.argv[1] if len(sys.argv) > 1 else "ForesTycoon/Assets/UI/forestycoon.ico", "wb") as out:
    out.write(struct.pack("<HHH", 0, 1, len(sizes)) + entries + b"".join(pictures))
