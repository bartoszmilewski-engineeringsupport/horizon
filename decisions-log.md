# Horizon — decisions

## 2026-09-22 — Native per-OS, not one cross-platform runtime
Electron/Tauri/Flutter were all viable and would have been one codebase.
Chose GTK4+libadwaita on Linux and WPF on Windows: best desktop integration,
at the cost of writing the card twice. `shared/design-tokens.json` and
`shared/SPEC.md` exist so the two ports cannot drift apart silently.

## 2026-09-22 — Floating window + tray on Linux, not a shell extension
A GNOME extension would give a true wallpaper-pinned widget on Wayland, but
means a second Linux-only implementation in GJS/St. Deferred; revisit if the
floating card proves annoying to keep on screen.

## 2026-09-22 — Open-Meteo over OpenWeatherMap
No API key, no account, no rate-limit paperwork for a hobby project, and it
returns current + 7-day daily in one request. WMO weather codes map cleanly
onto the seven dome states.

## 2026-09-22 — The glass is drawn, not styled
GTK CSS has no `backdrop-filter`. The frosted panel is produced by drawing the
dome twice inside `Sky.do_snapshot`: once sharp above the glass line, once
inside a `push_blur()` clipped to the band. Rounded corners likewise have to be
a `push_rounded_clip()` — GTK will not clip a child to a CSS border-radius.

## 2026-09-22 — Hand-rolled StatusNotifierItem instead of libayatana
libayatana-appindicator is GTK3, which cannot share a process with GTK4, and it
always hands the Shell a menu — making left-click and right-click identical.
Talking StatusNotifierItem directly over GDBus sets `ItemIsMenu=false`, so the
Shell sends `Activate` on left click and shows the menu on right click, and it
lets us publish the temperature through `XAyatanaLabel`. Cost: we also had to
implement `com.canonical.dbusmenu`, because GNOME registers a menu-less item and
then silently drops it seconds later.

## 2026-09-22 — Shadow removed, window margin zeroed
The reference has a soft drop shadow, but on this desktop it read as a grey
frame: GTK paints a `decoration` node around an undecorated window, and the
theme's rules are PRIORITY_APPLICATION, so the app stylesheet has to load at
PRIORITY_USER to beat them. With `shadowMargin: 0` the window is exactly the
card, leaving no surface that can show a frame at all.

## 2026-09-22 — Autostart as a .desktop file, not a config flag
The presence of ~/.config/autostart/horizon.desktop *is* the setting, so it
survives a wiped config and can be seen and removed with ordinary tools.

## 2026-09-23 — The week expands the card, it does not replace it
First pass used a `Gtk.Stack` crossfade between a "today" face and a "week"
face. The card stayed one size and the forecast felt like a different screen.
A `Gtk.Revealer` under the day strip grows the card instead, so the 7 days are
revealed rather than swapped in — with `resizable(False)`, the window tracks the
card's natural height and the animation resizes the frame for free.

## 2026-09-23 — X11 backend, for the two things Wayland cannot do
Wayland has no skip-taskbar and no window positioning, and both are hard
requirements here (tray-only presence, remembered position). Under XWayland the
X protocol still does both, so the app sets `GDK_BACKEND=x11` before GTK opens a
display — and the import of `Gtk` must not happen before that, because
PyGObject's Gtk override initialises GDK on import and silently locks in Wayland.
Position and window states go through libX11 via ctypes: `XMoveWindow` to place
the card, and a `_NET_WM_STATE` ClientMessage to change state on a mapped window.

## 2026-09-23 — Weather icons are drawn, not themed
Adwaita's symbolics are static and much heavier than the reference's line art.
`icons.py` draws each condition in Cairo with a tick-driven phase, which gets
animation and correct weight in one move, and keeps the look identical on the
Windows port (same geometry, redrawn in WPF paths).

## 2026-09-23 — The weather is staged inside the disc, not across the sky
First attempt drew clouds across the whole sky area. They read well but
swallowed the city and date, and needed a scrim behind the header to stay
legible. Clipping the whole scene to the disc is better on both counts: the
circle becomes a porthole onto the weather, the header is never at risk, and
the card keeps the reference design's shape. Particles are simulated in the
disc's own bounding box for the same reason.

## 2026-09-23 — What makes drawn rain read as rain
Three things, learned by getting each wrong first:
1. **No specular highlight.** A white pin on each drop is exactly what makes
   them look like sparkling bubbles. Real drops on glass read as lenses with a
   dark rim and a shadow, not as beads of light.
2. **The track, not the drops.** A running drop has to leave a continuous
   stroked streak. Discrete residue dots alone just add more speckle.
3. **Sparse, with a skewed size distribution.** A uniform field of similar
   drops is noise. Most drops should be near-invisible specks; a handful are
   big enough to run, and those carry the whole effect.
Also: the population cap must keep *feeding* existing drops once reached,
instead of refusing to spawn - otherwise nothing ever grows past breakaway, no
drop ever runs, and the glass freezes into a static speckle.

