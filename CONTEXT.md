# Horizon — context

## What this is
A hobby cross-platform rebuild of Horizon, the macOS weather widget, for
Ubuntu/Debian, Windows and, again, macOS.

## Why it is being rebuilt
The original was written on a Mac that has since been returned. No source
survived — only the public support repo,
<https://github.com/bartoszmilewski-engineeringsupport/horizon>, which is
documentation only (1 commit, no code). Everything here is written from scratch.

## Target platforms
- **Linux**: Ubuntu 26.04, GNOME Shell 50.1, **Wayland**. GTK4 + libadwaita.
- **Windows**: WPF on .NET 8. **Working**, and currently well ahead of Linux —
  it has the system dashboard, several saved places, the multi-model reading,
  the redesigned settings and an accent colour that follows the desktop.
  `PARITY.md` is the catch-up list for Linux, and **Linux is the next piece of
  work**.

- **macOS**: SwiftUI, macOS 15+, App Store. **Rebuilt 2026-12-01** in `macos/`
  after Apple rejected the lost 1.0; uses Open-Meteo, not WeatherKit. What to
  send Apple is in `macos/APP-REVIEW.md`.

## Where to start on Linux
`PARITY.md`, end to end. It is the whole catch-up list with file and function
pointers, ordered by what to do first, and §6 and §6a carry the lessons that
cost the most to learn on Windows. §1.1 is a live crash in `app.py`.

## The three documents that matter
- `shared/SPEC.md` — the cross-platform contract. Anything in it is shared
  behaviour; anything not in it is free to be platform-idiomatic.
- `PARITY.md` — what Linux needs so the two ports stay one product.
- `decisions-log.md` — why anything is the way it is, dated.

## Constraints that shaped the design
- **WeatherKit is Apple-only.** Replaced by Open-Meteo (free, keyless).
  NOAA SWPC still serves the aurora data the Mac version used.
- **Mutter implements no layer-shell protocol.** On GNOME Wayland an app
  cannot pin itself to the wallpaper or set itself always-on-top. The card is a
  frameless floating window the user places; the compositor moves it via
  `Gtk.WindowHandle`. True desktop-pinning would need a GNOME Shell extension
  (the way the installed `azclock@azclock.gitlab.com` does it), or an X11 session.
- **libayatana-appindicator is GTK3.** GTK3 and GTK4 cannot share a process, so
  the tray is a second process driving the card over D-Bus.
- **Temperatures cost a kernel driver on Windows and nothing on Linux.** Windows
  needs LibreHardwareMonitor and administrator rights, which is why autostart
  there becomes a scheduled logon task; Linux reads `/sys/class/hwmon` as the
  user.
- **Build output lives off the Google Drive folder on Windows.** That filesystem
  refuses the memory-mapped write the .NET SDK uses to stamp the icon into the
  exe.
