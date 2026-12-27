"""Draw the app icon: a Georgian letter on a round watch face, from Noto Sans Georgian."""

import io
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

sys.path.insert(0, str(Path(__file__).resolve().parent))
import build_georgian as bg  # noqa: E402

ICON = bg.ROOT / "app/GarminGeorgian/app.ico"
SIZES = (16, 20, 24, 32, 40, 48, 64, 256)


def draw(size):
    big = size * 8
    image = Image.new("RGBA", (big, big))
    pen = ImageDraw.Draw(image)
    pen.ellipse((0, 0, big - 1, big - 1), fill=(16, 24, 32, 255))
    ring = max(big // 14, 8)
    pen.ellipse((ring // 2, ring // 2, big - 1 - ring // 2, big - 1 - ring // 2), outline=(0, 150, 214, 255), width=ring)
    face = ImageFont.truetype(io.BytesIO(bg.NOTO.read_bytes()), round(big * 0.62))
    face.set_variation_by_axes([600, 100] if face.get_variation_axes()[0]["name"] in (b"Weight", "Weight") else [100, 600])
    left, top, right, bottom = face.getbbox("ქ")
    pen.text(((big - left - right) / 2, (big - top - bottom) / 2), "ქ", font=face, fill=(255, 255, 255, 255))
    return image.resize((size, size), Image.Resampling.LANCZOS)


def main():
    images = [draw(size) for size in SIZES]
    images[-1].save(ICON, format="ICO", sizes=[(s, s) for s in SIZES], append_images=images[:-1])
    print(f"{ICON.relative_to(bg.ROOT)}: {ICON.stat().st_size} bytes")
    return 0


if __name__ == "__main__":
    sys.exit(main())
