import struct
import unittest

import bitmap_font as bf
import build_georgian as bg
import export_letters as el


def read_letters(data):
    """A reader written from the format description, not from the writer."""
    assert data[:4] == b"GGL1"
    count, pos, fonts = struct.unpack_from("<H", data, 4)[0], 6, {}
    for _ in range(count):
        part, height, baseline, letters = struct.unpack_from("<12sHHH", data, pos)
        pos += 18
        glyphs = []
        for _ in range(letters):
            cp, width = struct.unpack_from("<IB", data, pos)
            size = (width + 3) // 4 * height
            glyphs.append(bf.Glyph(cp, width, data[pos + 5:pos + 5 + size]))
            pos += 5 + size
        fonts[part.decode("ascii")] = (height, baseline, glyphs)
    assert pos == len(data)
    return fonts


class ExportTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.files = el.export()

    def test_files_in_the_repository_are_current(self):
        self.assertEqual(len(self.files), 7)
        for path, data in self.files.items():
            with self.subTest(path.name):
                self.assertEqual(path.read_bytes(), data)

    def test_letters_match_the_proven_sizes(self):
        self.assertEqual({part: (size, percent) for part, (size, percent, _) in el.drawn().items()}, {
            "006-D8945-50": (29.25, 83), "006-D8945-13": (36.75, 76), "006-D8945-46": (44.0, 73)})
        fonts = read_letters(el.LETTERS.read_bytes())
        self.assertEqual({part: (h, b) for part, (h, b, _) in fonts.items()}, {
            "006-D8945-50": (31, 25), "006-D8945-13": (36, 29), "006-D8945-46": (44, 36)})
        for _, _, glyphs in fonts.values():
            self.assertEqual([g.codepoint for g in glyphs], sorted(bg.GEORGIAN))
            self.assertEqual(len(glyphs), 67)

    def test_fixtures_are_synthetic_and_belong_together(self):
        fonts = read_letters(el.LETTERS.read_bytes())
        for part, (_, _, letters) in fonts.items():
            with self.subTest(part):
                original = (el.FIXTURES / f"{part}.original.dat").read_bytes()
                georgian = (el.FIXTURES / f"{part}.georgian.dat").read_bytes()
                font = bf.parse(original)
                self.assertEqual(font.part, part)
                self.assertEqual(len(font.glyphs), 1 + 26 + 26 + 1)
                self.assertLess(len(original), 20_000)
                self.assertEqual(bf.serialize(bf.add_glyphs(font, letters)), georgian)


if __name__ == "__main__":
    unittest.main()
