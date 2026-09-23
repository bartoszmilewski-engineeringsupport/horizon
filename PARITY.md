# Horizon — parity between the two ports

> Written 2026-09-23, at the end of the session that built the Windows port,
> and extended the same day after a round of UI work on it.
> Windows is now well ahead. This is the list of what Linux needs so the two
> stay one product rather than becoming two apps that share a palette.

`shared/design-tokens.json` is **unchanged** by any of this, and
`shared/SPEC.md` has been updated to describe the new shared behaviour. Nothing
below breaks the Linux app as it stands: the extra config keys are additive and
`Config` on Linux merges unknown keys harmlessly.

---

## 1. Correctness — do these first

### 1.1 `select_day()` raises NameError while the card is expanded
`linux/horizon/app.py`, in `select_day()`:

```python
if self.expanded:
    self.hourly.set_hours(forecast.hours, units)   # both names are undefined here
self.hourly.set_colors(...)
```

`forecast` and `units` are not in scope. Selecting a day with the week open
throws. Use `self.forecast` and `self.config["units"]`, and move the two
`self.hourly` calls inside the `if`, which is what the Windows port does.

**Found while porting, not fixed — it is a live bug on the machine the card
runs on.**

### 1.2 The current reading comes from one model, and one model is sometimes wrong
This is the change with the most user-visible value.

On a clear morning in South Lanarkshire, Open-Meteo's `best_match` (the UK Met
Office model there) reported **82% cloud** while ECMWF, GFS, MET Norway and
Météo-France all said under 12%. The card drew an overcast sky over a sunny one,
and the user noticed before we did.

Windows now asks five global models for the *current* reading only and takes the
median — see `windows/Horizon/Services/WeatherService.cs`,
`ConsensusNowAsync`. The rules are written up in `shared/SPEC.md` under
"The reading on the face of the card".

To port into `linux/horizon/weather.py`:

- Models: `ecmwf_ifs025`, `gfs_seamless`, `icon_seamless`, `gem_seamless`,
  `ukmo_seamless`. All five cover the whole planet.
- One request each, `current=temperature_2m,weather_code,cloud_cover,precipitation`
  plus `models=<one>`. **The `models=` parameter suffixes hourly fields per
  model but silently collapses `current` to a single model**, so they cannot be
  batched into one call.
- Median of temperature, cloud cover and precipitation.
- Condition from cloud cover, not the code: `< 20` sunny, `< 60` partly,
  otherwise cloudy — because WMO lumps "mainly clear" in with "partly cloudy"
  and cannot tell a few cumulus from a grey lid.
- Rain, snow, storm and fog stay with the codes, and need a majority of the
  models to agree before the card shows them.
- Daily rows and the hourly chart stay on the single `best_match` request. Five
  models × seven days × twenty-four hours is a lot of requests for numbers
  nobody checks against a window.
- Fall back to the single-model reading if the consensus fails. It runs in the
  same worker thread as the existing fetch.

Python makes this easier than C# did: `statistics.median` and a
`ThreadPoolExecutor` over the five URLs.

---

## 2. The drawn art — the two ports should look identical

### 2.1 The cloud glyph has a sheared base
`linux/horizon/icons.py`, `_cloud_path()`. The left lobe is centred at `0.25r`
with radius `0.70r` and bottoms out at `0.95r`; the right lobe is at `0.05r`
with `0.62r` and bottoms out at `0.67r`. `close_path()` therefore draws the base
as a line running downhill at about nine degrees, and the whole glyph reads as
if it had been sheared.

Fix: move the right lobe to `cy + r * 0.33`, keeping radius `0.62r`. Both sides
then bottom out at `0.95r` and the base is level. One number.

### 2.2 Nothing occludes anything
`_partly()` strokes the sun disc and its rays, then strokes the cloud over the
top, so rays run straight through the cloud. `_cloudy()` has the same problem
between its two clouds.

Cairo makes this easier than WPF did:

```python
ctx.save()
ctx.rectangle(-30, -30, 60, 60)        # everything
self._cloud_path(ctx, cx, cy, scale)   # minus the cloud, grown a little
ctx.set_fill_rule(cairo.FILL_RULE_EVEN_ODD)
ctx.clip()
# draw the sun and rays here
ctx.restore()
self._cloud_path(ctx, cx, cy, scale)
ctx.stroke()
```

Grow the mask by the stroke width plus about 1.5 so the two shapes do not touch.
Windows uses 3.6 total for a 2.1 stroke.

### 2.3 The `partly` composition sits high in its box
Sun at `(3.5, -6.5)` with rays to 10.2, cloud at `(-2, 4)`: the pair spans
roughly -16.7 to 10.7 about the origin, so it hangs above the middle. Windows
drops the whole composition by 3. Worth matching.

