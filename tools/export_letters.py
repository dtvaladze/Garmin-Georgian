"""Write the Georgian letters the Windows app adds, and synthetic fonts for its tests.

The letters are drawn from Noto Sans Georgian only. No Garmin font is read: the three numbers
below were measured on the originals when the proven versions were built.
"""

import struct
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import bitmap_font as bf  # noqa: E402
import build_georgian as bg  # noqa: E402

LETTERS = bg.ROOT / "app/GarminGeorgian.Core/Data/georgian-letters.dat"
FIXTURES = bg.ROOT / "tests/GarminGeorgian.Tests/Data"
X_HEIGHTS = {"006-D8945-50": 16, "006-D8945-13": 20, "006-D8945-46": 24}  # Pixels.


def drawn():
    """Part: (size in pixels, descender percent, letters in code point order)."""
    noto = bg.NOTO.read_bytes()
    bg.check(bg.sha256(noto) == bg.NOTO_SHA256, "Not the pinned Noto Sans Georgian")
    result = {}
    for part, x_height in X_HEIGHTS.items():
        _, height, baseline, _ = bg.TARGETS[part + ".fnt"]
        size = bg.choose_size(noto, x_height)
        glyphs, percent = bg.letters(noto, size, height, baseline)
        result[part] = size, percent, sorted(glyphs, key=lambda g: g.codepoint)
    return result


def letter_file(fonts):
    """GGL1, u16 fonts. Font: part, u16 height, baseline, letters. Letter: u32 code point, u8 width, rows."""
    out = bytearray(b"GGL1" + struct.pack("<H", len(fonts)))
    for part, (_, _, glyphs) in fonts.items():
        _, height, baseline, _ = bg.TARGETS[part + ".fnt"]
        out += struct.pack("<12sHHH", part.encode("ascii"), height, baseline, len(glyphs))
        for g in glyphs:
            out += struct.pack("<IB", g.codepoint, g.width) + g.rows
    return bytes(out)


def synthetic(part):
    """A font with the real frame and invented pixels."""
    version, height, baseline, _ = bg.TARGETS[part + ".fnt"]

    def glyph(cp):
        seed = cp or 1
        width = 5 + seed % 9
        return bf.Glyph(cp, width, bf.pack(width, bytes((seed * (y + 3) + x * x) % 4 for y in range(height) for x in range(width))))

    characters = [None, *range(ord("A"), ord("Z") + 1), *range(ord("a"), ord("z") + 1), 0xAC00]
    return bf.BitmapFont(0x0403, height, baseline, (32767, 7, 0, 1), tuple(map(glyph, characters)), version, part)


def export():
    fonts = drawn()
    files = {LETTERS: letter_file(fonts)}
    for part, (_, _, glyphs) in fonts.items():
        font = synthetic(part)
        files[FIXTURES / f"{part}.original.dat"] = bf.serialize(font)
        files[FIXTURES / f"{part}.georgian.dat"] = bf.serialize(bf.add_glyphs(font, glyphs))
    return files


def main():
    for path, data in export().items():
        path.parent.mkdir(parents=True, exist_ok=True)
        bg.replace_file(path, data)
        print(f"{path.relative_to(bg.ROOT)}: {len(data)} bytes")
    return 0


if __name__ == "__main__":
    sys.exit(main())
