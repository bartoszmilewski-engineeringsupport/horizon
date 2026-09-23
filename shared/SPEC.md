# Horizon — cross-platform contract

Both ports are written natively, so nothing stops them drifting apart except
this document and `design-tokens.json`. Anything listed here is shared
behaviour; anything not listed is free to be platform-idiomatic.

## Geometry and palette
`design-tokens.json` is authoritative. Neither port hard-codes a colour or a
size that appears in that file. Card is 260 × 286 at 1×, radius 24, with the
glass line at y=150 and the dome radius 78 centred at y=140.

## Weather data
- Source: Open-Meteo `https://api.open-meteo.com/v1/forecast`
- Request: `current=temperature_2m,weather_code`,
  `daily=weather_code,temperature_2m_max,temperature_2m_min`,
  `timezone=auto`, `forecast_days=7`
- Geocoding: `https://geocoding-api.open-meteo.com/v1/search?name=<city>&count=1`
- Refresh every 15 minutes; failures are non-fatal and leave the last reading on
  screen.

## WMO code → condition key
Both ports must produce the same key, or the same sky shows different colours
on the two machines.

| Codes | Key |
|---|---|
| 0, 1 | `sunny` |
| 2 | `partly` |
| 3 | `cloudy` |
| 45, 48 | `fog` |
| 51–57, 61–67, 80–82 | `rain` |
| 71–77, 85, 86 | `snow` |
| 95, 96, 99 | `storm` |

## The reading on the face of the card
Day 0 does not take its temperature and condition from a single model. Five
global models (ECMWF, GFS, ICON, GEM, UKMO) are asked for `temperature_2m`,
`weather_code`, `cloud_cover` and `precipitation` at the point, and the card
shows the median. The condition comes from cloud cover, not the code:

| Median cloud cover | Key |
|---|---|
| < 20% | `sunny` |
| < 60% | `partly` |
| otherwise | `cloudy` |

unless a majority of the models report rain, snow, storm or fog, in which case
the most common of those wins. The daily rows and the hourly chart stay on the
model Open-Meteo picks for the location.

This exists because a single model is occasionally badly wrong in a way anyone
can see out of the window: on a clear morning in South Lanarkshire the UK model
reported 82% cloud while ECMWF, GFS and MET Norway all said under 12%.
*Windows implements this; the Linux port still shows the single-model code.*

## Behaviour
- Day 0 shows the *current* temperature and condition; days 1-6 show that day's
  high and its daily code.
- Selecting a day cross-fades dome colour, temperature, label and icon together
  over `animation.transitionMs`, easing `easeOutCubic`.
- The dome rises once on launch over `animation.riseMs`.
- Date line format: `Tue, Sep 22`. Day pill format: `Tue 22`.
- Units toggle is persisted; °F = round(C × 9/5 + 32), °C = round(C).
- Closing the card hides it; only the tray/menu Quit actually exits.

## Rendering notes
The frosted panel is *not* a translucent rectangle. The dome is drawn twice:
sharp above the glass line, and again blurred (`glass.blurSigma`) clipped to the
band below it, with `glass.fill` over the top and a 1px `glass.topHighlight`
line at the seam. A port that skips the second pass will look flat and wrong.

## Verification
`linux/tools/render_preview.py` writes a PNG per state, into `docs/previews/`.
The Windows port has the equivalent built into the app,
`Horizon.exe --render-previews <dir>`, writing the same set of names into
`docs/previews/windows/` from a fixed synthetic week, so the two can be compared
frame to frame and two runs of either differ only where the code does.


## Appearance settings (both ports)
Persisted in the same JSON shape (`~/.config/horizon/config.json`,
`%APPDATA%\\Horizon\\config.json`):

| key | meaning |
|---|---|
| `theme` | `system` / `light` / `dark`; `system` follows the OS |
| `accent` | `system` to follow the desktop's accent colour, or `#RRGGBB`; the highlight the app draws its controls and its selected pills with. `system` is the default and anything unparseable falls back to it |
| `opacity` | 0.45–1.0, applied to the card background and the glass |
| `blur` | 0–44, the frosted-glass sigma |
| `scale` | multiplies every geometry token |
| `always_on_desktop` | pinned below all windows, all workspaces |
| `position` | `[x, y]` where the user left the card |
| `glass` | 0-1, how milky the frosted panel is; multiplies `glassFill` (Windows) |
| `places` | saved places, `[{name, detail, latitude, longitude}]`; the active one is mirrored into `city`/`latitude`/`longitude` (Windows) |
| `sensors` | whether temperatures and fans are wanted, which makes autostart a logon task (Windows) |
| `tray_meters` | non-empty draws the processor load strip on the tray icon (Windows) |

The last two keys are additive: the Linux card ignores what it does not know,
so a config written by either port still opens on the other.

`themes.light` / `themes.dark` in design-tokens.json carry the palettes. In dark
mode the dome is mixed 30% toward the card colour, and the condition sky tint
82% toward it — otherwise the sky glares.

## Behaviour added 2026-09-23
- Clicking the sky expands the card downward to reveal the 7-day list
  (`animation.expandMs`), rather than switching to another page.
- Weather icons are drawn, not themed, and animate: sun rotates (0.35 rad/s) and
  breathes, clouds drift on two sine speeds, drops/flakes fall on a loop,
  lightning double-flashes every 3 s, fog lines slide.
- Rain draws on the glass surface: clinging beads plus heavier runners that
  slide, wobble, absorb beads and leave thinning trails. Storm = 1.6× speed.

## Windows equivalents for the platform-specific parts
| Linux | Windows |
|---|---|
| X11 `_NET_WM_STATE_SKIP_TASKBAR` | `ShowInTaskbar="False"` |
| X11 `_NET_WM_STATE_BELOW` + `STICKY` | always-on-bottom via `SetWindowPos(HWND_BOTTOM)` |
| `XMoveWindow` / `XTranslateCoordinates` | `Window.Left` / `Window.Top` |
| GeoClue2 | `Windows.Devices.Geolocation.Geolocator` |
| `~/.config/autostart/*.desktop` | `HKCU\\...\\Run` registry value |
| StatusNotifierItem + DBusMenu | `NotifyIcon` with a context menu |