---

## 3. The glass

### 3.1 The fill lands on the seam as a cut
`linux/horizon/card.py` paints `glass.fill` as a flat rectangle over the band.
Sampling a column across the glass line on Windows showed the dome going from
`(146, 97, 76)` to `(226, 206, 196)` in two pixels — a cut, not a piece of
glass, and the user called it out.

Windows ramps the fill from **55% of its value at the seam to full over the
first third of the band**. Taking it all the way to zero there removes the step
completely but costs the panel its identity: the dome carries on below the line
and the temperature ends up sitting on the warm part of the sky.

In GTK this is a `cairo.LinearGradient` down the band instead of
`snapshot.append_color(fill, band)`.

### 3.2 The glass covers only the sky area
`Sky.do_measure` returns `layout["skyHeight"]`, so the frosted band stops where
the sky does. The day strip and the week list then sit on flat card colour while
the readout sits on glass — two materials in one card.

Windows stretches the sky behind everything, so the band runs from the glass
line to the bottom edge and the whole widget is one sheet of glass. On GTK that
means making `Sky` the bottom layer of an overlay that spans the card rather
than a row in the box, and letting its height follow the card.

### 3.3 Blur and glass are one control, not two
Windows replaced the Blur slider with a single **Glass** slider driving both the
blur sigma and the milkiness: they are the same material seen from two angles,
and pulling them apart only ever produced a smeared sky that was still fully
visible, or a white panel with a sharp dome behind it.

New config key `glass` (0–1). Windows still writes `blur` as a sigma so the
Linux card keeps working unchanged until this is ported.

---

## 4. Features Linux does not have yet

| Feature | Where it is on Windows | Notes for the Linux port |
|---|---|---|
| **Several saved places** | `Config.Places`, tray `Place` submenu, settings list | New `places` key: `[{name, detail, latitude, longitude}]`. The active one is mirrored into `city`/`latitude`/`longitude`, so nothing else changes. The tray already has a menu — add a submenu. |
| **System dashboard** | `Controls/StatsPanel.cs`, `Services/SystemStats.cs` | See section 5. |
| **Card opens sideways** | `MainWindow.SetStatsOpen` | Two gestures: click the face for the week (exists), a tab on the outer edge for the dashboard. |
| **Settings redesign** | `SettingsWindow.cs`, `Controls/Chrome.cs` | Frameless, two columns, drawn controls. On Linux the equivalent is to keep libadwaita's controls — GTK's *are* the system's, which is the point. Two columns and the About panel still apply. |
| **An accent colour** | `Design/SystemTheme.cs`, `Controls/Swatches` | New `accent` key: `"system"` or `#RRGGBB`, default `"system"`. On Linux the system accent is `Adw.StyleManager.get_default().get_accent_color_rgba()` on libadwaita 1.6+, falling back to the GTK theme's `@accent_bg_color`. The chips row is the same idea; the custom slot can open `Gtk.ColorDialog`. It tints the selected day pill, the segmented control, the section labels and the two history graphs - not the sky, the temperature bars or the load colours, which mean something. |
| **The units toggle is a rounded rectangle** | `MainWindow.BuildUnits` | `linux/horizon/card.py` still draws `°F/°C` as a lozenge. Ten outside, seven in, three of padding, cells equalised - the same object as the day pills. |
| **About panel** | `SettingsWindow` | Version, build date, author, settings folder, attributions, GitHub Sponsors link. Every app should answer these. |
| **Generated app icon** | `windows/tools/make_icon.py` | Linux has a hand-drawn `horizon.svg`. Either is fine, but generating both from the tokens keeps them the same mark. |
| **Installer** | `windows/installer/` (Inno Setup) | Linux equivalent is a `.deb` or an AppImage. Today it is a manual copy of two files, documented in the README. |

---

## 5. System stats on Linux — easier than it was on Windows

Windows needs the LibreHardwareMonitor kernel driver and administrator rights
for temperatures, fan speeds and package power, which forced a whole elevation
design: a logon task registered with highest privileges so Windows does not
prompt at every sign-in.

**Linux needs none of that.** Everything is a file, readable as the user:

| Reading | Source |
|---|---|
| CPU load, per core | `/proc/stat`, two samples a second apart |
| Memory | `/proc/meminfo` |
| Temperatures, fans | `/sys/class/hwmon/hwmon*/temp*_input`, `fan*_input` |
| Network throughput | `/sys/class/net/*/statistics/{rx,tx}_bytes`, delta over time |
| Disk activity | `/proc/diskstats` |
| Disk space | `os.statvfs` |
| Uptime | `/proc/uptime` |
| Battery | `/sys/class/power_supply/BAT*/capacity`, `status` |

