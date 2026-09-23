"""Keep Horizon's windows out of the dock.

Wayland has no skip-taskbar: every xdg_toplevel is listed, full stop. X11 does,
and Mutter honours it for XWayland clients - so the card runs on the X11 backend
and marks itself both SKIP_TASKBAR/SKIP_PAGER and a utility window. Mutter
treats either as "not an app window", so the dock and the app switcher ignore it
and only the tray icon remains.

The properties must be set while the window is realized but not yet mapped:
Mutter reads the initial state when the window maps.
"""

from __future__ import annotations

import os
import shutil
import subprocess

# Deliberately no `from gi.repository import Gtk` here: PyGObject's Gtk override
# initialises GDK on import, which opens the display before prefer_x11() can set
# GDK_BACKEND - and then we silently stay on Wayland.

BACKEND_ENV = "GDK_BACKEND"


def prefer_x11() -> None:
    """Called before GTK opens a display. XWayland gives us the one thing the
    Wayland backend cannot do."""
    if os.environ.get("HORIZON_BACKEND"):
        os.environ[BACKEND_ENV] = os.environ["HORIZON_BACKEND"]
        return
    if os.environ.get("DISPLAY"):
        os.environ[BACKEND_ENV] = "x11"


def on_x11() -> bool:
    try:
        import gi
        gi.require_version("GdkX11", "4.0")
        from gi.repository import GdkX11  # noqa: F401
        return True
    except (ImportError, ValueError):
        return False


def _xid(window) -> int | None:
    try:
        import gi
        gi.require_version("GdkX11", "4.0")
        from gi.repository import GdkX11
        surface = window.get_surface()
        if isinstance(surface, GdkX11.X11Surface):
            return surface.get_xid()
    except (ImportError, ValueError, AttributeError):
        pass
    return None


def hide_from_taskbar(window) -> bool:
    """Realize the window, tag it, and report whether it took."""
    if not shutil.which("xprop"):
        return False
    window.realize()
    xid = _xid(window)
    if xid is None:
        return False

    for args in (
        ["-f", "_NET_WM_WINDOW_TYPE", "32a", "-set", "_NET_WM_WINDOW_TYPE",
         "_NET_WM_WINDOW_TYPE_UTILITY"],
        ["-f", "_NET_WM_STATE", "32a", "-set", "_NET_WM_STATE",
         "_NET_WM_STATE_SKIP_TASKBAR,_NET_WM_STATE_SKIP_PAGER"],
    ):
        try:
            subprocess.run(["xprop", "-id", str(xid), *args],
                           check=False, capture_output=True, timeout=5)
        except (OSError, subprocess.SubprocessError):
            return False
    return True


# --- ctypes X11 -------------------------------------------------------------
# GTK4 removed window positioning entirely, and Wayland will never offer it.
# Under XWayland the X protocol still does exactly what we need, so we talk to
# libX11 directly: read where the user dragged the card, put it back at login,
# and flip window states on a window that is already mapped.

import ctypes  # noqa: E402
import ctypes.util  # noqa: E402

_xlib = None


def _lib():
    global _xlib
    if _xlib is None:
        path = ctypes.util.find_library("X11")
        _xlib = ctypes.CDLL(path) if path else False
        if _xlib:
            _xlib.XOpenDisplay.restype = ctypes.c_void_p
            _xlib.XInternAtom.restype = ctypes.c_ulong
            _xlib.XInternAtom.argtypes = [ctypes.c_void_p, ctypes.c_char_p,
                                          ctypes.c_int]
    return _xlib or None


class _XDisplay:
    """Short-lived connection; the card moves rarely enough not to keep one."""

    def __enter__(self):
        lib = _lib()
        if lib is None:
            return None
        self.lib = lib
        self.display = lib.XOpenDisplay(None)
        return self if self.display else None

    def __exit__(self, *_exc):
        if getattr(self, "display", None):
            self.lib.XCloseDisplay(ctypes.c_void_p(self.display))

    def atom(self, name: str) -> int:
        return self.lib.XInternAtom(ctypes.c_void_p(self.display),
                                    name.encode(), False)


