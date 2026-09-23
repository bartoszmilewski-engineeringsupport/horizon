"""Where the user is.

Two routes: the desktop portal (works unsandboxed, prompts once) and GeoClue2
directly. Both are optional - the card falls back to the configured city.
"""

from __future__ import annotations

import json
import threading
import urllib.parse
import urllib.request

from gi.repository import Gio, GLib

REVERSE_URL = "https://nominatim.openstreetmap.org/reverse"
LOCATION_SETTING = "org.gnome.system.location"


def system_location_enabled() -> bool:
    """Whether the user has Location Services switched on in GNOME Settings."""
    try:
        source = Gio.SettingsSchemaSource.get_default()
        if source is None or source.lookup(LOCATION_SETTING, True) is None:
            return False
        return Gio.Settings.new(LOCATION_SETTING).get_boolean("enabled")
    except Exception:
        return False


def reverse_geocode(latitude: float, longitude: float) -> str:
    """Coordinates -> a place name. Open-Meteo's geocoder is forward-only."""
    query = urllib.parse.urlencode(
        {"lat": latitude, "lon": longitude, "format": "json", "zoom": 10}
    )
    request = urllib.request.Request(
        f"{REVERSE_URL}?{query}",
        headers={"User-Agent": "Horizon/0.1 (hobby weather widget)"},
    )
    try:
        with urllib.request.urlopen(request, timeout=10) as response:
            address = json.load(response).get("address", {})
        for key in ("city", "town", "village", "municipality", "county", "state"):
            if address.get(key):
                return address[key]
    except Exception:
        pass
    return "Current location"


def _geoclue(on_done, on_error) -> None:
    bus = Gio.bus_get_sync(Gio.BusType.SYSTEM, None)
    manager = Gio.DBusProxy.new_sync(
        bus, Gio.DBusProxyFlags.NONE, None, "org.freedesktop.GeoClue2",
        "/org/freedesktop/GeoClue2/Manager", "org.freedesktop.GeoClue2.Manager", None,
    )
    client_path = manager.call_sync(
        "GetClient", None, Gio.DBusCallFlags.NONE, 5000, None
    ).unpack()[0]
    client = Gio.DBusProxy.new_sync(
        bus, Gio.DBusProxyFlags.NONE, None, "org.freedesktop.GeoClue2",
        client_path, "org.freedesktop.GeoClue2.Client", None,
    )
    client.set_cached_property("DesktopId", GLib.Variant("s", "horizon"))
    client.call_sync(
        "org.freedesktop.DBus.Properties.Set",
        GLib.Variant("(ssv)", ("org.freedesktop.GeoClue2.Client", "DesktopId",
                               GLib.Variant("s", "horizon"))),
        Gio.DBusCallFlags.NONE, 5000, None,
    )
    client.call_sync(
        "org.freedesktop.DBus.Properties.Set",
        GLib.Variant("(ssv)", ("org.freedesktop.GeoClue2.Client",
                               "RequestedAccuracyLevel", GLib.Variant("u", 4))),
        Gio.DBusCallFlags.NONE, 5000, None,
    )

    def on_signal(_proxy, _sender, signal, params):
        if signal != "LocationUpdated":
            return
        location = Gio.DBusProxy.new_sync(
            bus, Gio.DBusProxyFlags.NONE, None, "org.freedesktop.GeoClue2",
            params.unpack()[1], "org.freedesktop.GeoClue2.Location", None,
        )
        latitude = location.get_cached_property("Latitude").unpack()
        longitude = location.get_cached_property("Longitude").unpack()
        on_done(latitude, longitude)

    client.connect("g-signal", on_signal)
    client.call_sync("Start", None, Gio.DBusCallFlags.NONE, 5000, None)
    GLib.timeout_add_seconds(20, lambda: on_error(TimeoutError("no fix")) or False)


def locate_async(on_done, on_error) -> None:
    """Resolve the current position. Callbacks land on the main loop."""
    if not system_location_enabled():
        on_error(PermissionError("Location Services are off in GNOME Settings"))
        return

    def work():
        try:
            _geoclue(
                lambda lat, lon: GLib.idle_add(on_done, lat, lon),
                lambda error: GLib.idle_add(on_error, error),
            )
        except Exception as error:
            GLib.idle_add(on_error, error)

    threading.Thread(target=work, daemon=True, name="horizon-locate").start()
