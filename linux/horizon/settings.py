"""Settings window: where you are, how big the card is, whether it starts itself."""

from __future__ import annotations

import threading

from gi.repository import Adw, GLib, Gtk

from . import geo, weather
from . import x11

SCALES = [("Small", 0.8), ("Normal", 1.0), ("Large", 1.25), ("Extra large", 1.5),
          ("Huge", 2.0)]
THEMES = [("Follow system", "system"), ("Light", "light"), ("Dark", "dark")]


class SettingsWindow(Adw.PreferencesWindow):
    def __init__(self, app):
        super().__init__(title="Horizon Settings")
        self.app = app
        self.config = app.config
        self.set_default_size(420, 560)
        self.set_search_enabled(False)

        page = Adw.PreferencesPage()
        page.add(self._location_group())
        page.add(self._appearance_group())
        page.add(self._system_group())
        self.add(page)

        # The settings window remembers its place too, the same way the card
        # does - restored after mapping, since the window manager assigns a
        # position when the window first appears.
        self._position_timer = None
        self.connect("map", self._on_mapped)
        self.connect("close-request", self._on_close)

    def _on_mapped(self, *_args) -> None:
        saved = self.config["settings_position"]
        if saved and len(saved) == 2 and x11.placed(tuple(saved)):
            GLib.timeout_add(90, lambda: (x11.move_window(self, int(saved[0]),
                                                          int(saved[1])), False)[1])
        if self._position_timer is None:
            self._position_timer = GLib.timeout_add_seconds(3, self._poll_position)

    def _poll_position(self) -> bool:
        if not self.get_visible():
            self._position_timer = None
            return GLib.SOURCE_REMOVE
        self._remember_position()
        return GLib.SOURCE_CONTINUE

    def _remember_position(self) -> None:
        where = x11.get_position(self)
        if x11.placed(where) and list(where) != self.config["settings_position"]:
            self.config.set("settings_position", [where[0], where[1]])

    def _on_close(self, *_args) -> bool:
        self._remember_position()
        if self._position_timer is not None:
            GLib.source_remove(self._position_timer)
            self._position_timer = None
        return False

    # -- location ----------------------------------------------------------

    def _location_group(self) -> Adw.PreferencesGroup:
        group = Adw.PreferencesGroup(title="Location")

        self.auto_row = Adw.SwitchRow(title="Use system location")
        enabled = geo.system_location_enabled()
        self.auto_row.set_subtitle(
            "Asks GNOME's location service for your position"
            if enabled else
            "Turn on Settings → Privacy → Location Services to use this"
        )
        self.auto_row.set_sensitive(enabled)
        self.auto_row.set_active(bool(self.config["use_system_location"]) and enabled)
        self.auto_row.connect("notify::active", self._on_auto_location)
        group.add(self.auto_row)

        self.search_row = Adw.EntryRow(title="Search for a place")
        self.search_row.connect("changed", self._on_search_changed)
        group.add(self.search_row)

        self.results = Gtk.ListBox(css_classes=["boxed-list"], visible=False,
                                   selection_mode=Gtk.SelectionMode.NONE)
        self.results.set_margin_top(6)
        group.add(self.results)

        self.current_row = Adw.ActionRow(title="Showing", subtitle=self.config["city"])
        group.add(self.current_row)
        return group

    def _on_search_changed(self, entry: Adw.EntryRow) -> None:
        text = entry.get_text().strip()
        if hasattr(self, "_search_timer") and self._search_timer:
            GLib.source_remove(self._search_timer)
            self._search_timer = None
        if len(text) < 2:
            self.results.set_visible(False)
            return
        # debounce: one request per pause in typing, not per keystroke
        self._search_timer = GLib.timeout_add(350, self._run_search, text)

    def _run_search(self, text: str) -> bool:
        self._search_timer = None

        def work():
            try:
                found = weather.search_places(text)
            except Exception:
                found = []
            GLib.idle_add(self._show_results, found)

        threading.Thread(target=work, daemon=True, name="horizon-search").start()
        return GLib.SOURCE_REMOVE

    def _show_results(self, places: list[dict]) -> bool:
        while child := self.results.get_first_child():
            self.results.remove(child)
        for place in places[:6]:
            row = Adw.ActionRow(title=place["name"], subtitle=place["detail"],
                                activatable=True)
            row.connect("activated", self._on_place_chosen, place)
            self.results.append(row)
        self.results.set_visible(bool(places))
        return GLib.SOURCE_REMOVE

    def _on_place_chosen(self, _row, place: dict) -> None:
        self.config["city"] = place["name"]
        self.config["latitude"] = place["latitude"]
        self.config["longitude"] = place["longitude"]
        self.config["use_system_location"] = False
        self.config.save()
        self.auto_row.set_active(False)
        self.current_row.set_subtitle(place["name"])
        self.results.set_visible(False)
        self.search_row.set_text("")
        self.app.refresh()

    def _on_auto_location(self, row, _param) -> None:
        active = row.get_active()
        self.config.set("use_system_location", active)
        if not active:
            return
        row.set_subtitle("Locating…")

        def done(latitude, longitude):
            name = geo.reverse_geocode(latitude, longitude)
            self.config["latitude"] = latitude
            self.config["longitude"] = longitude
            self.config["city"] = name
            self.config.save()
            row.set_subtitle(f"Located: {name}")
            self.current_row.set_subtitle(name)
            self.app.refresh()
            return False

        def failed(error):
            row.set_subtitle(f"Could not locate: {error}")
            row.set_active(False)
            return False

        geo.locate_async(done, failed)

    # -- appearance --------------------------------------------------------

    def _slider_row(self, title: str, subtitle: str, lower: float, upper: float,
                    value: float, step: float, on_change, suffix: str = "") -> Adw.ActionRow:
        row = Adw.ActionRow(title=title, subtitle=subtitle)
        scale = Gtk.Scale.new_with_range(Gtk.Orientation.HORIZONTAL, lower, upper, step)
        scale.set_value(value)
        scale.set_size_request(190, -1)
        scale.set_valign(Gtk.Align.CENTER)
        scale.set_draw_value(False)
        readout = Gtk.Label(label=f"{round(value)}{suffix}", css_classes=["dim-label"],
                            width_chars=4)

        def changed(widget):
            current = widget.get_value()
            readout.set_label(f"{round(current)}{suffix}")
            on_change(current)

        scale.connect("value-changed", changed)
        row.add_suffix(scale)
        row.add_suffix(readout)
        return row

    def _appearance_group(self) -> Adw.PreferencesGroup:
        group = Adw.PreferencesGroup(
            title="Appearance",
            description="Resizing rebuilds the card at the new size",
        )

        theme = Adw.ComboRow(title="Theme")
        theme.set_model(Gtk.StringList.new([name for name, _ in THEMES]))
        theme.set_selected(next(i for i, (_, key) in enumerate(THEMES)
                                if key == self.config["theme"]))
        theme.connect("notify::selected", self._on_theme)
        group.add(theme)

        group.add(self._slider_row(
            "Opacity", "How solid the card looks on the desktop",
            45, 100, round(self.config["opacity"] * 100), 1,
            self._on_opacity, "%"))
        group.add(self._slider_row(
            "Blur", "Frosted-glass strength behind the temperature",
            0, self.app.tokens["appearance"]["blurMax"], self.config["blur"], 1,
            self._on_blur))

        row = Adw.ComboRow(title="Card size")
        row.set_model(Gtk.StringList.new([name for name, _ in SCALES]))
        current = self.config["scale"]
        row.set_selected(min(range(len(SCALES)),
                             key=lambda i: abs(SCALES[i][1] - current)))
        row.connect("notify::selected", self._on_scale)
        group.add(row)

        units = Adw.ComboRow(title="Units")
        units.set_model(Gtk.StringList.new(["Celsius", "Fahrenheit"]))
        units.set_selected(0 if self.config["units"] == "C" else 1)
        units.connect("notify::selected", self._on_units)
        group.add(units)
        return group

    def _on_scale(self, row, _param) -> None:
        self.config.set("scale", SCALES[row.get_selected()][1])
        self.app.rebuild_card()

    def _on_theme(self, row, _param) -> None:
        self.config.set("theme", THEMES[row.get_selected()][1])
        self.app.apply_theme()

    def _on_opacity(self, value: float) -> None:
        self.config.set("opacity", round(value / 100, 3))
        self.app.apply_appearance()

    def _on_blur(self, value: float) -> None:
        self.config.set("blur", round(value))
        self.app.apply_appearance()

    def _on_units(self, row, _param) -> None:
        self.config.set("units", "C" if row.get_selected() == 0 else "F")
        self.app.refresh_display()

    # -- system ------------------------------------------------------------

    def _system_group(self) -> Adw.PreferencesGroup:
        group = Adw.PreferencesGroup(title="System")
        row = Adw.SwitchRow(
            title="Start with the system",
            subtitle="Launches into the tray when you log in",
        )
        row.set_active(self.config.autostart_enabled())
        row.connect("notify::active",
                    lambda r, _p: self.config.set_autostart(r.get_active()))
        group.add(row)

        pinned = Adw.SwitchRow(
            title="Always on the desktop",
            subtitle="Card sits below other windows on every workspace, "
                     "instead of living only in the tray",
        )
        pinned.set_active(bool(self.config["always_on_desktop"]))
        pinned.connect("notify::active",
                       lambda r, _p: self.app.set_pinned(r.get_active()))
        group.add(pinned)
        return group