## 2026-09-23 — Day pills were being stretched, not mis-padded
The selected pill looked asymmetric because two things compounded: `.daystrip`
had 10px of padding on the bottom and none on top, and the day box defaulted to
`Align.FILL`, so each 23px pill was stretched to the strip's full 44px. Fixed by
symmetric padding plus `valign=CENTER`, which lets the pills keep their natural
height.

## 2026-09-23 — What goes in the expanded panel
Open-Meteo returns far more than the card was using, at no extra request cost.
Added the four that earn their space on a 260px card — feels-like, wind,
humidity, rain chance — plus per-day rain chance and a temperature range bar,
and a daylight line. Deliberately left out for now: UV index, pressure, gusts,
an hourly strip, and air quality (a second endpoint). The bar is the one that
changes how the week reads: numbers alone do not show that Tuesday is the cold
end of the week.

## 2026-09-23 — Aurora is fetched, but never allowed to matter
NOAA's OVATION grid is ~900 KB, so it is only fetched above 45° latitude (where
aurora is plausible at all), on the normal 15-minute refresh, in its own thread,
and any failure returns None rather than propagating — the weather refresh must
never fail because a space-weather feed is down. Kp comes from the much smaller
planetary K-index feed. The panel hides itself completely when there is nothing
to say.

## 2026-09-23 — The shadow came back, and it was never the problem
It was removed earlier because it "looked like an ugly frame" — but that frame
was GTK's `decoration` node, not the card's own shadow. With the decoration
stripped at PRIORITY_USER, a soft per-theme shadow (light: 22% ink, dark: 50%
black) reads as depth rather than a border. The window keeps a 16px margin so
there is room to draw it, and the rain overlay carries the same margin so the
drops stay on the glass instead of the margin.

## 2026-09-23 — (0, 0) means "not placed", not "top-left corner"
A window the compositor has not positioned yet reports the origin. Storing that
and restoring it later moves the window into the corner. Both windows now refuse
to store the origin — at the cost of not remembering a window deliberately
placed in the very corner, which is the better trade.

## 2026-09-23 — The Windows card is built in code, not XAML
Every colour and measurement comes from `shared/design-tokens.json` at runtime.
A XAML palette would be a second place for the design to live, and the two ports
would drift without anyone noticing — which is the one thing `SPEC.md` exists to
prevent. `App.xaml` is kept, because it is what gives WPF its entry point.

## 2026-09-23 — WinForms is in the project for one control, and had to be muzzled
`NotifyIcon` is the tray icon, and it is the only reason `UseWindowsForms` is
set. Its SDK adds `System.Drawing` and `System.Windows.Forms` as global usings,
which then collide with WPF over `Color`, `Pen`, `Size` and `Brush` in every
drawn control — 73 errors in the first build. `<Using Remove="…"/>` for both, and
the tray icon imports them itself.

## 2026-09-23 — blurSigma is a sigma; BlurEffect.Radius is not
`glass.blurSigma` is a Gaussian standard deviation, which is what GSK takes on
Linux. WPF's `BlurEffect.Radius` is the radius of the kernel, about three sigma.
Passing the token through unconverted gives a band a third as soft as the
reference, and the dome reads as a ball sitting behind clear glass rather than
something seen through frost. The port multiplies by 3 on the way in.

## 2026-09-23 — The temperature goes in the tray icon, because Windows has no label
The Linux tray publishes the reading through `XAyatanaLabel`, so the shell draws
the number beside the icon. Windows has no equivalent — a tray icon is an icon.
So the number is drawn *into* a 32×32 bitmap at refresh time, tinted from
`SystemUsesLightTheme` so it reads against whatever the taskbar is wearing, and
the place and condition go in the tooltip.

## 2026-09-23 — The expand animation measures by letting the host size itself
The week slides in by animating the height of the clipping host. Getting the
target by calling `Measure()` on the panel works exactly once: after the card is
open and something inside it changes — the aurora row arriving a few seconds
after the reading — the answer comes back near zero and the card snaps shut on
its own. Instead the host is set to `Height = NaN` for one `UpdateLayout()`, its
`ActualHeight` is read, and the animation runs from where it was to that.

## 2026-09-23 — Aurora gets its own catch, not a shared one
The first live run showed Glasgow at 13° *and* "Offline", because the OVATION
grid handed back a number where `GetInt32` wanted an integer and the exception
unwound into the same handler as a failed weather fetch. A space-weather feed
must not be able to mark a good reading offline: the aurora call now has its own
try/catch, and it catches everything rather than a list of what has gone wrong
so far. The Kp reader was wrong too — that product is a list of objects with a
`Kp` field, not the header-plus-rows table its neighbours use, so it had been
reporting Kp 0.0 for every location.

