import dataclasses
import io
import tempfile
import unittest
from contextlib import redirect_stderr, redirect_stdout
from pathlib import Path
from unittest import mock

import bitmap_font as bf
import build_georgian as bg


def host(height=31, baseline=25):
    """A synthetic host with box-shaped x and z and one Korean-range glyph."""
    def box(cp, width, top, bottom):
        pixels = bytes(3 if top <= y < bottom else 0 for y in range(height) for _ in range(width))
        return bf.Glyph(cp, width, bf.pack(width, pixels))
    top = baseline - round(16 * baseline / 25)
    glyphs = (box(None, 9, 2, baseline), box(ord("x"), 14, top, baseline),
              box(ord("z"), 13, top, baseline), box(0xD55C, 26, 1, baseline + 3))
    return bf.BitmapFont(0x0403, height, baseline, (32767, 7, 0, 1), glyphs, 220, "006-D0000-00")


class BuildTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.noto = bg.NOTO.read_bytes()
        cls.original = bf.serialize(host())
        cls.font, cls.result, cls.data, cls.info = bg.build(cls.original, cls.noto)

    def test_refuses_another_georgian_font(self):
        with self.assertRaisesRegex(bg.BuildError, "pinned"):
            bg.build(self.original, self.noto + b"\0")

    def test_letters_stand_upright_in_the_right_rows(self):
        # Compared with Pillow's own drawing of each letter, placed by hand on a larger canvas.
        face = bg.face_for(bg.outlines(self.noto, self.info["descender_percent"] / 100), self.info["size_px"])
        glyphs = {g.codepoint: g for g in self.result.glyphs}
        for cp in bg.GEORGIAN:
            g = glyphs[cp]
            canvas = bg.Image.new("L", (80, 80))
            bg.ImageDraw.Draw(canvas).text((20, 45), chr(cp), font=face, fill=255, anchor="ls")
            expected = [round(canvas.getpixel((20 + x, 45 - 25 + y)) * 3 / 255) for y in range(31) for x in range(g.width)]
            self.assertEqual(list(bf.unpack(g.width, 31, g.rows)), expected, hex(cp))
        # An asymmetric letter, checked by eye: the stem of U+10E1 is at the left and reaches the top.
        s = bf.unpack(glyphs[0x10E1].width, 31, glyphs[0x10E1].rows)
        w = glyphs[0x10E1].width
        self.assertTrue(any(s[5 * w:5 * w + w // 2]))
        self.assertFalse(any(s[5 * w + w // 2:6 * w]))

    def test_adds_exactly_the_georgian_letters_and_the_lari_sign(self):
        added = {g.codepoint for g in self.result.glyphs} - {g.codepoint for g in self.font.glyphs}
        self.assertEqual(added, set(range(0x10D0, 0x10F1)) | set(range(0x1C90, 0x1CB1)) | {0x20BE})
        self.assertEqual(len(added), 67)

    def test_keeps_everything_else(self):
        self.assertEqual(bf.differences(self.font, self.result), [])
        self.assertEqual(self.data[-21:], self.original[-21:])

    def test_is_reproducible(self):
        self.assertEqual(bg.build(self.original, self.noto)[2], self.data)

    def test_every_letter_has_its_own_picture(self):
        letters = [g for g in self.result.glyphs if g.codepoint in bg.GEORGIAN]
        self.assertTrue(all(any(g.rows) for g in letters))
        self.assertEqual(len({(g.width, g.rows) for g in letters}), 67)

    def test_size_and_baseline_match_the_host(self):
        top, bottom = bg.ink_rows(self.result, bg.ROUND)
        self.assertEqual(self.info["x_height_px"], 16)
        self.assertLessEqual(abs(top - 9), 1)
        self.assertLessEqual(abs(bottom - 25), 1)

    def test_nothing_is_cut_off(self):
        face = bg.face_for(bg.outlines(self.noto, self.info["descender_percent"] / 100), self.info["size_px"])
        self.assertEqual([cp for cp in bg.GEORGIAN if bg.draw(face, cp, 31, 25)[1]], [])

    def test_other_target_geometries(self):
        geometries = {(h, b) for _, h, b, _ in bg.TARGETS.values()}
        descenders = "გდევკლჟტუფქღყცჭჯ"  # The pinned Noto outlines that extend below the overshoot.
        for height, baseline in sorted(geometries - {(self.font.height, self.font.baseline)}):
            with self.subTest(height=height, baseline=baseline):
                original = host(height, baseline)
                _, result, _, info = bg.build(bf.serialize(original), self.noto)
                self.assertEqual(bf.differences(original, result), [])
                glyphs = {g.codepoint: g for g in result.glyphs}
                added = glyphs.keys() - {g.codepoint for g in original.glyphs}
                self.assertEqual(len(added), 67)
                self.assertEqual(added, set(bg.GEORGIAN))
                face = bg.face_for(bg.outlines(self.noto, info["descender_percent"] / 100), info["size_px"])
                for cp in added:
                    self.assertEqual(bg.draw(face, cp, height, baseline), (glyphs[cp], 0), hex(cp))
                    if chr(cp) not in descenders:
                        self.assertEqual(bg.ink_rows(result, chr(cp))[1], baseline, hex(cp))

    def test_shortening_keeps_the_part_above_the_baseline(self):
        plain, short = (bg.face_for(bg.outlines(self.noto, d), 200) for d in (1.0, 0.8))
        for char in "აბყჯ":
            a, b = plain.getbbox(char, anchor="ls"), short.getbbox(char, anchor="ls")
            self.assertEqual(a[1], b[1])
            self.assertLessEqual(b[3], a[3])
        self.assertLess(short.getbbox("ყ", anchor="ls")[3], plain.getbbox("ყ", anchor="ls")[3])

    def test_refuses_a_font_that_already_has_georgian(self):
        with self.assertRaises(bf.BitmapFontError):
            bg.build(self.data, self.noto)

    def test_refuses_a_font_without_room(self):
        with self.assertRaises(bg.BuildError):
            bg.build(bf.serialize(host(height=28)), self.noto)

    def test_refuses_an_unrecorded_original(self):
        with self.assertRaises(bg.BuildError):
            bg.recorded_hash("006-D0000-00.fnt")

    def run_main(self, *args):
        with tempfile.TemporaryDirectory() as folder, mock.patch.object(bg, "OUT", Path(folder) / "out"), \
                mock.patch("sys.argv", ["build_georgian.py", *map(str, args)]), \
                redirect_stderr(io.StringIO()), redirect_stdout(io.StringIO()):
            code = bg.main()
            files = sorted(p.name for p in Path(folder).rglob("*") if p.is_file())
        return code, files

    def test_command_line_refuses_and_writes_nothing(self):
        with tempfile.TemporaryDirectory() as folder:
            changed = Path(folder) / "006-D8945-50.fnt"
            changed.write_bytes(self.original)
            other = Path(folder) / "006-D8945-51.fnt"
            other.write_bytes(self.original)
            self.assertEqual(self.run_main(changed), (1, []))  # Not the recorded original.
            self.assertEqual(self.run_main(other), (1, []))  # Not a chosen part.
            self.assertEqual(self.run_main(), (2, []))
            with mock.patch.object(bg, "recorded_hash", return_value=bg.sha256(self.original)):
                self.assertEqual(self.run_main(changed), (1, []))  # Right hash, unexpected font.

    def test_command_line_writes_only_names_a_watch_ignores(self):
        original = bf.serialize(dataclasses.replace(host(), part="006-D8945-50"))
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "006-D8945-50.fnt"
            path.write_bytes(original)
            with mock.patch.object(bg, "recorded_hash", return_value=bg.sha256(original)), \
                    mock.patch.dict(bg.TARGETS, {path.name: (220, 31, 25, 3)}):
                code, files = self.run_main(path)
        self.assertEqual((code, files), (0, ["006-D8945-50.georgian.fnt", "build.json", "preview.png"]))

    def test_failed_write_leaves_the_old_file(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "font"
            path.write_bytes(b"old")
            with mock.patch("os.replace", side_effect=OSError), self.assertRaises(OSError):
                bg.replace_file(path, b"new")
            self.assertEqual([(p.name, p.read_bytes()) for p in Path(folder).iterdir()], [("font", b"old")])


if __name__ == "__main__":
    unittest.main()
