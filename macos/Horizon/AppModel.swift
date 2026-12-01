import AppKit
import CoreLocation
import Observation
import os

let log = Logger(subsystem: "com.bartoszmilewski.Horizon", category: "app")

/// Everything the card, the menu and Settings share.
@MainActor
@Observable
final class AppModel {
    private(set) var config = Config.load()
    private(set) var forecast: Forecast?
    private(set) var loading = false
    private(set) var weatherError: String?

    /// "Use My Location" is never silent: while it works the card says so, and
    /// when it fails the card says why and what to do.
    private(set) var locating = false
    private(set) var locationError: LocationProvider.LocationError?

    var selectedDay = 0
    var expanded = false

    @ObservationIgnored private let location = LocationProvider()
    @ObservationIgnored private var refreshTask: Task<Void, Never>?
    @ObservationIgnored private var timer: Timer?

    var place: Place? { config.activePlace }
    var units: String { config.units }
    var theme: String { config.theme }
    var usesSystemLocation: Bool { config.useSystemLocation }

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
                weatherError = forecast == nil
                    ? "The weather could not be loaded. Check the connection and try Refresh."
                    : nil
            }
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
}
