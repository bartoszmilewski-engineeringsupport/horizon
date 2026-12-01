# Horizon

A weather card for the desktop: a sky that turns with the real sun and a
seven-day forecast one click away. Rebuild of the macOS original, which was
lost with the returned Mac — this time for **Linux and Windows**.

> This repository also carries the GitHub Pages site that served support and the
> privacy policy for the original **macOS** app: `_config.yml`, `index.md` and
> `privacy.md`. That app no longer exists and its source was lost; the pages are
> kept because the privacy policy URL was published. The old support README is
> preserved at `docs/site/mac-support-README.md` — `index.md` links to its
> `#support` anchor, which now lives there rather than in this file.

Design reference: <https://www.inspora.design/posts/4-3> (Weather Widget, @raul_dronca).
The reference is a 20-second video; stills of every state are in `docs/reference/`.

```
horizon/
  shared/     design-tokens.json  — palette + geometry, read by BOTH ports
              SPEC.md             — the cross-platform contract
  linux/      GTK4 + libadwaita (Python/PyGObject) — working, and behind
  windows/    WPF on .NET 8 — working, with the system dashboard, an accent
              that follows the desktop, 61 tests and an installer.
              See windows/README.md
  macos/      SwiftUI, for the Mac App Store — rebuilt after the lost 1.0 was
              rejected. See macos/README.md and macos/APP-REVIEW.md
  docs/       previews, decisions, reference stills
  PARITY.md   what Linux needs so the two ports stay one product — read this
              first if you are picking the Linux app back up
```

## Running the Linux card

```bash
cd linux
python3 horizon.py              # card + tray icon
python3 horizon.py --tray       # start in the tray, no window until you click
python3 horizon.py --city Oslo  # one-off; the place is remembered afterwards
```

**Tray**: left click shows or hides the card, right click opens the menu
(Show/hide, 7-day forecast, Refresh, Settings…, Quit). The current temperature
sits beside the icon.

**Card**: click the sky for the 7-day forecast. Drag it by its face. Closing it
only hides it — Quit from the tray to exit.

**Settings** (right click → Settings…): search for a place or use the system's
location service, choose the card size, units, and whether Horizon starts with
the system. The Windows port's settings window has since grown an accent
picker, an About panel and a saved-places list; `PARITY.md` §4 and §5b.1 say
what that means here.

No build step, no virtualenv, no dependencies beyond what Ubuntu ships
(`python3-gi`, GTK 4, libadwaita). Weather comes from **Open-Meteo** — no API key, no account. WeatherKit was
Apple-only and could not follow the app off macOS.

## Running the Windows card

Needs the .NET 8 SDK (`winget install Microsoft.DotNet.SDK.8`).

```powershell
dotnet build windows\Horizon\Horizon.csproj
& "$env:LOCALAPPDATA\Horizon\build\bin\Horizon\Debug\net8.0-windows10.0.19041.0\Horizon.exe"
```

Or install it: `windows/installer/build.ps1` builds a setup that asks whether
to add the Start menu and Desktop shortcuts.

Same flags as the Linux card (`--tray`, `--city Oslo`), same tray behaviour, same
card. Two differences Windows forces: the tray has no text label, so the current
temperature is drawn into the icon and the tooltip carries the place and
condition; and settings live in `%APPDATA%\Horizon\config.json`, in the same
JSON shape. Details and the piece-by-piece translation are in
[windows/README.md](windows/README.md).

## Previewing the design without running it

```bash
cd linux && python3 tools/render_preview.py ../docs/previews
```

Renders every weather state straight to PNG through a `GskCairoRenderer`, with
no compositor involved. The Windows port has the same tool built in:

```powershell
Horizon.exe --render-previews docs\previews\windows
```

Same tokens in, same picture out — that is how the two are checked for drift.

## Installing it on a fresh machine

Everything the app needs ships with Ubuntu 26.04 (`python3-gi`, GTK 4, libadwaita,
`xprop`). No build step, no virtualenv, no pip install.

```bash
cd linux
python3 horizon.py                                  # run it
mkdir -p ~/.local/share/icons/hicolor/scalable/apps ~/.local/share/applications
cp data/icons/horizon.svg ~/.local/share/icons/hicolor/scalable/apps/
sed "s|Exec=.*|Exec=$(which python3) $PWD/horizon.py|" data/horizon.desktop \
  > ~/.local/share/applications/horizon.desktop      # so app search finds it
```

Turn on **Start with the system** in Settings to write
`~/.config/autostart/horizon.desktop` (it launches with `--tray`).

### Where state lives
| Path | What |
|---|---|
| `~/.config/horizon/config.json` | city, units, theme, opacity, blur, scale, window positions |
| `~/.config/autostart/horizon.desktop` | the autostart toggle — its presence *is* the setting |
| `~/.local/share/icons/hicolor/scalable/apps/horizon.svg` | launcher icon (copy of `linux/data/icons/`) |

### Environment
| Variable | Effect |
|---|---|
| `HORIZON_BACKEND=wayland` | force the Wayland backend — costs you the tray-only behaviour and position memory, both of which need X11 |

Nothing else is installed system-wide, and nothing is written outside the three paths above.