## 2026-09-23 — Arcs ported from Cairo have to be told to close
`icons.py` builds each cloud from three `ctx.arc()` calls and a `close_path()`.
WPF's `BeginFigure` takes `isClosed` up front, and without it the outline simply
stops after the last arc: the glyph renders as three loose fragments with a gap
along the bottom, which is what "rough cut" looks like at 44px behind frosted
glass. The shared arc helper now carries the flag.

## 2026-09-23 — The build output leaves the Google Drive folder
The repository syncs through Google Drive, and that filesystem refuses the
memory-mapped write the SDK uses to stamp the icon into `Horizon.exe`
(`IOException: … a file with a user-mapped section open`). `Directory.Build.props`
sends `bin/` and `obj/` to `%LOCALAPPDATA%\Horizon\build`, which also keeps the
build output out of the sync queue.

## 2026-09-23 — net8.0-windows10.0.19041.0, for the location service
`Windows.Devices.Geolocation` is the counterpart of GeoClue2, down to the one-off
consent prompt, but reaching it needs a Windows-versioned target framework. The
app still runs on 1809 and later (`SupportedOSPlatformVersion`); where the call
fails, the card falls back to the configured city exactly as it does on Linux.

## 2026-09-23 — The cloud had a sheared base, and the sun ran through it
Two faults in the ported glyph, both visible at 44px and both from taking
icons.py literally. Its three cloud lobes bottom out at different heights
(0.95r on the left, 0.67r on the right), so `close_path` draws the base as a
9-degree slope and the whole icon reads as if it had been sheared; the right
lobe now sits at 0.33r with the same 0.62r radius, and the base is level. And
nothing occluded anything: the sun disc and its rays were stroked straight
through the cloud. The cloud is now used as a mask for what is drawn behind it,
grown by the stroke width plus a hair so the two shapes do not touch.

Three WPF details had to be right for that mask to exist at all:
`BeginFigure(isFilled: false)` contributes nothing to a fill region even on a
path that is only ever stroked; `FillRule.Nonzero`, because the lobes overlap
and EvenOdd punches the overlaps back out; and `isClosed: true`, without which
the outline stops after the last arc and the glyph is three loose fragments.

## 2026-09-23 — The glass covers the whole widget, and has one control
The frosted panel used to stop at the bottom of the sky area, which left the day
strip and the week list sitting on flat card colour while the readout sat on
glass — two materials in one card. The sky now stretches behind everything, so
the band runs from the glass line to the bottom edge.

Blur and glass strength also collapsed into one slider. They are the same
material seen from two angles, and pulling them apart only ever produced a
smeared sky that was still fully visible, or a white panel with a sharp dome
behind it. One value drives both; `blur` is still written to config.json as a
sigma so the Linux card reads it.

## 2026-09-23 — 55% white lands on the seam as a cut, not as glass
Sampling a column across the glass line showed the dome going from (146, 97, 76)
to (226, 206, 196) in two pixels. That is what the tokens ask for — a flat
rectangle of `glassFill` — and it is what both ports drew. The fill now ramps
from 55% of its value at the seam to full over the first third of the band.
Taking it all the way to zero there removes the step completely but costs the
panel its identity: the dome simply carries on below the line and the
temperature ends up sitting on the warm part of the sky.

## 2026-09-23 — An installer, because the shortcut question belongs to the user
Inno Setup, self-contained, per-user by default so there is no elevation prompt
for a weather widget. Its Select Additional Tasks page asks about the Start menu
shortcut, the Desktop shortcut and starting with Windows rather than deciding
any of them. Settings has the same three toggles, and the two agree because in
both places the artefact *is* the setting — the .lnk on disk, the registry value
under Run — so a shortcut made by either shows up ticked in the other.

## 2026-09-23 — The app icon is generated, not drawn
`windows/tools/make_icon.py` renders horizon.ico from design-tokens.json: the
card, the dome, the glass line, at seven sizes. Drawing it by hand would have
been a second place for the palette to live. One trap worth recording: a
transparent-black background bleeds a dark rim into the rounded corners when
Pillow resamples, because LANCZOS averages the colour channels of fully
transparent pixels too. Filling with the card colour at zero alpha fixes it.

## 2026-09-23 — System stats: the data layer first, and what it costs
The card is growing an iStat-Menus half: live meters in the tray and a second
frosted card of graphs. The sampler came first, because the one thing that
could not be designed around was whether this machine answers at all.

`SystemStats` wraps LibreHardwareMonitor for load, throughput and thermals, and
takes memory from `GlobalMemoryStatusEx`, disks from `DriveInfo`, battery from
`PowerStatus`. Every field is nullable and a failed open is not fatal: a sensor
that is not there reads null and the panel simply leaves it out.

Run against this machine it returns CPU name and load, 13 core sensors, memory,
network throughput, both drives and the battery - and **no temperatures, no fan
speeds, no package power**. Those live behind model-specific registers and the
SMBus, which means the kernel driver, which means administrator rights. Running
elevated conflicts with autostart, since a Run key entry pointing at an elevated
app prompts for UAC at every sign-in; the way out is a scheduled task at logon
with highest privileges, created by the installer. Until then the card reports
what it can and says plainly that the rest needs the driver.

