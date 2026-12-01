import AppKit
import CoreLocation
import Observation
import ServiceManagement
import os

let log = Logger(subsystem: "com.bartoszmilewski.Horizon", category: "app")

/// Everything the card, the menu and Settings share.
@MainActor
@Observable
final class AppModel {
    static let shared = AppModel()

    private(set) var config = Config.load()
    private(set) var forecast: Forecast?
    private(set) var loading = false
    private(set) var weatherError: String?

    /// "Use My Location" is never silent: while it works the card says so, and
    /// when it fails the card says why and what to do.
    private(set) var locating = false
    private(set) var locationError: LocationProvider.LocationError?

    /// Whether Horizon opens at login. Not kept in config.json: macOS holds
    /// the answer, and the user can change it in System Settings at any time.
    private(set) var loginStatus: SMAppService.Status = SMAppService.mainApp.status
    private(set) var loginError: String?

    var selectedDay = 0
    var expanded = false

    @ObservationIgnored private let location = LocationProvider()
    @ObservationIgnored private var refreshTask: Task<Void, Never>?
    @ObservationIgnored private var timer: Timer?

    var place: Place? { config.activePlace }
    var units: String { config.units }
    var theme: String { config.theme }
    var usesSystemLocation: Bool { config.useSystemLocation }
    var showInDock: Bool { config.showInDock }
    var glass: Double { config.glass }
    var savedPosition: CGPoint? { config.position }

