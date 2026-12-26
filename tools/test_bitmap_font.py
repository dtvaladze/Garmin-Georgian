"""Offline tests using only hand-packed, synthetic bitmap fonts."""

import io
import struct
import sys
import unittest
from contextlib import redirect_stderr, redirect_stdout
from dataclasses import FrozenInstanceError, replace
from unittest.mock import patch

import bitmap_font as bf


PART = "006-D1234-56"
FOOTER = b"\xe2\xad\x4e\xf7\x01\x00\xc8\x00" + PART.encode("ascii") + b"\x00"
MISSING = b"\xe4\x1b"
NARROW = b"\x03\x02"
FIVE = b"\xe4\x01\x1b\x02"
WIDE = b"\xff" * 6 + b"\x0f" + b"\x55" * 6 + b"\x07"
END = 118


def sample():
    # Ranges at 52, index at 76, pixels at 96. The zero-width B shares
    # offset 4 with F. The missing glyph has two full rows of its own.
    return b"".join((
        struct.pack("<HH4I6HI", 36, 0x0403, END, 36, 76, 96,
                    32767, 2, 1, 17, 0, 1, 0x12345678),
        struct.pack("<4I", 12, 40, 0, 2),
        struct.pack("<3I", 0x41, 0x42, 1),
        struct.pack("<3I", 0x46, 0x47, 3),
        struct.pack("<5I", 0x04000000, 0x01000002, 4, 0x05000004, 0x1A000008),
        MISSING, NARROW, FIVE, WIDE, FOOTER,
    ))


def sample_model():
    return bf.BitmapFont(
        flags=0x0403, height=2, baseline=1, opaque=(32767, 17, 0, 1),
        glyphs=(
            bf.Glyph(None, 4, MISSING),
            bf.Glyph(0x41, 1, NARROW),
            bf.Glyph(0x42, 0, b""),
            bf.Glyph(0x46, 5, FIVE),
            bf.Glyph(0x47, 26, WIDE),
        ),
        version=200, part=PART,
    )


def large_sample(first=0):
    count = 12000  # Including the missing glyph.
    rows = (b"\xff" * 6 + b"\x03") * 36
    pixels = 64 + 4 * count
    end = pixels + count * len(rows)
    return b"".join((
        struct.pack("<HH4I6HI", 36, 0x0403, end, 36, 64, pixels,
                    7, 36, 31, 8, 9, 10, 0x12345678),
        struct.pack("<7I", 12, 28, 0, 1, first, first + count - 2, 1),
        b"".join(struct.pack("<I", 25 << 24 | i * len(rows)) for i in range(count)),
        rows * count, FOOTER,
    ))


def changed(offset, fmt, *values):
    data = bytearray(sample())
    struct.pack_into("<" + fmt, data, offset, *values)
    return bytes(data)


