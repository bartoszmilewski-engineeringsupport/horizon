import SwiftUI

@main
struct HorizonApp: App {
    @State private var model = AppModel()

    var body: some Scene {
        Window("Horizon", id: "card") {
            CardView()
                .environment(model)
                .preferredColorScheme(colorScheme)
        }
        .windowStyle(.plain)
        .windowResizability(.contentSize)
        .defaultPosition(.topTrailing)
        .commands {
            CommandGroup(replacing: .newItem) {}
            CommandGroup(after: .appInfo) {
                Button("Refresh") { model.refresh() }
                    .keyboardShortcut("r")
            }
        }

        MenuBarExtra {
            MenuContent()
                .environment(model)
        } label: {
            MenuBarLabel(model: model)
        }

        Settings {
            SettingsView()
                .environment(model)
                .preferredColorScheme(colorScheme)
        }
    }

    private var colorScheme: ColorScheme? {
        switch model.theme {
        case "light": .light
        case "dark": .dark
        default: nil
        }
    }
}

/// The icon beside the clock, with the temperature next to it.
struct MenuBarLabel: View {
    let model: AppModel

    var body: some View {
        if let forecast = model.forecast {
            Image(systemName: Self.symbol(forecast.currentCondition))
            Text("\(displayTemperature(forecast.currentC, units: model.units))°")
        } else {
            Image(systemName: "cloud.sun")
        }
    }

    static func symbol(_ condition: String) -> String {
        switch condition {
        case "sunny": "sun.max"
        case "partly": "cloud.sun"
        case "rain": "cloud.rain"
        case "snow": "cloud.snow"
        case "storm": "cloud.bolt.rain"
        case "fog": "cloud.fog"
        default: "cloud"
        }
    }
}

struct MenuContent: View {
    @Environment(AppModel.self) private var model
    @Environment(\.openWindow) private var openWindow
    @Environment(\.openSettings) private var openSettings

    var body: some View {
        Button("Show Card") {
            openWindow(id: "card")
            NSApp.activate(ignoringOtherApps: true)
        }
        Button(model.locating ? "Finding Your Location…" : "Use My Location") {
            openWindow(id: "card")
            NSApp.activate(ignoringOtherApps: true)
            Task { await model.useMyLocation() }
        }
        .disabled(model.locating)

        if !model.config.places.isEmpty {
            Divider()
            ForEach(model.config.places) { place in
                Button {
                    model.choose(place)
                } label: {
                    if place == model.place && !model.usesSystemLocation {
                        Text("✓ \(place.name)")
                    } else {
                        Text(place.name)
                    }
                }
            }
        }

        Divider()
        Button("Refresh") { model.refresh() }
            .disabled(model.place == nil)
        Button("Settings…") {
            NSApp.activate(ignoringOtherApps: true)
            openSettings()
        }
        .keyboardShortcut(",")
        Divider()
        Link("Weather data by Open-Meteo.com", destination: URL(string: "https://open-meteo.com/")!)
        Divider()
        Button("Quit Horizon") { NSApp.terminate(nil) }
            .keyboardShortcut("q")
    }
}
