# Horizon for macOS: resubmission after the October 2026 rejection

Submission `76faadb1-6125-456d-99cc-eaf2f7133747`, version 1.0 (2), reviewed 8 Oct 2026
on a MacBook Pro 14" with macOS 27.0. Two findings:

| Guideline | Finding | What changed |
|---|---|---|
| 2.1(a) | "Use My Location" showed no response | Rewritten (see below). Shows progress, then the place or a clear message |
| 5.2.5 | WeatherKit attribution not shown | The app no longer uses WeatherKit. Weather comes from Open-Meteo, credited in the app |

The 1.0 (2) source was lost with the returned Mac. This is a new app written
from `shared/SPEC.md`, as the Linux and Windows ports were. Build 3 onward.

## Why "Use My Location" was silent, and what this build does

On macOS every way this fails is silent unless the app says something:

- a sandboxed app without `com.apple.security.personal-information.location`
  is never asked and never told;
- without `NSLocationUsageDescription` / `NSLocationWhenInUseUsageDescription`
  macOS shows no prompt;
- a `CLLocationManager` held in a local variable is gone before its delegate is called;
- a denial, or no fix, that is not reported looks exactly like a dead button.

This build has the entitlement and both strings (checked in the built
Info.plist and signature), owns one manager for the life of the app
(`LocationProvider.swift`), puts a deadline on every wait (2 minutes for the
prompt, 20 seconds for a fix), and turns every outcome into either the place
on the card or a panel that says what happened, with buttons to open System
Settings or search for a city instead.

## Before uploading

1. The bundle identifier, `com.bartoszmilewski.Horizon`, is the App Store
   Connect record of the rejected app (confirmed 2026-12-01). Builds 1 and 2 are
   taken, so the project starts at build 3.
2. Test as a reviewer would, from a clean state:
   ```bash
   tccutil reset Location com.bartoszmilewski.Horizon
   ```
   Delete `~/Library/Containers/com.bartoszmilewski.Horizon`, run a **Release**
   build (Product, Archive, then Distribute, Copy App), click Use My Location,
   and try both Allow and Don't Allow. Also try with Location Services off.
3. Record the screen while doing it (Shift-Command-5). App Review asked for a
   recording in the Notes for future submissions.

## Text for App Review Information, Notes

> This build answers both points of the review of version 1.0 (2).
>
> 2.1(a), Use My Location: fixed. On first use the app asks for location
> permission. While it looks, the card says "Finding your location…", then shows
> the weather for that place. If permission is denied, Location Services are off
> or no position can be found, the card says so and offers to open System
> Settings or to search for a city. Use My Location is on the first screen, in
> the menu bar menu and in Settings. A screen recording is attached.
>
> 5.2.5, WeatherKit: the app does not use WeatherKit or Apple Weather data.
> Forecasts come from Open-Meteo (open-meteo.com), credited in the app under the
> 7-day forecast, in Settings and in the menu bar menu.

## Reply to the rejection message (Resolution Center)

> Hello, thank you for the review. Build 3 fixes Use My Location: it now asks
> for permission, shows progress and reports any failure with a way forward. On
> 5.2.5: the app does not use WeatherKit; weather data comes from Open-Meteo,
> which is credited in the app. This is also noted in App Review Information.
> A screen recording is attached to the new submission.

## Store listing to update

- **Privacy policy** (`privacy.md` at the repo root) now names Open-Meteo, not Apple Weather.
- **App Privacy** in App Store Connect: location is used for app functionality,
  not linked to the user, not used for tracking. Nothing else is collected.
- Remove any screenshot or description text that mentions Apple Weather,
  widgets, the morning briefing or a photo behind the glass: this build does
  not have them yet.
