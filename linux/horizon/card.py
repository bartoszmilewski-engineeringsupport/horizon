"""The sky: a gradient dome rising behind a frosted-glass panel.

Drawn in one custom widget rather than assembled from CSS boxes, because the
glass has to blur *the dome behind it* - GTK's CSS has no backdrop-filter. The
trick is drawing the dome twice: once sharp above the glass line, once more
inside a push_blur() clipped to the glass band.
"""

from __future__ import annotations

import math

import cairo
from gi.repository import Gdk, GLib, Graphene, Gsk, Gtk

from .scene import SkyScene


def hex_rgb(value: str) -> tuple[float, float, float]:
    value = value.lstrip("#")
    return tuple(int(value[i : i + 2], 16) / 255 for i in (0, 2, 4))


def lerp(a: float, b: float, t: float) -> float:
    return a + (b - a) * t


def lerp_rgb(a, b, t):
    return tuple(lerp(a[i], b[i], t) for i in range(3))


def ease_out_cubic(t: float) -> float:
    return 1 - pow(1 - t, 3)


class Sky(Gtk.Widget):
    """Dome + glass band. Set .condition to cross-fade between weather states."""

    __gtype_name__ = "HorizonSky"

    def __init__(self, tokens: dict, theme: str = "light", opacity: float = 1.0):
        super().__init__()
        self.tokens = tokens
        self.layout = tokens["layout"]
        self.glass = tokens["glass"]
        self.anim = tokens["animation"]
        self.palette = tokens["themes"][theme]
        self.theme_name = theme
        self.opacity = opacity
        self.blur_sigma = tokens["glass"]["blurSigma"]
        self.scene = SkyScene()
        self._last_frame = 0

        self._condition = "sunny"
        self._previous = "sunny"
        self._fade = 1.0          # 0 -> showing previous, 1 -> showing current
        self._rise = 0.0          # 0 -> dome hidden below glass, 1 -> at rest
        self._started_at = 0
        self._rise_started_at = 0
        self._tick_id = None

    # -- state -------------------------------------------------------------

    @property
    def condition(self) -> str:
        return self._condition

    def set_condition(self, key: str, animate: bool = True) -> None:
        if key == self._condition:
            return
        self._previous = self._condition
        self._condition = key
        if key in self.ANIMATED:
            self._ensure_tick()
        if animate:
            self._fade = 0.0
            self._started_at = GLib.get_monotonic_time()
            self._ensure_tick()
        else:
            self._fade = 1.0
            self.queue_draw()

    def rise(self) -> None:
        """Play the sunrise once, on launch."""
        self._rise = 0.0
        self._rise_started_at = GLib.get_monotonic_time()
        self._ensure_tick()

    def set_theme(self, theme: str) -> None:
        self.palette = self.tokens["themes"][theme]
        self.theme_name = theme
        self.queue_draw()

    def set_opacity_level(self, opacity: float) -> None:
        self.opacity = opacity
        self.queue_draw()

    def set_blur(self, sigma: float) -> None:
        self.blur_sigma = sigma
        self.queue_draw()

    def _ensure_tick(self) -> None:
        if self._tick_id is None:
            self._tick_id = self.add_tick_callback(self._on_tick)

    ANIMATED = ("partly", "cloudy", "rain", "storm", "snow", "fog")

    def scene_animates(self) -> bool:
        return self._condition in self.ANIMATED and self.get_mapped()

    def _on_tick(self, _widget, _clock) -> bool:
        now = GLib.get_monotonic_time()
        busy = False

        if self.scene_animates():
            dt = (now - self._last_frame) / 1_000_000 if self._last_frame else 1 / 60
            # Particles are simulated in the disc's own box, since that is
            # what they are clipped to.
            _, _, radius = self.scene.disc_geometry(
                self.get_width(), self.layout["glassLine"], ease_out_cubic(self._rise))
            self.scene.update(dt, self._condition, radius * 2, radius * 2)
            busy = True
        self._last_frame = now

        if self._fade < 1.0:
            elapsed = (now - self._started_at) / 1000
            self._fade = min(1.0, elapsed / self.anim["transitionMs"])
            busy = busy or self._fade < 1.0

        if self._rise < 1.0:
            elapsed = (now - self._rise_started_at) / 1000
            self._rise = min(1.0, elapsed / self.anim["riseMs"])
            busy = busy or self._rise < 1.0

        self.queue_draw()
        if not busy:
            self._tick_id = None
            return GLib.SOURCE_REMOVE
        return GLib.SOURCE_CONTINUE

    # -- painting ----------------------------------------------------------

    def _blend(self, field: str):
        current = hex_rgb(self.tokens["conditions"][self._condition][field])
        previous = hex_rgb(self.tokens["conditions"][self._previous][field])
        return lerp_rgb(previous, current, ease_out_cubic(self._fade))

    def scene_colors(self):
        top, bottom = self._blend("domeTop"), self._blend("domeBottom")
        if self.theme_name == "dark":
            # Full-brightness sky glares against a dark card; sink it back
            # toward the card colour so it reads as night.
            card = hex_rgb(self.palette["cardBackground"])
            top, bottom = lerp_rgb(top, card, 0.30), lerp_rgb(bottom, card, 0.34)
        return top, bottom

    def _paint_scene(self, ctx: cairo.Context, width: int, height: int,
                     glass_y: float) -> None:
        top, bottom = self.scene_colors()
        self.scene.condition = self._condition
        self.scene.draw(ctx, width, height, glass_y, top, bottom,
                        ease_out_cubic(self._rise), self.opacity,
                        self.theme_name == "dark")

    def do_snapshot(self, snapshot: Gtk.Snapshot) -> None:
        width, height = self.get_width(), self.get_height()
        if width <= 0 or height <= 0:
            return

        glass_y = self.layout["glassLine"]
        full = Graphene.Rect().init(0, 0, width, height)

        # GTK does not clip children to the card's CSS border-radius, so the sky
        # would paint square corners over it. Clip to the card's top corners;
        # the bottom two belong to the day strip below us.
        radius = self.tokens["card"]["radius"]
        corner = Graphene.Size().init(radius, radius)
        square = Graphene.Size().init(0, 0)
        rounded = Gsk.RoundedRect()
        rounded.init(full, corner, corner, square, square)
        snapshot.push_rounded_clip(rounded)

        # 1. sky wash: the theme's top colour down to the condition's tint. In
        #    dark mode the tint is mixed most of the way back to the card
        #    colour, so the sky reads as night rather than a bleached day.
        tint = self._blend("skyTint")
        top = hex_rgb(self.palette["skyTop"])
        if self.theme_name == "dark":
            card = hex_rgb(self.palette["cardBackground"])
            tint = lerp_rgb(tint, card, 0.82)
        ctx = snapshot.append_cairo(full)
        vertical = cairo.LinearGradient(0, 0, 0, height)
        vertical.add_color_stop_rgba(0.0, *top, self.opacity)
        vertical.add_color_stop_rgba(1.0, *tint, self.opacity)
        ctx.set_source(vertical)
        ctx.rectangle(0, 0, width, height)
        ctx.fill()

        # 2. the sky itself, sharp, above the glass line
        snapshot.push_clip(Graphene.Rect().init(0, 0, width, glass_y))
        self._paint_scene(snapshot.append_cairo(full), width, height, glass_y)
        snapshot.pop()

        # 3. the same sky again, blurred and clipped to the glass band
        band = Graphene.Rect().init(0, glass_y, width, height - glass_y)
        snapshot.push_clip(band)
        if self.blur_sigma > 0:
            snapshot.push_blur(self.blur_sigma)
            self._paint_scene(snapshot.append_cairo(full), width, height, glass_y)
            snapshot.pop()
        else:
            self._paint_scene(snapshot.append_cairo(full), width, height, glass_y)

        fill = Gdk.RGBA()
        fill.parse(self.palette["glassFill"])
        fill.alpha *= self.opacity
        snapshot.append_color(fill, band)

        highlight = Gdk.RGBA()
        highlight.parse(self.palette["glassHighlight"])
        highlight.alpha *= self.opacity
        snapshot.append_color(highlight, Graphene.Rect().init(0, glass_y, width, 1))

        snapshot.pop()   # glass band clip

        snapshot.pop()   # rounded card clip

    def do_map(self):
        Gtk.Widget.do_map(self)
        if self.scene_animates():
            self._ensure_tick()

    def do_measure(self, orientation, _for_size):
        if orientation == Gtk.Orientation.HORIZONTAL:
            size = self.tokens["card"]["width"]
        else:
            size = self.layout["skyHeight"]
        return (size, size, -1, -1)