No dependency beyond the standard library. `psutil` would do most of it in one
line if a dependency is acceptable, but the project has none today and that is
worth keeping.

The panel layout to match is in `windows/Horizon/Controls/StatsPanel.cs`: one
rounded **card per section**, each with a header row (label left, device name or
totals right) and its history graph inside it. Processor with a **core grid**
(one rounded cell per core, filling from the bottom — not a stack of thin bars,
which reads as a barcode), memory, graphics, network up and down, storage per
drive, temperatures, then uptime and battery as a plain footer. The stack is
vertically centred so the leftover height beside the open week reads as a
margin.

---

## 5a. Resilience and housekeeping — all of this ports cleanly

Added to Windows on 2026-09-23 and every bit of it applies to the Linux card.

| Change | Why | Linux equivalent |
|---|---|---|
| **Config writes are atomic** | A plain write leaves a window in which the file is half a config; anything reading it then falls back to defaults, and the next save makes that permanent | `os.replace()` after writing a temp file - Python's `os.replace` is atomic on POSIX |
| **An unreadable config is set aside** | It used to be silently replaced by defaults, turning a transient read error into data loss | rename to `config.broken.json` before starting fresh |
| **Refresh on wake, unlock and network return** | A shut lid means the card shows yesterday until the 15-minute timer fires | `org.freedesktop.login1` `PrepareForSleep` over D-Bus, and `NetworkManager` `StateChanged` |
| **Retry with backoff after a failure** | 20 s, 40 s, 80 s, 160 s, then every five minutes, instead of a full cycle | plain `GLib.timeout_add_seconds` |
| **Errors in words** | `show_error` puts `str(error)[:34]` in the date line, which is the same developer-output-in-a-user-slot mistake Windows had | map the exception to "No connection" / "No such place" and keep the last reading |
| **Check the saved position against the screens** | A card left on an unplugged monitor is unreachable | `Gdk.Display.get_monitors()` and intersect |
| **Rain follows the rainfall** | `precipitation` in mm is already in the response and was ignored | feed `RainLayer.intensity` and the population cap |
| **Wind follows the temperature units** | °F next to km/h is nobody's combination | one helper beside `to_display` |
| **Ease off on battery** | half the frame rate | `/sys/class/power_supply/AC/online` |
| **First run asks where it is** | opening on Warsaw for a user who has never been there | GeoClue2 is already wired up for the settings toggle |
| **A log file** | `print(..., file=sys.stderr)` is invisible once it autostarts | `logging` with a `RotatingFileHandler` at `~/.config/horizon/horizon.log` |
| **Tests** | 61 of them on Windows, over the WMO table, the consensus rule, units, colour parsing, the tokens loader and the config round-trip | `pytest`; the same list is all pure Python |
| **Keyboard and automation names** | the card was pointer-only | GTK gives most of this for free once widgets are focusable and have accessible names |

## 5b. The UI round — colour, the dashboard layout and the switch

Added to Windows late on 2026-09-23. All of it is design, and all of it applies.

### 5b.1 One accent, and it is the desktop's until told otherwise
New config key **`accent`**: `"system"` (the default) or `"#RRGGBB"`. Empty and
anything unparseable also mean follow the system, because the value lands in a
file a user can edit by hand.

On Linux the system accent is
`Adw.StyleManager.get_default().get_accent_color_rgba()` on libadwaita 1.6+,
falling back to the theme's `@accent_bg_color`. Watch
`notify::accent-color` the way Windows watches `UserPreferenceChanged`.

Windows draws the accent on: the switches, the slider fills, the selected day
pill, the selected cell of a segmented control, every section label, and the two
history graphs in the dashboard. It does **not** touch the sky, the temperature
bars, the load gauges, the core grid or the storage bars — those colours are the
reading, and an accent that repainted them would be an accent that destroyed it.

Where it lands on the card it *tints* rather than fills: the selected day is
`Mix(pill, accent, 0.12)` with its label at `0.45`. A fully coloured pill in the
middle of a weather card reads as a button.

The picker in Settings is a row of round chips: the system accent first, six
presets, then a slot that opens the platform's own colour dialog
(`Gtk.ColorDialog` on Linux). Presets, in
`windows/Horizon/Controls/Chrome.cs` `Swatches.Presets`:
`#3F8CFF #2FB5A8 #4CAF6E #E0A33E #E5664F #8A6BE0`.

### 5b.2 The stats panel is a stack of cards
A flat list puts every heading, meter and graph on one plane, and the history
graphs end up reading as lines floating in the margin. Each section — processor,
memory, graphics, network, storage, temperatures — is a rounded card with a
header row (label left, device name or totals right) and its graph inside it.
Uptime and battery stay a plain footer, because one line about the machine as a
whole should not look like a reading of its own.

