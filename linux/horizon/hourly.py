"""The next 24 hours, as one compact chart.

Rain chance sits behind as columns; temperature runs over it as a curve
coloured by the same absolute scale the day rows use. The point is to answer
"will it rain before I get home" without opening anything else.
"""

from __future__ import annotations

import cairo
from gi.repository import Graphene, Gtk

from .rangebar import temp_color


class HourlyStrip(Gtk.Widget):
    __gtype_name__ = "HorizonHourlyStrip"

    def __init__(self, height: int = 62, scale: float = 1.0):
        super().__init__()
        self.hours = []
        self.units = "C"
        self.strip_height = height
        self.scale = scale
        self.ink = (0.07, 0.09, 0.15)
        self.faint = (0.61, 0.64, 0.69)
        self.rain_color = (0.42, 0.58, 0.78)
        self.set_hexpand(True)

    def set_hours(self, hours, units: str) -> None:
        self.hours = list(hours)
        self.units = units
        self.queue_draw()

    def set_colors(self, ink, faint) -> None:
        self.ink, self.faint = ink, faint
        self.queue_draw()

    def do_measure(self, orientation, _for_size):
        if orientation == Gtk.Orientation.VERTICAL:
            return (self.strip_height, self.strip_height, -1, -1)
        return (80, 180, -1, -1)

    def _display(self, celsius: float) -> int:
        return round(celsius * 9 / 5 + 32) if self.units == "F" else round(celsius)

    def do_snapshot(self, snapshot) -> None:
        width, height = self.get_width(), self.get_height()
        if width <= 0 or height <= 0 or len(self.hours) < 2:
            return

        ctx = snapshot.append_cairo(Graphene.Rect().init(0, 0, width, height))
        scale = self.scale
        label_band = 13 * scale
        chart_bottom = height - label_band
        top_pad = 11 * scale

        temps = [hour.temp_c for hour in self.hours]
        low, high = min(temps), max(temps)
        span = max(1.0, high - low)
        step = width / (len(self.hours) - 1)

        def point(index: int) -> tuple[float, float]:
            hour = self.hours[index]
            y = chart_bottom - 4 - ((hour.temp_c - low) / span) * (
                chart_bottom - top_pad - 4)
            return index * step, y

        # -- rain chance, as columns behind the curve
        bar_width = max(1.6, step * 0.52)
        for index, hour in enumerate(self.hours):
            if hour.rain_chance < 5:
                continue
            column = (hour.rain_chance / 100) * (chart_bottom * 0.62)
            ctx.set_source_rgba(*self.rain_color,
                                0.14 + 0.24 * (hour.rain_chance / 100))
            ctx.rectangle(index * step - bar_width / 2, chart_bottom - column,
                          bar_width, column)
            ctx.fill()

        # -- temperature curve: one stroked segment per hour, so the colour
        #    tracks the temperature along the line
        ctx.set_line_width(1.9 * scale)
        ctx.set_line_cap(1)
        for index in range(len(self.hours) - 1):
            x0, y0 = point(index)
            x1, y1 = point(index + 1)
            gradient = cairo.LinearGradient(x0, y0, x1, y1)
            gradient.add_color_stop_rgb(0.0, *temp_color(self.hours[index].temp_c))
            gradient.add_color_stop_rgb(1.0, *temp_color(self.hours[index + 1].temp_c))
            ctx.set_source(gradient)
            ctx.move_to(x0, y0)
            ctx.line_to(x1, y1)
            ctx.stroke()

        # -- now marker
        x0, y0 = point(0)
        ctx.set_source_rgb(*temp_color(self.hours[0].temp_c))
        ctx.arc(x0 + 1, y0, 2.4 * scale, 0, 6.2832)
        ctx.fill()

        # -- warmest and coldest, labelled where they happen
        ctx.select_font_face("sans-serif", cairo.FONT_SLANT_NORMAL,
                             cairo.FONT_WEIGHT_NORMAL)
        ctx.set_font_size(9 * scale)
        for value, index in ((high, temps.index(high)), (low, temps.index(low))):
            if high - low < 0.6 and value == low:
                continue
            x, y = point(index)
            text = f"{self._display(value)}°"
            extents = ctx.text_extents(text)
            tx = min(max(0, x - extents.width / 2), width - extents.width)
            ctx.set_source_rgb(*self.ink)
            ctx.move_to(tx, max(8 * scale, y - 5 * scale))
            ctx.show_text(text)

        # -- a few hour labels along the bottom
        ctx.set_font_size(8.5 * scale)
        ctx.set_source_rgb(*self.faint)
        marks = [0]
        marks += [i for i in range(6, len(self.hours), 6)]
        for index in marks:
            hour = self.hours[index]
            text = "Now" if index == 0 else hour.time.strftime("%H:%M")
            extents = ctx.text_extents(text)
            x = index * step
            tx = min(max(0, x - extents.width / 2), width - extents.width)
            ctx.move_to(tx, height - 3 * scale)
            ctx.show_text(text)
