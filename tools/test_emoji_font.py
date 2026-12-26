"""Offline tests using only hand-packed, synthetic font data."""

import io
import struct
import sys
import unittest
from contextlib import redirect_stderr, redirect_stdout
from dataclasses import FrozenInstanceError, replace
from unittest.mock import patch

import emoji_font as ef


LEADING = b"\xff\x00\xff\x80\x01"
HEART = b"\xff\xff" * 72
ROOT = b"\x01\x00" * 48
LEFT = b"\x02\x00" * 56
RIGHT = b"\x03\x00" * 64
SMILE = b"\x04\x00" * 72
PART = "006-D1234-56"
END = 857

# Each change is applied to one packed field and to the corresponding model.
BAD_NODES = (
    ("wrong root", 0, "codepoint", 0x2764),
    ("surrogate child", 1, "codepoint", 0xD800),
    ("child past Unicode", 1, "codepoint", 0x110000),
    ("root points to itself", 0, "first_child", 0),
    ("skipped child", 1, "first_child", 4),
    ("shared child", 2, "first_child", 3),
    ("children past end", 2, "child_count", 2),
    ("unassigned node", 2, "child_count", 0),
    ("first image not zero", 0, "image", 1),
    ("skipped image", 2, "image", 2),
    ("repeated image", 3, "image", 1),
    ("image past end", 4, "image", 3),
    ("unused image", 3, "image", None),
    ("duplicate node key", 3, "id", 0xE000),
    ("duplicate earlier simple key", 3, "id", 0x2764),
    ("duplicate later simple key", 3, "id", 0x1F600),
)


def sample():
    # Absolute starts: ranges 56, index 80, records 96, leading 228,
    # pixels 233, footer 857. Image and index offsets are relative to 96.
    return b"".join((
        struct.pack("<HH4I6HI", 40, 0x1403, END, 40, 80, 96,
                    32767, 2, 1, 0, 2, 1, 0x12345678),
        b"\x01\x01\x00\x00",
        struct.pack("<4I", 12, 40, 0, 2),
        struct.pack("<3I", 0x2764, 0x2765, 1),
        struct.pack("<3I", 0x1F600, 0x1F600, 3),
        struct.pack("<4I", 0, 0, 12, 120),
        struct.pack("<HHII", 0, 1, 137, 36),
        struct.pack("<HH", 5, 3),
        struct.pack("<IIHHHH", 0x2765, 0x20000, 0, 1, 2, 1),
        struct.pack("<IIHHHH", 0xFE0F, 0, 0xFFFF, 3, 1, 0),
        struct.pack("<IIHHHH", 0x1F3FB, 0xE000, 1, 4, 1, 1),
        struct.pack("<IIHHHH", 0x20E3, 0xE002, 2, 0xFFFF, 0, 0xABCD),
        struct.pack("<IIHHHH", 0x200D, 0xE000, 0xFFFF, 7, 0, 0),
        struct.pack("<6I", 665, 24, 281, 28, 393, 32),
        struct.pack("<HHII", 0, 1, 521, 36),
        # Keys: U+2764, 0xE000, 0xE002, U+1F600, 0x20000.
        LEADING, HEART, LEFT, RIGHT, SMILE, ROOT,
        b"\xe2\xad\x4e\xf7\x01\x00\xd2\x00" + PART.encode("ascii") + b"\x00",
    ))


