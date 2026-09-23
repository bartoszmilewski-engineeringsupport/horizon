#!/usr/bin/env python3
"""Render the card to PNG for every weather state, without a compositor.

Used to eyeball the design against the reference without taking screenshots,
and to give the Windows port something exact to match.

    python3 tools/render_preview.py out/
"""

from __future__ import annotations

import sys
import traceback
from datetime import datetime, timedelta
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))

import gi

gi.require_version("Gtk", "4.0")
gi.require_version("Adw", "1")
gi.require_version("Gsk", "4.0")

from gi.repository import Adw, Gio, GLib, Gsk, Gtk  # noqa: E402

from horizon import weather  # noqa: E402
from horizon.app import HorizonApp, HorizonWindow  # noqa: E402

STATES = [
    ("sunny", 36.1, "Chicago"),
    ("partly", 33.3, "Chicago"),
    ("cloudy", 26.1, "Chicago"),
    ("rain", 22.2, "Chicago"),
]


def fake_forecast(condition: str, celsius: float, place: str) -> weather.Forecast:
    start = datetime(2026, 8, 3)
    order = ["sunny", "partly", "cloudy", "rain", "snow", "storm", "fog"]
    days = [
        weather.Day(
            date=start + timedelta(days=i),
            condition=order[i % len(order)],
            high_c=celsius - i * 1.5,
            low_c=celsius - 8 - i,
            rain_chance=(0, 15, 45, 90, 70, 30, 10)[i],
            precipitation_mm=(0.0, 0.2, 1.4, 12.2, 4.1, 0.8, 0.0)[i],
            wind_kmh=9 + i * 2.5,
            uv_index=max(0.0, 5.5 - i * 0.6),
            sunrise=start + timedelta(days=i, hours=7, minutes=4),
            sunset=start + timedelta(days=i, hours=19, minutes=13),
        )
        for i in range(7)
    ]
    curve = (0, 0.6, 1.4, 2.6, 3.4, 3.9, 4.1, 3.6, 2.7, 1.5, 0.4, -0.8,
             -1.7, -2.4, -2.9, -3.1, -2.8, -2.2, -1.4, -0.5, 0.4, 1.3, 2.0, 2.5)
    chances = (95, 80, 55, 30, 12, 5, 0, 0, 5, 18, 40, 65,
               80, 72, 55, 35, 20, 10, 5, 0, 0, 8, 22, 45)
    hours = [
        weather.Hour(
            time=start + timedelta(hours=7 + i),
            temp_c=celsius + curve[i],
            rain_chance=chances[i],
            condition="rain" if chances[i] > 50 else
                      ("cloudy" if chances[i] > 15 else "sunny"),
        )
        for i in range(24)
    ]
    return weather.Forecast(place=place, current_c=celsius,
                            current_condition=condition,
                            feels_like_c=celsius - 2.1, humidity=86,
                            wind_kmh=22.0, wind_direction=215, days=days,
                            hours=hours)


def capture(widget: Gtk.Widget, path: Path) -> None:
    paintable = Gtk.WidgetPaintable.new(widget)
    snapshot = Gtk.Snapshot()
    paintable.snapshot(snapshot, widget.get_width(), widget.get_height())
    node = snapshot.to_node()
    if node is None:
        raise RuntimeError("nothing to render - widget not allocated yet")
    renderer = Gsk.CairoRenderer()
    renderer.realize(None)
    texture = renderer.render_texture(node, None)
    texture.save_to_png(str(path))
    renderer.unrealize()


def main() -> int:
    out = Path(sys.argv[1] if len(sys.argv) > 1 else "out")
    out.mkdir(parents=True, exist_ok=True)

    Adw.StyleManager.get_default().set_color_scheme(Adw.ColorScheme.FORCE_LIGHT)
    app = HorizonApp()
    # NON_UNIQUE: otherwise a running Horizon owns the bus name, this process
    # becomes a remote client, and the preview never renders anything.
    app.set_flags(Gio.ApplicationFlags.NON_UNIQUE)
    app.set_application_id("io.github.bartoszmilewski.HorizonPreview")
    results: list[Path] = []

    def on_activate(_app):
        window = HorizonWindow(app, app.tokens, app.config)
        window.present()
        queue = list(STATES)

        def step():
            # Any exception in here would otherwise strand the main loop.
            try:
                return _step()
            except Exception:
                traceback.print_exc()
                app.quit()
                return GLib.SOURCE_REMOVE

        def _step():
            if not queue:
                app.quit()
                return GLib.SOURCE_REMOVE
            condition, celsius, place = queue.pop(0)
            window.apply(fake_forecast(condition, celsius, place))
            window.sky._rise = 1.0          # skip the sunrise for a still frame
            window.sky._fade = 1.0
            window.sky.queue_draw()

            def shoot():
                path = out / f"card-{condition}.png"
                try:
                    capture(window.get_content(), path)
                    results.append(path)
                except Exception as error:
                    print(f"capture failed for {condition}: {error}", file=sys.stderr)

                if condition != "sunny":
                    GLib.timeout_add(120, step)
                    return GLib.SOURCE_REMOVE

                # once, with the week revealed, to check the expanded layout
                window.show_week()

                def shoot_expanded():
                    expanded = out / "card-expanded.png"
                    try:
                        capture(window.get_content(), expanded)
                        results.append(expanded)
                    except Exception as error:
                        print(f"expanded capture failed: {error}", file=sys.stderr)
                    window.show_today()
                    GLib.timeout_add(260, step)
                    return GLib.SOURCE_REMOVE

                GLib.timeout_add(700, shoot_expanded)
                return GLib.SOURCE_REMOVE

            GLib.timeout_add(260, shoot)
            return GLib.SOURCE_REMOVE

        GLib.timeout_add(700, step)

    app.connect("activate", on_activate)
    app.run([])
    for path in results:
        print("wrote", path)
    return 0 if results else 1


if __name__ == "__main__":
    raise SystemExit(main())
