"""A minimal com.canonical.dbusmenu server.

GNOME's AppIndicator support drops a StatusNotifierItem that has no menu -
it registers, then removes it again a few seconds later. So the tray needs a
real menu even though left-click is handled by Activate. The Shell renders
these entries itself; we only answer for the layout and receive clicks.
"""

from __future__ import annotations

from gi.repository import Gio, GLib

MENU_PATH = "/MenuBar"
IFACE = "com.canonical.dbusmenu"

INTROSPECTION = """
<node>
  <interface name="com.canonical.dbusmenu">
    <property name="Version" type="u" access="read"/>
    <property name="TextDirection" type="s" access="read"/>
    <property name="Status" type="s" access="read"/>
    <property name="IconThemePath" type="as" access="read"/>
    <method name="GetLayout">
      <arg type="i" name="parentId" direction="in"/>
      <arg type="i" name="recursionDepth" direction="in"/>
      <arg type="as" name="propertyNames" direction="in"/>
      <arg type="u" name="revision" direction="out"/>
      <arg type="(ia{sv}av)" name="layout" direction="out"/>
    </method>
    <method name="GetGroupProperties">
      <arg type="ai" name="ids" direction="in"/>
      <arg type="as" name="propertyNames" direction="in"/>
      <arg type="a(ia{sv})" name="properties" direction="out"/>
    </method>
    <method name="GetProperty">
      <arg type="i" name="id" direction="in"/>
      <arg type="s" name="name" direction="in"/>
      <arg type="v" name="value" direction="out"/>
    </method>
    <method name="Event">
      <arg type="i" name="id" direction="in"/>
      <arg type="s" name="eventId" direction="in"/>
      <arg type="v" name="data" direction="in"/>
      <arg type="u" name="timestamp" direction="in"/>
    </method>
    <method name="EventGroup">
      <arg type="a(isvu)" name="events" direction="in"/>
      <arg type="ai" name="idErrors" direction="out"/>
    </method>
    <method name="AboutToShow">
      <arg type="i" name="id" direction="in"/>
      <arg type="b" name="needUpdate" direction="out"/>
    </method>
    <method name="AboutToShowGroup">
      <arg type="ai" name="ids" direction="in"/>
      <arg type="ai" name="updatesNeeded" direction="out"/>
      <arg type="ai" name="idErrors" direction="out"/>
    </method>
    <signal name="ItemsPropertiesUpdated">
      <arg type="a(ia{sv})" name="updatedProps"/>
      <arg type="a(ias)" name="removedProps"/>
    </signal>
    <signal name="LayoutUpdated">
      <arg type="u" name="revision"/>
      <arg type="i" name="parent"/>
    </signal>
    <signal name="ItemActivationRequested">
      <arg type="i" name="id"/>
      <arg type="u" name="timestamp"/>
    </signal>
  </interface>
</node>
"""


class DBusMenu:
    """items: list of (label, callback). A label of None is a separator."""

    def __init__(self, bus: Gio.DBusConnection, items: list):
        self.bus = bus
        self.revision = 1
        self.items = items
        node = Gio.DBusNodeInfo.new_for_xml(INTROSPECTION)
        self.registration_id = bus.register_object(
            MENU_PATH, node.interfaces[0], self._on_method, self._on_get, None
        )

    # -- layout ------------------------------------------------------------

    def _properties(self, index: int) -> dict:
        label, _callback = self.items[index]
        if label is None:
            return {"type": GLib.Variant("s", "separator"),
                    "visible": GLib.Variant("b", True)}
        return {
            "label": GLib.Variant("s", label),
            "enabled": GLib.Variant("b", True),
            "visible": GLib.Variant("b", True),
        }

    def _layout(self) -> GLib.Variant:
        # Each child goes in as the (ia{sv}av) struct itself - wrapping it in a
        # "v" variant first double-boxes it and the build fails.
        children = [
            GLib.Variant("(ia{sv}av)", (index + 1, self._properties(index), []))
            for index in range(len(self.items))
        ]
        # Build the whole thing in one call: handing a pre-built Variant to a
        # slot whose format is a struct makes PyGObject try to unpack it as a
        # tuple and fail. Only the 'av' children are Variants.
        return GLib.Variant(
            "(u(ia{sv}av))",
            (self.revision,
             (0, {"children-display": GLib.Variant("s", "submenu")}, children)),
        )

    def _on_get(self, _conn, _sender, _path, _iface, prop, _data=None):
        return {
            "Version": GLib.Variant("u", 3),
            "TextDirection": GLib.Variant("s", "ltr"),
            "Status": GLib.Variant("s", "normal"),
            "IconThemePath": GLib.Variant("as", []),
        }.get(prop)

    def _on_method(self, _conn, _sender, _path, _iface, method, params, invocation,
                   _data=None):
        if method == "GetLayout":
            invocation.return_value(self._layout())
        elif method == "GetGroupProperties":
            ids = params.unpack()[0]
            wanted = ids or list(range(1, len(self.items) + 1))
            result = [(i, self._properties(i - 1)) for i in wanted
                      if 1 <= i <= len(self.items)]
            invocation.return_value(GLib.Variant("(a(ia{sv}))", (result,)))
        elif method == "GetProperty":
            item_id, name = params.unpack()[:2]
            value = self._properties(item_id - 1).get(name, GLib.Variant("s", ""))
            invocation.return_value(GLib.Variant("(v)", (value,)))
        elif method == "Event":
            item_id, event_id = params.unpack()[:2]
            if event_id == "clicked" and 1 <= item_id <= len(self.items):
                callback = self.items[item_id - 1][1]
                if callback:
                    GLib.idle_add(lambda: (callback(), False)[1])
            invocation.return_value(None)
        elif method == "EventGroup":
            invocation.return_value(GLib.Variant("(ai)", ([],)))
        elif method == "AboutToShow":
            invocation.return_value(GLib.Variant("(b)", (False,)))
        elif method == "AboutToShowGroup":
            invocation.return_value(GLib.Variant("(aiai)", ([], [])))
        else:
            invocation.return_value(None)
