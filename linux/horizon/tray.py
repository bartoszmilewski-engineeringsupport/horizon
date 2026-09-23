"""System tray icon, implemented as a StatusNotifierItem over D-Bus.

libayatana-appindicator would be less code, but it is GTK3-only (so it needs a
second process) and it always hands the Shell a menu, which makes left-click and
right-click do the same thing. Talking StatusNotifierItem directly lets us set
ItemIsMenu=false, so the Shell sends Activate on left click and ContextMenu on
right click - and lets us publish the temperature next to the icon via the
Ayatana label extension that Ubuntu's AppIndicator extension understands.
"""

from __future__ import annotations

import os

from gi.repository import Gio, GLib

from .dbusmenu import MENU_PATH, DBusMenu

WATCHER_NAME = "org.kde.StatusNotifierWatcher"
WATCHER_PATH = "/StatusNotifierWatcher"
ITEM_PATH = "/StatusNotifierItem"

INTROSPECTION = """
<node>
  <interface name="org.kde.StatusNotifierItem">
    <property name="Category" type="s" access="read"/>
    <property name="Id" type="s" access="read"/>
    <property name="Title" type="s" access="read"/>
    <property name="Status" type="s" access="read"/>
    <property name="IconName" type="s" access="read"/>
    <property name="AttentionIconName" type="s" access="read"/>
    <property name="OverlayIconName" type="s" access="read"/>
    <property name="ToolTip" type="(sa(iiay)ss)" access="read"/>
    <property name="ItemIsMenu" type="b" access="read"/>
    <property name="Menu" type="o" access="read"/>
    <property name="XAyatanaLabel" type="s" access="read"/>
    <property name="XAyatanaLabelGuide" type="s" access="read"/>
    <method name="Activate">
      <arg name="x" type="i" direction="in"/>
      <arg name="y" type="i" direction="in"/>
    </method>
    <method name="SecondaryActivate">
      <arg name="x" type="i" direction="in"/>
      <arg name="y" type="i" direction="in"/>
    </method>
    <method name="ContextMenu">
      <arg name="x" type="i" direction="in"/>
      <arg name="y" type="i" direction="in"/>
    </method>
    <method name="Scroll">
      <arg name="delta" type="i" direction="in"/>
      <arg name="orientation" type="s" direction="in"/>
    </method>
    <signal name="NewIcon"/>
    <signal name="NewStatus"><arg name="status" type="s"/></signal>
    <signal name="NewToolTip"/>
    <signal name="XAyatanaNewLabel">
      <arg name="label" type="s"/>
      <arg name="guide" type="s"/>
    </signal>
  </interface>
</node>
"""


class Tray:
    def __init__(self, on_activate, on_context_menu, menu_items=None):
        self.on_activate = on_activate
        self.on_context_menu = on_context_menu
        self.icon_name = "weather-few-clouds-symbolic"
        self.label = ""
        self.registered = False

        self.bus = Gio.bus_get_sync(Gio.BusType.SESSION, None)
        self.bus_name = f"org.kde.StatusNotifierItem-{os.getpid()}-1"

        # GNOME drops a tray item that exposes no menu, so this is not optional.
        self.menu = DBusMenu(self.bus, menu_items or [])
        node = Gio.DBusNodeInfo.new_for_xml(INTROSPECTION)
        self.interface = node.interfaces[0]

        # Both handles are kept on the instance: let them fall out of scope and
        # Python collects the closures, the bus name is never acquired, and the
        # icon silently never appears.
        self.registration_id = self.bus.register_object(
            ITEM_PATH, self.interface, self._on_method, self._on_get, None
        )
        self.owner_id = Gio.bus_own_name_on_connection(
            self.bus, self.bus_name, Gio.BusNameOwnerFlags.NONE,
            self._on_name_acquired, self._on_name_lost,
        )

    # -- registration ------------------------------------------------------

    def _on_name_acquired(self, _connection, _name) -> None:
        self._register_with_watcher()
        # The Shell's watcher can miss a registration sent the instant we take
        # the name; retry until it sticks.
        GLib.timeout_add_seconds(2, self._retry_registration)

    def _retry_registration(self) -> bool:
        if self.registered:
            return GLib.SOURCE_REMOVE
        self._register_with_watcher()
        return GLib.SOURCE_CONTINUE

    def _on_name_lost(self, _connection, name) -> None:
        print(f"horizon: lost tray bus name {name}")
        self.registered = False

    def _register_with_watcher(self) -> None:
        try:
            self.bus.call_sync(
                WATCHER_NAME, WATCHER_PATH, WATCHER_NAME,
                "RegisterStatusNotifierItem", GLib.Variant("(s)", (self.bus_name,)),
                None, Gio.DBusCallFlags.NONE, 3000, None,
            )
            self.registered = self._listed_by_watcher()
        except GLib.Error as error:
            print(f"horizon: no system tray available ({error.message})")

    def _listed_by_watcher(self) -> bool:
        """Registration can return cleanly and still not take, so confirm."""
        try:
            items = self.bus.call_sync(
                WATCHER_NAME, WATCHER_PATH, "org.freedesktop.DBus.Properties",
                "Get", GLib.Variant("(ss)", (WATCHER_NAME,
                                             "RegisteredStatusNotifierItems")),
                None, Gio.DBusCallFlags.NONE, 3000, None,
            ).unpack()[0]
            return any(self.bus_name in item for item in items)
        except GLib.Error:
            return False

    # -- state -------------------------------------------------------------

    def set_temperature(self, text: str, icon_name: str) -> None:
        """Show the current reading beside the icon in the top bar."""
        self.label = text
        changed_icon = icon_name != self.icon_name
        self.icon_name = icon_name
        self._emit("XAyatanaNewLabel", GLib.Variant("(ss)", (text, text)))
        if changed_icon:
            self._emit("NewIcon", None)

    def _emit(self, signal: str, params) -> None:
        try:
            self.bus.emit_signal(None, ITEM_PATH, "org.kde.StatusNotifierItem",
                                 signal, params)
        except GLib.Error:
            pass

    # -- D-Bus plumbing ----------------------------------------------------

    def _on_get(self, _conn, _sender, _path, _iface, prop, _data=None):
        values = {
            "Category": GLib.Variant("s", "ApplicationStatus"),
            "Id": GLib.Variant("s", "horizon"),
            "Title": GLib.Variant("s", "Horizon"),
            "Status": GLib.Variant("s", "Active"),
            "IconName": GLib.Variant("s", self.icon_name),
            "AttentionIconName": GLib.Variant("s", ""),
            "OverlayIconName": GLib.Variant("s", ""),
            "ToolTip": GLib.Variant("(sa(iiay)ss)",
                                    (self.icon_name, [], "Horizon", self.label)),
            # false => the Shell sends Activate on left click instead of
            # opening a menu, which is the whole point of hand-rolling this.
            "ItemIsMenu": GLib.Variant("b", False),
            "Menu": GLib.Variant("o", MENU_PATH),
            "XAyatanaLabel": GLib.Variant("s", self.label),
            "XAyatanaLabelGuide": GLib.Variant("s", "-99°"),
        }
        return values.get(prop)

    def _on_method(self, _conn, _sender, _path, _iface, method, params, invocation,
                   _data=None):
        if method == "Activate":
            self.on_activate()
        elif method in ("ContextMenu", "SecondaryActivate"):
            self.on_context_menu()
        invocation.return_value(None)
