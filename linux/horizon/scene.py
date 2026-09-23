"""The sky above the glass.

A plain disc only ever says "sun". This paints what the sky is actually doing:
the disc stays for clear weather, clouds roll in and thicken as conditions
worsen, rain and snow fall behind the glass, and a storm lights the whole sky.
Everything is drawn from the condition colours in design-tokens.json, so the
scene and the card's palette can never disagree.
"""

from __future__ import annotations

import math
import random

import cairo


def _clamp(value: float, low: float = 0.0, high: float = 1.0) -> float:
    return max(low, min(high, value))


def _shade(color, factor: float):
    return tuple(_clamp(channel * factor) for channel in color)


class Particle:
    __slots__ = ("x", "y", "speed", "length", "sway", "phase", "size")

    def __init__(self, width: float, height: float, snow: bool):
        self.reset(width, height, snow, first=True)

    def reset(self, width: float, height: float, snow: bool,
              first: bool = False) -> None:
        self.x = random.uniform(-10, width + 10)
        self.y = random.uniform(0, height) if first else random.uniform(-24, -4)
        if snow:
            self.speed = random.uniform(9, 20)
            self.size = random.uniform(1.0, 2.2)
            self.length = 0.0
        else:
            self.speed = random.uniform(70, 118)
            self.length = random.uniform(7, 15)
            self.size = random.uniform(0.7, 1.25)
        self.sway = random.uniform(0.4, 1.6)
        self.phase = random.uniform(0, math.tau)