    init() {
        // Refresh every 15 minutes (shared/SPEC.md); a failure leaves the last reading up.
        location.onLateAuthorization = { [weak self] in
            guard let self, case .noAnswerToPrompt = self.locationError else { return }
            Task { await self.useMyLocation() }
        }
        timer = Timer.scheduledTimer(withTimeInterval: 15 * 60, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.refresh() }
        }
        if config.useSystemLocation, location.isAuthorized {
            // Already allowed: follow the Mac if it has moved, quietly.
            Task { await useMyLocation(quietly: true) }
        }
        refresh()
        #if DEBUG
        // For testing the location flow from a script: -HorizonAutoLocate YES
        if UserDefaults.standard.bool(forKey: "HorizonAutoLocate") {
            Task { await useMyLocation() }
        }
        #endif
    }

    #if DEBUG
    /// A model with a fixed reading and no network, for previews and rendered stills.
    init(preview forecast: Forecast?, place: Place?, units: String = "C") {
        config = Config()
        config.city = place?.name
        config.latitude = place?.latitude
        config.longitude = place?.longitude
        config.units = units
        self.forecast = forecast
    }

    /// A made-up week, shown but never saved, for scripted window checks.
    func showDemoWeekIfEmpty() {
        guard forecast == nil else { return }
        let start = Calendar.current.startOfDay(for: Date())
        let days = (0..<7).map { index in
            Day(date: start.addingTimeInterval(Double(index) * 86_400),
                condition: ["partly", "rain", "cloudy", "sunny", "storm", "snow", "fog"][index],
                highC: 14 - Double(index), lowC: 6, rainChance: 20, sunrise: nil, sunset: nil)
        }
        forecast = Forecast(currentC: 13, currentCondition: "partly", feelsLikeC: 12, humidity: 70,
                            windKmh: 10, days: days, timeZone: .current, fetched: Date())
    }

    func previewLocationState(locating: Bool, error: LocationProvider.LocationError?) {
        self.locating = locating
        self.locationError = error
    }
    #endif

    // MARK: Weather

    func refresh() {
        guard let place else { return }
        refreshTask?.cancel()
        loading = true
        refreshTask = Task {
            defer { if !Task.isCancelled { loading = false } }
            do {
                let fresh = try await WeatherService.forecast(latitude: place.latitude,
                                                              longitude: place.longitude)
                guard !Task.isCancelled, place == self.place else { return }
                forecast = fresh
                weatherError = nil
                if selectedDay >= fresh.days.count { selectedDay = 0 }
            } catch is CancellationError {
            } catch {
                guard !Task.isCancelled else { return }
                log.error("weather: \(place.name, privacy: .private) (\(place.latitude, privacy: .private), \(place.longitude, privacy: .private)) failed: \(String(describing: error), privacy: .public)")
                weatherError = forecast == nil
                    ? "The weather could not be loaded. Trying again in a minute…"
                    : nil
                // Do not leave an empty card waiting for the 15-minute timer.
                if forecast == nil { retrySoon() }
            }
        }
    }

    private func retrySoon() {
        Task { [weak self] in
            try? await Task.sleep(for: .seconds(60))
            guard let self, self.forecast == nil, self.place != nil else { return }
            self.refresh()
        }
    }

    // MARK: Places

    func choose(_ newPlace: Place, fromLocation: Bool = false) {
        let changed = newPlace != place
        config.city = newPlace.name
        config.detail = newPlace.detail
        config.latitude = newPlace.latitude
        config.longitude = newPlace.longitude
        config.useSystemLocation = fromLocation
        if !fromLocation, !config.places.contains(newPlace) {
            config.places.insert(newPlace, at: 0)
            config.places = Array(config.places.prefix(8))
        }
        config.save()
        if changed {
            forecast = nil
            selectedDay = 0
        }
        refresh()
    }

    func forget(_ old: Place) {
        config.places.removeAll { $0 == old }
        config.save()
    }

    func useMyLocation(quietly: Bool = false) async {
        guard !locating else { return }
        locating = true
        locationError = nil
        defer { locating = false }
        log.info("location: requested (quietly: \(quietly))")
        do {
            let fix = try await location.locate()
            log.info("location: fix received")
            let name = await location.placeName(for: fix)
            choose(Place(name: name.name, detail: name.detail,
                         latitude: fix.coordinate.latitude, longitude: fix.coordinate.longitude),
                   fromLocation: true)
        } catch let error as LocationProvider.LocationError {
            log.info("location: failed: \(error.errorDescription ?? "?", privacy: .public)")
            if !quietly { locationError = error }
        } catch {
            if !quietly { locationError = .failed(error.localizedDescription) }
        }
    }

    func dismissLocationError() { locationError = nil }

    // MARK: Preferences

    func setUnits(_ units: String) {
        config.units = units
        config.save()
    }

    func setTheme(_ theme: String) {
        config.theme = theme
        config.save()
    }

    /// Live while the slider moves; written to disk when it is let go.
    func setGlass(_ value: Double, save: Bool) {
        config.glass = min(max(value, 0), 1)
        if save { config.save() }
    }

    func savePosition(_ topLeft: CGPoint) {
        config.position = topLeft
        config.save()
    }

    func setShowInDock(_ show: Bool) {
        config.showInDock = show
        config.save()
        Self.applyDockPolicy(show)
        // Changing the policy deactivates the app and can send its windows
        // behind others; bring Horizon back to the front.
        DispatchQueue.main.async { NSApp.activate(ignoringOtherApps: true) }
    }

    var opensAtLogin: Bool { loginStatus == .enabled || loginStatus == .requiresApproval }

    func setOpensAtLogin(_ on: Bool) {
        loginError = nil
        do {
            if on {
                try SMAppService.mainApp.register()
            } else {
                try SMAppService.mainApp.unregister()
            }
        } catch {
            loginError = on
                ? "Horizon could not be added to the login items: \(error.localizedDescription)"
                : "Horizon could not be removed from the login items: \(error.localizedDescription)"
            log.error("login item: \(error.localizedDescription, privacy: .public)")
        }
        refreshLoginStatus()
    }

    /// Read again whenever Settings opens, in case it was changed in System Settings.
    func refreshLoginStatus() {
        loginStatus = SMAppService.mainApp.status
    }

    static func applyDockPolicy(_ show: Bool) {
        NSApp.setActivationPolicy(show ? .regular : .accessory)
    }
}
