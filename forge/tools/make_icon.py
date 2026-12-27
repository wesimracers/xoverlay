"""Generates src/InputForge/app.ico (16-256 px) without third-party packages."""
import math, struct, sys, zlib

def render(size, ss=4):
    n = size * ss
    px = [[(0, 0, 0, 0)] * size for _ in range(size)]
    r = n / 4.0  # corner radius
    lw = max(2.0, size / 12.0) * ss  # arrow line width
    m, a = n / 2.0, n * 0.26
    segs = [((m - a, m), (m + a, m)), ((m + a * 0.35, m - a * 0.6), (m + a, m)), ((m + a * 0.35, m + a * 0.6), (m + a, m))]

    def in_rrect(x, y):
        lo, hi = ss * 1.0, n - ss * 1.0
        if x < lo or x > hi or y < lo or y > hi: return False
        cx = min(max(x, lo + r), hi - r); cy = min(max(y, lo + r), hi - r)
        return (x - cx) ** 2 + (y - cy) ** 2 <= r * r

    def seg_dist(px_, py_, p, q):
        (x1, y1), (x2, y2) = p, q
        dx, dy = x2 - x1, y2 - y1
        t = max(0.0, min(1.0, ((px_ - x1) * dx + (py_ - y1) * dy) / (dx * dx + dy * dy)))
        return math.hypot(px_ - (x1 + t * dx), py_ - (y1 + t * dy))

    top, bot = (46, 204, 113), (22, 128, 70)
    for yy in range(size):
        for xx in range(size):
            acc = [0.0, 0.0, 0.0, 0.0]
            for sy in range(ss):
                for sx in range(ss):
                    x, y = xx * ss + sx + 0.5, yy * ss + sy + 0.5
                    if not in_rrect(x, y): continue
                    if any(seg_dist(x, y, p, q) <= lw / 2 for p, q in segs):
                        c = (255, 255, 255)
                    else:
                        t = y / n
                        c = tuple(int(top[i] + (bot[i] - top[i]) * t) for i in range(3))
                    acc[0] += c[0]; acc[1] += c[1]; acc[2] += c[2]; acc[3] += 255
            cnt = acc[3] / 255.0
            if cnt:
                px[yy][xx] = (int(acc[0] / cnt), int(acc[1] / cnt), int(acc[2] / cnt), int(acc[3] / (ss * ss)))
    return px

def png(px):
    h, w = len(px), len(px[0])
    raw = b"".join(b"\x00" + b"".join(struct.pack("BBBB", *p) for p in row) for row in px)
    def chunk(t, d): return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xFFFFFFFF)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b"")

def ico(sizes):
    images = [(s, png(render(s, 4 if s <= 64 else 2))) for s in sizes]
    out = struct.pack("<HHH", 0, 1, len(images))
    offset = 6 + 16 * len(images)
    body = b""
    for s, data in images:
        out += struct.pack("<BBBBHHII", s % 256, s % 256, 0, 0, 1, 32, len(data), offset + len(body))
        body += data
    return out + body

if __name__ == "__main__":
    open(sys.argv[1], "wb").write(ico([16, 24, 32, 48, 64, 256]))