def get_position(window) -> tuple[int, int] | None:
    """Absolute position of the window on screen, or None if unavailable."""
    xid = _xid(window)
    if xid is None:
        return None
    with _XDisplay() as x:
        if x is None:
            return None
        root = ctypes.c_ulong()
        child = ctypes.c_ulong()
        gx, gy = ctypes.c_int(), ctypes.c_int()
        width, height = ctypes.c_uint(), ctypes.c_uint()
        border, depth = ctypes.c_uint(), ctypes.c_uint()
        if not x.lib.XGetGeometry(ctypes.c_void_p(x.display), ctypes.c_ulong(xid),
                                  ctypes.byref(root), ctypes.byref(gx),
                                  ctypes.byref(gy), ctypes.byref(width),
                                  ctypes.byref(height), ctypes.byref(border),
                                  ctypes.byref(depth)):
            return None
        abs_x, abs_y = ctypes.c_int(), ctypes.c_int()
        x.lib.XTranslateCoordinates(ctypes.c_void_p(x.display),
                                    ctypes.c_ulong(xid), root, 0, 0,
                                    ctypes.byref(abs_x), ctypes.byref(abs_y),
                                    ctypes.byref(child))
        return abs_x.value, abs_y.value


def placed(where) -> bool:
    """Whether a position is worth storing.

    A window the compositor has not positioned yet reports (0, 0). Storing that
    and restoring it later would slam the window into the top-left corner, so
    treat the origin as "not placed" - at the cost of not remembering a window
    a user deliberately put in the very corner.
    """
    return bool(where) and where != (0, 0)


def move_window(window, x_pos: int, y_pos: int) -> bool:
    xid = _xid(window)
    if xid is None:
        return False
    with _XDisplay() as x:
        if x is None:
            return False
        x.lib.XMoveWindow(ctypes.c_void_p(x.display), ctypes.c_ulong(xid),
                          ctypes.c_int(x_pos), ctypes.c_int(y_pos))
        x.lib.XFlush(ctypes.c_void_p(x.display))
        return True


class _XClientMessageEvent(ctypes.Structure):
    _fields_ = [
        ("type", ctypes.c_int),
        ("serial", ctypes.c_ulong),
        ("send_event", ctypes.c_int),
        ("display", ctypes.c_void_p),
        ("window", ctypes.c_ulong),
        ("message_type", ctypes.c_ulong),
        ("format", ctypes.c_int),
        ("data", ctypes.c_long * 5),
    ]


def set_wm_state(window, add: bool, *states: str) -> bool:
    """Add or remove _NET_WM_STATE_* on a window that may already be mapped.

    A mapped window's state cannot be changed by writing the property - the
    window manager owns it then - so this sends the ClientMessage the EWMH
    spec defines.
    """
    xid = _xid(window)
    if xid is None or not states:
        return False
    with _XDisplay() as x:
        if x is None:
            return False
        event = _XClientMessageEvent()
        event.type = 33                      # ClientMessage
        event.send_event = True
        event.display = x.display
        event.window = xid
        event.message_type = x.atom("_NET_WM_STATE")
        event.format = 32
        event.data[0] = 1 if add else 0      # _NET_WM_STATE_ADD / _REMOVE
        event.data[1] = x.atom(states[0])
        event.data[2] = x.atom(states[1]) if len(states) > 1 else 0
        event.data[3] = 1                    # source: application
        event.data[4] = 0

        root = x.lib.XDefaultRootWindow(ctypes.c_void_p(x.display))
        # SubstructureRedirectMask | SubstructureNotifyMask
        x.lib.XSendEvent(ctypes.c_void_p(x.display), ctypes.c_ulong(root), False,
                         ctypes.c_long((1 << 20) | (1 << 19)),
                         ctypes.byref(event))
        x.lib.XFlush(ctypes.c_void_p(x.display))
        return True


def pin_to_desktop(window, pinned: bool) -> bool:
    """Keep the card on the desktop: below every other window, on every
    workspace. Turning it off returns the card to a normal floating window."""
    ok = set_wm_state(window, pinned, "_NET_WM_STATE_BELOW")
    set_wm_state(window, pinned, "_NET_WM_STATE_STICKY")
    return ok
