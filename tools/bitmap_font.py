"""Read, extend and rebuild plain two-bit bitmap fonts offline."""

import sys
from collections.abc import Iterable, Iterator
from dataclasses import dataclass, replace
from itertools import chain
from struct import Struct

__all__ = [
    "BitmapFontError", "Glyph", "BitmapFont", "parse", "serialize",
    "pack", "unpack", "add_glyphs", "differences",
]


class BitmapFontError(ValueError):
    """Invalid bitmap font data or model."""


@dataclass(frozen=True, slots=True)
class Glyph:
    """Packed rows, with the leftmost pixel in the lowest two bits."""

    codepoint: int | None
    width: int
    rows: bytes


@dataclass(frozen=True, slots=True)
class BitmapFont:
    """Glyph zero has no code point. Version is stored in hundredths."""

    flags: int
    height: int
    baseline: int
    opaque: tuple[int, int, int, int]  # Words 1, 4, 5 and 6 of the six u16s.
    glyphs: tuple[Glyph, ...]
    version: int
    part: str


_MAX_SIZE = 32 * 1024 * 1024
_MAX_PIXELS = 1 << 24
_FLAGS = 0x0403
_MAGIC = 0x12345678
_SIGNATURE = b"\xe2\xad\x4e\xf7\x01\x00"
_HEADER = Struct("<HH4I6HI")
_TABLE = Struct("<4I")
_RANGE = Struct("<3I")
_INDEX = Struct("<I")
_FOOTER = Struct("<6sH12sB")
_RANGES = _HEADER.size + _TABLE.size


def _check(condition: bool, message: str) -> None:
    if not condition:
        raise BitmapFontError(message)


def _u16(value: int) -> bool:
    return type(value) is int and 0 <= value <= 65535


def _check_height(height: int) -> None:
    _check(type(height) is int and 1 <= height <= 255, "Invalid height")


def _check_metrics(flags: int, height: int, baseline: int) -> None:
    _check(_u16(flags) and flags == _FLAGS, "Invalid flags")
    _check_height(height)
    _check(_u16(baseline) and baseline <= height, "Invalid baseline")


def _stride(width: int) -> int:
    _check(type(width) is int and 0 <= width <= 255, "Invalid width")
    return (width + 3) // 4


def _check_rows(width: int, height: int, rows: bytes) -> int:
    stride = _stride(width)
    _check(type(rows) is bytes and len(rows) == stride * height, "Invalid pixel size")
    if width % 4:
        # Only the last byte of each row can contain padding.
        _check(max(rows[stride - 1::stride]) < 1 << (2 * (width % 4)), "Nonzero row padding")
    return stride


