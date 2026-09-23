"""Animated weather glyphs.

Adwaita's symbolic icons are static and heavier than the reference's line art,
so the card draws its own: thin strokes, and each condition moves - the sun
turns, clouds drift, rain falls, lightning flashes.
"""

from __future__ import annotations

import math

from gi.repository import GLib, Gtk


class WeatherGlyph(Gtk.Widget):
    """One weather icon. `animated=False` gives a still frame for list rows."""

    __gtype_name__ = "HorizonWeatherGlyph"

    def __init__(self, size: int = 44, animated: bool = True,
                 color: tuple[float, float, float] = (0.07, 0.09, 0.15)):
        super().__init__()
        self.size = size
        self.animated = animated
        self.color = color
        self.condition = "sunny"
        self._phase = 0.0
        self._started = GLib.get_monotonic_time()
        self._tick_id = None
        self._flash = 0.0

    # -- state -------------------------------------------------------------

    def set_condition(self, condition: str) -> None:
        self.condition = condition
        self.queue_draw()
        if self.animated:
            self._ensure_tick()

    def set_color(self, color: tuple[float, float, float]) -> None:
        self.color = color
        self.queue_draw()

    def _ensure_tick(self) -> None:
        if self._tick_id is None and self.animated:
            self._tick_id = self.add_tick_callback(self._on_tick)

    def _on_tick(self, _widget, _clock) -> bool:
        if not self.get_mapped():
            self._tick_id = None
            return GLib.SOURCE_REMOVE
        self._phase = (GLib.get_monotonic_time() - self._started) / 1_000_000
        self.queue_draw()
        return GLib.SOURCE_CONTINUE

    def do_map(self):
        Gtk.Widget.do_map(self)
        self._ensure_tick()

    def do_measure(self, _orientation, _for_size):
        return (self.size, self.size, -1, -1)

    # -- drawing -----------------------------------------------------------

    def do_snapshot(self, snapshot: Gtk.Snapshot) -> None:
        from gi.repository import Graphene

        width, height = self.get_width(), self.get_height()
        if width <= 0 or height <= 0:
            return
        ctx = snapshot.append_cairo(Graphene.Rect().init(0, 0, width, height))
        scale = min(width, height) / 44.0
        ctx.translate(width / 2, height / 2)
        ctx.scale(scale, scale)
        ctx.set_line_width(2.1)
        ctx.set_line_cap(1)      # round
        ctx.set_line_join(1)
        ctx.set_source_rgb(*self.color)

        painter = {
            "sunny": self._sun,
            "partly": self._partly,
            "cloudy": self._cloudy,
            "rain": self._rain,
            "snow": self._snow,
            "storm": self._storm,
            "fog": self._fog,
        }.get(self.condition, self._cloudy)
        painter(ctx)

    # -- pieces ------------------------------------------------------------

    def _sun_disc(self, ctx, cx: float, cy: float, r: float) -> None:
        ctx.arc(cx, cy, r, 0, math.tau)
        ctx.stroke()

    def _rays(self, ctx, cx: float, cy: float, inner: float, outer: float,
              count: int = 8, spin: float = 0.0) -> None:
        for index in range(count):
            angle = spin + index * math.tau / count
            ctx.move_to(cx + math.cos(angle) * inner, cy + math.sin(angle) * inner)
            ctx.line_to(cx + math.cos(angle) * outer, cy + math.sin(angle) * outer)
        ctx.stroke()

    def _cloud_path(self, ctx, cx: float, cy: float, scale: float = 1.0) -> None:
        r = 7.0 * scale
        ctx.new_sub_path()
        ctx.arc(cx - r * 0.75, cy + r * 0.25, r * 0.70, math.pi * 0.5, math.pi * 1.5)
        ctx.arc(cx - r * 0.1, cy - r * 0.45, r * 0.80, math.pi * 1.05, math.pi * 1.95)
        ctx.arc(cx + r * 0.95, cy + r * 0.05, r * 0.62, math.pi * 1.6, math.pi * 0.5)
        ctx.close_path()

    # -- conditions --------------------------------------------------------

    def _sun(self, ctx) -> None:
        # slow turn, with a gentle breathing of the rays
        spin = self._phase * 0.35
        breathe = 1 + math.sin(self._phase * 1.6) * 0.06
        self._sun_disc(ctx, 0, 0, 7.4)
        self._rays(ctx, 0, 0, 11.0 * breathe, 15.4 * breathe, 8, spin)

    def _partly(self, ctx) -> None:
        drift = math.sin(self._phase * 0.7) * 1.1
        spin = self._phase * 0.3
        self._sun_disc(ctx, 3.5, -6.5, 5.2)
        self._rays(ctx, 3.5, -6.5, 7.6, 10.2, 8, spin)
        ctx.save()
        ctx.translate(drift - 2.0, 4.0)
        self._cloud_path(ctx, 0, 0, 1.0)
        ctx.stroke()
        ctx.restore()

    def _cloudy(self, ctx) -> None:
        front = math.sin(self._phase * 0.55) * 1.4
        back = math.sin(self._phase * 0.4 + 1.2) * 2.0
        ctx.save()
        ctx.translate(back + 2.5, -5.0)
        self._cloud_path(ctx, 0, 0, 0.72)
        ctx.stroke()
        ctx.restore()
        ctx.save()
        ctx.translate(front - 1.5, 2.5)
        self._cloud_path(ctx, 0, 0, 1.05)
        ctx.stroke()
        ctx.restore()

    def _falling(self, ctx, count: int, speed: float, length: float,
                 snow: bool = False) -> None:
        for index in range(count):
            offset = (self._phase * speed + index / count) % 1.0
            x = -7.0 + index * (14.0 / max(1, count - 1))
            y = 6.0 + offset * 11.0
            fade = 1 - abs(offset - 0.5) * 1.2
            ctx.save()
            ctx.set_source_rgba(*self.color, max(0.15, fade))
            if snow:
                ctx.translate(x + math.sin(offset * math.tau) * 1.6, y)
                for arm in range(3):
                    angle = arm * math.pi / 3
                    ctx.move_to(-math.cos(angle) * 1.7, -math.sin(angle) * 1.7)
                    ctx.line_to(math.cos(angle) * 1.7, math.sin(angle) * 1.7)
                ctx.set_line_width(1.5)
            else:
                ctx.move_to(x, y)
                ctx.line_to(x - 0.8, y + length)
                ctx.set_line_width(2.0)
            ctx.stroke()
            ctx.restore()

    def _rain(self, ctx) -> None:
        drift = math.sin(self._phase * 0.5) * 0.8
        ctx.save()
        ctx.translate(drift, -3.5)
        self._cloud_path(ctx, 0, 0, 1.05)
        ctx.stroke()
        ctx.restore()
        self._falling(ctx, 4, 0.9, 3.4)

    def _snow(self, ctx) -> None:
        ctx.save()
        ctx.translate(math.sin(self._phase * 0.4) * 0.7, -3.5)
        self._cloud_path(ctx, 0, 0, 1.05)
        ctx.stroke()
        ctx.restore()
        self._falling(ctx, 3, 0.35, 0, snow=True)

    def _storm(self, ctx) -> None:
        # flash every ~3 s, with a quick double blink
        cycle = self._phase % 3.0
        flash = 1.0 if cycle < 0.12 or (0.22 < cycle < 0.30) else 0.55
        ctx.save()
        ctx.translate(0, -4.0)
        self._cloud_path(ctx, 0, 0, 1.05)
        ctx.stroke()
        ctx.restore()
        ctx.save()
        ctx.set_source_rgba(*self.color, flash)
        ctx.move_to(1.5, 4.0)
        ctx.line_to(-2.5, 10.0)
        ctx.line_to(1.0, 10.0)
        ctx.line_to(-1.5, 15.5)
        ctx.set_line_width(2.1)
        ctx.stroke()
        ctx.restore()

    def _fog(self, ctx) -> None:
        ctx.save()
        ctx.translate(0, -5.0)
        self._cloud_path(ctx, 0, 0, 0.95)
        ctx.stroke()
        ctx.restore()
        for index in range(3):
            slide = math.sin(self._phase * 0.8 + index * 0.9) * 2.6
            y = 5.0 + index * 4.2
            ctx.move_to(-8.5 + slide, y)
            ctx.line_to(8.5 + slide, y)
        ctx.set_line_width(2.0)
        ctx.stroke()
