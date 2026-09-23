"""Rain on the glass.

Modelled on what actually happens on a window: most drops cling where they
land and never move; new drops keep hitting and merging into them; and once a
drop grows past what surface tension can hold, it breaks loose and runs down,
shedding most of its mass as a trail of small stationary droplets behind it.

That trail of residue - not a smooth fading streak - is what reads as rain.
Deliberately no specular highlight: a white pin on each drop is what makes them
look like bubbles instead of water.
"""

from __future__ import annotations

import math
import random

from gi.repository import GLib, Graphene, Gsk, Gtk


class Drop:
    __slots__ = ("x", "y", "r", "vy", "running", "impact", "wobble", "phase",
                 "track")

    def __init__(self, x: float, y: float, r: float):
        self.x = x
        self.y = y
        self.r = r
        self.vy = 0.0
        self.running = False
        self.impact = 1.0        # 1 -> just landed, decays to 0
        self.wobble = random.uniform(-0.35, 0.35)
        self.phase = random.uniform(0, math.tau)
        # Where it has been: drawn as one continuous wet streak, which is what
        # actually reads as "running down the glass". Discrete residue dots on
        # their own just look like more speckle.
        self.track: list[tuple[float, float]] = []

    @property
    def breakaway(self) -> float:
        """Radius at which surface tension gives up. Slight jitter so drops do
        not all start running at the same size."""
        return 2.35 + self.wobble


