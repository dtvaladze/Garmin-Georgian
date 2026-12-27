"""Makes watch-long.png: the watch with 2600 px more strap above and below, so no cut end shows in an ad."""
from PIL import Image, ImageEnhance

EXTRA = 2600
source = Image.open("watch.png").convert("RGBA")
width, height = source.size
alpha = source.getchannel("A")


def span(y):
    row = [x for x in range(300, 1400) if alpha.getpixel((x, y)) > 128]
    return row[0], row[-1]


def taper(distance, start, slope=0.36):
    """The strap keeps narrowing as in the photo, then runs straight."""
    reach = 420
    d = min(distance, reach)
    return start - slope * (d - d * d / (2 * reach))


long = Image.new("RGBA", (width, height + 2 * EXTRA))
long.paste(source, (0, EXTRA))
# (first row, number of rows of whole ribs, edge row, direction)
for first, rows, edge, step in ((21, 118, 0, -1), (1961, 97, height - 1, 1)):
    left, right = span(edge)
    middle, half = (left + right) / 2, (right - left) / 2
    for n in range(1, EXTRA + 1):
        y = first + (edge + step * n - first) % rows
        a, b = span(y)
        want = taper(n, half)
        scale = want / ((b - a) / 2)
        strip = source.crop((a - 6, y, b + 7, y + 1))
        strip = strip.resize((round(strip.width * scale), 1), Image.Resampling.BILINEAR)
        shade = 1 - 0.5 * min(1, n / 1200)
        colour = ImageEnhance.Brightness(strip.convert("RGB")).enhance(shade)
        colour.putalpha(strip.getchannel("A"))
        long.paste(colour, (round(middle - strip.width / 2), EXTRA + edge + step * n))
long.save("watch-long.png", optimize=True)
print(long.size)