The stack is **vertically centred**, not top-aligned: the weather half is taller
once the week is open, and a column that stops two thirds of the way down reads
as unfinished. The cards are a shade of the panel behind them
(`Track` at 0.75 alpha), never an outline.

### 5b.3 Sparklines spread, they do not scroll
The graphs were pinned to the right edge of a ninety-second window — more honest
about elapsed time, and for the first minute and a half of every session it drew
a thumbnail-sized squiggle in the corner of the card, which reads as a fault.
They now spread whatever samples exist across the full width. There is no time
axis on a sparkline to contradict the stretch.

### 5b.4 The dashboard opens with the week
Opening the system column used to reveal a wall of numbers beside a collapsed
card. The week now opens with it, and closing the dashboard puts the week back
the way it was found. Watch the ordering: the centring measurement reads the
week host's height, so the week animation has to start *after* it.

### 5b.5 The setting has to do something
`config.sensors` on Windows was written by its toggle and read by nothing — the
sampler always opened the motherboard group, so turning it off changed no
behaviour. Linux has the same trap waiting: if a sensors toggle is added there,
it must actually stop reading `/sys/class/hwmon` and stop reporting
temperatures, fans and package power, not merely record a preference.

Two more rules from the same fix, both of which apply anywhere:

- **Turning a privileged feature off is not a privileged operation.** Windows
  used to relaunch elevated in both directions, so switching the feature off
  meant a prompt in order to use *less* of the machine.
- **A failure the user caused has to be visible.** `Relaunch` logged a refused
  UAC prompt to `Debug.WriteLine`, which is nowhere in a running build, so a
  declined prompt and a dead switch looked identical.

### 5b.6 The two small shapes
- **The units toggle** (`°F`/`°C`) was a lozenge while everything else had become
  a rounded rectangle. It is now the same object as the segmented control and
  the day pills: ten outside, seven in, three of padding, cells measured and
  equalised because `°F` and `°C` are not the same width.
- **The switch has no outline.** It was matched pixel-for-pixel to a Windows 11
  toggle first — fill `#F6F5F5`, outline `#8A8A8A`, knob `#5E5D5D` — and that
  was the wrong answer, because nothing else in either window has a border. Off
  is now a filled pill, `#E1E2E3` with a `#5E5D5D` knob; on is the accent with a
  white knob. On Linux this does not arise: GTK's switch *is* the system's, and
  keeping it is the whole point.

---

## 6. Two lessons that transfer

**Sample slowly, and only what moves.** Timing every device showed the whole
hardware update costs 2.4 ms a second; the disks and motherboard are read every
sixth sample because SMART data does not change at 1 Hz, and free space is
cached because one of the mounted drives is a cloud filesystem that takes its
time.

**The frame rate should follow what is actually moving.** On Windows the idle
cost was nine per cent of a core for a sun turning at a fifth of a degree per
frame, and the culprit was subscribing to the per-frame render callback at all —
throttling inside it changed nothing. GTK's `add_tick_callback` is the same
shape of trap: it fires every frame while it is installed. The card now runs at
thirty frames a second for falling rain or a cross-fade, twenty for drifting
cloud, and ten for a still sky. The Linux tick callbacks return
`GLib.SOURCE_REMOVE` when idle, which is better than Windows was — but the
scene, rain and glyph callbacks all run at full frame rate while active and
could take the same treatment.

---

## 6a. One more lesson, from the last round

**"Match the system" and "make it look right here" are different instructions,
and when they disagree the second one wins.** The switch was measured off a real
Windows toggle and matched to within a few levels on all three colours — and was
still wrong, because the objection was never that it failed to match Windows. It
was that it had an outline at all, in a window where nothing else does.
Measuring settles what the pixels *are*. It cannot settle what they *should be*.

The corollary cost a round of its own: a design token is what the toolkit is
*asked* for, not what it *draws*. WinUI strokes its toggle outline thinner than
a device pixel, so `ControlStrongStrokeColorDefault` at 0.604 alpha arrives on
screen around `#8A8A8A`; WPF's 1 DIP border covers a whole pixel and drew the
same token at `#63`. Sample the screen, not the stylesheet.

---

## Suggested order

1. §1.1 the NameError — it is a crash on the running machine.
2. §5a atomic config writes — the same data-loss bug is sitting in `config.py`
   today, and it is four lines to fix.
3. §2.1 and §2.2 the glyph — two small edits, visible everywhere.
4. §1.2 the consensus — the biggest accuracy win.
5. §3 the glass — the look of the card.
6. §5b.1 the accent — small, self-contained, and the most visible thing per
   line of code on this list.
7. The rest of §5a, then §4 places, then §5 and §5b.2 stats.