class ParseTests(unittest.TestCase):
    def test_hand_packed_font(self):
        raw = sample()
        font = bf.parse(raw)
        self.assertEqual(font, sample_model())
        self.assertEqual(bf.serialize(font), raw)
        for obj, field in ((font, "height"), (font.glyphs[0], "rows")):
            self.assertFalse(hasattr(obj, "__dict__"))
            with self.assertRaises(FrozenInstanceError):
                setattr(obj, field, None)

    def test_large_offsets_and_opaque_values(self):
        data = large_sample()
        font = bf.parse(data)
        self.assertEqual(font.opaque, (7, 8, 9, 10))
        self.assertEqual(len(font.glyphs), 12000)
        self.assertEqual(font.glyphs[1].codepoint, 0)
        self.assertEqual(font.glyphs[-1].codepoint, 11998)
        self.assertEqual(bf.serialize(font), data)

    def test_every_truncation(self):
        raw = sample()
        for length in range(len(raw)):
            with self.subTest(length=length), self.assertRaises(bf.BitmapFontError):
                bf.parse(raw[:length])

    def test_truncated_body_with_valid_footer_and_end(self):
        raw = sample()
        for end in range(56, END):
            data = bytearray(raw[:end] + FOOTER)
            struct.pack_into("<I", data, 4, end)
            with self.subTest(end=end), self.assertRaises(bf.BitmapFontError):
                bf.parse(bytes(data))

    def test_one_bad_field(self):
        for field, offset, fmt, value in (
            ("header size", 0, "H", 40),
            ("flags", 2, "H", 0x1403),
            ("end", 4, "I", END + 1),
            ("ranges start", 8, "I", 35),
            ("index start", 12, "I", 77),
            ("pixels start", 16, "I", 97),
            ("pixels past footer", 16, "I", 0xFFFFFFFF),
            ("zero height", 22, "H", 0),
            ("height too large", 22, "H", 256),
            ("baseline", 24, "H", 3),
            ("magic", 32, "I", 0),
            ("range stride", 36, "I", 16),
            ("range size", 40, "I", 39),
            ("reserved", 44, "I", 1),
            ("range count", 48, "I", 0xFFFFFFFF),
            ("reversed", 52, "I", 0x43),
            ("first glyph", 60, "I", 0),
            ("skipped glyph", 72, "I", 4),
            ("too few glyphs", 68, "I", 0x46),
            ("too many glyphs", 68, "I", 0x48),
            ("first offset", 76, "I", 0x04000001),
            ("gap", 80, "I", 0x01000003),
            ("overlap", 80, "I", 0x01000001),
            ("zero width offset", 84, "I", 5),
            ("wrong width", 91, "B", 9),
            ("last glyph too long", 95, "B", 29),
            ("last glyph too short", 95, "B", 24),
            ("padding first row", 98, "B", 4),
            ("padding second row", 103, "B", 0x80),
            ("padding last byte", END - 1, "B", 0x10),
            ("footer signature", END, "B", 0),
            ("footer prefix", END + 5, "B", 1),
            ("non-ASCII part", END + 8, "B", 255),
            ("embedded NUL", END + 14, "B", 0),
            ("part terminator", END + 20, "B", 1),
        ):
            with self.subTest(field=field), self.assertRaises(bf.BitmapFontError):
                bf.parse(changed(offset, fmt, value))

    def test_bad_ranges_with_correct_coverage(self):
        for first in (0x30, 0x42, 0x43, 0xD800, 0xDFFF, 0x10FFFF):
            with self.subTest(first=first), self.assertRaises(bf.BitmapFontError):
                bf.parse(changed(64, "II", first, first + 1))
        with self.assertRaises(bf.BitmapFontError):
            bf.parse(large_sample(0xD7FF))  # Both endpoints are valid scalars.

    def test_trailing_bytes_and_wrong_type(self):
        extended = changed(4, "I", END + 1)
        for data in (sample() + b"!", extended[:END] + b"!" + FOOTER, bytearray(sample())):
            with self.assertRaises(bf.BitmapFontError):
                bf.parse(data)

    def test_size_caps(self):
        self.assertEqual(bf._MAX_SIZE, 32 * 1024 * 1024)
        self.assertEqual(bf._MAX_PIXELS, 0x1000000)
        for name, limit in (("_MAX_SIZE", len(sample()) - 1), ("_MAX_PIXELS", 21)):
            with (self.subTest(name=name), patch.object(bf, name, limit),
                  self.assertRaises(bf.BitmapFontError)):
                bf.parse(sample())


