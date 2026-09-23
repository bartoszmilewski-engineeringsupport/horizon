"""Generate the installer artwork from the shared design tokens.

Inno Setup wants BMPs, and wants one per DPI scale it might be asked to draw
at. Both images are built from the same palette the card uses, so the installer
looks like the thing it is installing rather than like a generic wizard.

    python windows/tools/make_installer_art.py

Needs Pillow. Writes into windows/installer/art/.
"""

from __future__ import annotations

import json
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

HERE = Path(__file__).resolve().parent
TOKENS = HERE.parent.parent / "shared" / "design-tokens.json"
OUTPUT = HERE.parent / "installer" / "art"

# The sizes Inno picks between, by DPI. The first of each list is the 100% one.
LARGE = [(164, 314), (192, 386), (246, 459), (328, 628)]
SMALL = [(55, 55), (64, 68), (92, 97), (110, 106), (138, 140)]

FONTS = (
    r"C:\Windows\Fonts\segoeuisb.ttf",
    r"C:\Windows\Fonts\segoeui.ttf",
    r"C:\Windows\Fonts\arial.ttf",
)


def rgb(value: str) -> tuple[int, int, int]:
    value = value.lstrip("#")
    return tuple(int(value[i:i + 2], 16) for i in (0, 2, 4))


def lerp(a, b, t):
    return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3))


def font_for(size: int) -> ImageFont.FreeTypeFont | ImageFont.ImageFont:
    for path in FONTS:
        if Path(path).exists():
            return ImageFont.truetype(path, size)
    return ImageFont.load_default()


def vertical_gradient(width: int, height: int, top, bottom) -> Image.Image:
    image = Image.new("RGB", (width, height))
    art = ImageDraw.Draw(image)
    for y in range(height):
        art.line((0, y, width, y), fill=lerp(top, bottom, y / max(1, height - 1)))
    return image


def large(size: tuple[int, int], tokens: dict) -> Image.Image:
    """The tall panel down the left of the welcome page."""
    width, height = size
    top = rgb(tokens["conditions"]["sunny"]["domeTop"])
    bottom = rgb(tokens["conditions"]["sunny"]["domeBottom"])
    card = rgb(tokens["themes"]["light"]["cardBackground"])
    image = vertical_gradient(width, height, top, bottom)
    art = ImageDraw.Draw(image)

    # One dome, big enough that its centre falls past the bottom edge, so only
    # the rising arc shows. The panel then reads as a piece of the card rather
    # than as a logo floating in a box - and there is no second shape to line
    # it up with.
    radius = width * 0.80
    centre_y = height * 1.02
    art.ellipse((width / 2 - radius, centre_y - radius,
                 width / 2 + radius, centre_y + radius), fill=card)

    title = font_for(max(14, round(width * 0.135)))
    art.text((width * 0.10, height * 0.075), "Horizon", font=title, fill=(255, 255, 255))
    caption = font_for(max(9, round(width * 0.062)))
    art.text((width * 0.10, height * 0.075 + width * 0.175),
             "A weather card\nfor the desktop", font=caption,
             fill=(255, 255, 255), spacing=round(width * 0.02))
    return image


def small(size: tuple[int, int], tokens: dict) -> Image.Image:
    """The badge in the top corner of every other page."""
    width, height = size
    card = rgb(tokens["themes"]["light"]["cardBackground"])
    top = rgb(tokens["conditions"]["sunny"]["domeTop"])
    bottom = rgb(tokens["conditions"]["sunny"]["domeBottom"])

    image = Image.new("RGB", (width, height), card)
    art = ImageDraw.Draw(image)

    radius = min(width, height) * 0.34
    centre_y = height * 0.66
    disc = vertical_gradient(round(radius * 2), round(radius * 2), top, bottom)
    mask = Image.new("L", disc.size, 0)
    ImageDraw.Draw(mask).ellipse((0, 0, disc.size[0] - 1, disc.size[1] - 1), fill=255)
    ImageDraw.Draw(mask).rectangle((0, disc.size[1] // 2, disc.size[0], disc.size[1]), fill=0)
    image.paste(disc, (round(width / 2 - radius), round(centre_y - radius)), mask)

    art.rectangle((width * 0.16, centre_y, width * 0.84, centre_y + max(1, height // 55)),
                  fill=(210, 214, 220))
    return image


def main() -> None:
    tokens = json.loads(TOKENS.read_text(encoding="utf-8"))
    OUTPUT.mkdir(parents=True, exist_ok=True)

    written = []
    for size in LARGE:
        path = OUTPUT / f"wizard-{size[0]}x{size[1]}.bmp"
        large(size, tokens).save(path, format="BMP")
        written.append(path.name)
    for size in SMALL:
        path = OUTPUT / f"badge-{size[0]}x{size[1]}.bmp"
        small(size, tokens).save(path, format="BMP")
        written.append(path.name)

    print(f"wrote {len(written)} files into {OUTPUT}")


if __name__ == "__main__":
    main()
