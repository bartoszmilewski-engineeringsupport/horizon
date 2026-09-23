"""The temperature range bar in each day row.

A number pair tells you Tuesday is 8-14°; the bar tells you at a glance that
Tuesday is the cold end of the week. Each day's segment is positioned against
the whole week's span, so the row reads as a chart without being one.
"""

from __future__ import annotations

import cairo
from gi.repository import Graphene, Gtk

# Absolute temperature colours, so the same reading always looks the same.
STOPS = (
    (-8.0, (0.40, 0.56, 0.84)),
    (0.0, (0.45, 0.71, 0.86)),
    (8.0, (0.53, 0.79, 0.68)),
    (16.0, (0.94, 0.77, 0.42)),
    (24.0, (0.93, 0.61, 0.31)),
    (32.0, (0.89, 0.39, 0.24)),
)


def temp_color(celsius: float):
    if celsius <= STOPS[0][0]:
        return STOPS[0][1]
    if celsius >= STOPS[-1][0]:
        return STOPS[-1][1]
    for index in range(len(STOPS) - 1):
        low, low_color = STOPS[index]
        high, high_color = STOPS[index + 1]
        if low <= celsius <= high:
            t = (celsius - low) / (high - low)
            return tuple(low_color[i] + (high_color[i] - low_color[i]) * t
                         for i in range(3))
    return STOPS[-1][1]


class RangeBar(Gtk.Widget):
    __gtype_name__ = "HorizonRangeBar"

    def __init__(self, width: int = 46, height: int = 5):
        super().__init__()
        self.bar_width = width
        self.bar_height = height
        self.low = 0.0
        self.high = 0.0
        self.week_low = 0.0
        self.week_high = 1.0
        self.track = (0.5, 0.5, 0.5, 0.16)
        self.set_valign(Gtk.Align.CENTER)

    def set_range(self, low: float, high: float, week_low: float,
                  week_high: float) -> None:
        self.low, self.high = low, high
        self.week_low, self.week_high = week_low, week_high
        self.queue_draw()

    def set_track(self, rgba) -> None:
        self.track = rgba
        self.queue_draw()

    def do_measure(self, orientation, _for_size):
        size = self.bar_width if orientation == Gtk.Orientation.HORIZONTAL \
            else self.bar_height
        return (size, size, -1, -1)

    def do_snapshot(self, snapshot) -> None:
        width, height = self.get_width(), self.get_height()
        if width <= 0 or height <= 0:
            return
        ctx = snapshot.append_cairo(Graphene.Rect().init(0, 0, width, height))
        radius = height / 2

        def pill(x0: float, x1: float) -> None:
            x0, x1 = max(0.0, x0), min(width, max(x1, x0 + height))
            ctx.new_path()
            ctx.arc(x0 + radius, radius, radius, 1.5708, 4.7124)
            ctx.arc(x1 - radius, radius, radius, 4.7124, 1.5708)
            ctx.close_path()

        pill(0, width)
        ctx.set_source_rgba(*self.track)
        ctx.fill()

        span = max(0.5, self.week_high - self.week_low)
        start = (self.low - self.week_low) / span * width
        end = (self.high - self.week_low) / span * width
        pill(start, end)
        gradient = cairo.LinearGradient(start, 0, max(end, start + height), 0)
        gradient.add_color_stop_rgb(0.0, *temp_color(self.low))
        gradient.add_color_stop_rgb(1.0, *temp_color(self.high))
        ctx.set_source(gradient)
        ctx.fill()