def sample_model():
    nodes = (
        ef.Node(0x2765, 0x20000, 0, 1, 2, 1),
        ef.Node(0xFE0F, 0, None, 3, 1, 0),
        ef.Node(0x1F3FB, 0xE000, 1, 4, 1, 1),
        ef.Node(0x20E3, 0xE002, 2, 0xFFFF, 0, 0xABCD),
        ef.Node(0x200D, 0xE000, None, 7, 0, 0),
    )
    return ef.EmojiFont(
        flags=0x1403, height=2, baseline=1, opaque=(32767, 0, 2, 1),
        extra=b"\x01\x01\x00\x00", leading=LEADING,
        glyphs=(
            ef.Glyph(None, (), ()),
            ef.Glyph(0x2764, (), (ef.Image(36, HEART),)),
            ef.Glyph(0x2765, nodes, (ef.Image(24, ROOT), ef.Image(28, LEFT),
                                     ef.Image(32, RIGHT))),
            ef.Glyph(0x1F600, (), (ef.Image(36, SMILE),)),
        ),
        version=210, part=PART,
    )


def large_sample():
    count = 4096
    stride = 36 * 36 * 2
    data_start = 68 + 4 * (count + 1)
    end = data_start + count * (12 + stride)
    return b"".join((
        struct.pack("<HH4I6HI4s", 40, 0x1403, end, 40, 68, data_start,
                    7, 36, 31, 8, 9, 10, 0x12345678, b"test"),
        struct.pack("<7I", 12, 28, 0, 1, 0, count - 1, 1),
        struct.pack("<I", 0),
        b"".join(struct.pack("<I", i * 12) for i in range(count)),
        b"".join(struct.pack("<HHII", 0, 1, count * 12 + i * stride, 36)
                 for i in range(count)),
        b"\x34\x12" * (count * stride // 2),
        b"\xe2\xad\x4e\xf7\x01\x00\xd2\x00" + PART.encode("ascii") + b"\x00",
    ))


def changed(offset, fmt, value):
    data = bytearray(sample())
    struct.pack_into("<" + fmt, data, offset, value)
    return bytes(data)


class ParseTests(unittest.TestCase):
    def test_hand_packed_font(self):
        raw = sample()
        font = ef.parse(raw)
        self.assertEqual(font, sample_model())
        self.assertEqual(ef.serialize(font), raw)
        self.assertFalse(hasattr(font.glyphs[2].nodes[0], "__dict__"))
        for obj, key in ((font, "height"), (font.glyphs[1], "nodes"),
                         (font.glyphs[2].nodes[0], "flag"),
                         (font.glyphs[1].images[0], "pixels")):
            with self.assertRaises(FrozenInstanceError):
                setattr(obj, key, None)

    def test_large_plain_offsets_and_opaque_values(self):
        data = large_sample()
        font = ef.parse(data)
        self.assertEqual(font.opaque, (7, 8, 9, 10))
        self.assertEqual(font.extra, b"test")
        self.assertEqual(font.leading, b"")
        self.assertEqual(len(font.glyphs), 4097)
        self.assertEqual(ef.serialize(font), data)

    def test_every_truncation(self):
        raw = sample()
        for length in range(len(raw)):
            with self.subTest(length=length), self.assertRaises(ef.EmojiFontError):
                ef.parse(raw[:length])

    def test_truncated_body_with_valid_footer_and_end(self):
        raw = sample()
        for end in range(60, END):
            data = bytearray(raw[:end] + raw[END:])
            struct.pack_into("<I", data, 4, end)
            with self.subTest(end=end), self.assertRaises(ef.EmojiFontError):
                ef.parse(bytes(data))

    def test_one_bad_field(self):
        for field, offset, fmt, value in (
            ("header size", 0, "H", 36),
            ("flags", 2, "H", 0x1402),
            ("end", 4, "I", END + 1),
            ("ranges start", 8, "I", 41),
            ("index start", 12, "I", 79),
            ("data start", 16, "I", 100),
            ("height zero", 22, "H", 0),
            ("height too large", 22, "H", 256),
            ("magic", 32, "I", 0),
            ("range stride", 40, "I", 16),
            ("range size", 44, "I", 41),
            ("reserved", 48, "I", 1),
            ("range count", 52, "I", 0xFFFFFFFF),
            ("reversed", 56, "I", 0x2766),
            ("first glyph", 64, "I", 0),
            ("overlap", 68, "I", 0x2765),
            ("surrogate", 68, "I", 0xD800),
            ("spans surrogates", 68, "I", 0xD7FF),
            ("past Unicode", 72, "I", 0x110000),
            ("skipped glyph", 76, "I", 4),
            ("coverage", 72, "I", 0x1F601),
            ("index zero", 80, "I", 4),
            ("index one", 84, "I", 1),
            ("empty character", 88, "I", 0),
            ("gap between records", 92, "I", 121),
            ("packed index", 92, "I", 0x01000078),
            ("node count", 108, "H", 0xFFFF),
            ("image count", 110, "H", 0xFFFF),
            ("empty final glyph", 218, "H", 0),
            ("multiple simple images", 218, "H", 2),
            ("image in record", 100, "I", 131),
            ("image past data", 100, "I", 0xFFFFFFFF),
            ("width zero", 104, "I", 0),
            ("width too large", 104, "I", 256),
            ("late reference in records", 220, "I", 130),
            ("shared image", 200, "I", 137),
            ("gap between images", 200, "I", 282),
            ("overlapping images", 208, "I", 392),
            ("last image too long", 196, "I", 25),
            ("last image too short", 196, "I", 23),
            ("keys out of physical order", 116, "I", 0xE001),
            ("footer signature", END, "B", 0),
            ("footer prefix", END + 5, "B", 1),
            ("non-ASCII part", END + 8, "B", 255),
            ("embedded NUL", END + 14, "B", 0),
            ("part terminator", END + 20, "B", 1),
        ):
            with self.subTest(field=field), self.assertRaises(ef.EmojiFontError):
                ef.parse(changed(offset, fmt, value))

    def test_bad_nodes(self):
        fields = {"codepoint": (0, "I"), "id": (4, "I"), "image": (8, "H"),
                  "first_child": (10, "H"), "child_count": (12, "H")}
        for case, index, field, value in BAD_NODES:
            offset, fmt = fields[field]
            with self.subTest(case=case), self.assertRaises(ef.EmojiFontError):
                ef.parse(changed(112 + 16 * index + offset, fmt,
                                 0xFFFF if value is None else value))

    def test_nonempty_glyph_zero(self):
        with self.assertRaisesRegex(ef.EmojiFontError, "missing glyph"):
            ef.parse(changed(84, "I", 12))

    def test_disconnected_node_cannot_assign_itself(self):
        # The child spans still cover 1..4 in order, but node 1 is unreachable.
        data = bytearray(sample())
        struct.pack_into("<H", data, 124, 0)
        struct.pack_into("<HH", data, 138, 1, 3)
        with self.assertRaises(ef.EmojiFontError):
            ef.parse(bytes(data))

    def test_swapped_image_indexes_with_full_coverage(self):
        data = bytearray(sample())
        struct.pack_into("<H", data, 152, 2)
        struct.pack_into("<H", data, 168, 1)
        with self.assertRaises(ef.EmojiFontError):
            ef.parse(bytes(data))

    def test_contiguous_images_in_record_order(self):
        data = bytearray(sample())
        # With this smaller root id the two orders agree.
        struct.pack_into("<I", data, 116, 0xD000)
        struct.pack_into("<6I", data, 192, 281, 24, 377, 28, 489, 32)
        struct.pack_into("<I", data, 220, 617)
        data[233:END] = HEART + ROOT + LEFT + RIGHT + SMILE
        self.assertEqual(ef.serialize(ef.parse(bytes(data))), data)
        # Changing just the id leaves a contiguous but wrongly ordered stream.
        struct.pack_into("<I", data, 116, 0x20000)
        with self.assertRaisesRegex(ef.EmojiFontError, "Invalid image offset"):
            ef.parse(bytes(data))

    def test_smallest_offset_is_not_first_reference(self):
        data = bytearray(sample())
        struct.pack_into("<I", data, 148, 0x100)
        struct.pack_into("<I", data, 200, 137)
        struct.pack_into("<I", data, 100, 249)
        data[233:END] = LEFT + HEART + RIGHT + SMILE + ROOT
        font = ef.parse(bytes(data))
        self.assertEqual(font.leading, LEADING)
        self.assertEqual(font.glyphs[2].images[1].pixels, LEFT)
        self.assertEqual(ef.serialize(font), data)

    def test_non_maximal_ranges_with_correct_coverage(self):
        data = bytearray(sample())
        struct.pack_into("<II", data, 68, 0x2766, 0x2766)
        with self.assertRaises(ef.EmojiFontError):
            ef.parse(bytes(data))

    def test_surrogate_with_correct_coverage(self):
        for cp in (0xD800, 0xDFFF, 0x110000):
            data = bytearray(sample())
            struct.pack_into("<II", data, 68, cp, cp)
            with self.subTest(cp=cp), self.assertRaises(ef.EmojiFontError):
                ef.parse(bytes(data))

    def test_trailing_bytes_inside_and_outside_data(self):
        raw = sample()
        extended = changed(4, "I", END + 1)
        for data in (raw + b"!", extended[:END] + b"!" + extended[END:]):
            with self.assertRaises(ef.EmojiFontError):
                ef.parse(data)

    def test_size_cap(self):
        with self.assertRaisesRegex(ef.EmojiFontError, "size"):
            ef.parse(bytes(64 * 1024 * 1024 + 1))


class SerializeTests(unittest.TestCase):
    def setUp(self):
        self.font = sample_model()
        self.zero, self.first, self.sequence, self.last = self.font.glyphs

    def test_key_order_with_record_order_descriptors(self):
        self.assertEqual(ef.serialize(self.font), sample())

    def test_insert_narrow_character_between_node_keys(self):
        original = ef.parse(sample())
        pixels = b"\x55\xaa" * 40
        new = ef.Glyph(0xE001, (), (ef.Image(20, pixels),))
        glyphs = original.glyphs[:3] + (new,) + original.glyphs[3:]
        data = ef.serialize(replace(original, glyphs=glyphs))
        rebuilt = ef.parse(data)
        self.assertEqual(rebuilt.glyphs[:3] + rebuilt.glyphs[4:], original.glyphs)
        self.assertEqual(rebuilt.glyphs[3], new)
        self.assertEqual(rebuilt.leading, LEADING)
        # Three ranges and five index entries put the records at 112.
        self.assertEqual(struct.unpack_from("<II", data, 112 + 120 + 4), (405, 20))
        self.assertEqual(data[112 + 149:-21], HEART + LEFT + pixels + RIGHT + SMILE + ROOT)

    def test_rebuild_after_changes(self):
        # Merge both ranges, shorten the nodes and leading block, widen an image.
        root = replace(self.sequence.nodes[0], child_count=0)
        sequence = replace(self.sequence, nodes=(root,), images=self.sequence.images[:1])
        glyphs = (self.zero, self.first, sequence,
                  ef.Glyph(0x2766, (), (ef.Image(40, bytes(160)),)))
        font = replace(self.font, glyphs=glyphs, leading=b"x", version=305)
        data = ef.serialize(font)
        self.assertEqual(struct.unpack_from("<4I", data, 4), (537, 40, 68, 84))
        self.assertEqual(struct.unpack_from("<7I", data, 40),
                         (12, 28, 0, 1, 0x2764, 0x2766, 1))
        self.assertEqual(struct.unpack_from("<4I", data, 68), (0, 0, 12, 40))
        self.assertEqual(struct.unpack_from("<II", data, 88), (53, 36))
        self.assertEqual(struct.unpack_from("<II", data, 116), (357, 24))
        self.assertEqual(struct.unpack_from("<II", data, 128), (197, 40))
        self.assertEqual(ef.parse(data), font)

    def test_upper_bounds_and_zero_key(self):
        image = ef.Image(255, bytes(255 * 255 * 2))
        nodes = (ef.Node(0x10FFFF, 0xFFFFFFFF, 0, 1, 1, 65535),
                 ef.Node(0, 0, 1, 65535, 0, 0))
        glyphs = (self.zero, ef.Glyph(0x10FFFF, nodes, (image, image)))
        font = replace(self.font, height=255, baseline=65535, glyphs=glyphs)
        self.assertEqual(ef.parse(ef.serialize(font)), font)

    def test_nonempty_glyph_zero(self):
        for glyph in (self.first, self.sequence):
            glyphs = (replace(glyph, codepoint=None), self.last)
            with self.subTest(glyph=glyph.codepoint), self.assertRaisesRegex(
                    ef.EmojiFontError, "missing glyph"):
                ef.serialize(replace(self.font, glyphs=glyphs))

    def test_no_characters(self):
        font = replace(self.font, glyphs=(self.zero,))
        self.assertEqual(ef.parse(ef.serialize(font)), font)
        with self.assertRaises(ef.EmojiFontError):
            ef.serialize(replace(font, glyphs=(replace(self.first, codepoint=None),)))

    def test_nodes_without_images(self):
        nodes = tuple(replace(node, image=None) for node in self.sequence.nodes)
        glyphs = (self.zero, replace(self.sequence, nodes=nodes, images=()))
        font = replace(self.font, glyphs=glyphs)
        self.assertEqual(ef.parse(ef.serialize(font)), font)

    def test_bad_nodes(self):
        for case, index, field, value in BAD_NODES:
            nodes = list(self.sequence.nodes)
            nodes[index] = replace(nodes[index], **{field: value})
            glyphs = (self.zero, self.first, replace(self.sequence, nodes=tuple(nodes)),
                      self.last)
            with self.subTest(case=case), self.assertRaises(ef.EmojiFontError):
                ef.serialize(replace(self.font, glyphs=glyphs))

    def test_disconnected_node_cannot_assign_itself(self):
        root, child, *rest = self.sequence.nodes
        nodes = (replace(root, child_count=0), replace(child, first_child=1, child_count=3),
                 *rest)
        glyph = replace(self.sequence, nodes=nodes)
        with self.assertRaises(ef.EmojiFontError):
            ef.serialize(replace(self.font, glyphs=(self.zero, glyph)))

    def test_swapped_image_indexes_with_full_coverage(self):
        root, child, left, right, leaf = self.sequence.nodes
        nodes = (root, child, replace(left, image=2), replace(right, image=1), leaf)
        glyph = replace(self.sequence, nodes=nodes)
        with self.assertRaises(ef.EmojiFontError):
            ef.serialize(replace(self.font, glyphs=(self.zero, glyph)))

    def test_node_field_types_and_bounds(self):
        for field, values in (
            ("codepoint", (-1, None, True)),
            ("id", (-1, 0x100000000, False, "private")),
            ("image", (-1, 0xFFFF, False, 0.0)),
            ("first_child", (-1, 65536, True)),
            ("child_count", (-1, 65536, False)),
            ("flag", (-1, 65536, None, True)),
        ):
            for value in values:
                node = ef.Node(65, 1, 0, 0, 0, 0)
                glyph = ef.Glyph(65, (replace(node, **{field: value}),), self.first.images)
                with self.subTest(field=field, value=value), self.assertRaises(ef.EmojiFontError):
                    ef.serialize(replace(self.font, glyphs=(self.zero, glyph)))

    def test_bad_font_fields(self):
        for field, value in (
            ("flags", 0), ("height", 0), ("height", 256), ("height", 2.0),
            ("baseline", -1), ("baseline", None),
            ("opaque", (1, 2, 3)), ("opaque", (1, 2, 3, 65536)),
            ("extra", b"123"), ("leading", "x"), ("glyphs", ()),
            ("version", 65536), ("part", "short"), ("part", PART + "X"),
            ("part", "\0" + PART[1:]), ("part", "é" + PART[1:]), ("part", PART.encode()),
        ):
            with self.subTest(field=field, value=value), self.assertRaises(ef.EmojiFontError):
                ef.serialize(replace(self.font, **{field: value}))

    def test_bad_glyphs(self):
        for glyphs in (
            (self.first,), (self.zero, self.zero), (self.zero, self.last, self.first),
            (self.zero, self.first, self.first),
            (self.zero, replace(self.first, codepoint=-1)),
            (self.zero, replace(self.first, codepoint=0xD800)),
            (self.zero, replace(self.first, codepoint=0x110000)),
            (self.zero, ef.Glyph(65, (), ())),
            (self.zero, replace(self.first, images=self.first.images * 2)),
            (self.zero, replace(self.first, nodes=b"short")),
            (self.zero, replace(self.first, nodes=(None,))),
            (self.zero, replace(self.first, nodes=self.sequence.nodes[:1] * 65536)),
            (self.zero, replace(self.first, images=self.first.images * 65536)),
            (self.zero, ef.Glyph(65, (), (ef.Image(0, b""),))),
            (self.zero, ef.Glyph(65, (), (ef.Image(256, bytes(1024)),))),
            (self.zero, ef.Glyph(65, (), (ef.Image(2, bytes(7)),))),
        ):
            with self.assertRaises(ef.EmojiFontError):
                ef.serialize(replace(self.font, glyphs=glyphs))

    def test_oversized_model_with_shared_pixel_buffers(self):
        image = ef.Image(255, bytes(255 * 255 * 2))
        glyphs = (self.zero,) + tuple(ef.Glyph(i, (), (image,)) for i in range(520))
        with self.assertRaisesRegex(ef.EmojiFontError, "size"):
            ef.serialize(replace(self.font, height=255, glyphs=glyphs))


class CommandTests(unittest.TestCase):
    def run_cli(self, data):
        out, err = io.StringIO(), io.StringIO()
        with (patch.object(sys, "argv", ["emoji_font.py", "synthetic.bin"]),
              patch("builtins.open", return_value=io.BytesIO(data)) as opened,
              redirect_stdout(out), redirect_stderr(err)):
            status = ef._main()
        opened.assert_called_once_with("synthetic.bin", "rb")
        return status, out.getvalue(), err.getvalue()

    def test_report(self):
        status, out, err = self.run_cli(sample())
        self.assertEqual(status, 0)
        self.assertEqual(err, "")
        self.assertEqual(out.splitlines(), [
            "flags: 0x1403", "height: 2", "baseline: 1", "ranges: 2",
            "characters: 3", "simple glyphs: 2", "sequence glyphs: 1",
            "images: 5", "widths: 24, 28, 32, 36", "bytes: 878", "version: 2.10",
            "part: " + PART, "round trip: identical",
        ])

    def test_different(self):
        with patch.object(ef, "serialize", return_value=b""):
            status, out, _ = self.run_cli(sample())
        self.assertNotEqual(status, 0)
        self.assertIn("round trip: DIFFERENT", out)

    def test_invalid_file(self):
        status, out, err = self.run_cli(b"private content")
        self.assertNotEqual(status, 0)
        self.assertEqual(out, "")
        self.assertTrue(err)
        self.assertNotIn("private", err)

    def test_usage_and_open_error(self):
        for args in ([], ["private-path"]):
            err = io.StringIO()
            with (patch.object(sys, "argv", ["emoji_font.py", *args]),
                  patch("builtins.open", side_effect=OSError("private-path")),
                  redirect_stderr(err)):
                self.assertNotEqual(ef._main(), 0)
            self.assertTrue(err.getvalue())
            self.assertNotIn("private", err.getvalue())


if __name__ == "__main__":
    unittest.main()
