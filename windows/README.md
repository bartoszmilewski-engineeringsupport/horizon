# Horizon for Windows

WPF on .NET 8, built from the same `shared/design-tokens.json` as the Linux
card. Chosen over WinUI 3 because per-pixel window transparency
(`AllowsTransparency`) is a solved problem in WPF and still awkward in WinUI.

```
windows/
  Directory.Build.props   build output goes to %LOCALAPPDATA%\Horizon\build
  Horizon.sln
  Horizon/
    App.xaml(.cs)         lifetime, refresh loop, tray wiring, theme resolution
    MainWindow.cs         the card
    SettingsWindow.cs     place, appearance, behaviour
    Design/               tokens, colour arithmetic, geometry helpers
    Controls/             SkyView, SkyScene, WeatherGlyph, RangeBar, HourlyStrip
    Services/             Open-Meteo, NOAA SWPC, Windows location, config
    Interop/              always-on-bottom
    Tray/                 NotifyIcon
    Tools/                PreviewRenderer
```

## Building and running

Needs the .NET 8 SDK (`winget install Microsoft.DotNet.SDK.8`). The target
framework is `net8.0-windows10.0.19041.0` so the app can ask
`Windows.Devices.Geolocation` where it is; it still runs on Windows 10 1809 and
later, where that call simply fails and the card falls back to the configured
city.

```powershell
dotnet build windows\Horizon\Horizon.csproj
& "$env:LOCALAPPDATA\Horizon\build\bin\Horizon\Debug\net8.0-windows10.0.19041.0\Horizon.exe"
```

| Flag | Effect |
|---|---|
| `--tray` | start in the tray, no card until you click |
| `--city Oslo` | one-off; the place is remembered afterwards |
| `--settings` | open Settings on launch as well as the card |
| `--show-stats` | open the stats card on launch |
| `--stats` | print one system sample and exit |
| `--render-previews <dir>` | write a PNG per weather state and exit |

**Tray**: left click shows or hides the card, right click opens the menu
(Show/hide, 7-day forecast, Refresh, Settings…, Quit). Windows has no text label
beside a tray icon, so the current temperature is drawn *into* the icon and the
place and condition go in the tooltip.

**Card**: two expansions, one gesture each. Click the face and the 7-day
forecast slides out **downwards**; click the tab on the outer right edge and the
system dashboard slides out **sideways**. They are independent, so the card can
show both. Drag it anywhere. Closing it only hides it — Quit from the tray.

**Places**: Settings searches Open-Meteo and keeps what you pick. Saved places
appear in the tray under Place, and the active one is mirrored into the
`city`/`latitude`/`longitude` keys both ports share, so the Linux card still
reads the same file.

**Colours**: the card's sky comes from the shared tokens and stays the same on
both platforms, but the highlight - the switches, the sliders, the selected day,
the selected segment, the section labels and the two history graphs - follows
the accent from Personalisation. The gauges, the core grid and the temperature
bars do not: those colours are the reading. Settings has
a row of chips to override it: six presets, or the system colour picker for
anything else. The first chip is Windows' own accent and is where the app
starts, because the colour the user already chose is the right default for one
more thing.

**Glass**: one slider, not two. It drives the blur and the milkiness of the
frosted panel together, and the panel covers the whole card rather than only the
band under the readout.

## Tests

```powershell
dotnet test windows\Horizon.Tests\Horizon.Tests.csproj
```

61 tests over the parts that are pure functions and that `shared/SPEC.md` makes
promises about: the WMO table, the consensus rule, the median, unit conversion,
colour parsing, the accent resolver, the tokens loader and its scaling, and the
config file - which is the only thing in the app a user can lose.

## Where to look when something is wrong

`%APPDATA%\Horizon\horizon.log` records the start, which config was loaded and
every failure, rolled once per session at a quarter of a megabyte.
`Horizon.exe --stats` prints the config it loaded, the place, and a full
hardware sample with the cost of reading each device.

## System stats

The right-hand half of the card, opened from the tab on its edge or from System
stats in the tray menu. One rounded card per section, each with its own header
and its history graph inside it. The sampler is `Services/SystemStats.cs`; one
`StatsMonitor` drives the panel and the tray icon on a single one-second clock,
and it only runs while something is looking at it.

Temperatures, fan speeds and package power need the LibreHardwareMonitor kernel
driver and administrator rights. Turning the toggle in Settings **on** restarts
Horizon elevated and turns autostart from a `Run` value into a logon task with
highest privileges, so Windows does not prompt at every sign-in. Turning it
**off** needs no rights and no restart: the motherboard group is removed from
the running sampler and the readings stop. Everything else - load, per-core
load, memory, network, drives, uptime, battery - needs neither.