`Horizon.exe --stats` prints one sample and exits, which is how any of this gets
checked on a machine that is not this one.

## 2026-09-23 — The reading on the card goes to a vote
A single forecast model is occasionally wrong in a way anyone can check out of
the window. On a clear morning in South Lanarkshire the UK model, which is the
one Open-Meteo picks for the UK, reported 82% cloud; ECMWF, GFS, MET Norway and
Meteo-France all said under 12%, and the sky agreed with them. The card drew an
overcast dome over a sunny day.

Day 0 now asks five global models and takes the median of temperature, cloud
cover and precipitation. The condition comes from cloud cover rather than the
WMO code, which lumps "mainly clear" in with "partly cloudy" and cannot tell a
few fair-weather cumulus from a grey lid: under 20% is clear, under 60% partly,
otherwise overcast. Rain, snow, storms and fog stay with the codes, and a
majority has to report one before the card shows it.

Only the face of the card votes. The daily rows and the hourly chart stay on the
model Open-Meteo picks, because a consensus for 7 days x 24 hours x 5 models is
a lot of requests for numbers nobody is checking against a window. Also:
`models=` suffixes hourly fields per model but silently collapses `current` to
one of them, so the five go out as separate requests.

## 2026-09-23 — A NotifyIcon shown before it has an icon is never shown at all
The tray meters were built, updating and invisible. `new NotifyIcon { Visible =
true, Text = ... }` and only then assigning `Icon` means the shell is never
asked to add the icon in the first place, and nothing later makes it reconsider.
Icon first, then Visible.

Worth knowing for the next time a tray icon "does not appear": Windows 11 also
hides every new tray icon in the overflow by default, so the two failures look
identical from a screenshot. The way to tell them apart is the accessibility
tree, where a registered icon shows up as a button with its tooltip as the name.

## 2026-09-23 — Elevation is a logon task, not a Run value
Temperatures, fan speeds and package power come from model-specific registers
and the SMBus, which means the LibreHardwareMonitor kernel driver, which means
administrator rights. A `Run` value pointing at an app that needs elevation
prompts for UAC at every sign-in, which is unacceptable for a widget. A
scheduled task registered at logon with highest privileges starts elevated
without prompting, so autostart changes shape when sensors are turned on. The
switch itself needs elevation to register the task, so an unelevated instance
relaunches itself with `--sensors-on` and stands down.

That handover needed the single-instance guard to wait rather than exit at once:
the outgoing instance still holds the mutex while the new one starts, and the
new one was losing the race and quitting.

## 2026-09-23 — The card opens in two directions, not two windows
The stats started as a second window and then as a proposed flip of the first.
Both were wrong. A second window is a second thing to place, and a flip hides
the weather to show the machine when the whole point of a dashboard is seeing
them together. The card now expands twice, with a gesture each: down for the
forecast, on the face, as it always did; and right for the machine, from a tab
on the outer edge. The two are independent, so it can be showing both.

Two details the sideways expansion needed. The sky and the rain clip themselves
to the rounded card, and once a panel sits beside them their right-hand corners
are no longer the edge of anything - rounding them leaves a notch against the
divider, so both take a flag. And the tab spans both columns of the grid rather
than sitting in the weather one, or it ends up stranded against the divider
when the dashboard is open, and over the day strip when it is not.

## 2026-09-23 — One tray icon for both halves
Four icons - weather, processor, memory, network - said the same thing four
times and cost four slots in a notification area Windows 11 already hides by
default. One icon now: the temperature as the headline, the processor load as a
strip along its foot, and the rest in the tooltip. The dashboard is a click
away for anything more.

## 2026-09-23 — Cores are a grid, not a barcode
Thirteen thin full-width bars is a chart of thirteen unrelated series and reads
as a barcode. One rounded cell per core, laid out as a block that fills from the
bottom, reads as one object with thirteen parts - which is what a processor is.
The shape of the block answers the question people actually have: idling, busy
on one thread, or pinned. Shape taken from the dot-matrix and rounded-cell grids
in the references the user sent.

## 2026-09-23 — Porting a Python loop that edits its own list
`rain.py` walks `self.drops` while `_absorb` rebinds the list and `_shed`
appends to it. Python tolerates both; C# throws on the first frame, and because
this is a WinExe with no console the whole preview run died silently after
three files with nothing to show for it. The port walks a snapshot and marks
drops gone instead of rebuilding the list mid-walk.

The other porting trap in the same file: the drops take their colour from the
bottom of the dome, and the call that sets it ran before the sky had been told
about the new condition, so rain fell in the colour of the weather it was
replacing - orange water on a grey day.

## 2026-09-23 — A collapsed column still has a height
Closing the dashboard left the weather card as tall as the panel it had just
hidden. A Border with `ClipToBounds` and an animated width still measures its
child, so the grid row stayed as tall as the stats panel while showing none of
it. Width zero is not absence; `Visibility.Collapsed` is, and the close
animation sets it when it finishes.

