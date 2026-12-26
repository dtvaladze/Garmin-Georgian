"""Read and rebuild extended emoji fonts, retaining the original pixel data."""

import sys
from dataclasses import dataclass
from itertools import chain
from struct import Struct

__all__ = ["EmojiFontError", "Image", "Node", "Glyph", "EmojiFont", "parse", "serialize"]


class EmojiFontError(ValueError):
    """Invalid extended font data or model."""


@dataclass(frozen=True, slots=True)
class Image:
    width: int
    pixels: bytes


@dataclass(frozen=True, slots=True)
class Node:
    codepoint: int
    id: int
    image: int | None
    first_child: int
    child_count: int
    flag: int


@dataclass(frozen=True, slots=True)
class Glyph:
    codepoint: int | None
    nodes: tuple[Node, ...]
    images: tuple[Image, ...]


@dataclass(frozen=True, slots=True)
class EmojiFont:
    """Glyph zero has no code point. Version is stored in hundredths."""

    flags: int
    height: int
    baseline: int
    opaque: tuple[int, int, int, int]  # Words 1, 4, 5 and 6 of the six u16s.
    extra: bytes
    leading: bytes
    glyphs: tuple[Glyph, ...]
    version: int
    part: str


_MAX_SIZE = 64 * 1024 * 1024
_FLAGS = 0x1403
_MAGIC = 0x12345678
_SIGNATURE = b"\xe2\xad\x4e\xf7\x01\x00"
_NO_IMAGE = 0xFFFF
_HEADER = Struct("<HH4I6HI4s")
_TABLE = Struct("<4I")
_RANGE = Struct("<3I")
_INDEX = Struct("<I")
_RECORD = Struct("<HH")
_NODE = Struct("<IIHHHH")
_IMAGE = Struct("<II")
_FOOTER = Struct("<6sH12sB")
_RANGES = _HEADER.size + _TABLE.size


def _check(condition: bool, message: str) -> None:
    if not condition:
        raise EmojiFontError(message)


def _dimension(value: int) -> bool:
    return type(value) is int and 1 <= value <= 255


def _u16(value: int) -> bool:
    return type(value) is int and 0 <= value <= 65535


def _valid_range(first: int, last: int) -> bool:
    return (0 <= first <= last <= 0x10FFFF
            and (last < 0xD800 or first > 0xDFFF))


def _read_ranges(data: bytes, index_start: int, data_start: int) -> list[range]:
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
        _check(index_start + next_index * _INDEX.size <= data_start, "Index too short")
        ranges.append(range(first, last + 1))
        previous = last
    _check(index_start + next_index * _INDEX.size == data_start, "Invalid index size")
    return ranges


def _read_node(data: bytes, pos: int) -> Node:
    cp, node_id, image, first, count, flag = _NODE.unpack_from(data, pos)
    return Node(cp, node_id, None if image == _NO_IMAGE else image, first, count, flag)


def _image_keys(cp: int, nodes: tuple[Node, ...], count: int) -> list[int]:
    """Validate a character's tree and return keys in descriptor order."""
    if not nodes:
        _check(count == 1, "Invalid simple image count")
        return [cp]

    keys = []
    next_child = 1  # Only the root is assigned initially.
    for i, node in enumerate(nodes):
        _check(type(node) is Node, "Invalid node")
        _check(type(node.codepoint) is int and _valid_range(node.codepoint, node.codepoint),
               "Invalid node code point")
        _check(type(node.id) is int and 0 <= node.id <= 0xFFFFFFFF, "Invalid node id")
        _check(_u16(node.first_child) and _u16(node.child_count) and _u16(node.flag),
               "Invalid node fields")
        if i == 0:
            _check(node.codepoint == cp, "Invalid root code point")
        _check(i < next_child, "Unassigned node")
        if node.child_count:
            _check(node.first_child == next_child, "Invalid first child")
            next_child += node.child_count
            _check(next_child <= len(nodes), "Invalid child count")
        if node.image is not None:
            _check(type(node.image) is int and node.image == len(keys) < count,
                   "Invalid node image index")
            keys.append(node.id)
    _check(len(keys) == count, "Invalid node image count")
    return keys


