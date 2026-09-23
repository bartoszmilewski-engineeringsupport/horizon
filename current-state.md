# Horizon — current state (2026-09-23, after the UI round)

## Working on Linux
**The card**
- All seven weather states, matching the reference design. Frameless,
  transparent, no shadow, rounded on all four corners, dragged by its face.
- **Expands on click**: the sky is a button — the card grows downward and the
  detail panel slides in (`Gtk.Revealer`, 420 ms). Click again to collapse.
  The panel carries:
  - **Right now**: feels-like, wind (speed + compass arrow), humidity, rain chance
  - **Next 24 hours**: a chart — rain-chance columns behind a temperature curve
    coloured by the same absolute scale as the day rows, warmest/coldest
    labelled where they occur, "Now" plus 6-hourly marks along the bottom
  - **Aurora** (NOAA SWPC): local OVATION probability + planetary Kp, with a
    verdict (Unlikely → Strong) and a strength bar. Hidden entirely below 45°
    latitude, and never allowed to fail a weather refresh
  - **Next 7 days**: day, animated icon, rain chance, low, a temperature
    **range bar**, high. Every bar is drawn against the same week-wide span and
    coloured by absolute temperature, so the week compares at a glance.
  - **Daylight**: sunrise, sunset and total daylight for the selected day
- **The disc is a porthole onto live weather** (`scene.py`). It is no longer a
  plain gradient: clouds are staged inside it with lit tops and shaded bellies,
  rain and snow fall within it, lightning washes it, fog bands slide across it.
  Everything is clipped to the circle, so the sky never bleeds onto the card.
  The condition comes from the current reading, so Glasgow in the rain shows
  rain clouds.
- **Animated weather glyphs**, drawn in Cairo rather than taken from the icon
  theme: the sun turns and breathes, clouds drift at two speeds, rain and snow
  fall, lightning double-flashes every 3 s, fog slides.
- **Rain on the glass** (`rain.py`), as a full-card overlay so it keeps running
  over the 7-day list when the card expands. Drops cling where they land, get
  fed by later hits, and break loose once they pass surface tension - then run
  down leaving a wet track (stroked, two passes) and shedding residue. No
  specular highlight anywhere: that is what made them look like bubbles.
  The track is drawn darker on a light card and lighter on a dark one, because
  "clearer" is invisible against near-white.
- **Both windows remember where you put them** — the card and the settings
  window. A position of (0, 0) is treated as "the compositor has not placed it
  yet" and never stored, otherwise the window would be slammed into the corner
  on the next open.
- **Soft shadow** under the card, per theme, so it does not read as flat
  against the wallpaper.
- **Remembers where you put it.** GTK4 has no window positioning and Wayland
  never will, so position is read and restored through X11 (XTranslateCoordinates /
  XMoveWindow), polled every 3 s and saved on hide and on quit.

**Tray** — left click shows/hides, right click opens the menu (Show/hide, 7-day,
Refresh, Settings…, Quit), current temperature beside the icon.

**Settings**
- Place search (Open-Meteo geocoder, debounced) and "Use system location" via GeoClue2
- **Theme**: Follow system / Light / Dark — dark repaints the whole palette and
  sinks the dome back toward the card colour so it reads as night
- **Opacity slider** (45–100%) and **Blur slider** (0–44) — both live
- Card size (Small → Huge), units
- **Start with the system**, and **Always on the desktop** (pins the card BELOW
  every window on every workspace — verified: `_NET_WM_STATE_BELOW`,
  `_NET_WM_STATE_STICKY`, `_NET_WM_DESKTOP = 0xFFFFFFFF`)

**No dock entry.** The card runs on the X11 backend under XWayland and marks
itself `_NET_WM_WINDOW_TYPE_UTILITY` + `SKIP_TASKBAR` + `SKIP_PAGER`, so only
the tray icon remains. `HORIZON_BACKEND=wayland` forces the Wayland backend back
(and with it, a dock entry).

## Working on Windows
WPF on .NET 8, built from the same `shared/design-tokens.json`. A translation of
the GTK4 card rather than a redesign, and everything below is verified running
against the live Open-Meteo and NOAA feeds:

- **The card**: all seven states, frameless and transparent, rounded, dragged by
  its face, soft per-theme shadow, remembered position, no taskbar entry.
- **The sky**: the same four-layer construction as the GTK version — wash, sharp
  scene above the glass line, the scene a second time under a blur clipped to
  the band, then the glass fill and its 1px seam. Clouds, rain, snow, fog bands
  and lightning are staged inside the disc and clipped to it. The sky spans the
  **whole card**, so the day strip and the week panel sit on the same piece of
  glass as the readout, and the fill fades in over the top of the band instead
  of stepping.
- **One Glass slider** drives both the blur and the milkiness: they are the same
  material seen from two angles, and two controls only ever disagreed.
- **Animated glyphs** drawn in `DrawingContext` from the geometry of `icons.py`.
- **Expands on click** to the detail panel: right now, the 24-hour chart, the
  7 days with range bars, daylight, and the aurora row.
- **Tray**: left click shows/hides, right click opens the menu. Windows has no
  label beside a tray icon, so the temperature is drawn into the icon itself.
- **Several places**, saved and switched from the tray submenu or Settings; the
  active one is mirrored into the config keys both ports share.
- **Settings**: place search and the saved list, system location, theme,
  **accent**, card size, units, opacity, glass, always-on-desktop, start with
  the system, and Start menu / Desktop shortcuts. Its controls are drawn, not
  templated: a filled switch with no outline, a rounded segmented control, a
  drawn slider — the same family of shapes as the card, which is why the
  °F/°C toggle on the card is now that shape too.
