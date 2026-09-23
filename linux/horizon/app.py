"""Horizon - a weather card for the Linux desktop.

The tray icon owns the app's lifetime: left click shows or hides the card,
right click opens settings, and the card itself is a frameless transparent
window the compositor moves for us.
"""

from __future__ import annotations

import json
import sys
import threading
from pathlib import Path

import gi

gi.require_version("Gtk", "4.0")
gi.require_version("Adw", "1")

from gi.repository import Adw, Gdk, Gio, GLib, Gtk  # noqa: E402

from . import geo, weather  # noqa: E402
from .card import Sky, hex_rgb  # noqa: E402
from .icons import WeatherGlyph  # noqa: E402
from .rain import GlassRain  # noqa: E402
from .rangebar import RangeBar  # noqa: E402
from .hourly import HourlyStrip  # noqa: E402
from . import aurora as aurora_api  # noqa: E402
from .config import Config, scaled  # noqa: E402
from .settings import SettingsWindow  # noqa: E402
from .tray import Tray  # noqa: E402
from . import x11  # noqa: E402
from .x11 import hide_from_taskbar  # noqa: E402

APP_ID = "io.github.bartoszmilewski.Horizon"
HERE = Path(__file__).resolve().parent
TOKENS_PATH = HERE.parent.parent / "shared" / "design-tokens.json"
REFRESH_MINUTES = 15


