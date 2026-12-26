"""Offline build: a copy of one Garmin 2-bit font with the Georgian letters and the lari sign added.

Reads the exported original, checks its SHA-256 against the recorded baseline, and writes the
result to work/build/. It never touches a watch, and the output name is one a watch ignores.
"""

import hashlib
import io
import json
import os
import re
import sys
from pathlib import Path

from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont
from PIL import Image, ImageDraw, ImageFont, features

sys.path.insert(0, str(Path(__file__).resolve().parent))
import bitmap_font as bf  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
NOTO = ROOT / "third_party/noto-sans-georgian/NotoSansGeorgian.ttf"
NOTO_SHA256 = "fbc282fa1995b77383a66ea3131e2dfee5fc03233a279ce36edc84b2e801c80e"
BASELINE = ROOT / "docs/evidence/baseline-amoled50.md"
OUT = ROOT / "work/build"  # Git-ignored: the result contains Garmin's copyrighted font.
TARGETS = {  # Version, height, baseline, characters.
    "006-D8945-50.fnt": (220, 31, 25, 11957),  # Title line of a pop-up.
    "006-D8945-13.fnt": (230, 36, 29, 11957),  # Message text of a pop-up (inferred).
    "006-D8945-46.fnt": (200, 44, 36, 11957),  # Sender on the first screen, with the large icon (inferred).
    "006-D8945-64.fnt": (210, 37, 30, 11957),  # Medium-weight text, use unknown.
}
WEIGHT = 400  # Noto Regular: its strokes match the watch's own Roboto text.
MKHEDRULI = range(0x10D0, 0x10F1)
MTAVRULI = range(0x1C90, 0x1CB1)
LARI = 0x20BE  # In none of the watch's 64 fonts, and common in bank messages.
GEORGIAN = (*MKHEDRULI, *MTAVRULI, LARI)
ROUND = "აიოთ"  # Letters without ascender or descender: they show the x-height.
OVERSHOOT = -20  # Font units below the baseline that shortening leaves alone.


class BuildError(Exception):
    pass


def check(condition, message):
    if not condition:
        raise BuildError(message)


def sha256(data):
    return hashlib.sha256(data).hexdigest()


def recorded_hash(name):
    row = re.search(rf"^\| `{re.escape(name)}` .*\| `([0-9a-f]{{64}})` \|$",
                    BASELINE.read_text(encoding="utf-8"), re.M)
    check(row, f"{name} is not in the recorded baseline")
    return row[1]