class SkyScene:
    """Animated sky for one card. Owns cloud drift, precipitation and flashes."""

    def __init__(self):
        self.width = 0.0
        self.height = 0.0
        self.condition = "sunny"
        self.particles: list[Particle] = []
        self.drift = 0.0
        self.flash = 0.0
        self._next_flash = random.uniform(2.5, 6.0)

    # -- simulation --------------------------------------------------------

    def _wants(self, condition: str) -> tuple[bool, bool]:
        """(precipitation, is_snow)"""
        return condition in ("rain", "storm", "snow"), condition == "snow"

    @staticmethod
    def disc_geometry(width: float, glass_y: float, rise: float):
        """The porthole. Everything the weather does is drawn inside it."""
        radius = glass_y * 0.52
        rest_y = glass_y * 0.93
        center_y = rest_y + (1 - rise) * (glass_y + radius - rest_y)
        return width / 2, center_y, radius

    def update(self, dt: float, condition: str, width: float, height: float) -> None:
        dt = min(dt, 0.05)
        self.condition = condition
        resized = abs(width - self.width) > 1 or abs(height - self.height) > 1
        self.width, self.height = width, height

        wants, snow = self._wants(condition)
        target = (0 if not wants else (54 if snow else 90))
        if condition == "storm":
            target = 120

        if resized:
            self.particles = []
        while len(self.particles) > target:
            self.particles.pop()
        while len(self.particles) < target:
            self.particles.append(Particle(width, height, snow))

        self.drift += dt
        for particle in self.particles:
            particle.phase += dt * 1.4
            particle.y += particle.speed * dt
            particle.x += math.sin(particle.phase) * particle.sway * (2.4 if snow else 0.6)
            if particle.y - particle.length > height + 8:
                particle.reset(width, height, snow)

        if condition == "storm":
            self._next_flash -= dt
            if self._next_flash <= 0:
                self.flash = 1.0
                self._next_flash = random.uniform(3.0, 7.5)
            self.flash = max(0.0, self.flash - dt * 3.2)
        else:
            self.flash = 0.0

    # -- painting ----------------------------------------------------------

    def draw(self, ctx: cairo.Context, width: float, height: float, glass_y: float,
             top, bottom, rise: float, opacity: float = 1.0,
             dark: bool = False) -> None:
        condition = self.condition
        center_x, center_y, radius = self.disc_geometry(width, glass_y, rise)

        # 1. the disc itself - the sky behind whatever weather is staged on it
        self._disc(ctx, center_x, center_y, radius, top, bottom, opacity)

        # 2. everything else is clipped to the disc, so clouds, rain and
        #    lightning stay inside the circle instead of bleeding across the card
        ctx.save()
        ctx.arc(center_x, center_y, radius, 0, math.tau)
        ctx.clip()
        ctx.translate(center_x - radius, center_y - radius)
        span = radius * 2

        if condition in ("partly", "cloudy", "rain", "storm", "snow", "fog"):
            self._clouds(ctx, span, top, bottom, opacity, condition, dark)

        if self.particles:
            self._precipitation(ctx, span, span, top, bottom, opacity)

        if condition == "storm" and self.flash > 0.01:
            self._lightning(ctx, span, span, opacity)

        if condition == "fog":
            self._fog(ctx, span, span, top, opacity)
        ctx.restore()

        # 3. sheen over the whole disc, so the staging reads as one object
        self._sheen(ctx, center_x, center_y, radius, opacity)

    def _disc(self, ctx, center_x: float, center_y: float, radius: float,
              top, bottom, opacity: float) -> None:
        gradient = cairo.LinearGradient(center_x - radius * 0.6, center_y - radius,
                                        center_x + radius * 0.5, center_y + radius)
        gradient.add_color_stop_rgba(0.0, *top, opacity)
        gradient.add_color_stop_rgba(1.0, *bottom, opacity)
        ctx.save()
        ctx.arc(center_x, center_y, radius, 0, math.tau)
        ctx.set_source(gradient)
        ctx.fill()
        ctx.restore()

    def _sheen(self, ctx, center_x: float, center_y: float, radius: float,
               opacity: float) -> None:
        ctx.save()
        ctx.arc(center_x, center_y, radius, 0, math.tau)
        highlight = cairo.RadialGradient(center_x - radius * 0.34,
                                         center_y - radius * 0.42, radius * 0.05,
                                         center_x, center_y, radius * 1.15)
        highlight.add_color_stop_rgba(0.0, 1, 1, 1, 0.26 * opacity)
        highlight.add_color_stop_rgba(1.0, 1, 1, 1, 0.0)
        ctx.set_source(highlight)
        ctx.fill()
        ctx.restore()

    def _puff(self, ctx, x: float, y: float, r: float, color, alpha: float) -> None:
        """One soft lobe of a cloud - a radial gradient, so the edge dissolves
        instead of drawing a hard circle."""
        gradient = cairo.RadialGradient(x, y - r * 0.15, r * 0.15, x, y, r)
        gradient.add_color_stop_rgba(0.0, *color, alpha)
        # Hold the colour most of the way out, then fall off fast: a long soft
        # falloff makes a cloud look like an out-of-focus smudge.
        gradient.add_color_stop_rgba(0.78, *color, alpha * 0.96)
        gradient.add_color_stop_rgba(1.0, *color, 0.0)
        ctx.set_source(gradient)
        ctx.arc(x, y, r, 0, math.tau)
        ctx.fill()

    def _cloud(self, ctx, cx: float, cy: float, scale: float, color, alpha: float,
               opacity: float) -> None:
        lobes = (
            (-1.15, 0.18, 0.62), (-0.45, -0.22, 0.86), (0.35, -0.34, 0.95),
            (1.10, 0.02, 0.70), (0.15, 0.30, 0.78), (-0.75, 0.34, 0.62),
        )
        # Shaded belly first, so the cloud has a lit top and a heavy underside
        # instead of being one flat tone.
        belly = _shade(color, 0.72)
        for dx, dy, r in lobes:
            self._puff(ctx, cx + dx * scale, cy + (dy + 0.26) * scale,
                       r * scale * 0.94, belly, alpha * 0.55 * opacity)
        for dx, dy, r in lobes:
            self._puff(ctx, cx + dx * scale, cy + dy * scale, r * scale, color,
                       alpha * opacity)

    def _clouds(self, ctx, span: float, top, bottom, opacity: float,
                condition: str, dark: bool) -> None:
        """Clouds staged inside the disc. Coordinates are 0..span, the disc's
        bounding box, and the caller has already clipped to the circle."""
        heavy = condition in ("rain", "storm", "snow")
        base = _shade(bottom, 0.80 if heavy else 0.92)
        light = _shade(top, 1.12)
        if dark:
            base = _shade(base, 0.82)

        back = math.sin(self.drift * 0.055) * span * 0.07
        front = math.sin(self.drift * 0.085 + 1.3) * span * 0.10

        layers = [
            (span * 0.34 + back, span * 0.40, span * 0.20, light, 0.72),
            (span * 0.70 + back * 0.7, span * 0.34, span * 0.16, light, 0.62),
        ]
        if condition == "partly":
            layers = layers[:1]
        layers.append((span * 0.50 + front, span * 0.56, span * 0.24, base,
                       0.95 if heavy else 0.88))
        if heavy:
            layers.append((span * 0.22 + front * 0.8, span * 0.62, span * 0.19,
                           _shade(base, 0.90), 0.86))
            layers.append((span * 0.80 + front * 0.6, span * 0.60, span * 0.18,
                           _shade(base, 0.95), 0.84))

        for cx, cy, scale, color, alpha in layers:
            self._cloud(ctx, cx, cy, scale, color, alpha, opacity)

    def _precipitation(self, ctx, width: float, height: float, top, bottom,
                       opacity: float) -> None:
        snow = self.condition == "snow"
        color = _shade(bottom, 1.45) if not snow else (1.0, 1.0, 1.0)
        ctx.save()
        if snow:
            for particle in self.particles:
                ctx.set_source_rgba(*color, 0.55 * opacity)
                ctx.arc(particle.x, particle.y, particle.size, 0, math.tau)
                ctx.fill()
        else:
            for particle in self.particles:
                ctx.set_source_rgba(*color, 0.30 * opacity)
                ctx.set_line_width(particle.size)
                ctx.move_to(particle.x, particle.y)
                ctx.line_to(particle.x - particle.length * 0.16,
                            particle.y + particle.length)
                ctx.stroke()
        ctx.restore()

    def _lightning(self, ctx, width: float, height: float, opacity: float) -> None:
        ctx.save()
        wash = cairo.LinearGradient(0, 0, 0, height)
        wash.add_color_stop_rgba(0.0, 1, 1, 1, self.flash * 0.55 * opacity)
        wash.add_color_stop_rgba(1.0, 1, 1, 1, self.flash * 0.10 * opacity)
        ctx.set_source(wash)
        ctx.rectangle(0, 0, width, height)
        ctx.fill()
        ctx.restore()

    def _fog(self, ctx, width: float, height: float, top, opacity: float) -> None:
        ctx.save()
        for index in range(4):
            slide = math.sin(self.drift * 0.3 + index * 1.1) * width * 0.05
            y = height * (0.30 + index * 0.17)
            band = cairo.LinearGradient(0, y - 6, 0, y + 6)
            band.add_color_stop_rgba(0.0, *top, 0.0)
            band.add_color_stop_rgba(0.5, *top, 0.42 * opacity)
            band.add_color_stop_rgba(1.0, *top, 0.0)
            ctx.set_source(band)
            ctx.rectangle(slide - width * 0.1, y - 6, width * 1.2, 12)
            ctx.fill()
        ctx.restore()
