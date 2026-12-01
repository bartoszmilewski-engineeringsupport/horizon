import SwiftUI

final class AppDelegate: NSObject, NSApplicationDelegate {
    func applicationWillFinishLaunching(_ notification: Notification) {
        // Before any window shows, so a hidden Dock icon never flashes up.
        var showInDock = Config.load().showInDock
        #if DEBUG
        // For checking from a script without touching the saved settings.
        if UserDefaults.standard.object(forKey: "HorizonShowInDock") != nil {
            showInDock = UserDefaults.standard.bool(forKey: "HorizonShowInDock")
        }
        #endif
        AppModel.applyDockPolicy(showInDock)
    }

    func applicationDidFinishLaunching(_ notification: Notification) {
        MainActor.assumeIsolated { CardWindow.shared.show(model: AppModel.shared) }
    }

    /// Clicking the Dock icon brings the card back.
    func applicationShouldHandleReopen(_ sender: NSApplication, hasVisibleWindows: Bool) -> Bool {
        MainActor.assumeIsolated { CardWindow.shared.show(model: AppModel.shared) }
        return true
    }

    /// Hiding the card is not quitting; only Quit in the menu ends the app.
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { false }
}

@main
struct HorizonApp: App {
    @NSApplicationDelegateAdaptor(AppDelegate.self) private var delegate
    @State private var model = AppModel.shared

    var body: some Scene {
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
        .commands {
            CommandGroup(replacing: .newItem) {}
            CommandGroup(after: .appInfo) {
                Button("Refresh") { model.refresh() }
                    .keyboardShortcut("r")
            }
            CommandGroup(replacing: .windowList) {
                Button(CardWindow.shared.isVisible ? "Hide Card" : "Show Card") {
                    CardWindow.shared.toggle(model: model)
                }
                .keyboardShortcut("0")
            }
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
    @Environment(\.openSettings) private var openSettings

    var body: some View {
        Button(CardWindow.shared.isVisible ? "Hide Card" : "Show Card") {
            CardWindow.shared.toggle(model: model)
        }
        Button(model.locating ? "Finding Your Location…" : "Use My Location") {
            CardWindow.shared.show(model: model)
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