class RainLayer:
    """Simulation for one pane of glass. Coordinates are local to the pane."""

    def __init__(self, density: float = 1.0):
        self.width = 0.0
        self.height = 0.0
        self.density = density
        self.drops: list[Drop] = []
        self.intensity = 1.0
        self._spawn_credit = 0.0

    # -- setup -------------------------------------------------------------

    def resize(self, width: float, height: float) -> None:
        if abs(width - self.width) < 1 and abs(height - self.height) < 1:
            return
        grew = height > self.height
        self.width, self.height = width, height
        if not self.drops:
            self._seed()
        elif grew:
            self._seed(extra=True)

    def _seed(self, extra: bool = False) -> None:
        """Pre-populate so the glass never starts bone dry."""
        count = int(self.width * self.height / 4200 * self.density)
        area = self.drops if extra else []
        for _ in range(count if not extra else count // 3):
            drop = Drop(random.uniform(2, self.width - 2),
                        random.uniform(2, self.height - 2),
                        random.triangular(0.35, 2.6, 0.75))
            drop.impact = 0.0
            area.append(drop)
        if not extra:
            self.drops = area

    # -- simulation --------------------------------------------------------

    def update(self, dt: float) -> None:
        if not self.width:
            return
        dt = min(dt, 0.05)

        self._spawn(dt)
        self._promote()
        survivors = []
        for drop in self.drops:
            if drop.impact > 0:
                drop.impact = max(0.0, drop.impact - dt * 4.0)

            if not drop.running:
                if drop.r >= drop.breakaway:
                    drop.running = True
                    drop.vy = 6.0
                    drop.track = [(drop.x, drop.y)]
                survivors.append(drop)
                continue

            # Running: gravity, but heavily damped by drag on the glass, so the
            # drop crawls rather than falls.
            drop.vy = min(52.0, drop.vy + 34.0 * dt * (drop.r / 3.4))
            drop.y += drop.vy * dt * self.intensity
            drop.phase += dt * 1.6
            drop.x += math.sin(drop.phase) * 3.4 * dt

            if not drop.track or abs(drop.y - drop.track[-1][1]) > 1.6:
                drop.track.append((drop.x, drop.y))
                if len(drop.track) > 90:
                    drop.track.pop(0)

            self._absorb(drop)
            self._shed(drop, dt)

            if drop.y - drop.r > self.height + 4 or drop.r < 1.0:
                if drop.r >= 1.0:
                    continue          # ran off the bottom
                drop.running = False  # too little mass left to keep moving
                drop.vy = 0.0
            survivors.append(drop)

        self.drops = survivors

    def _cap(self) -> int:
        """Sparse on purpose: a uniform speckle of drops reads as noise, not
        as rain. The card should carry a few dozen, with the trails doing the
        talking."""
        return max(18, int(self.width * self.height / 3800 * self.density))

    def _promote(self) -> None:
        """Keep a few drops actually running. Waiting for accumulation alone
        leaves the glass static for a long time on a small card."""
        running = sum(1 for drop in self.drops if drop.running)
        target = 4 + int(self.height / 170)
        if running >= target:
            return
        candidates = [d for d in self.drops if not d.running and d.y < self.height * 0.7]
        if not candidates:
            return
        biggest = max(candidates, key=lambda d: d.r)
        if biggest.r > 1.2:
            biggest.r = max(biggest.r, 2.6)   # it broke loose because it is heavy
            biggest.running = True
            biggest.vy = 4.0
            biggest.track = [(biggest.x, biggest.y)]

    def _spawn(self, dt: float) -> None:
        """New drops landing on the glass.

        A hit either starts a new drop or feeds one that is already there -
        that feeding is what eventually pushes a drop past breakaway, so at the
        population cap we must keep feeding rather than stop spawning, or the
        glass freezes into a static speckle and nothing ever runs.
        """
        rate = self.width * self.height / 3200 * self.density * self.intensity
        self._spawn_credit += rate * dt
        while self._spawn_credit >= 1.0:
            self._spawn_credit -= 1.0
            x = random.uniform(2, self.width - 2)
            y = random.uniform(2, self.height - 2)

            landed_on = None
            for drop in self.drops:
                if (drop.x - x) ** 2 + (drop.y - y) ** 2 < (drop.r + 2.4) ** 2:
                    landed_on = drop
                    break
            if landed_on is None and len(self.drops) >= self._cap():
                landed_on = random.choice(self.drops) if self.drops else None

            if landed_on is not None:
                # volumes add, so radius grows as the root of the sum
                landed_on.r = min(5.2, math.hypot(landed_on.r, 1.35))
                landed_on.impact = 1.0
            else:
                self.drops.append(Drop(x, y, random.triangular(0.35, 2.0, 0.7)))

    def _absorb(self, runner: Drop) -> None:
        """A running drop sweeps up whatever is in its path and grows."""
        for other in self.drops:
            if other is runner or other.running:
                continue
            if (abs(other.x - runner.x) < runner.r * 1.15
                    and -runner.r * 1.4 < other.y - runner.y < runner.r * 2.2):
                runner.r = min(5.4, math.hypot(runner.r, other.r * 0.92))
                other.r = 0.0

        self.drops = [d for d in self.drops if d.r > 0.12 or d.running]

    def _shed(self, runner: Drop, dt: float) -> None:
        """Leave residue behind - the wet track a real drop draws."""
        if random.random() < dt * 13:
            left = Drop(runner.x + random.uniform(-0.55, 0.55),
                        runner.y - runner.r * random.uniform(0.7, 1.6),
                        runner.r * random.uniform(0.13, 0.24))
            left.impact = 0.0
            self.drops.append(left)
            runner.r = max(0.9, runner.r - left.r * 0.55)

    # -- drawing -----------------------------------------------------------

    def draw(self, ctx, width: float, height: float,
             tint: tuple[float, float, float], opacity: float = 1.0,
             dark: bool = False) -> None:
        self.resize(width, height)
        red, green, blue = tint

        ctx.save()
        ctx.rectangle(0, 0, width, height)
        ctx.clip()

        for drop in self.drops:
            if drop.running and len(drop.track) > 1:
                self._paint_track(ctx, drop, opacity, dark)

        for drop in self.drops:
            if drop.r < 0.2:
                continue
            self._paint(ctx, drop, red, green, blue, opacity, dark)
        ctx.restore()

    @staticmethod
    def _paint_track(ctx, drop: Drop, opacity: float, dark: bool) -> None:
        """The damp streak behind a running drop.

        On a pale card a "clearer" streak is invisible - white on white - so
        wet has to read as slightly darker there, and only on a dark card does
        it read as lighter.
        """
        points = drop.track
        ctx.set_line_cap(1)      # round
        ctx.set_line_join(1)

        if dark:
            passes = ((1.7, (1, 1, 1, 0.07)), (0.8, (1, 1, 1, 0.16)))
        else:
            passes = ((1.8, (0.32, 0.36, 0.42, 0.055)),
                      (0.85, (0.24, 0.28, 0.35, 0.115)))

        for width_factor, (red, green, blue, alpha) in passes:
            ctx.move_to(*points[0])
            for point in points[1:]:
                ctx.line_to(*point)
            ctx.line_to(drop.x, drop.y)
            ctx.set_line_width(max(0.7, drop.r * width_factor))
            ctx.set_source_rgba(red, green, blue, alpha * opacity)
            ctx.stroke()

    @staticmethod
    def _paint(ctx, drop: Drop, red: float, green: float, blue: float,
               opacity: float, dark: bool) -> None:
        r = drop.r
        alpha = min(0.68, 0.06 + r * 0.17) * opacity

        ctx.save()
        ctx.translate(drop.x, drop.y)

        # Running drops are pulled into a teardrop: round at the bottom, drawn
        # out behind them.
        if drop.running and r > 1.2:
            tail = min(3.4, r * 1.25)
            ctx.move_to(-r * 0.32, -tail)
            ctx.curve_to(-r, -tail * 0.2, -r, r * 0.55, 0, r)
            ctx.curve_to(r, r * 0.55, r, -tail * 0.2, r * 0.32, -tail)
            ctx.close_path()
        else:
            ctx.arc(0, 0, r, 0, math.tau)

        # The lens: what is behind the glass, but clearer and a touch brighter
        # at the bottom where the drop focuses.
        body = ctx.get_source()
        import cairo
        lens = cairo.LinearGradient(0, -r, 0, r)
        shade = 0.55 if not dark else 0.72
        lens.add_color_stop_rgba(0.0, red * shade, green * shade, blue * shade,
                                 alpha * 0.85)
        lens.add_color_stop_rgba(1.0, min(1, red * 1.25), min(1, green * 1.25),
                                 min(1, blue * 1.25), alpha)
        ctx.set_source(lens)
        ctx.fill_preserve()

        # A soft rim - no bright pin anywhere, that is what made them bubbles.
        ctx.set_source_rgba(0, 0, 0, alpha * (0.16 if dark else 0.26))
        ctx.set_line_width(max(0.35, r * 0.15))
        ctx.stroke()

        if not dark and r > 1.0:
            # a hint of shadow under the drop, so it sits on the glass
            ctx.set_source_rgba(0.18, 0.21, 0.27, alpha * 0.16)
            ctx.arc(0, r * 0.42, r * 0.82, 0, math.tau)
            ctx.fill()

        if drop.impact > 0.05:
            ctx.set_source_rgba(1, 1, 1, drop.impact * 0.18 * opacity)
            ctx.set_line_width(0.8)
            ctx.arc(0, 0, r + (1 - drop.impact) * 5.0, 0, math.tau)
            ctx.stroke()
        ctx.restore()
        del body


class GlassRain(Gtk.Widget):
    """Rain drawn over the whole card, not just the sky's glass band.

    It is an overlay so that it keeps covering the 7-day list when the card
    expands - the card is one sheet of glass, so the water runs the full height
    of it. can_target(False) keeps it from swallowing clicks.
    """

    __gtype_name__ = "HorizonGlassRain"

    def __init__(self, tokens: dict, theme: str = "light", opacity: float = 1.0):
        super().__init__()
        self.tokens = tokens
        self.glass_y = tokens["layout"]["glassLine"]
        self.radius = tokens["card"]["radius"]
        self.layer = RainLayer()
        self.opacity = opacity
        self.dark = theme == "dark"
        self.tint = (0.62, 0.66, 0.72)
        self.active = False
        self._tick_id = None
        self._last_frame = 0
        self.set_can_target(False)
        self.set_can_focus(False)

    # -- state -------------------------------------------------------------

    def set_active(self, active: bool, intensity: float = 1.0) -> None:
        self.active = active
        self.layer.intensity = intensity
        if active:
            self._ensure_tick()
        self.queue_draw()

    def set_tint(self, tint) -> None:
        self.tint = tint
        self.queue_draw()

    def set_opacity_level(self, opacity: float) -> None:
        self.opacity = opacity
        self.queue_draw()

    def set_dark(self, dark: bool) -> None:
        self.dark = dark
        self.queue_draw()

    def _ensure_tick(self) -> None:
        if self._tick_id is None:
            self._last_frame = 0
            self._tick_id = self.add_tick_callback(self._on_tick)

    def _on_tick(self, _widget, _clock) -> bool:
        if not (self.active and self.get_mapped()):
            self._tick_id = None
            return GLib.SOURCE_REMOVE
        now = GLib.get_monotonic_time()
        dt = (now - self._last_frame) / 1_000_000 if self._last_frame else 1 / 60
        self._last_frame = now
        self.layer.update(dt)
        self.queue_draw()
        return GLib.SOURCE_CONTINUE

    def do_map(self):
        Gtk.Widget.do_map(self)
        if self.active:
            self._ensure_tick()

    # -- drawing -----------------------------------------------------------

    def do_snapshot(self, snapshot) -> None:
        if not self.active:
            return
        width, height = self.get_width(), self.get_height()
        if width <= 0 or height <= self.glass_y:
            return

        full = Graphene.Rect().init(0, 0, width, height)
        corner = Graphene.Size().init(self.radius, self.radius)
        rounded = Gsk.RoundedRect()
        rounded.init(full, corner, corner, corner, corner)
        snapshot.push_rounded_clip(rounded)

        ctx = snapshot.append_cairo(full)
        ctx.translate(0, self.glass_y)
        self.layer.draw(ctx, width, height - self.glass_y, self.tint,
                        self.opacity, self.dark)
        snapshot.pop()
