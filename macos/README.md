# Horizon for macOS

SwiftUI, macOS 15 or later, sandboxed for the Mac App Store. A rebuild of the
lost 1.0 written from `../shared/SPEC.md`; see `APP-REVIEW.md` for why it
exists and what to send Apple.

```
Horizon/
  HorizonApp.swift        the menu bar item, Settings, and the app delegate
  CardWindow.swift        the card's AppKit window: top edge fixed while the week
                          opens and folds, position remembered, theme
  AppModel.swift          state shared by all three; refresh every 15 minutes
  LocationProvider.swift  Use My Location: permission, fix, deadlines, messages
  WeatherService.swift    Open-Meteo forecast, the five-model reading, place search
  Config.swift            config.json in the SPEC's shape, in the app container
  Tokens.swift            reads ../shared/design-tokens.json (copied into the bundle)
  SkyView.swift           dome drawn twice (sharp, then blurred under the glass)
  WeatherSky.metal        the weather in the dome: noise clouds, rain, snow, fog,
                          lightning, stars; parameters blend for cross-fades
  CardView.swift          the card, day strip, week, location panel, glyphs
  SettingsView.swift      places, units, theme, attribution
HorizonTests/
  WeatherRulesTests       the shared WMO and consensus rules, rounding, tokens
  RenderPreviewsTests     renders every state to PNG, attached to the test result
```

## Build and test

Open `Horizon.xcodeproj` in Xcode, or:

```bash
xcodebuild -project Horizon.xcodeproj -scheme Horizon -derivedDataPath ~/Library/Developer/Horizon test
```

Keep derived data off OneDrive, as on Windows. Rendered stills: run the tests
with `-resultBundlePath r.xcresult`, then
`xcrun xcresulttool export attachments --path r.xcresult --output-path previews`.
(ImageRenderer cannot draw scroll views, links or spinners, so the day strip,
the attribution link and the progress spinner are missing or yellow in the stills, not in the app.)

To try the location flow from a clean state:

```bash
tccutil reset Location com.bartoszmilewski.Horizon
```

A Debug build launched with `-HorizonAutoLocate YES` presses Use My Location
by itself; `log show --info --predicate 'subsystem == "com.bartoszmilewski.Horizon"'`
shows each step.

## Not in this build yet

Compared with the lost 1.0: widgets, desktop-level pinning, the morning
briefing, a photo behind the glass, aurora, rain on the glass and card sizes.
The Windows port is the reference for the last three.