def _read_glyphs(data: bytes, ranges: list[range], index_start: int,
                 data_start: int, end: int, height: int) -> tuple[tuple[Glyph, ...], bytes]:
    _check(_INDEX.unpack_from(data, index_start)[0] == 0, "Invalid first record offset")
    if ranges:
        _check(_INDEX.unpack_from(data, index_start + _INDEX.size)[0] == 0,
               "Non-empty missing glyph")

    record = data_start
    image_start = end
    records = []
    descriptors = {}
    for i, cp in enumerate(chain.from_iterable(ranges), 1):
        # Check the computed record length against the next index entry
        # before consuming any nodes or image descriptors.
        next_index = index_start + (i + 1) * _INDEX.size
        next_record = None
        if next_index < data_start:
            next_record = data_start + _INDEX.unpack_from(data, next_index)[0]
        _check(record + _RECORD.size <= image_start, "Truncated record")
        node_count, count = _RECORD.unpack_from(data, record)
        node_start = record + _RECORD.size
        refs = node_start + node_count * _NODE.size
        record = refs + count * _IMAGE.size
        _check(record <= image_start, "Record exceeds available data")
        _check(next_record is None or record == next_record, "Invalid record offset")

        nodes = tuple(_read_node(data, pos) for pos in range(node_start, refs, _NODE.size))
        keys = _image_keys(cp, nodes, count)
        records.append((cp, nodes, keys))
        for j, key in enumerate(keys):
            _check(key not in descriptors, "Duplicate image key")
            offset, width = _IMAGE.unpack_from(data, refs + j * _IMAGE.size)
            _check(_dimension(width), "Invalid image width")
            start = data_start + offset
            _check(start >= record, "Image overlaps records")
            _check(start + width * height * 2 <= end, "Image exceeds available data")
            image_start = min(image_start, start)
            descriptors[key] = start, width

    # Validate contiguity in key order before returning images in record order.
    images = {}
    next_image = image_start
    for key in sorted(descriptors):
        start, width = descriptors[key]
        _check(start == next_image, "Invalid image offset")
        next_image = start + width * height * 2
        images[key] = Image(width, data[start:next_image])
    _check(next_image == end, "Invalid end of images")

    glyphs = [Glyph(None, (), ())]
    for cp, nodes, keys in records:
        glyphs.append(Glyph(cp, nodes, tuple(images[key] for key in keys)))
    return tuple(glyphs), data[record:image_start]


def parse(data: bytes) -> EmojiFont:
    """Validate the complete layout and retain all opaque data verbatim."""
    _check(type(data) is bytes, "Expected bytes")
    _check(_RANGES + _INDEX.size + _FOOTER.size <= len(data) <= _MAX_SIZE,
           "Invalid file size")
    (size, flags, end, ranges_start, index_start, data_start,
     first, height, baseline, a, b, c, magic, extra) = _HEADER.unpack_from(data)
    _check(size == _HEADER.size and ranges_start == size, "Invalid header size")
    _check(flags == _FLAGS, "Invalid flags")
    _check(magic == _MAGIC, "Invalid magic")
    _check(_dimension(height), "Invalid height")
    _check(end + _FOOTER.size == len(data), "Invalid footer offset")
    _check(_RANGES <= index_start <= data_start <= end, "Invalid table offsets")

    signature, version, part, nul = _FOOTER.unpack_from(data, end)
    _check(signature == _SIGNATURE and nul == 0, "Invalid footer")
    _check(all(32 <= byte <= 126 for byte in part), "Invalid part number")
    ranges = _read_ranges(data, index_start, data_start)
    glyphs, leading = _read_glyphs(data, ranges, index_start, data_start, end, height)
    return EmojiFont(flags, height, baseline, (first, a, b, c), extra, leading,
                     glyphs, version, part.decode("ascii"))


def _measure(font: EmojiFont) -> tuple[int, int, dict[int, tuple[int, Image]]]:
    """Validate the model and locate each image's descriptor relative to data_start."""
    _check(type(font) is EmojiFont, "Expected an emoji font")
    _check(_u16(font.flags) and font.flags == _FLAGS, "Invalid flags")
    _check(_dimension(font.height), "Invalid height")
    _check(_u16(font.baseline), "Invalid baseline")
    _check(type(font.opaque) is tuple and len(font.opaque) == 4
           and all(map(_u16, font.opaque)), "Invalid opaque words")
    _check(type(font.extra) is bytes and len(font.extra) == 4, "Invalid extra bytes")
    _check(type(font.leading) is bytes, "Invalid leading bytes")
    _check(_u16(font.version), "Invalid version")
    _check(type(font.part) is str and len(font.part) == 12
           and font.part.isascii() and font.part.isprintable(), "Invalid part number")
    _check(type(font.glyphs) is tuple and 1 <= len(font.glyphs) <= 0x110000 - 0x800 + 1,
           "Invalid glyph count")

    records = pixels = 0
    descriptors = {}
    previous = -1
    for i, glyph in enumerate(font.glyphs):
        _check(type(glyph) is Glyph, "Invalid glyph")
        _check(type(glyph.nodes) is tuple and _u16(len(glyph.nodes)), "Invalid nodes")
        _check(type(glyph.images) is tuple and _u16(len(glyph.images)), "Invalid images")
        cp = glyph.codepoint
        if i == 0:
            _check(cp is None and not glyph.nodes and not glyph.images, "Invalid missing glyph")
            continue
        _check(type(cp) is int and _valid_range(cp, cp), "Invalid code point")
        _check(cp > previous, "Code points must increase")
        previous = cp
        keys = _image_keys(cp, glyph.nodes, len(glyph.images))
        records += _RECORD.size + len(glyph.nodes) * _NODE.size
        for key, image in zip(keys, glyph.images):
            _check(key not in descriptors, "Duplicate image key")
            _check(type(image) is Image and _dimension(image.width), "Invalid image width")
            _check(type(image.pixels) is bytes
                   and len(image.pixels) == image.width * font.height * 2, "Invalid pixel size")
            descriptors[key] = records, image
            records += _IMAGE.size
            pixels += len(image.pixels)
        _check(records + pixels <= _MAX_SIZE, "Invalid file size")
    return records, pixels, descriptors