class SerializeTests(unittest.TestCase):
    def setUp(self):
        self.font = sample_model()
        self.zero, self.first, *_, self.last = self.font.glyphs

    def test_build_from_model(self):
        self.assertEqual(bf.serialize(self.font), sample())

    def test_rebuild_after_changes(self):
        glyphs = (replace(self.zero, width=0, rows=b""),
                  replace(self.last, codepoint=0), self.first)
        font = replace(self.font, glyphs=glyphs, baseline=0, version=305, part="ABCDEFGHIJKL")
        data = bf.serialize(font)
        self.assertEqual(struct.unpack_from("<4I", data, 4), (104, 36, 76, 88))
        self.assertEqual(struct.unpack_from("<6I", data, 52), (0, 0, 1, 0x41, 0x41, 2))
        self.assertEqual(struct.unpack_from("<3I", data, 76), (0, 0x1A000000, 0x0100000E))
        self.assertEqual(data[88:104], WIDE + NARROW)
        self.assertEqual(bf.parse(data), font)

    def test_no_characters_or_pixels(self):
        font = replace(self.font, glyphs=(bf.Glyph(None, 0, b""),))
        data = bf.serialize(font)
        self.assertEqual(len(data), 77)
        self.assertEqual(bf.parse(data), font)

    def test_upper_bounds(self):
        glyphs = (bf.Glyph(None, 255, bytes(64 * 255)), bf.Glyph(0x10FFFF, 0, b""))
        font = replace(self.font, height=255, baseline=255, opaque=(0, 65535, 1, 0),
                       glyphs=glyphs, version=65535)
        self.assertEqual(bf.parse(bf.serialize(font)), font)

    def test_bad_fields(self):
        for field, value in (
            ("flags", 0), ("flags", 1027.0),
            ("height", 0), ("height", 256), ("height", 2.0),
            ("baseline", -1), ("baseline", 3), ("baseline", True),
            ("opaque", (1, 2, 3)), ("opaque", (1, 2, 3, 65536)),
            ("opaque", [0, 1, 2, 3]), ("opaque", (0, False, 2, 3)),
            ("glyphs", ()), ("glyphs", [self.zero]),
            ("version", -1), ("version", 65536), ("version", None),
            ("part", "short"), ("part", PART + "X"), ("part", PART.encode()),
            ("part", "\0" + PART[1:]), ("part", "\xe9" + PART[1:]),
        ):
            with self.subTest(field=field, value=value), self.assertRaises(bf.BitmapFontError):
                bf.serialize(replace(self.font, **{field: value}))

    def test_bad_glyphs(self):
        for glyphs in (
            (None,), (self.first,), (self.zero, self.zero), (self.zero, self.first, self.first),
            (self.zero, self.last, self.first), (replace(self.zero, rows=b""),),
            (self.zero, replace(self.first, codepoint=-1)),
            (self.zero, replace(self.first, codepoint=0xD800)),
            (self.zero, replace(self.first, codepoint=0x110000)),
            (self.zero, replace(self.first, codepoint=True)),
            (self.zero, replace(self.first, width=-1)),
            (self.zero, replace(self.first, width=256)),
            (self.zero, replace(self.first, width=1.0)),
            (self.zero, replace(self.first, width=0)),
            (self.zero, replace(self.first, rows=bytearray(NARROW))),
            (self.zero, replace(self.first, rows=b"\0")),
            (self.zero, replace(self.first, rows=b"\0\x04")),
        ):
            with self.subTest(glyphs=glyphs), self.assertRaises(bf.BitmapFontError):
                bf.serialize(replace(self.font, glyphs=glyphs))

    def test_24_bit_offsets_with_shared_rows(self):
        # 2048 glyphs of 8192 bytes each fill the pixel section exactly.
        rows = bytes(64 * 128)
        zero = bf.Glyph(None, 255, rows)
        chars = tuple(bf.Glyph(i, 255, rows) for i in range(2047))
        font = replace(self.font, height=128, glyphs=(zero,) + chars[:-1])
        full = bf.add_glyphs(font, chars[-1:])
        # A trailing empty glyph would still need the unencodable offset 2**24.
        for extra in (bf.Glyph(2047, 0, b""), bf.Glyph(2047, 4, bytes(128))):
            with self.subTest(width=extra.width), self.assertRaises(bf.BitmapFontError):
                bf.serialize(replace(full, glyphs=full.glyphs + (extra,)))
            with self.assertRaises(bf.BitmapFontError):
                bf.add_glyphs(full, [extra])
        # The last glyph starts at a representable offset but ends past the cap.
        too_big = replace(font, glyphs=font.glyphs + (bf.Glyph(2046, 4, bytes(128)),
                                                     bf.Glyph(2047, 255, rows)))
        with self.assertRaises(bf.BitmapFontError):
            bf.serialize(too_big)