## 2026-09-23 — Opening the dashboard walks the card to the middle
The dashboard is twice the width of the card. Opening it where the card
happens to be sitting pushes half of it off the right of the screen, which is
exactly where people park a weather widget. The window now animates its own
Left and Top to the centre of the work area while the panel grows, and returns
to where the user left it when it closes. Knowing where the middle is means
knowing the finished size first, so the panel is opened for a single layout
pass, measured, and shut again before anything is animated - the same trick the
week expansion needs for its height.

## 2026-09-23 — The settings window is drawn, not themed
WPF's checkbox, combo box and slider each bring the system theme with them:
grey boxes and blue highlights beside a card made of gradients and pills. The
window is now frameless and rounded like the card, and its controls - switch,
segmented control, slider - are drawn from the same tokens. The scrollbar is
the one part that has to be a template, and it is parsed from markup: building
one with FrameworkElementFactory looks reasonable and takes the process down on
startup, because a Track needs parts wired to it that the factory API will not
supply.

One trap in that markup: in an interpolated raw string with `$$`, the holes are
`{{expr}}`, so `{{{colour}}}` renders as `{#FF9CA3AF}` and XAML reads the
leading brace as a markup extension. The style silently failed to parse and the
stock scrollbar stayed.

## 2026-09-23 — The settings controls are the system's, in the system's colour
The card is a picture of the sky and takes its colours from design-tokens.json,
because it has to look the same on both platforms. A settings window is not
that: it is a settings window, and the switches in it should be the ones the
user already knows how to read, in the accent colour they picked in
Personalisation.

The switch now has WinUI's geometry - a 40 by 20 track, a 12 pixel knob inset
by four, an outline when off and the accent fill with a white knob when on, and
a knob that swells under the pointer. The accent comes from
`UISettings.GetColorValue`, which is exactly what the Settings app uses, with
the DWM registry value as a fallback and Windows blue as a last resort. The
sliders take the same colour, because a window of accent-coloured switches and
brand-coloured sliders reads as two designs.

## 2026-09-23 — Two columns, so the window fits the screen
Eighteen rows in one column made a window taller than a laptop screen, and a
settings window that has to be scrolled is a settings window where half the
options are invisible. Places and Behaviour on the left, Appearance and System
on the right: 672 by 427 at the default size, which fits anything. The scroller
stays as a floor for very short screens, with nothing to do on a normal one.

## 2026-09-23 — Pills are for switches, rectangles for everything else
The segmented controls were fully rounded tracks with fully rounded cells, and
sitting between a search field and a list of place rows - both rounded
rectangles at about ten pixels - they read as a different family of object that
had wandered in. They are now rectangles at the same radius, with the raised
cell at seven, which is the shape the day pills on the card already use. A pill
is reserved for the one control whose whole meaning is a thing sliding from one
end to the other.

Their cells are also equalised to the widest label after layout rather than
sized to their own text, so a segmented control is a row of equal segments and
not three blobs of whatever width their words happen to be.

## 2026-09-23 — The animation cost was the subscription, not the frames
The card felt laggy and idled at nearly nine per cent of a core doing nothing
but turning a sun. Three rounds of measurement, because the first two guesses
were both wrong:

1. Blurring the sky twice a frame looked like the obvious culprit. Caching the
   blurred layer at half resolution and narrowing the invalidation to the two
   layers that actually move saved almost nothing on a clear day, because on a
   clear day the sky does not animate at all.
2. The hardware sampler looked like the next culprit. Timing every device
   showed the whole update costs 2.4 ms a second - a quarter of one per cent.
   Staggering the slow devices and caching free space is still worth having,
   especially with a cloud drive mounted, but it was not the problem either.
3. The problem was `CompositionTarget.Rendering`. Subscribing to it keeps WPF's
   render loop awake for every display frame whether the handler does anything
   or not, so throttling *inside* the handler changed nothing. A DispatcherTimer
   at the rate actually wanted halved the idle cost at a stroke.

The rate now follows what is moving: thirty frames a second for falling rain or
a cross-fade, twenty for drifting cloud, ten for a still sky. The window is
per-pixel transparent, so every frame is a full copy of it to the desktop
whether one pixel changed or all of them - which is why the rate matters far
more than the drawing does.

The drop shadow also moved off the card and onto an empty sibling behind it. A
blurred shadow hung on the card itself is re-rendered every time anything
inside moves, which with a turning sun is every frame there is.

## 2026-09-23 — About, and where the money goes
GitHub Sponsors, linked from an About panel rather than nagged about: one row
in settings, no timer, no modal, no feature held back. The app is free and says
so. The panel also carries what every app should be able to answer without
being asked - version, build date, author, where its settings live, and who the
data belongs to: Open-Meteo, NOAA SWPC, LibreHardwareMonitor, and the design
this was drawn from.

The build date is stamped in at compile time through `SourceRevisionId`, which
lands after the plus in the informational version, so About reads it from the
assembly rather than being told twice.