def _ranges(glyphs: tuple[Glyph, ...]):
    """Yield maximal ranges from validated, strictly increasing code points."""
    i = 1
    while i < len(glyphs):
        start = i
        while i + 1 < len(glyphs) and glyphs[i + 1].codepoint == glyphs[i].codepoint + 1:
            i += 1
        yield glyphs[start].codepoint, glyphs[i].codepoint, start
        i += 1


def serialize(font: EmojiFont) -> bytes:
    """Rebuild the tables, offsets, records, images and footer from the model."""
    records, pixels, descriptors = _measure(font)
    count = sum(1 for _ in _ranges(font.glyphs))
    table_size = _TABLE.size + count * _RANGE.size
    index_start = _HEADER.size + table_size
    data_start = index_start + len(font.glyphs) * _INDEX.size
    leading_start = data_start + records
    image = leading_start + len(font.leading)
    end = image + pixels
    _check(end + _FOOTER.size <= _MAX_SIZE, "Invalid file size")

    out = bytearray(end + _FOOTER.size)
    first, a, b, c = font.opaque
    _HEADER.pack_into(out, 0, _HEADER.size, font.flags, end, _HEADER.size,
                      index_start, data_start, first, font.height, font.baseline,
                      a, b, c, _MAGIC, font.extra)
    _TABLE.pack_into(out, _HEADER.size, _RANGE.size, table_size, 0, count)
    for i, entry in enumerate(_ranges(font.glyphs)):
        _RANGE.pack_into(out, _RANGES + i * _RANGE.size, *entry)

    out[leading_start:image] = font.leading
    record = data_start
    for i, glyph in enumerate(font.glyphs):
        _INDEX.pack_into(out, index_start + i * _INDEX.size, record - data_start)
        if i == 0:
            continue
        _RECORD.pack_into(out, record, len(glyph.nodes), len(glyph.images))
        record += _RECORD.size
        for node in glyph.nodes:
            index = _NO_IMAGE if node.image is None else node.image
            _NODE.pack_into(out, record, node.codepoint, node.id, index,
                            node.first_child, node.child_count, node.flag)
            record += _NODE.size
        record += len(glyph.images) * _IMAGE.size

    # Fill each reserved descriptor as its pixels are written in key order.
    for key in sorted(descriptors):
        ref, item = descriptors[key]
        _IMAGE.pack_into(out, data_start + ref, image - data_start, item.width)
        out[image:image + len(item.pixels)] = item.pixels
        image += len(item.pixels)
    _FOOTER.pack_into(out, end, _SIGNATURE, font.version, font.part.encode("ascii"), 0)
    return bytes(out)


def _main() -> int:
    if len(sys.argv) != 2:
        print("Usage: emoji_font.py FILE", file=sys.stderr)
        return 2
    try:
        with open(sys.argv[1], "rb") as source:
            data = source.read(_MAX_SIZE + 1)
        font = parse(data)
        identical = serialize(font) == data
    except OSError:
        print("Cannot read file", file=sys.stderr)
        return 2
    except EmojiFontError as exc:
        print(exc, file=sys.stderr)
        return 2

    characters = len(font.glyphs) - 1
    simple = images = 0
    widths = set()
    for glyph in font.glyphs:
        if glyph.codepoint is not None and not glyph.nodes and len(glyph.images) == 1:
            simple += 1
        images += len(glyph.images)
        widths.update(item.width for item in glyph.images)

    print(f"flags: {font.flags:#06x}")
    print(f"height: {font.height}")
    print(f"baseline: {font.baseline}")
    print(f"ranges: {sum(1 for _ in _ranges(font.glyphs))}")
    print(f"characters: {characters}")
    print(f"simple glyphs: {simple}")
    print(f"sequence glyphs: {characters - simple}")
    print(f"images: {images}")
    print("widths:", ", ".join(map(str, sorted(widths))))
    print(f"bytes: {len(data)}")
    print(f"version: {font.version // 100}.{font.version % 100:02d}")
    print(f"part: {font.part}")
    print("round trip:", "identical" if identical else "DIFFERENT")
    return 0 if identical else 1


if __name__ == "__main__":
    sys.exit(_main())