There is one tray icon for the whole app: the temperature, with a processor
load strip along its foot when the sampler is running. Windows 11 hides new tray
icons in the overflow - drag it onto the taskbar, or use Settings,
Personalisation, Taskbar, Other system tray icons.

## Building the installer

```powershell
winget install JRSoftware.InnoSetup
powershell -File windows\installer\build.ps1
```

Publishes self-contained — no .NET runtime needed on the target machine — and
compiles `horizon.iss` around it, leaving
`%LOCALAPPDATA%\Horizon\build\dist\Horizon-<version>-setup.exe` (about 50 MB).

The installer is per-user by default, so it asks for no elevation, and its
**Select Additional Tasks** page asks whether to add the Start menu shortcut,
the Desktop shortcut and autostart rather than deciding any of them. Settings
carries the same three toggles, and the two agree because in both places the
artefact is the setting — the .lnk on disk, the registry value under `Run`.

## The app icon

`horizon.ico` is generated from the shared tokens, not drawn by hand:

```powershell
python windows\tools\make_icon.py
```

Regenerate it if the sunny dome colours change.

### Why the build output moves

`Directory.Build.props` sends `bin/` and `obj/` to `%LOCALAPPDATA%\Horizon\build`.
The repository lives in a Google Drive folder, and that filesystem refuses the
memory-mapped write the SDK uses to stamp the icon into `Horizon.exe`:

```
error MSB4018: System.IO.IOException: The requested operation cannot be
performed on a file with a user-mapped section open.
```

Override with `-p:HorizonBuildRoot=C:\somewhere\`.

## Checking the port against the Linux card

```powershell
Horizon.exe --render-previews ..\docs\previews\windows
```

Writes `card-<condition>.png` and `card-dark-<condition>.png` for all seven
states plus the two expanded cards, from a fixed synthetic week so two runs
differ only where the code does. `docs/previews/` holds the Linux set rendered
by `linux/tools/render_preview.py`: same tokens in, same picture out.

## Piece-by-piece translation

| Linux (GTK4) | Windows (WPF) |
|---|---|
| `Adw.ApplicationWindow`, `set_decorated(False)` | `Window` with `WindowStyle=None`, `AllowsTransparency=true`, transparent background |
| `Gtk.WindowHandle` (compositor-side drag) | `MouseLeftButtonDown` → `DragMove()` |
| `.card` CSS: radius + box-shadow | `Border` with `CornerRadius` + `DropShadowEffect` |
| `Sky.do_snapshot` dome | `SkyView`: wash, sharp scene, blurred scene, glass — four layers in a `Grid` |
| `push_blur()` frosted band | the scene drawn a second time under a `BlurEffect`, clipped to the band |
| `push_rounded_clip` for the top corners | `CardShapes.RoundedRect` as the `Clip` of the sky |
| `cairo` scene and glyphs | `DrawingContext` in `OnRender`, same geometry |
| `Gtk.Revealer` | a `DoubleAnimation` on the height of the clipping host |
| `Gtk.ToggleButton` day pills | `Pill`, a `Border` that marks its own clicks handled |
| Ayatana AppIndicator (separate process) | `NotifyIcon` in-process — no GTK3/GTK4 split to work around |
| X11 `_NET_WM_STATE_SKIP_TASKBAR` | `ShowInTaskbar=false` |
| X11 `_NET_WM_STATE_BELOW` + `STICKY` | `SetWindowPos(HWND_BOTTOM)`, held there from `WM_WINDOWPOSCHANGING` |
| `XMoveWindow` / `XTranslateCoordinates` | `Window.Left` / `Window.Top` |
| GeoClue2 | `Windows.Devices.Geolocation.Geolocator` |
| `~/.config/autostart/*.desktop` | `HKCU\...\Run` registry value |
| `~/.config/horizon/config.json` | `%APPDATA%\Horizon\config.json`, same JSON shape |

## Not done yet

- **Rain on the glass** (`linux/horizon/rain.py`): the full-card overlay of
  clinging and running drops. The condition already drives the scene inside the
  disc; this is the layer on top of the whole card.
- **Live theme repaint on the fly**: `ApplyAppearance` repaints the card, but a
  card-size change rebuilds the window rather than re-laying it out.
- The installer is unsigned, so Windows SmartScreen warns on first run.