class PixelTests(unittest.TestCase):
    def test_low_bits_first_and_fresh_byte_for_each_row(self):
        pixels = bytes((0, 1, 2, 3, 1, 3, 2, 1, 0, 2))
        self.assertEqual(bf.pack(5, pixels), FIVE)
        self.assertEqual(bf.unpack(5, 2, FIVE), pixels)

    def test_all_widths(self):
        for width in range(256):
            pixels = bytes(i % 4 for i in range(3 * width))
            with self.subTest(width=width):
                rows = bf.pack(width, pixels)
                self.assertEqual(len(rows), 3 * ((width + 3) // 4))
                self.assertEqual(bf.unpack(width, 3, rows), pixels)
        self.assertEqual(bf.pack(1, b"\x03" * 255), b"\x03" * 255)

    def test_pack_refusals(self):
        for width, pixels in (
            (-1, b""), (256, bytes(256)), (True, b"\0"), (0, b"\0"),
            (1, b""), (1, bytes(256)), (2, b"\0" * 3), (1, [0]),
            (2, b"\x00\x04"), (1, b"\xff"),
        ):
            with self.subTest(width=width, pixels=pixels), self.assertRaises(bf.BitmapFontError):
                bf.pack(width, pixels)

    def test_unpack_refusals(self):
        for width, height, rows in (
            (-1, 1, b""), (256, 1, bytes(64)), (1.0, 1, b"\0"), (0, 1, b"\0"),
            (4, 0, b""), (4, 256, bytes(256)), (4, True, b"\0"),
            (1, 1, None), (4, 1, b""), (5, 1, bytes(3)),
            (1, 1, b"\x04"), (6, 1, b"\xff\x10"), (3, 2, b"\0\x40"),
        ):
            with self.subTest(width=width, height=height), self.assertRaises(bf.BitmapFontError):
                bf.unpack(width, height, rows)


class AddGlyphsTests(unittest.TestCase):
    def setUp(self):
        self.font = bf.parse(sample())

    def test_before_between_and_after(self):
        before = bf.Glyph(0, 1, NARROW)
        between = bf.Glyph(0x44, 5, FIVE)
        after = bf.Glyph(0x10FFFF, 0, b"")
        new = bf.add_glyphs(self.font, iter((between, after, before)))
        zero, a, b, f, g = self.font.glyphs
        expected = (zero, before, a, b, between, f, g, after)
        self.assertEqual(new, replace(self.font, glyphs=expected))
        self.assertEqual(self.font, sample_model())
        data = bf.serialize(new)
        self.assertEqual(struct.unpack_from("<4I", data, 36), (12, 76, 0, 5))
        self.assertEqual(bf.parse(data), new)
        self.assertEqual(bf.differences(self.font, new), [])

    def test_join_two_ranges(self):
        new = bf.add_glyphs(self.font, (bf.Glyph(cp, 1, NARROW) for cp in (0x45, 0x43, 0x44)))
        raw = bf.serialize(new)
        self.assertEqual(struct.unpack_from("<4I", raw, 4), (124, 36, 64, 96))
        self.assertEqual(struct.unpack_from("<7I", raw, 36), (12, 28, 0, 1, 0x41, 0x47, 1))
        self.assertEqual(struct.unpack_from("<8I", raw, 64),
                         (0x04000000, 0x01000002, 4, 0x01000004, 0x01000006,
                          0x01000008, 0x0500000A, 0x1A00000E))
        self.assertEqual(raw[96:], MISSING + NARROW * 4 + FIVE + WIDE + FOOTER)
        self.assertEqual(bf.parse(raw), new)
        self.assertEqual(bf.differences(self.font, new), [])

    def test_empty_iterable(self):
        new = bf.add_glyphs(self.font, ())
        self.assertEqual(new, self.font)
        self.assertIsNot(new, self.font)

    def test_refusals(self):
        char = bf.Glyph(0x43, 1, NARROW)
        for new in (
            [self.font.glyphs[1]], [replace(char, codepoint=0x42)],
            [char, replace(char, width=0, rows=b"")], [self.font.glyphs[0]],
            [replace(char, codepoint=-1)], [replace(char, codepoint=0xDFFF)],
            [replace(char, codepoint=0x110000)], [replace(char, codepoint=False)],
            [replace(char, width=256)], [replace(char, rows=b"")],
            [replace(char, rows=b"\x04\0")], [None], None,
        ):
            with self.subTest(new=new), self.assertRaises(bf.BitmapFontError):
                bf.add_glyphs(self.font, new)

    def test_does_not_repair_invalid_input(self):
        zero, a, b, *_ = self.font.glyphs
        with self.assertRaises(bf.BitmapFontError):
            bf.add_glyphs(replace(self.font, glyphs=(zero, b, a)), ())

    def test_stop_reading_at_pixel_limit(self):
        def additions():
            yield bf.Glyph(0x43, 1, NARROW)
            self.fail("Read beyond the pixel limit")

        with patch.object(bf, "_MAX_PIXELS", 22):
            # An empty glyph before the last one still has a valid offset.
            new = bf.add_glyphs(self.font, [bf.Glyph(0x43, 0, b"")])
            self.assertEqual(bf.parse(bf.serialize(new)), new)
            with self.assertRaises(bf.BitmapFontError):
                bf.add_glyphs(self.font, additions())


class DifferenceTests(unittest.TestCase):
    def test_changed_and_removed_glyphs(self):
        old = sample_model()
        zero, a, b, f, g = old.glyphs
        for glyphs, message in (
            ((replace(zero, rows=b"\0\0"), a, b, f, g), "Missing glyph changed"),
            ((zero, replace(a, rows=b"\x03\x03"), b, f, g), "Glyph pixels changed"),
            ((zero, replace(a, width=2), b, f, g), "Glyph width changed"),
            ((zero, a, f, g), "Glyph removed"),
        ):
            with self.subTest(message=message):
                self.assertEqual(bf.differences(old, replace(old, glyphs=glyphs)), [message])

    def test_header_and_footer(self):
        old = sample_model()
        self.assertEqual(bf.differences(old, bf.parse(sample())), [])
        new = replace(old, flags=0, height=3, baseline=2, opaque=(0, 1, 2, 3),
                      version=201, part="ABCDEFGHIJKL")
        self.assertEqual(bf.differences(old, new), [
            "Flags changed", "Height changed", "Baseline changed", "Opaque words changed",
            "Version changed", "Part number changed",
        ])
        self.assertEqual(bf.differences(old, replace(old, version=0)), ["Version changed"])


class CommandTests(unittest.TestCase):
    def run_cli(self, data):
        out, err = io.StringIO(), io.StringIO()
        with (patch.object(sys, "argv", ["bitmap_font.py", "synthetic.bin"]),
              patch("builtins.open", return_value=io.BytesIO(data)) as opened,
              redirect_stdout(out), redirect_stderr(err)):
            status = bf._main()
        opened.assert_called_once_with("synthetic.bin", "rb")
        return status, out.getvalue(), err.getvalue()

    def test_report(self):
        status, out, err = self.run_cli(sample())
        self.assertEqual(status, 0)
        self.assertEqual(err, "")
        self.assertEqual(out.splitlines(), [
            "flags: 0x0403", "height: 2", "baseline: 1", "ranges: 2",
            "characters: 4", "widths: 0-26", "bytes: 139", "version: 2.00",
            "part: " + PART, "round trip: identical",
        ])

    def test_different(self):
        with patch.object(bf, "serialize", return_value=b""):
            status, out, err = self.run_cli(sample())
        self.assertEqual(status, 1)
        self.assertIn("round trip: DIFFERENT", out)
        self.assertEqual(err, "")

    def test_invalid_file(self):
        self.assertEqual(self.run_cli(b"private content"), (2, "", "Invalid file size\n"))

    def test_usage_and_open_error(self):
        cases = (([], "Usage: bitmap_font.py FILE"), (["private"], "Cannot read file"))
        for args, message in cases:
            err = io.StringIO()
            with (patch.object(sys, "argv", ["bitmap_font.py", *args]),
                  patch("builtins.open", side_effect=OSError("private")),
                  redirect_stderr(err)):
                self.assertEqual(bf._main(), 2)
            self.assertEqual(err.getvalue(), message + "\n")


if __name__ == "__main__":
    unittest.main()