def pack(width: int, pixels: bytes) -> bytes:
    """Pack one byte per pixel, inferring the height from complete rows."""
    stride = _stride(width)
    _check(type(pixels) is bytes, "Expected pixel bytes")
    if width == 0:
        _check(not pixels, "Invalid pixel size")
        return b""
    height, remainder = divmod(len(pixels), width)
    _check(remainder == 0, "Incomplete row")
    _check_height(height)
    rows = bytearray(stride * height)
    for i, pixel in enumerate(pixels):
        _check(pixel <= 3, "Invalid pixel value")
        y, x = divmod(i, width)
        rows[y * stride + x // 4] |= pixel << (2 * (x % 4))
    return bytes(rows)


def unpack(width: int, height: int, rows: bytes) -> bytes:
    """Expand checked, byte-aligned rows to one byte per pixel."""
    _check_height(height)
    stride = _check_rows(width, height, rows)
    return bytes((rows[y * stride + x // 4] >> (2 * (x % 4))) & 3
                 for y in range(height) for x in range(width))


def _valid_range(first: int, last: int) -> bool:
    return (0 <= first <= last <= 0x10FFFF
            and (last < 0xD800 or first > 0xDFFF))


def _read_ranges(data: bytes, index_start: int, pixels_start: int) -> list[range]:
    stride, size, reserved, count = _TABLE.unpack_from(data, _HEADER.size)
    _check(stride == _RANGE.size and reserved == 0, "Invalid range header")
    _check(size == _TABLE.size + count * _RANGE.size
           and index_start == _HEADER.size + size, "Invalid range table size")

    ranges = []
    next_index = 1
    previous = -2  # Allow U+0000 while requiring gaps between ranges.
    for pos in range(_RANGES, index_start, _RANGE.size):
        first, last, index = _RANGE.unpack_from(data, pos)
        _check(_valid_range(first, last), "Invalid code point range")
        _check(first > previous + 1, "Unsorted or nonmaximal ranges")
        _check(index == next_index, "Invalid range glyph index")
        next_index += last - first + 1
        _check(index_start + next_index * _INDEX.size <= pixels_start, "Index too short")
        ranges.append(range(first, last + 1))
        previous = last
    _check(index_start + next_index * _INDEX.size == pixels_start, "Invalid index size")
    return ranges


def parse(data: bytes) -> BitmapFont:
    """Validate the complete layout without expanding individual pixels."""
    _check(type(data) is bytes, "Expected bytes")
    _check(_RANGES + _INDEX.size + _FOOTER.size <= len(data) <= _MAX_SIZE,
           "Invalid file size")
    (size, flags, end, ranges_start, index_start, pixels_start,
     first, height, baseline, a, b, c, magic) = _HEADER.unpack_from(data)
    _check(size == _HEADER.size and ranges_start == size, "Invalid header size")
    _check(magic == _MAGIC, "Invalid magic")
    _check_metrics(flags, height, baseline)
    _check(end + _FOOTER.size == len(data), "Invalid footer offset")
    _check(_RANGES <= index_start <= pixels_start <= end, "Invalid table offsets")
    _check(end - pixels_start <= _MAX_PIXELS, "Pixel section too large")

    signature, version, part, nul = _FOOTER.unpack_from(data, end)
    _check(signature == _SIGNATURE and nul == 0, "Invalid footer")
    _check(all(32 <= byte <= 126 for byte in part), "Invalid part number")
    ranges = _read_ranges(data, index_start, pixels_start)

    glyphs = []
    start = pixels_start
    for i, cp in enumerate(chain((None,), chain.from_iterable(ranges))):
        entry, = _INDEX.unpack_from(data, index_start + i * _INDEX.size)
        width = entry >> 24
        _check((entry & 0xFFFFFF) == start - pixels_start, "Invalid pixel offset")
        stop = start + _stride(width) * height
        _check(stop <= end, "Glyph exceeds available pixels")
        rows = data[start:stop]
        _check_rows(width, height, rows)
        glyphs.append(Glyph(cp, width, rows))
        start = stop
    _check(start == end, "Invalid end of pixels")
    return BitmapFont(flags, height, baseline, (first, a, b, c), tuple(glyphs),
                      version, part.decode("ascii"))


def _character_codepoint(glyph: Glyph) -> int:
    _check(type(glyph) is Glyph, "Invalid glyph")
    cp = glyph.codepoint
    _check(type(cp) is int and _valid_range(cp, cp), "Invalid code point")
    return cp


def _check_order(font: BitmapFont) -> None:
    _check(type(font) is BitmapFont, "Expected a bitmap font")
    _check(type(font.glyphs) is tuple and 1 <= len(font.glyphs) <= 0x110000 - 0x800 + 1,
           "Invalid glyph count")
    zero = font.glyphs[0]
    _check(type(zero) is Glyph and zero.codepoint is None, "Invalid missing glyph")
    previous = -1
    for i in range(1, len(font.glyphs)):
        cp = _character_codepoint(font.glyphs[i])
        _check(cp > previous, "Code points must increase")
        previous = cp


def _include_rows(pixels: int, glyph: Glyph, height: int) -> int:
    _check_rows(glyph.width, height, glyph.rows)
    pixels += len(glyph.rows)
    _check(pixels <= _MAX_PIXELS, "Pixel section too large")
    return pixels


def _check_last_offset(pixels: int, last: Glyph) -> None:
    # Offsets never decrease. Even an empty final glyph needs a 24-bit start.
    _check(pixels - len(last.rows) < _MAX_PIXELS, "Invalid pixel offset")


def _measure(font: BitmapFont) -> int:
    """Validate the model before allocating the output buffer."""
    _check_order(font)
    _check_metrics(font.flags, font.height, font.baseline)
    _check(type(font.opaque) is tuple and len(font.opaque) == 4
           and all(map(_u16, font.opaque)), "Invalid opaque words")
    _check(_u16(font.version), "Invalid version")
    _check(type(font.part) is str and len(font.part) == 12
           and font.part.isascii() and font.part.isprintable(), "Invalid part number")

    pixels = 0
    for glyph in font.glyphs:
        pixels = _include_rows(pixels, glyph, font.height)
    _check_last_offset(pixels, font.glyphs[-1])
    return pixels


def _ranges(glyphs: tuple[Glyph, ...]) -> Iterator[tuple[int, int, int]]:
    """Yield maximal ranges from validated, strictly increasing code points."""
    i = 1
    while i < len(glyphs):
        start = i
        while i + 1 < len(glyphs) and glyphs[i + 1].codepoint == glyphs[i].codepoint + 1:
            i += 1
        yield glyphs[start].codepoint, glyphs[i].codepoint, start
        i += 1


def serialize(font: BitmapFont) -> bytes:
    """Rebuild the range table, index, contiguous pixels and footer."""
    pixels = _measure(font)
    count = sum(1 for _ in _ranges(font.glyphs))
    table_size = _TABLE.size + count * _RANGE.size
    index_start = _HEADER.size + table_size
    pixels_start = index_start + len(font.glyphs) * _INDEX.size
    end = pixels_start + pixels
    _check(end + _FOOTER.size <= _MAX_SIZE, "Invalid file size")

    out = bytearray(end + _FOOTER.size)
    first, a, b, c = font.opaque
    _HEADER.pack_into(out, 0, _HEADER.size, font.flags, end, _HEADER.size,
                      index_start, pixels_start, first, font.height, font.baseline,
                      a, b, c, _MAGIC)
    _TABLE.pack_into(out, _HEADER.size, _RANGE.size, table_size, 0, count)
    for i, entry in enumerate(_ranges(font.glyphs)):
        _RANGE.pack_into(out, _RANGES + i * _RANGE.size, *entry)

    start = pixels_start
    for i, glyph in enumerate(font.glyphs):
        entry = glyph.width << 24 | (start - pixels_start)
        _INDEX.pack_into(out, index_start + i * _INDEX.size, entry)
        stop = start + len(glyph.rows)
        out[start:stop] = glyph.rows
        start = stop
    _FOOTER.pack_into(out, end, _SIGNATURE, font.version, font.part.encode("ascii"), 0)
    return bytes(out)


def add_glyphs(font: BitmapFont, new: Iterable[Glyph]) -> BitmapFont:
    """Insert new characters in code point order, keeping glyph zero first."""
    pixels = _measure(font)
    characters = {g.codepoint: g for g in font.glyphs if g.codepoint is not None}
    try:
        additions = iter(new)
    except TypeError:
        raise BitmapFontError("Expected an iterable of glyphs") from None
    for glyph in additions:
        cp = _character_codepoint(glyph)
        _check(cp not in characters, "Duplicate code point")
        pixels = _include_rows(pixels, glyph, font.height)
        characters[cp] = glyph
    glyphs = (font.glyphs[0], *(characters[cp] for cp in sorted(characters)))
    _check_last_offset(pixels, glyphs[-1])
    return replace(font, glyphs=glyphs)


def differences(old: BitmapFont, new: BitmapFont) -> list[str]:
    """Report each kind of change once, ignoring newly added characters."""
    _check_order(old)
    _check_order(new)
    lines = []
    for before, after, message in (
        (old.flags, new.flags, "Flags changed"),
        (old.height, new.height, "Height changed"),
        (old.baseline, new.baseline, "Baseline changed"),
        (old.opaque, new.opaque, "Opaque words changed"),
        (old.version, new.version, "Version changed"),
        (old.part, new.part, "Part number changed"),
    ):
        if before != after:
            lines.append(message)

    current = {g.codepoint: g for g in new.glyphs}
    for glyph in old.glyphs:
        other = current.get(glyph.codepoint)
        if other is None:
            lines.append("Glyph removed")
        elif glyph.codepoint is None:
            if glyph != other:
                lines.append("Missing glyph changed")
        else:
            if glyph.width != other.width:
                lines.append("Glyph width changed")
            if glyph.rows != other.rows:
                lines.append("Glyph pixels changed")
    return list(dict.fromkeys(lines))


def _main() -> int:
    if len(sys.argv) != 2:
        print("Usage: bitmap_font.py FILE", file=sys.stderr)
        return 2
    try:
        with open(sys.argv[1], "rb") as source:
            data = source.read(_MAX_SIZE + 1)
        font = parse(data)
        identical = serialize(font) == data
    except OSError:
        print("Cannot read file", file=sys.stderr)
        return 2
    except BitmapFontError as exc:
        print(exc, file=sys.stderr)
        return 2

    widths = {glyph.width for glyph in font.glyphs}
    print(f"flags: {font.flags:#06x}")
    print(f"height: {font.height}")
    print(f"baseline: {font.baseline}")
    print(f"ranges: {sum(1 for _ in _ranges(font.glyphs))}")
    print(f"characters: {len(font.glyphs) - 1}")
    print(f"widths: {min(widths)}-{max(widths)}")
    print(f"bytes: {len(data)}")
    print(f"version: {font.version // 100}.{font.version % 100:02d}")
    print(f"part: {font.part}")
    print("round trip:", "identical" if identical else "DIFFERENT")
    return 0 if identical else 1


if __name__ == "__main__":
    sys.exit(_main())
