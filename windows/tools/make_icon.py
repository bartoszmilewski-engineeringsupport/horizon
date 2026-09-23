"""Generate windows/Horizon/horizon.ico from the shared design tokens.

The app icon is the card itself, reduced to what survives at 16px: the rounded
card, the dome rising out of it, and the glass line across the front. Colours
come from shared/design-tokens.json, so the icon cannot drift from the app the
way a hand-drawn one would.

    python windows/tools/make_icon.py

Needs Pillow. Regenerate whenever the sunny dome colours change.
"""

from __future__ import annotations

import json
from pathlib import Path

from PIL import Image, ImageDraw

HERE = Path(__file__).resolve().parent
TOKENS = HERE.parent.parent / "shared" / "design-tokens.json"
OUTPUT = HERE.parent / "Horizon" / "horizon.ico"

SIZES = (16, 24, 32, 48, 64, 128, 256)
SUPERSAMPLE = 8


def rgb(value: str) -> tuple[int, int, int]:
    value = value.lstrip("#")
    return tuple(int(value[i:i + 2], 16) for i in (0, 2, 4))


def lerp(a, b, t):
    return tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3))


def draw(size: int, tokens: dict) -> Image.Image:
    """One frame, drawn large and shrunk, which is cheaper than antialiasing it."""
    scale = size * SUPERSAMPLE
    card = rgb(tokens["themes"]["light"]["cardBackground"])
    top = rgb(tokens["conditions"]["sunny"]["domeTop"])
    bottom = rgb(tokens["conditions"]["sunny"]["domeBottom"])

    # Card colour at zero alpha, not transparent black: LANCZOS averages the
    # colour channels of fully transparent pixels too, and black outside the
    # rounded corners bleeds into them as a dark rim.
    image = Image.new("RGBA", (scale, scale), (*card, 0))
    art = ImageDraw.Draw(image)

    # The card. Its radius is the token radius as a fraction of the card width,
    # so the icon keeps the proportions of the real thing.
    radius = scale * tokens["card"]["radius"] / tokens["card"]["width"] * 1.7
    art.rounded_rectangle((0, 0, scale - 1, scale - 1), radius=radius,
                          fill=(*card, 255))

    # The dome, clipped to the card and to the glass line, drawn as one-pixel
    # bands of the vertical gradient.
    glass_y = scale * 0.66
    dome_radius = scale * 0.30
    centre = (scale / 2, glass_y)

    dome = Image.new("RGBA", (scale, scale), (0, 0, 0, 0))
    strokes = ImageDraw.Draw(dome)
    span = dome_radius * 2
    for offset in range(int(span)):
        t = offset / max(1.0, span - 1)
        y = centre[1] - dome_radius + offset
        strokes.line((0, y, scale, y), fill=(*lerp(top, bottom, t), 255))

    mask = Image.new("L", (scale, scale), 0)
    ImageDraw.Draw(mask).ellipse(
        (centre[0] - dome_radius, centre[1] - dome_radius,
         centre[0] + dome_radius, centre[1] + dome_radius), fill=255)
    ImageDraw.Draw(mask).rectangle((0, glass_y, scale, scale), fill=0)
    image.paste(dome, (0, 0), mask)

    # The glass line, and the card clip over the lot.
    art.rectangle((0, glass_y, scale, glass_y + scale * 0.012),
                  fill=(255, 255, 255, 190))

    corners = Image.new("L", (scale, scale), 0)
    ImageDraw.Draw(corners).rounded_rectangle(
        (0, 0, scale - 1, scale - 1), radius=radius, fill=255)
    image.putalpha(corners)

    return image.resize((size, size), Image.LANCZOS)


def main() -> None:
    tokens = json.loads(TOKENS.read_text(encoding="utf-8"))
    frames = [draw(size, tokens) for size in SIZES]
    frames[-1].save(OUTPUT, format="ICO",
                    sizes=[(size, size) for size in SIZES])
    print(f"wrote {OUTPUT} ({', '.join(str(s) for s in SIZES)})")


if __name__ == "__main__":
    main()
