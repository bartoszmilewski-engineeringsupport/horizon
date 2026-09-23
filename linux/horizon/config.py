"""User settings, persisted to ~/.config/horizon/config.json."""

from __future__ import annotations

import json
import sys
from pathlib import Path

from gi.repository import GLib

CONFIG_PATH = Path(GLib.get_user_config_dir()) / "horizon" / "config.json"
AUTOSTART_PATH = Path(GLib.get_user_config_dir()) / "autostart" / "horizon.desktop"
ENTRY_POINT = Path(__file__).resolve().parent.parent / "horizon.py"

DEFAULTS = {
    "city": "Warsaw",
    "units": "C",
    "scale": 1.0,
    "use_system_location": False,
    "latitude": None,
    "longitude": None,
    "theme": "system",          # system | light | dark
    "opacity": 1.0,             # 0.45 - 1.0
    "blur": 26,                 # frosted-glass strength, 0 - 44
    "always_on_desktop": False,  # pinned below other windows, all workspaces
    "position": None,           # [x, y] where the user left the card
    "settings_position": None,  # and where they left the settings window
}


class Config(dict):
    def __init__(self):
        super().__init__(DEFAULTS)
        try:
            self.update(json.loads(CONFIG_PATH.read_text()))
        except (OSError, ValueError):
            pass

    def save(self) -> None:
        try:
            CONFIG_PATH.parent.mkdir(parents=True, exist_ok=True)
            CONFIG_PATH.write_text(json.dumps(self, indent=2))
        except OSError as error:
            print(f"horizon: could not save config: {error}", file=sys.stderr)

    def set(self, key: str, value) -> None:
        self[key] = value
        self.save()

    # -- autostart ---------------------------------------------------------
    # Not stored in config.json: the presence of the .desktop file *is* the
    # setting, so it stays true even if the config is wiped.

    @staticmethod
    def autostart_enabled() -> bool:
        return AUTOSTART_PATH.exists()

    @staticmethod
    def set_autostart(enabled: bool) -> None:
        if not enabled:
            AUTOSTART_PATH.unlink(missing_ok=True)
            return
        AUTOSTART_PATH.parent.mkdir(parents=True, exist_ok=True)
        AUTOSTART_PATH.write_text(
            "[Desktop Entry]\n"
            "Type=Application\n"
            "Name=Horizon\n"
            "Comment=Weather card in the system tray\n"
            f"Exec={sys.executable} {ENTRY_POINT} --tray\n"
            "Icon=horizon\n"
            "Terminal=false\n"
            "X-GNOME-Autostart-enabled=true\n"
            "NoDisplay=true\n"
        )


def scaled(tokens: dict, scale: float) -> dict:
    """Return a copy of the design tokens with every geometry value scaled.

    Colours and labels pass through untouched; only pixel measurements move,
    so the card keeps its proportions at any size.
    """
    if scale == 1.0:
        return tokens

    out = json.loads(json.dumps(tokens))
    for section in ("card", "layout", "type"):
        for key, value in out[section].items():
            if isinstance(value, (int, float)) and not isinstance(value, bool):
                if key.endswith("Weight"):
                    continue
                out[section][key] = round(value * scale)
    out["glass"]["blurSigma"] = round(tokens["glass"]["blurSigma"] * scale)
    return out