## 2026-09-23 — A half-written config reads as no config at all
The card came back up showing Warsaw, which is the built-in default, after a
restart on a machine whose settings file says South Lanarkshire. The file on
disk was correct and loads correctly when asked, so the failure was a moment,
not a state: `Save()` was a plain `WriteAllText`, and settings are saved on
nearly every interaction - a slider drag writes several times a second. Anything
reading the file during one of those writes gets half a config, a parse error,
and a silent fall back to defaults.

Two changes, because the second is what made it dangerous:

1. **Saves go through a temporary file and a move.** A move is atomic; a write
   is not. There is no longer a window in which the file on disk is half a
   config.
2. **An unreadable config is set aside, not replaced.** It used to fall back to
   defaults and then happily save those over the file at the next interaction,
   turning a transient read error into permanent data loss. The bad file is now
   renamed to `config.broken.json` first.

`--stats` also prints which config it loaded and what it made of it, because a
setting that silently reverts to a default is close to undiagnosable from the
outside.

## 2026-09-23 — Cores are lit, not filled
The grid of cells that fill from the bottom was still wrong. At fifteen pixels a
rising level is three or four pixels of difference nobody can read, and the
cells were wide rectangles, which reads as a bar chart lying on its side rather
than as a processor.

Square cells now, lit by load on the gauge colour scale: a pale green square is
a core doing nothing, a solid orange one is a core working. The rows are also
balanced - thirteen cores lay out as seven and six, not as twelve and one
stranded square, which is what taking as many columns as fit produces.

## 2026-09-23 — Behaving well when the world misbehaves
A batch of work aimed at the week after release rather than the demo.

**The card refreshes when the reading is probably stale**, not only every
fifteen minutes: on resume from sleep, on session unlock, and when the network
comes back. A failed fetch now retries with a backoff of 20 s, 40 s, 80 s, 160 s
and then every five minutes, instead of waiting out a full cycle — a dropped
connection usually comes back in seconds.

**A failure says something a person can act on.** It used to put a truncated
exception message in the date line, which is developer output in a user-facing
slot. It now maps to "No connection", "No such place" or "The service did not
answer", keeps the last good reading on screen rather than blanking it, and
notes the problem beside the date. The exception itself goes to the log.

**A remembered position is checked against the screens that exist.** Unplug the
monitor the card was on and the saved coordinates put it somewhere with no
desktop under it and no way to drag it back. It now needs a quarter of the card
to land on a connected working area, or it starts fresh in the corner.

**Rain follows the rainfall.** The drops only knew "rain" or "storm"; the
forecast carries millimetres and now drives both the speed and how many drops
the glass holds. The response is deliberately gentle — drizzle is a few tenths
of a millimetre and heavy rain is a few, so a linear mapping turns a shower into
a hurricane.

**Wind follows the temperature units.** Degrees Fahrenheit next to kilometres
per hour is nobody's combination.

**The app eases off on battery**: half the frame rate, and the hardware sampler
drops from one second to two and a half. A weather widget should not be a reason
to reach for the charger.

**A first run asks Windows where it is** rather than opening on Warsaw, which is
a city the user has probably never been to. The consent prompt is the system's
own and a refusal just falls through to the default.

## 2026-09-23 — A log, and the tests worth having
`Debug.WriteLine` is invisible in a release build, which is why the card coming
back up on the default city left nothing to look at. There is now a rolling log
beside the config, capped at a quarter of a megabyte and rolled once per
session, that records the start, which config was loaded, and every failure.

And 51 tests, over the parts that are pure functions and that shared/SPEC.md
makes promises about: the WMO table, the consensus rule including the exact case
it was built for, the median, unit conversion, colour parsing for both the hex
and rgba forms the tokens file uses, the tokens loader and its scaling, and the
config — round-tripping a real file from this machine, reading one written by
the Linux port without the newer keys, and keeping the computed properties out
of it. The config tests are the ones that earn their place: that file is the
only thing in the app a user can lose.

Deliberately not tested: anything that needs a window, a network or particular
hardware. Those are checked by looking at the card, which is what the preview
renderer is for.

## 2026-09-23 — The card can be used without a mouse
It was pointer-only, and a screen reader saw an unnamed window full of unnamed
rectangles. The card now takes focus and answers keys in the directions its two
expansions open: down or space for the forecast, right for the dashboard, left
to close it, escape to hide the card. The drawn controls in settings — switch,
segmented control, slider, link row — are all tab-reachable, operable with space
or the arrows, and carry automation names, as do the day pills and the
dashboard tab.

## 2026-09-23 — The dashboard opens with the week
Opening the dashboard used to reveal the system column beside a collapsed card,
so the two halves were a full weather reading and a wall of numbers. The week
now opens with it, and closing the dashboard puts the week back the way it was
found rather than always shutting it.