def ink_rows(font, text):
    """Median (first, last + 1) row with ink, over the characters of `text` the font has."""
    glyphs = {g.codepoint: g for g in font.glyphs}
    spans = []
    for char in text:
        g = glyphs.get(ord(char))
        if g is None:
            continue
        pixels = bf.unpack(g.width, font.height, g.rows)
        rows = [y for y in range(font.height) if any(pixels[y * g.width:(y + 1) * g.width])]
        spans.append((rows[0], rows[-1] + 1))
    check(spans, "The font has none of the letters used for measuring")
    spans.sort()
    return spans[len(spans) // 2]


def outlines(noto, descender):
    """Noto at WEIGHT. The part of each letter below the baseline is scaled to `descender`."""
    font = instantiateVariableFont(TTFont(io.BytesIO(noto)), {"wght": WEIGHT, "wdth": 100})
    glyf, cmap = font["glyf"], font.getBestCmap()
    names = {cmap[cp] for cp in GEORGIAN}
    pending = list(names)
    while pending:  # Letters may be built from shared parts. Scale each part once.
        glyph = glyf[pending.pop()]
        if glyph.isComposite():
            for part in glyph.components:
                check(part.y == 0, "A letter part is moved vertically; shortening would misplace it")
                if part.glyphName not in names:
                    names.add(part.glyphName)
                    pending.append(part.glyphName)
    for name in names:
        glyph = glyf[name]
        if not glyph.isComposite() and glyph.numberOfContours > 0:
            for i, (x, y) in enumerate(glyph.coordinates):
                if y < OVERSHOOT:
                    glyph.coordinates[i] = (x, round(OVERSHOOT + (y - OVERSHOOT) * descender))
            glyph.recalcBounds(glyf)
    out = io.BytesIO()
    font.save(out)
    return out.getvalue()


def draw(face, cp, height, baseline):
    """One letter as a font glyph, plus the number of ink pixels that did not fit."""
    char = chr(cp)
    width = max(1, round(face.getlength(char)))
    pad = 16
    tile = Image.new("L", (width + 2 * pad, height + 2 * pad))
    ImageDraw.Draw(tile).text((pad, pad + baseline), char, font=face, fill=255, anchor="ls")
    levels = tile.point([round(v * 3 / 255) for v in range(256)])
    inside = levels.crop((pad, pad, pad + width, pad + height))
    lost = sum(1 for v in levels.tobytes() if v) - sum(1 for v in inside.tobytes() if v)
    return bf.Glyph(cp, width, bf.pack(width, inside.tobytes())), lost


def face_for(data, size):
    return ImageFont.truetype(io.BytesIO(data), size, layout_engine=ImageFont.Layout.BASIC)


def choose_size(noto, target):
    """The size in quarter pixels whose round letters come closest to `target` pixels high."""
    data = outlines(noto, 1.0)
    big = face_for(data, 1000)
    tops = sorted(-big.getbbox(c, anchor="ls")[1] for c in ROUND)
    return round(target * 1000 / tops[len(tops) // 2] * 4) / 4


def letters(noto, size, height, baseline):
    """All Georgian letters, with descenders shortened only as far as the font's rows require."""
    for percent in range(100, 69, -1):
        face = face_for(outlines(noto, percent / 100), size)
        drawn = [draw(face, cp, height, baseline) for cp in GEORGIAN]
        if not any(lost for _, lost in drawn):
            return [g for g, _ in drawn], percent
    raise BuildError("The Georgian letters do not fit, even with shortened descenders")


def build(original, noto):
    check(sha256(noto) == NOTO_SHA256, "Not the pinned Noto Sans Georgian")
    font = bf.parse(original)
    check(bf.serialize(font) == original, "The original does not round-trip")
    top, bottom = ink_rows(font, "xz")  # Flat letters: v and w dip below the baseline.
    size = choose_size(noto, bottom - top)
    new, percent = letters(noto, size, font.height, font.baseline)
    result = bf.add_glyphs(font, new)
    data = bf.serialize(result)
    again = bf.parse(data)
    check(again == result, "The new font does not read back as built")
    check(not bf.differences(font, again), "An original character changed")
    check({g.codepoint for g in again.glyphs} - {g.codepoint for g in font.glyphs} == set(GEORGIAN),
          "The added characters are not exactly the Georgian letters and the lari sign")
    return font, again, data, {"weight": WEIGHT, "size_px": size, "descender_percent": percent,
                               "x_height_px": bottom - top}


def text_image(font, lines, color=(156, 204, 253), scale=1, gap=4):
    glyphs = {g.codepoint: g for g in font.glyphs}
    rows = [[glyphs.get(ord(c), font.glyphs[0]) for c in line] for line in lines]
    width = max(sum(g.width for g in row) for row in rows) + 16
    image = Image.new("RGB", (width, len(rows) * (font.height + gap) + 12))
    shades = [tuple(round(c * v / 3) for c in color) for v in range(4)]
    for n, row in enumerate(rows):
        x = 8
        for g in row:
            if g.width:
                tile = Image.new("RGB", (g.width, font.height))
                tile.putdata([shades[v] for v in bf.unpack(g.width, font.height, g.rows)])
                image.paste(tile, (x, 6 + n * (font.height + gap)))
            x += g.width
    return image.resize((image.width * scale, image.height * scale), Image.Resampling.NEAREST)


def replace_file(path, data):
    """Write completely or not at all."""
    part = path.with_name(path.name + ".part")
    try:
        part.write_bytes(data)
        os.replace(part, path)
    finally:
        part.unlink(missing_ok=True)


def main():
    if len(sys.argv) != 2:
        print("Usage: build_georgian.py ORIGINAL.fnt", file=sys.stderr)
        return 2
    path = Path(sys.argv[1])
    try:
        check(path.name in TARGETS, "Not a font this project has chosen to change")
        original, noto = path.read_bytes(), NOTO.read_bytes()
        check(sha256(original) == recorded_hash(path.name), "Not the recorded original font")
        font, result, data, sizing = build(original, noto)
        check((font.version, font.height, font.baseline, len(font.glyphs) - 1) == TARGETS[path.name]
              and font.part == path.stem, "The original is not the expected font")
    except (BuildError, bf.BitmapFontError, OSError) as error:
        print(f"Not built: {error}", file=sys.stderr)
        return 1
    target = OUT / font.part
    target.mkdir(parents=True, exist_ok=True)
    # The manifest is written last, so one that exists always describes the font beside it.
    (target / "build.json").unlink(missing_ok=True)
    replace_file(target / f"{font.part}.georgian.fnt", data)
    manifest = {
        "part": font.part, "version": font.version, "original_sha256": sha256(original),
        "noto_sha256": NOTO_SHA256, "result_sha256": sha256(data), "result_bytes": len(data),
        "added": len(GEORGIAN), **sizing,
        "pillow": features.version("pil"), "freetype": features.version("freetype2"),
    }
    alphabets = ["".join(map(chr, cps[i:i + 17])) for cps in (MKHEDRULI, MTAVRULI) for i in (0, 17)]
    text_image(result, ["გამარჯობა, როგორ ხარ?", "ᲒᲐᲛᲐᲠᲯᲝᲑᲐ 123 ABC xyz", *alphabets, "ბარათი *0000, 12.34 ₾", "한글 გამარჯობა 한글"],
               scale=3).save(target / "preview.png")
    replace_file(target / "build.json", (json.dumps(manifest, indent=2) + "\n").encode())
    print(json.dumps(manifest, indent=2))
    return 0


if __name__ == "__main__":
    sys.exit(main())
