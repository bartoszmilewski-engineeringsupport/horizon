import AppKit
import CoreLocation

/// Where the Mac is.
///
/// Version 1.0 of the Mac app was rejected because "Use My Location" did
/// nothing on the reviewer's Mac. Every way that can happen on macOS ends in
/// silence: a sandboxed app without the location entitlement is never asked,
/// a missing usage string means no prompt is shown, a manager held in a local
/// variable is gone before its delegate is called, and a denial that is not
/// reported looks exactly like a dead button. So here:
///
/// - the entitlement and both usage strings are in the build (see the project);
/// - the manager is owned for the life of the app;
/// - every wait has a deadline, and every way out is a `LocationError` with a
///   sentence the card puts on screen.
@MainActor
final class LocationProvider: NSObject, CLLocationManagerDelegate {
    enum LocationError: LocalizedError {
        case servicesOff
        case denied
        case restricted
        case noAnswerToPrompt
        case timedOut
        case failed(String)

        var errorDescription: String? {
            switch self {
            case .servicesOff:
                "Location Services are turned off. Turn them on in System Settings, Privacy & Security, Location Services, or search for a city instead."
            case .denied:
                "Horizon is not allowed to use your location. Allow it in System Settings, Privacy & Security, Location Services, or search for a city instead."
            case .restricted:
                "Location access is restricted on this Mac. Search for a city instead."
            case .noAnswerToPrompt:
                "Horizon is still waiting for permission to use your location. Answer the macOS prompt, or search for a city instead."
            case .timedOut:
                "Your Mac could not work out where it is. Check that Wi-Fi is on, or search for a city instead."
            case .failed(let reason):
                "Your location could not be found: \(reason)"
            }
        }

        /// Whether System Settings is where this gets fixed.
        var opensSettings: Bool {
            switch self {
            case .servicesOff, .denied: true
            default: false
            }
        }
    }

    private let manager = CLLocationManager()
    private var authorizationWaiters: [CheckedContinuation<CLAuthorizationStatus, Never>] = []
    private var fixWaiter: CheckedContinuation<CLLocation, Error>?
    private var fixRequest = 0

    /// Called when permission is granted with nobody waiting for it: the user
    /// answered the prompt after the app had stopped waiting.
    var onLateAuthorization: (() -> Void)?

    override init() {
        super.init()
        manager.delegate = self
        // City-level accuracy is all a weather card needs, and it lets the
        // system answer from Wi-Fi without waiting for anything better.
        manager.desiredAccuracy = kCLLocationAccuracyKilometer
    }

    var isAuthorized: Bool {
        switch manager.authorizationStatus {
        case .authorizedAlways, .authorized: true
        default: false
        }
    }

    /// The current position, asking for permission first if it has never been asked.
    func locate() async throws -> CLLocation {
        // Apple warns against calling this on the main thread: it can block.
        let enabled = await Task.detached { CLLocationManager.locationServicesEnabled() }.value
        guard enabled else { throw LocationError.servicesOff }

        var status = manager.authorizationStatus
        if status == .notDetermined {
            status = await authorization(within: 120)
        }
        switch status {
        case .denied: throw LocationError.denied
        case .restricted: throw LocationError.restricted
        case .notDetermined: throw LocationError.noAnswerToPrompt
        default: break
        }
        return try await fix(within: 20)
    }

    /// A short place name for coordinates, from Apple's geocoder.
    func placeName(for location: CLLocation) async -> (name: String, detail: String) {
        let placemark = try? await CLGeocoder().reverseGeocodeLocation(location).first
        let name = placemark?.locality ?? placemark?.subAdministrativeArea
            ?? placemark?.administrativeArea ?? placemark?.name ?? "Current Location"
        let detail = [placemark?.administrativeArea, placemark?.country]
            .compactMap { $0 }.filter { !$0.isEmpty && $0 != name }.joined(separator: ", ")
        return (name, detail)
    }

    static func openLocationSettings() {
        let address = "x-apple.systempreferences:com.apple.preference.security?Privacy_LocationServices"
        if let url = URL(string: address) { NSWorkspace.shared.open(url) }
    }

    // MARK: Waiting, always with a deadline

    private func authorization(within seconds: Double) async -> CLAuthorizationStatus {
        await withCheckedContinuation { continuation in
            authorizationWaiters.append(continuation)
            // The app must be in front for macOS to show its prompt.
            NSApp.activate(ignoringOtherApps: true)
            manager.requestWhenInUseAuthorization()
            Task { @MainActor [weak self] in
                try? await Task.sleep(for: .seconds(seconds))
                self?.finishAuthorization(.notDetermined)
            }
        }
    }

    private func finishAuthorization(_ status: CLAuthorizationStatus) {
        let waiters = authorizationWaiters
        authorizationWaiters.removeAll()
        waiters.forEach { $0.resume(returning: status) }
    }

    private func fix(within seconds: Double) async throws -> CLLocation {
        // A request already in flight is superseded, not left hanging.
        finishFix(.failure(LocationError.timedOut))
        fixRequest += 1
        let request = fixRequest
        return try await withCheckedThrowingContinuation { continuation in
            fixWaiter = continuation
            manager.requestLocation()
            Task { @MainActor [weak self] in
                try? await Task.sleep(for: .seconds(seconds))
                // The deadline of an earlier request must not end a newer one.
                guard let self, self.fixRequest == request else { return }
                self.finishFix(.failure(LocationError.timedOut))
            }
        }
    }

    private func finishFix(_ result: Result<CLLocation, Error>) {
        guard let waiter = fixWaiter else { return }
        fixWaiter = nil
        waiter.resume(with: result)
    }

    // MARK: CLLocationManagerDelegate (called on the main thread, which made the manager)

    nonisolated func locationManagerDidChangeAuthorization(_ manager: CLLocationManager) {
        let status = manager.authorizationStatus
        MainActor.assumeIsolated {
            guard status != .notDetermined else { return }
            if authorizationWaiters.isEmpty, status == .authorizedAlways || status == .authorized {
                onLateAuthorization?()
            }
            finishAuthorization(status)
        }
    }

    nonisolated func locationManager(_ manager: CLLocationManager, didUpdateLocations locations: [CLLocation]) {
        guard let location = locations.last else { return }
        MainActor.assumeIsolated { finishFix(.success(location)) }
    }

    nonisolated func locationManager(_ manager: CLLocationManager, didFailWithError error: Error) {
        let failure: LocationError
        if let code = (error as? CLError)?.code {
            switch code {
            case .denied: failure = .denied
            case .locationUnknown: failure = .timedOut
            default: failure = .failed(error.localizedDescription)
            }
        } else {
            failure = .failed(error.localizedDescription)
        }
        MainActor.assumeIsolated { finishFix(.failure(failure)) }
    }
}