The catch was the `--show-stats` switch, which opens the dashboard before the
first reading has arrived; `ShowWeek()` returns early with no forecast to put in
the list, so the week has to catch up in `Apply()` once one exists. The two
animations also have to start in the right order: the centring measurement reads
`_weekHost.ActualHeight`, so `ShowWeek()` runs after it, or the measurement's
own assignment cancels the animation it just started.

## 2026-09-23 — One accent, and it is the system's until told otherwise
The app now draws its highlights — the switches, the slider fills, the selected
day on the card, the selected cell of a segmented control — in a single accent
colour, and Settings has a row of chips to choose it: Windows' own accent first,
six presets after it, and the system colour picker last for anything else.

The default is the system accent, and that is the point of the feature rather
than a fallback for it. An app that arrives wearing its own colour over the one
the user chose for everything else has decided it is special; the setting exists
for the user who wants Horizon to be a different colour from their desktop, not
to give the app an opinion about it.

Three decisions inside it worth keeping:

**The sky is not accent-coloured.** Neither are the temperature bars, the load
gauges or the network graph. Those colours mean something — sixteen degrees is
that shade of amber on both platforms, ninety per cent load is that red — and an
accent that repainted them would be an accent that destroyed the reading. What
the accent touches is the interface: the things that are controls.

**And where it touches the card, it tints rather than fills.** The selected day
is `Mix(pill, accent, 0.12)` with its label at `0.45`, not a coloured button in
the middle of a weather card. The same tint went on the segmented control in
Settings so the two are one object.

**A colour chosen here is not a system reading.** `SystemTheme.Forget()` runs
whenever Windows reports a colour change, and it now clears only the cached
system accent; the user's choice survives it. The setting is parsed leniently —
`system`, empty, and anything that is not a colour all mean follow Windows —
because it lands in a file a user can edit by hand.

## 2026-09-23 — The units toggle was the last lozenge
`°F / °C` in the corner of the card was a fully rounded track with a fully
rounded pill inside it, left over from before the segmented control in Settings
was squared off to rounded rectangles. It was the one control in the app from a
different family, and it showed. It is now the same shape as the segmented
control and the day pills — ten outside, seven in, three of padding — with its
two cells measured and equalised, because `°F` and `°C` are not the same width
in Segoe UI and two different-sized cells read as a mistake.

## 2026-09-23 — The accent had to reach the dashboard
The first cut of the accent touched the settings controls and the selected day
pill, which meant that with the dashboard open — the state the app now opens in
— changing the colour changed nothing you could see. The section labels on both
halves of the card now carry it at half strength, and so do the two history
graphs, which were an arbitrary orange and an arbitrary blue: decoration, not a
reading. The network graph needs two distinguishable lines, so up is a darker
shade of the same colour rather than a second hue.

Still untouched, and this is the line: the gauges, the core grid, the storage
bars and the temperature bars. Those colours *are* the reading.

## 2026-09-23 — The sensors setting was recorded and then ignored
`config.sensors` was written by the toggle, read by nothing. The sampler always
opened the motherboard group, so the setting changed no behaviour at all.
Turning it off did nothing; turning it on appeared to work only because the app
had restarted elevated, which is what actually made the temperatures readable.

Three things were wrong and all three are fixed.

**The setting now decides what is opened.** `IsMotherboardEnabled` follows it,
and a sample taken with sensors off reports no temperatures, no fans and no
package power even where the driver would have answered — the CPU package
temperature arrives through the processor rather than the motherboard, and a
user who turned this off should not still be shown a number they declined.

**Turning it off no longer asks for administrator rights.** It used to relaunch
elevated for both directions, so switching the feature off meant a UAC prompt in
order to use less of the machine, and refusing the prompt left the switch stuck
on.

**And it changes on the running app, not on the next start.** The first attempt
disposed the sampler and built a second one, which looked right and was not:
LibreHardwareMonitor still holds the ring-0 handle, the second `Open()` fails
silently, and the dashboard loses the processor, the cores, the graphics and the
network along with the temperatures. The supported way is to set
`IsMotherboardEnabled` on the open `Computer`, which adds and removes the group
in place. Caught by looking at the dashboard after the toggle rather than at the
config file.

`Elevation.Relaunch` also logged its failures to `Debug.WriteLine`, which is
nowhere at all in a running build — so a refused UAC prompt and a dead switch
looked identical. It logs to the file now, as does every step of the change.

## 2026-09-23 — The off switch was the right shape in the wrong grey
Measured against WinUI at 125% DPI the geometry was already exact: a 40×20
track, a 12px knob, 4px of inset. What was wrong was the colour. The off state
took its track, outline and knob from the card's palette, and the card's `Muted`
is a blue-grey — so beside a real Windows switch it read as a different control
wearing the same shape. It now uses WinUI's own values as neutral black or
white at their alphas: `ControlAltFillColorSecondary` for the track,
`ControlStrongStrokeColorDefault` for the outline, `TextFillColorSecondary` for
the knob. The on state was already accent-filled with a white knob and is
unchanged.

