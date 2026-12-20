"""Zeichnet das App-Symbol (roter Kreis mit weißem Wiedergabe-Dreieck) und schreibt Assets/AppIcon.ico.

Aufruf: python tools/make_icon.py
Reines Python (nur Standardbibliothek); die PNG-Bilder liegen komprimiert in der ICO-Datei.
"""
import struct
import zlib
from pathlib import Path

SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]
RED = (0xFF, 0x00, 0x33)
RED_DARK = (0xD6, 0x00, 0x2B)
SUB = 4  # 4x4 Unterabtastung für glatte Kanten


def in_triangle(p, a, b, c):
    def side(p1, p2, p3):
        return (p1[0] - p3[0]) * (p2[1] - p3[1]) - (p2[0] - p3[0]) * (p1[1] - p3[1])
    d1, d2, d3 = side(p, a, b), side(p, b, c), side(p, c, a)
    return not ((d1 < 0 or d2 < 0 or d3 < 0) and (d1 > 0 or d2 > 0 or d3 > 0))


def render(size):
    rows = []
    cx = cy = 0.5
    radius = 0.47
    # Dreieck, optisch mittig (etwas nach rechts verschoben)
    tri = ((0.40, 0.30), (0.40, 0.70), (0.72, 0.50))
    for y in range(size):
        row = bytearray([0])  # PNG-Filter „keiner“
        for x in range(size):
            r = g = b = a = 0
            for sy in range(SUB):
                for sx in range(SUB):
                    u = (x + (sx + 0.5) / SUB) / size
                    v = (y + (sy + 0.5) / SUB) / size
                    if (u - cx) ** 2 + (v - cy) ** 2 > radius ** 2:
                        continue
                    t = v  # leichter Verlauf von oben (hell) nach unten (dunkel)
                    base = tuple(RED[i] + (RED_DARK[i] - RED[i]) * t for i in range(3))
                    col = (255, 255, 255) if in_triangle((u, v), *tri) else base
                    r += col[0]; g += col[1]; b += col[2]; a += 255
            n = SUB * SUB
            if a == 0:
                row += bytes((0, 0, 0, 0))
            else:
                covered = a // 255  # Anzahl getroffener Teilpixel
                row += bytes((round(r / covered), round(g / covered), round(b / covered), round(a / n)))
        rows.append(bytes(row))
    return rows


def png(size):
    raw = b"".join(render(size))

    def chunk(tag, data):
        body = tag + data
        return struct.pack(">I", len(data)) + body + struct.pack(">I", zlib.crc32(body) & 0xFFFFFFFF)

    return (b"\x89PNG\r\n\x1a\n"
            + chunk(b"IHDR", struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(raw, 9))
            + chunk(b"IEND", b""))


def main():
    images = [(s, png(s)) for s in SIZES]
    header = struct.pack("<HHH", 0, 1, len(images))
    offset = 6 + 16 * len(images)
    entries = b""
    for size, data in images:
        entries += struct.pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(data), offset)
        offset += len(data)
    out = Path(__file__).resolve().parent.parent / "src" / "YtmWindows.App" / "Assets" / "AppIcon.ico"
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_bytes(header + entries + b"".join(d for _, d in images))
    print(f"{out} ({out.stat().st_size // 1024} KB)")


if __name__ == "__main__":
    main()