- **An installer** (`windows/installer/`, Inno Setup) that asks on its own page
  whether to add the Start menu and Desktop shortcuts, and whether to start
  with Windows. Self-contained, so it needs no .NET runtime on the machine.
- **An app icon** generated from the shared tokens by `windows/tools/make_icon.py`.
- **Previews**: `Horizon.exe --render-previews <dir>` writes a PNG per state to
  `docs/previews/windows/`, the counterpart of `linux/tools/render_preview.py`.

## System stats on Windows
The card is a dashboard that opens in two directions, with a gesture each:

- **Down** - click the face, and the seven-day forecast slides out underneath,
  as before.
- **Right** - the tab on the outer edge, or System stats in the tray menu, and
  the machine slides out beside the sky: processor with a core grid and a
  90-second graph, memory, graphics, network up and down, storage per drive,
  temperatures and fans where available, uptime and battery. The week opens
  with it, so the dashboard is a full weather reading beside a full machine
  reading rather than a wall of numbers next to a collapsed card; closing the
  dashboard puts the week back the way it was found.

**One tray icon**, not four. The temperature is the headline, with processor
load as a strip along its foot when the sampler is running, and the place,
condition, CPU and memory in the tooltip.

**The stats column is a stack of cards**, one per section — processor, memory,
graphics, network, storage, temperatures — each with a header row carrying the
device name or the totals, and its history graph inside it rather than floating
beside it. The stack is vertically centred, so the leftover height beside the
open week reads as a margin rather than as an unfinished column.

**Cores are a grid**, not a stack of bars: one rounded cell per core, filling
from the bottom and coloured on the gauge scale. A barcode of thin full-width
bars said nothing at a glance; the shape of the block says whether the machine
is idling, busy on one thread, or pinned.

**Settings** is frameless and rounded like the card, laid out in two columns so
it fits a screen without scrolling. It carries an About panel with the
version, build date, author, attributions and a GitHub Sponsors link. Its
switches and sliders follow Windows rather than the card: WinUI geometry, and
the accent colour from Personalisation. Places are rows you pick or drop; the active one is
highlighted.

**The accent is the system's by default**, and a row of chips in Settings
changes it: Windows' own accent, six presets, or the system colour picker. It
drives the switches, the slider fills, the selected day on the card and the
selected cell of a segmented control - the controls, in other words. The sky,
the temperature bars and the load colours are left alone, because those colours
carry a reading. On the card it tints rather than fills.

**Sensors**: temperatures, fan speeds and package power need the
LibreHardwareMonitor kernel driver and administrator rights. Settings has a
toggle that restarts Horizon elevated and converts autostart from a `Run` value
into a logon task with highest privileges, so Windows does not ask for consent
every morning. Without it the card shows everything else and says plainly what
is missing. `Horizon.exe --stats` prints one sample and exits.

**Rain on the glass** is ported: clinging beads that grow as new drops land on
them, break loose past surface tension, run down leaving a wet track, and sweep
up whatever is in their path. Over the whole card, so it keeps running across
the forecast and the dashboard.

## Behaviour when things go wrong (Windows)
- Refreshes on resume, on unlock and when the network returns, not only every
  fifteen minutes. A failed fetch retries at 20 s, 40 s, 80 s, 160 s, then every
  five minutes.
- A failure says "No connection" or "No such place" and keeps the last good
  reading on screen. The exception goes to `%APPDATA%\Horizon\horizon.log`.
- A remembered window position is checked against the screens that exist; a card
  left on a monitor that is now unplugged starts in the corner instead of off
  the edge of the world.
- On battery: half the frame rate, and the sampler drops to one reading every
  two and a half seconds.
- First run asks Windows where it is rather than opening on Warsaw.
- Config writes go through a temp file and a move, and an unreadable config is
  renamed to `config.broken.json` rather than replaced.
- Turning the sensors off needs no administrator rights and no restart: the
  motherboard group leaves the running sampler and the readings stop. Only
  turning them **on** costs an elevated restart, because only the driver does.
- The card takes focus and works from the keyboard; the drawn controls carry
  automation names.
- **61 tests** in `windows/Horizon.Tests` over the WMO table, the consensus rule,
  the median, units, colour parsing, the accent resolver, the tokens loader and
  the config.

## Not done yet

**Windows**
- The installer is **unsigned**, so SmartScreen warns on first run. This is the
  highest-value thing to fix before asking anyone for money: Azure Trusted
  Signing is about $10/month, an OV certificate £200-400/year.
- GitHub Sponsors is linked from About but the account is **not enrolled** yet.
  The URL is one constant in `windows/Horizon/SettingsWindow.cs`.
- Intel iGPU load reads as a dash. Not exposed without the driver.

**Linux** — the port is now behind on almost everything added this session.
`PARITY.md` is the full list with file and function pointers. The short version:

1. `linux/horizon/app.py` `select_day()` references `forecast` and `units` as
   bare names where they are not in scope, so selecting a day while the card is
   expanded raises `NameError`. **A live crash on the machine it runs on.**
2. The cloud glyph has a sheared base and nothing occludes anything.
3. The current reading still comes from one model, which was wrong by 70
   percentage points of cloud cover on a clear morning.
4. The glass fill lands on the seam as a hard cut, and covers only the sky area.
5. No saved places, no system dashboard, no About panel.
6. No accent setting — `PARITY.md` §5b.1, the most visible thing per line of
   code on the whole list, and libadwaita hands you the system accent directly.

**This is the agreed next piece of work**, to be picked up on the Ubuntu box.
Read `PARITY.md` end to end first: it carries the file and function pointers,
and §6 and §6a are the four lessons that cost the most to learn here.

Temperatures on Linux need no driver and no privileges - `/sys/class/hwmon` is
readable as the user - so the whole elevation design Windows needed does not
apply there.