## 2026-09-23 — The stats column is a stack of cards
The flat list put every heading, meter and graph on one plane, and the two
history graphs ended up reading as lines floating in the margin rather than as
part of the thing above them. Each section — processor, memory, graphics,
network, storage, temperatures — is now a rounded card with its own header row
(label on the left, the device name or the totals on the right) and its graph
inside it. It is the shape Windows uses for a settings page, which is the
nearest thing this half of the dashboard has to a convention.

The stack is vertically centred rather than top-aligned. The weather half is
taller once the week is open, and a column that stopped two thirds of the way
down read as unfinished; splitting the leftover space reads as a margin.

The cards are a shade of the panel behind them, not an outline. There is not a
single border in the weather half and there should not be one here.

## 2026-09-23 — Sparklines spread rather than scroll
The graphs were pinned to the right edge of a ninety-second window, which was
the more honest thing to do about elapsed time and looked like a fault: for the
first minute and a half of every session the card held a thumbnail-sized
squiggle in its corner. They now spread whatever samples exist across the full
width. There is no time axis on a sparkline to contradict the stretch, and no
value is reported differently either way.

## 2026-09-23 — The switch, measured rather than specified
The off state was matched to WinUI's tokens and came out too heavy. The reason
is that a token is what XAML asks for, not what it draws: the system's toggle
strokes its outline thinner than a device pixel, so
`ControlStrongStrokeColorDefault` at 0.604 alpha arrives on screen around
`#8A8A8A`. WPF's 1 DIP border covers a whole pixel at 125% and drew that token
at full strength, `#63`.

Sampled off a real Windows 11 toggle at 125%: fill `#F6F5F5`, outline
`#8A8A8A`, knob `#5E5D5D`. Ours now renders `#F1F2F4`, `#949596`, `#5C5C5D` —
within a couple of levels on all three, on a page that is itself a slightly
different white. The lesson is the general one: match the pixels, not the
token.

## 2026-09-23 — And then the outline came off anyway
The measured match was right about the numbers and wrong about the question.
Sampling the reported screenshot confirmed the outline was rendering at
`#9A9B9C`, a few levels off Windows' own `#8A8A8A` — so the objection was not
that it failed to match Windows. It was that it had an outline at all.

Nothing else in either window has a border: not the segmented control, not the
search field, not the place rows, not the cards in the dashboard, not the day
pills. An outlined pill among them reads as the one control that came from
somewhere else, which is the opposite of what matching the system was for.

So the off state is now a filled pill with no stroke, at a stronger fill than
Windows uses under its border — `#E1E2E3` — because with nothing outlining it
the fill has to carry the shape. The knob keeps the measured `#5E5D5D`; that
part was never the problem. Both states are now the same object in two colours,
which is what the control was always meant to be.

The general lesson, which cost three rounds: "make it match the system" and
"make it look right here" are different instructions, and when they disagree
the second one wins. Measuring settled what the pixels were. It could not
settle what they should have been.

## 2026-12-01 — A macOS port again, on Open-Meteo, after the App Store rejection
Version 1.0 (2) of the lost Mac app was rejected on 8 Oct 2026: "Use My
Location" did nothing on the reviewer's Mac (2.1a), and WeatherKit attribution
was not shown (5.2.5). With no source left, the fix is a new SwiftUI app in
`macos/`, written from SPEC.md like the other two ports.
- **Open-Meteo, not WeatherKit.** The same sky as Linux and Windows, no key, and
  5.2.5 no longer applies. Attribution to Open-Meteo (CC BY 4.0) is in the week
  view, Settings and the menu. Open-Meteo's free tier is non-commercial: fine for
  a free app, a commercial plan if Horizon is ever sold.
- **Location is never silent.** Sandbox location entitlement and both usage
  strings, one long-lived `CLLocationManager`, a deadline on every wait, and a
  message with a way out for every failure. Reverse geocoding goes to Apple's
  `CLGeocoder` rather than Nominatim: no extra third party in the privacy policy.
- **A plain floating window plus a menu bar item**, macOS 15 for
  `.windowStyle(.plain)` and `WindowDragGesture`. Desktop pinning, widgets and
  the briefing wait for a later version.
- **The weather in the dome is a Metal shader**, not drawn shapes. Ellipse
  clouds and line rain looked cheap; domain-warped noise lit from the sun's side
  gives clouds with bright tops and shaded bellies, and rain, snow, fog,
  lightning and stars are functions of pixel and clock, so there is no particle
  state. Conditions are a set of numbers (coverage, darkness, rain...) that
  blend, so a cross-fade thins the cloud instead of swapping pictures. Meshy
  (3D) was considered and rejected: meshes read as foam, and a widget should not
  run a 3D scene.
- **Consensus tie-break.** When the wet conditions tie, the more serious one
  wins (storm, snow, rain, fog). Windows takes whichever came first; a tie
  between majority-wet conditions needs at least four wet votes out of five
  split two and two, which is rare enough to leave the ports as they are.