class HorizonWindow(Adw.ApplicationWindow):
    """The card. Two faces: today, and the seven-day forecast."""

    def __init__(self, application, tokens: dict, config: Config):
        super().__init__(application=application)
        self.tokens = tokens
        self.config = config
        self.forecast: weather.Forecast | None = None
        self.selected = 0
        self.day_buttons: list[Gtk.ToggleButton] = []

        self.set_title("Horizon")
        self.add_css_class("horizon")
        self.set_decorated(False)
        self.set_resizable(False)

        card_width = tokens["card"]["width"]
        card_height = tokens["card"]["height"]
        margin = tokens["card"]["shadowMargin"]
        self.set_default_size(card_width + margin * 2, card_height + margin * 2)
        # resizable(False) makes the window track the card's natural height, so
        # the revealer's animation resizes the window frame by frame.
        self.set_size_request(-1, -1)

        self.theme = application.effective_theme()
        self.palette = tokens["themes"][self.theme]
        self.sky = Sky(tokens, theme=self.theme, opacity=config["opacity"])
        self.sky.set_blur(config["blur"])
        self.glass_rain = GlassRain(tokens, theme=self.theme,
                                    opacity=config["opacity"])
        self.city_label = Gtk.Label(label="…", xalign=0, css_classes=["city"])
        self.date_label = Gtk.Label(label="", xalign=0, css_classes=["date"])
        self.temp_label = Gtk.Label(label="--°", xalign=0, css_classes=["temp"])
        self.condition_label = Gtk.Label(label="", xalign=0, css_classes=["condition"])
        self.icon = WeatherGlyph(size=round(44 * config["scale"]),
                                 animated=True, color=hex_rgb(self.palette["ink"]))

        self.set_content(self._build(card_width, card_height, margin))
        self.connect("close-request", self._on_close)
        # Tagged before the first present, while realized but unmapped.
        self.hidden_from_taskbar = hide_from_taskbar(self)
        self._position_timer = None
        self.connect("map", self._on_mapped)

    # -- construction ------------------------------------------------------

    def _build(self, card_width: int, card_height: int, margin: int) -> Gtk.Widget:
        # The week is not a second page - it slides in underneath, and the card
        # (and so the window, which is fixed-size) grows to make room for it.
        self.revealer = Gtk.Revealer(
            transition_type=Gtk.RevealerTransitionType.SLIDE_DOWN,
            transition_duration=self.tokens["animation"]["expandMs"],
            reveal_child=False,
        )
        self.revealer.set_child(self._build_week())

        card = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, css_classes=["card"],
                       halign=Gtk.Align.CENTER, valign=Gtk.Align.CENTER)
        card.set_size_request(card_width, card_height)
        card.append(self._build_today())
        card.append(self.revealer)
        for setter in ("set_margin_top", "set_margin_bottom", "set_margin_start",
                       "set_margin_end"):
            getattr(card, setter)(margin)

        wet = Gtk.Overlay()
        wet.set_child(card)
        # Same margins as the card: the overlay would otherwise stretch across
        # the shadow margin too, and the drops would sit off the glass.
        for setter in ("set_margin_top", "set_margin_bottom", "set_margin_start",
                       "set_margin_end"):
            getattr(self.glass_rain, setter)(margin)
        wet.add_overlay(self.glass_rain)

        handle = Gtk.WindowHandle()
        handle.set_child(wet)
        return handle

    def _build_today(self) -> Gtk.Widget:
        pad = self.tokens["layout"]["padding"]

        header = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL)
        titles = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, hexpand=True)
        titles.append(self.city_label)
        titles.append(self.date_label)
        header.append(titles)
        header.append(self._build_units())
        header.set_margin_top(round(pad * 0.9))
        header.set_margin_start(pad)
        header.set_margin_end(round(pad * 0.9))

        glass_row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL,
                            valign=Gtk.Align.END)
        readout = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, hexpand=True,
                          valign=Gtk.Align.CENTER)
        readout.append(self.temp_label)
        readout.append(self.condition_label)
        glass_row.append(readout)
        glass_row.append(self.icon)
        glass_row.set_margin_start(pad)
        glass_row.set_margin_end(pad)
        glass_row.set_size_request(
            -1, self.tokens["layout"]["skyHeight"] - self.tokens["layout"]["glassLine"]
        )

        stack = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        stack.append(header)
        stack.append(Gtk.Box(vexpand=True))
        stack.append(glass_row)

        overlay = Gtk.Overlay()
        overlay.set_child(self.sky)
        overlay.add_overlay(stack)

        # Clicking the sky expands or collapses; the day strip keeps its own clicks.
        reveal = Gtk.GestureClick(button=Gdk.BUTTON_PRIMARY)
        reveal.connect("released", lambda *_: self.toggle_week())
        overlay.add_controller(reveal)

        page = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        page.append(overlay)
        page.append(self._build_daystrip())
        return page

    def _build_units(self) -> Gtk.Widget:
        box = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, valign=Gtk.Align.START,
                      css_classes=["units"])
        first = None
        for unit in ("F", "C"):
            button = Gtk.ToggleButton(label=f"°{unit}")
            if first is None:
                first = button
            else:
                button.set_group(first)
            button.set_active(self.config["units"] == unit)
            button.connect("toggled", self._on_units_toggled, unit)
            box.append(button)
        return box

    def _build_daystrip(self) -> Gtk.Widget:
        # CENTER, not the default FILL: otherwise each pill is stretched to the
        # full height of the strip and reads as a tall slab rather than a pill.
        self.day_box = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=2,
                               valign=Gtk.Align.CENTER)
        scroller = Gtk.ScrolledWindow(css_classes=["daystrip"])
        scroller.set_policy(Gtk.PolicyType.EXTERNAL, Gtk.PolicyType.NEVER)
        scroller.set_child(self.day_box)
        # Without this the seven pills dictate the card's width; the reference
        # design clips the strip after ~five days instead.
        scroller.set_propagate_natural_width(False)
        scroller.set_size_request(1, self.tokens["layout"]["dayStripHeight"])
        return scroller

    def _build_week(self) -> Gtk.Widget:
        pad = self.tokens["layout"]["padding"]
        panel = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, css_classes=["week"])

        # -- conditions right now, which the collapsed card has no room for
        self.now_title = Gtk.Label(label="Right now", xalign=0,
                                   css_classes=["weekhead"])
        self.now_title.set_margin_start(pad)
        self.now_title.set_margin_end(pad)
        self.now_title.set_margin_bottom(round(pad * 0.25))
        panel.append(self.now_title)

        self.stats = Gtk.Grid(column_homogeneous=True, row_spacing=4,
                              column_spacing=6)
        self.stats.set_margin_start(pad)
        self.stats.set_margin_end(pad)
        self.stats.set_margin_bottom(round(pad * 0.55))
        self.stat_values = {}
        for index, (key, label) in enumerate((("feels", "Feels like"),
                                              ("wind", "Wind"),
                                              ("humidity", "Humidity"),
                                              ("rain", "Rain chance"))):
            cell = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=0,
                           css_classes=["stat"])
            caption = Gtk.Label(label=label, xalign=0, css_classes=["statlabel"])
            value = Gtk.Label(label="—", xalign=0, css_classes=["statvalue"])
            cell.append(caption)
            cell.append(value)
            self.stat_values[key] = value
            self.stats.attach(cell, index % 2, index // 2, 1, 1)
        panel.append(self.stats)

        # -- next 24 hours
        self.hourly_title = Gtk.Label(label="Next 24 hours", xalign=0,
                                      css_classes=["weekhead"])
        self.hourly_title.set_margin_start(pad)
        self.hourly_title.set_margin_end(pad)
        self.hourly_title.set_margin_bottom(round(pad * 0.15))
        panel.append(self.hourly_title)

        self.hourly = HourlyStrip(height=round(62 * self.config["scale"]),
                                  scale=self.config["scale"])
        self.hourly.set_margin_start(pad)
        self.hourly.set_margin_end(pad)
        self.hourly.set_margin_bottom(round(pad * 0.5))
        panel.append(self.hourly)

        self.week_title = Gtk.Label(label="Next 7 days", xalign=0,
                                    css_classes=["weekhead"])
        self.week_title.set_margin_start(pad)
        self.week_title.set_margin_end(pad)
        self.week_title.set_margin_bottom(round(pad * 0.25))
        panel.append(self.week_title)

        self.week_rows = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        self.week_rows.set_margin_start(pad)
        self.week_rows.set_margin_end(pad)
        panel.append(self.week_rows)

        # -- daylight for the selected day
        self.sun_row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=6,
                               css_classes=["sunrow"])
        self.sunrise_label = Gtk.Label(label="", xalign=0, hexpand=True,
                                       css_classes=["statlabel"])
        self.sunset_label = Gtk.Label(label="", xalign=1,
                                      css_classes=["statlabel"])
        self.sun_row.append(self.sunrise_label)
        self.sun_row.append(self.sunset_label)
        self.sun_row.set_margin_start(pad)
        self.sun_row.set_margin_end(pad)
        self.sun_row.set_margin_top(round(pad * 0.45))
        panel.append(self.sun_row)

        # -- aurora, only where it is worth showing at all
        self.aurora_row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=6,
                                  css_classes=["sunrow"], visible=False)
        self.aurora_label = Gtk.Label(label="", xalign=0, hexpand=True,
                                      css_classes=["statlabel"])
        self.aurora_bar = RangeBar(width=round(44 * self.config["scale"]),
                                   height=max(4, round(5 * self.config["scale"])))
        self.aurora_value = Gtk.Label(label="", xalign=1,
                                      css_classes=["statlabel"])
        self.aurora_row.append(self.aurora_label)
        self.aurora_row.append(self.aurora_bar)
        self.aurora_row.append(self.aurora_value)
        self.aurora_row.set_margin_start(pad)
        self.aurora_row.set_margin_end(pad)
        self.aurora_row.set_margin_top(round(pad * 0.25))
        self.aurora_row.set_margin_bottom(round(pad * 0.7))
        panel.append(self.aurora_row)
        return panel

    # -- faces -------------------------------------------------------------

    def show_week(self) -> None:
        if not self.forecast or self.revealer.get_reveal_child():
            return
        self._fill_week()
        self.revealer.set_reveal_child(True)

    def show_today(self) -> None:
        self.revealer.set_reveal_child(False)

    def toggle_week(self) -> None:
        if self.revealer.get_reveal_child():
            self.show_today()
        else:
            self.show_week()

    @property
    def expanded(self) -> bool:
        return self.revealer.get_reveal_child()

    def _fill_week(self) -> None:
        while child := self.week_rows.get_first_child():
            self.week_rows.remove(child)
        units = self.config["units"]
        forecast = self.forecast
        scale = self.config["scale"]

        # every bar is drawn against the same span, so the week compares
        week_low = min(day.low_c for day in forecast.days)
        week_high = max(day.high_c for day in forecast.days)
        track = (*hex_rgb(self.palette["faint"]), 0.22)

        for day in forecast.days:
            row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=5,
                          css_classes=["weekrow"])
            name = Gtk.Label(label=day.short_label, xalign=0, hexpand=True,
                             css_classes=["weekday"])
            icon = WeatherGlyph(size=round(18 * scale), animated=False,
                                color=hex_rgb(self.palette["muted"]))
            icon.set_condition(day.condition)
            chance = Gtk.Label(
                label=f"{day.rain_chance}%" if day.rain_chance >= 10 else "",
                xalign=1, width_chars=4, css_classes=["rainpct"])
            low = Gtk.Label(label=f"{weather.to_display(day.low_c, units)}°",
                            xalign=1, width_chars=3, css_classes=["weeklow"])
            bar = RangeBar(width=round(44 * scale), height=max(4, round(5 * scale)))
            bar.set_range(day.low_c, day.high_c, week_low, week_high)
            bar.set_track(track)
            high = Gtk.Label(label=f"{weather.to_display(day.high_c, units)}°",
                             xalign=1, width_chars=3, css_classes=["weekhigh"])
            for child in (name, icon, chance, low, bar, high):
                row.append(child)
            self.week_rows.append(row)

        self.hourly.set_hours(forecast.hours, units)
        self.hourly.set_colors(hex_rgb(self.palette["ink"]),
                               hex_rgb(self.palette["faint"]))
        self._fill_stats()
        self.show_aurora(self.get_application().aurora)

    def _fill_stats(self) -> None:
        forecast = self.forecast
        units = self.config["units"]
        today = forecast.days[self.selected] if forecast.days else None

        self.stat_values["feels"].set_label(
            f"{weather.to_display(forecast.feels_like_c, units)}°")
        self.stat_values["wind"].set_label(
            f"{round(forecast.wind_kmh)} km/h {forecast.wind_arrow}")
        self.stat_values["humidity"].set_label(f"{forecast.humidity}%")
        self.stat_values["rain"].set_label(
            f"{today.rain_chance}%" if today else "—")

        if today and today.sunrise and today.sunset:
            daylight = today.sunset - today.sunrise
            hours, minutes = divmod(int(daylight.total_seconds() // 60), 60)
            self.sunrise_label.set_label(
                f"Sunrise {today.sunrise.strftime('%H:%M')}")
            self.sunset_label.set_label(
                f"{hours}h {minutes:02d}m daylight · sunset "
                f"{today.sunset.strftime('%H:%M')}")
        else:
            self.sunrise_label.set_label("")
            self.sunset_label.set_label("")

    # -- data --------------------------------------------------------------

    def apply(self, forecast: weather.Forecast) -> None:
        self.forecast = forecast
        self.city_label.set_label(forecast.place)
        self._rebuild_days()
        self.select_day(0, animate=False)
        self.sky.rise()

    def show_error(self, error: Exception) -> None:
        self.city_label.set_label(self.config["city"])
        self.condition_label.set_label("Offline")
        self.date_label.set_label(str(error)[:34])

    def _rebuild_days(self) -> None:
        while child := self.day_box.get_first_child():
            self.day_box.remove(child)
        self.day_buttons = []
        first = None
        for index, day in enumerate(self.forecast.days):
            button = Gtk.ToggleButton(label=day.short_label, css_classes=["day"])
            if first is None:
                first = button
            else:
                button.set_group(first)
            button.connect("toggled", self._on_day_toggled, index)
            self.day_box.append(button)
            self.day_buttons.append(button)

    def _on_day_toggled(self, button: Gtk.ToggleButton, index: int) -> None:
        if button.get_active():
            self.select_day(index)

    def select_day(self, index: int, animate: bool = True) -> None:
        if not self.forecast:
            return
        self.selected = index
        day = self.forecast.days[index]
        is_today = index == 0

        celsius = self.forecast.current_c if is_today else day.high_c
        condition = self.forecast.current_condition if is_today else day.condition

        self.temp_label.set_label(f"{weather.to_display(celsius, self.config['units'])}°")
        self.condition_label.set_label(self.tokens["conditions"][condition]["label"])
        self.icon.set_condition(condition)
        self._update_rain(condition)
        self.date_label.set_label(day.date.strftime("%a, %b %-d"))
        self.sky.set_condition(condition, animate=animate)

        if self.day_buttons and not self.day_buttons[index].get_active():
            self.day_buttons[index].set_active(True)

        if self.expanded:
            self.hourly.set_hours(forecast.hours, units)
        self.hourly.set_colors(hex_rgb(self.palette["ink"]),
                               hex_rgb(self.palette["faint"]))
        self._fill_stats()
        self.show_aurora(self.get_application().aurora)

    def _on_units_toggled(self, button: Gtk.ToggleButton, unit: str) -> None:
        if not button.get_active() or self.config["units"] == unit:
            return
        self.config.set("units", unit)
        self.select_day(self.selected, animate=False)
        if self.expanded:
            self._fill_week()
        self.get_application().publish_to_tray()

    def _update_rain(self, condition: str) -> None:
        wet = condition in ("rain", "storm")
        self.glass_rain.set_tint(self.sky.scene_colors()[1])
        self.glass_rain.set_active(wet, 1.45 if condition == "storm" else 1.0)

    def _on_close(self, *_args) -> bool:
        self.remember_position()
        self.set_visible(False)   # the tray brings it back
        return True

    # -- where the card sits ----------------------------------------------

    def show_aurora(self, reading) -> None:
        """Aurora is a nice-to-have: hidden entirely where it cannot be seen."""
        if reading is None:
            self.aurora_row.set_visible(False)
            return
        self.aurora_label.set_label(f"Aurora · {reading.verdict}")
        self.aurora_value.set_label(f"{reading.probability}% · Kp {reading.kp:.1f}")
        # reuse the range bar as a strength meter: 0 -> 1 of the same track
        self.aurora_bar.set_range(0.0, reading.level * 30 - 8, -8.0, 22.0)
        self.aurora_bar.set_track((*hex_rgb(self.palette["faint"]), 0.22))
        self.aurora_row.set_visible(True)

    def _on_mapped(self, *_args) -> None:
        # Restore after mapping: the window manager assigns a position when the
        # window first appears, so moving it earlier is simply overwritten.
        GLib.timeout_add(90, self._restore_position)
        if self.config["always_on_desktop"]:
            GLib.timeout_add(140, lambda: (x11.pin_to_desktop(self, True), False)[1])
        if self._position_timer is None:
            # Wayland/X11 give no "user finished dragging" signal, so poll.
            self._position_timer = GLib.timeout_add_seconds(3, self._poll_position)

    def _restore_position(self) -> bool:
        saved = self.config["position"]
        if saved and len(saved) == 2 and x11.placed(tuple(saved)):
            x11.move_window(self, int(saved[0]), int(saved[1]))
        return GLib.SOURCE_REMOVE

    def _poll_position(self) -> bool:
        if self.get_visible():
            self.remember_position()
        return GLib.SOURCE_CONTINUE

    def remember_position(self) -> None:
        where = x11.get_position(self)
        if x11.placed(where) and list(where) != self.config["position"]:
            self.config.set("position", [where[0], where[1]])

    # -- live appearance changes -------------------------------------------

    def apply_appearance(self) -> None:
        self.theme = self.get_application().effective_theme()
        self.palette = self.tokens["themes"][self.theme]
        self.sky.set_theme(self.theme)
        self.sky.set_opacity_level(self.config["opacity"])
        self.sky.set_blur(self.config["blur"])
        self.glass_rain.set_opacity_level(self.config["opacity"])
        self.glass_rain.set_dark(self.theme == "dark")
        self.glass_rain.set_tint(self.sky.scene_colors()[1])
        self.icon.set_color(hex_rgb(self.palette["ink"]))
        if self.expanded:
            self._fill_week()

    def set_pinned(self, pinned: bool) -> None:
        x11.pin_to_desktop(self, pinned)


class HorizonApp(Adw.Application):
    def __init__(self):
        super().__init__(application_id=APP_ID,
                         flags=Gio.ApplicationFlags.HANDLES_COMMAND_LINE)
        self.window: HorizonWindow | None = None
        self.settings_window: SettingsWindow | None = None
        self.tray: Tray | None = None
        self.forecast: weather.Forecast | None = None
        self.aurora = None
        self.start_hidden = False
        self.base_tokens = json.loads(TOKENS_PATH.read_text())
        self.config = Config()
        self.tokens = scaled(self.base_tokens, self.config["scale"])
        self.scale_provider = Gtk.CssProvider()

        self.add_main_option("city", ord("c"), GLib.OptionFlags.NONE,
                             GLib.OptionArg.STRING, "Place to show weather for", "CITY")
        self.add_main_option("tray", ord("t"), GLib.OptionFlags.NONE,
                             GLib.OptionArg.NONE, "Start in the tray, card hidden", None)

    # -- lifecycle ---------------------------------------------------------

    def do_command_line(self, command_line):
        options = command_line.get_options_dict().end().unpack()
        if "city" in options:
            self.config["city"] = options["city"]
            self.config["latitude"] = self.config["longitude"] = None
            self.config["use_system_location"] = False
            self.config.save()
        self.start_hidden = "tray" in options
        self.activate()
        return 0

    def do_startup(self):
        Adw.Application.do_startup(self)

        provider = Gtk.CssProvider()
        provider.load_from_path(str(HERE / "style.css"))
        display = Gdk.Display.get_default()
        # PRIORITY_USER, not PRIORITY_APPLICATION: Adwaita's own window/decoration
        # rules are application-priority and would otherwise keep painting a
        # border and shadow around the card.
        Gtk.StyleContext.add_provider_for_display(
            display, provider, Gtk.STYLE_PROVIDER_PRIORITY_USER)
        Gtk.StyleContext.add_provider_for_display(
            display, self.scale_provider, Gtk.STYLE_PROVIDER_PRIORITY_USER + 1)
        self._apply_scale_css()

        for name, callback in (("refresh", lambda *_: self.refresh()),
                               ("settings", lambda *_: self.open_settings()),
                               ("toggle", lambda *_: self.toggle_card()),
                               ("quit", lambda *_: self.quit())):
            action = Gio.SimpleAction.new(name, None)
            action.connect("activate", callback)
            self.add_action(action)

        self.apply_theme()
        # When the user picked "follow system", track GNOME switching itself.
        Adw.StyleManager.get_default().connect(
            "notify::dark",
            lambda *_: self.config["theme"] == "system" and self.apply_appearance(),
        )

        self.tray = Tray(
            on_activate=self.toggle_card,
            on_context_menu=self.open_settings,
            menu_items=[
                ("Show / hide card", self.toggle_card),
                ("7-day forecast", self.show_week),
                ("Refresh now", self.refresh),
                (None, None),
                ("Settings…", self.open_settings),
                ("Quit Horizon", self.quit),
            ],
        )
        self.hold()          # the tray keeps the app alive with no window open
        GLib.timeout_add_seconds(REFRESH_MINUTES * 60, self._on_timer)

    def do_activate(self):
        if self.window is None:
            self.window = HorizonWindow(self, self.tokens, self.config)
            if self.forecast:
                self.window.apply(self.forecast)
            self.refresh()
        if self.start_hidden and not self.config["always_on_desktop"]:
            self.start_hidden = False   # only applies to the launch itself
            return
        self.start_hidden = False
        self.window.present()

    # -- tray-driven actions ----------------------------------------------

    def toggle_card(self) -> None:
        if self.window and self.window.get_visible():
            self.window.set_visible(False)
        else:
            self.activate()

    def show_week(self) -> None:
        self.activate()
        if self.window:
            self.window.show_week()

    def open_settings(self) -> None:
        if self.settings_window is None:
            self.settings_window = SettingsWindow(self)
            hide_from_taskbar(self.settings_window)
            self.settings_window.connect(
                "close-request", lambda *_: (setattr(self, "settings_window", None),
                                             False)[1])
        self.settings_window.present()

    def rebuild_card(self) -> None:
        """Re-create the card at a new size. Cheaper than making every widget
        listen for a scale change."""
        self.tokens = scaled(self.base_tokens, self.config["scale"])
        self._apply_scale_css()
        was_visible = bool(self.window and self.window.get_visible())
        if self.window:
            self.window.destroy()
            self.window = None
        self.window = HorizonWindow(self, self.tokens, self.config)
        if self.forecast:
            self.window.apply(self.forecast)
        if was_visible:
            self.window.present()
        if self.config["always_on_desktop"]:
            GLib.timeout_add(200, lambda: (self.window.set_pinned(True), False)[1])

    def effective_theme(self) -> str:
        """'system' resolves against whatever GNOME is currently doing."""
        choice = self.config["theme"]
        if choice in ("light", "dark"):
            return choice
        return "dark" if Adw.StyleManager.get_default().get_dark() else "light"

    def apply_theme(self) -> None:
        manager = Adw.StyleManager.get_default()
        manager.set_color_scheme({
            "light": Adw.ColorScheme.FORCE_LIGHT,
            "dark": Adw.ColorScheme.FORCE_DARK,
        }.get(self.config["theme"], Adw.ColorScheme.DEFAULT))
        self._apply_scale_css()
        if self.window:
            self.window.apply_appearance()

    def _apply_scale_css(self) -> None:
        t = self.tokens["type"]
        theme = self.effective_theme()
        palette = self.tokens["themes"][theme]
        opacity = self.config["opacity"]
        red, green, blue = (round(channel * 255)
                            for channel in hex_rgb(palette["cardBackground"]))
        card_bg = f"rgba({red}, {green}, {blue}, {opacity:.3f})"

        self.scale_provider.load_from_string(f"""
        .card {{
          border-radius: {self.tokens['card']['radius']}px;
          background: {card_bg};
          box-shadow: 0 {self.tokens['card']['shadowOffsetY']}px {self.tokens['card']['shadowBlur']}px {palette['shadow']};
        }}
        .city, .condition, .temp {{ color: {palette['ink']}; }}
        .date, .weekday, .backbtn {{ color: {palette['muted']}; }}
        .day, .weeklow, .weekhead {{ color: {palette['faint']}; }}
        .weekhigh, .statvalue {{ color: {palette['ink']}; }}
        .statlabel, .rainpct {{ color: {palette['faint']}; }}
        .units {{ background: {palette['track']}; }}
        .units button {{ color: {palette['muted']}; }}
        .units button:checked {{
          background: {palette['pill']};
          color: {palette['ink']};
          box-shadow: 0 1px 2px {palette['pillShadow']};
        }}
        .day:checked {{
          background: {palette['pill']};
          color: {palette['ink']};
          box-shadow: 0 1px 3px {palette['pillShadow']};
        }}
        .week {{ border-top: 1px solid {palette['rowLine']}; }}
        .weekrow {{ border-bottom: 1px solid {palette['rowLine']}; }}
        .backbtn:hover {{ background: {palette['track']}; }}

        .city {{ font-size: {t['citySize']}px; }}
        .date {{ font-size: {t['dateSize']}px; }}
        .temp {{ font-size: {t['tempSize']}px; }}
        .condition {{ font-size: {t['conditionSize']}px; }}
        .day, .weekday, .weekhigh, .weeklow {{ font-size: {t['daySize'] + 1}px; }}
        """)

    # -- settings applied live ---------------------------------------------

    def apply_appearance(self) -> None:
        self._apply_scale_css()
        if self.window:
            self.window.apply_appearance()

    def set_pinned(self, pinned: bool) -> None:
        self.config.set("always_on_desktop", pinned)
        if pinned:
            self.activate()
        if self.window:
            self.window.set_pinned(pinned)

    # -- data --------------------------------------------------------------

    def refresh(self) -> None:
        weather.fetch_async(
            lambda forecast: GLib.idle_add(self._on_forecast, forecast),
            lambda error: GLib.idle_add(self._on_error, error),
            city=self.config["city"],
            latitude=self.config["latitude"],
            longitude=self.config["longitude"],
            place=self.config["city"],
        )

    def refresh_display(self) -> None:
        if self.window and self.forecast:
            self.window.select_day(self.window.selected, animate=False)
            self.publish_to_tray()

    def _on_timer(self) -> bool:
        self.refresh()
        return GLib.SOURCE_CONTINUE

    def _on_forecast(self, forecast: weather.Forecast) -> bool:
        self.forecast = forecast
        if self.window:
            self.window.apply(forecast)
        self.publish_to_tray()
        self._refresh_aurora()
        return GLib.SOURCE_REMOVE

    def _refresh_aurora(self) -> None:
        latitude = self.config["latitude"]
        if latitude is None or not aurora_api.relevant(latitude):
            self.aurora = None
            if self.window:
                self.window.show_aurora(None)
            return

        def work():
            reading = aurora_api.fetch(latitude, self.config["longitude"] or 0.0)
            GLib.idle_add(self._on_aurora, reading)

        threading.Thread(target=work, daemon=True, name="horizon-aurora").start()

    def _on_aurora(self, reading) -> bool:
        self.aurora = reading
        if self.window and self.window.expanded:
            self.window.show_aurora(reading)
        return GLib.SOURCE_REMOVE

    def _on_error(self, error: Exception) -> bool:
        print(f"horizon: {error}", file=sys.stderr)
        if self.window:
            self.window.show_error(error)
        return GLib.SOURCE_REMOVE

    def do_shutdown(self):
        if self.window:
            self.window.remember_position()
        Adw.Application.do_shutdown(self)

    def publish_to_tray(self) -> None:
        if not (self.tray and self.forecast):
            return
        degrees = weather.to_display(self.forecast.current_c, self.config["units"])
        icon = self.tokens["conditions"][self.forecast.current_condition]["icon"]
        self.tray.set_temperature(f"{degrees}°", icon)


def main() -> int:
    app = HorizonApp()
    if app.config["use_system_location"] and geo.system_location_enabled():
        geo.locate_async(
            lambda lat, lon: _store_location(app, lat, lon),
            lambda error: print(f"horizon: {error}", file=sys.stderr) or False,
        )
    return app.run(sys.argv)


def _store_location(app: HorizonApp, latitude: float, longitude: float) -> bool:
    app.config["latitude"] = latitude
    app.config["longitude"] = longitude
    app.config["city"] = geo.reverse_geocode(latitude, longitude)
    app.config.save()
    app.refresh()
    return False


if __name__ == "__main__":
    raise SystemExit(main())
