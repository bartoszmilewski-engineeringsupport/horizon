#!/usr/bin/env python3
"""Entry point: python3 horizon.py [--city "Berlin"]"""
import sys

# The project lives in a Google Drive folder; .pyc churn would sync on every run.
sys.dont_write_bytecode = True

# Must happen before GTK opens a display: the X11 backend is the only one that
# can keep the card out of the dock. HORIZON_BACKEND=wayland overrides.
from horizon.x11 import prefer_x11

prefer_x11()

# Sets WM_CLASS, so the window matches horizon.desktop rather than "horizon.py".
from gi.repository import GLib  # noqa: E402

GLib.set_prgname("horizon")

from horizon.app import main

raise SystemExit(main())
