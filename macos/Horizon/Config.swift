import Foundation

/// The settings, in the JSON shape the other ports write (shared/SPEC.md,
/// Appearance settings). Keys this port does not use are kept as they were
/// read, so a config.json carried over from Linux or Windows survives a save.
struct Config {
    var city: String?
    var detail: String = ""
    var latitude: Double?
    var longitude: Double?
    var units = "C"
    var theme = "system"
    var useSystemLocation = false
    var places: [Place] = []
    /// Whether Horizon has a Dock icon; the menu bar item is always there.
    var showInDock = true
    /// Top-left corner of the card, in screen points (AppKit, origin bottom-left).
    var position: CGPoint?
    /// 0 clear glass to 1 full frost: drives the blur and the milkiness together.
    var glass = 1.0

    private var extra: [String: Any] = [:]

    var activePlace: Place? {
        guard let city, let latitude, let longitude else { return nil }
        return Place(name: city, detail: detail, latitude: latitude, longitude: longitude)
    }

    static var fileURL: URL {
        // Inside the sandbox this is the app's own container.
        let support = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        return support.appendingPathComponent("Horizon", isDirectory: true)
            .appendingPathComponent("config.json")
    }

    static func load() -> Config {
        var config = Config()
        guard let data = try? Data(contentsOf: fileURL),
              let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any] else {
            return config
        }
        config.extra = root
        config.city = root["city"] as? String
        config.detail = root["detail"] as? String ?? ""
        config.latitude = (root["latitude"] as? NSNumber)?.doubleValue
        config.longitude = (root["longitude"] as? NSNumber)?.doubleValue
        if let units = root["units"] as? String, ["C", "F"].contains(units) { config.units = units }
        if let theme = root["theme"] as? String, ["system", "light", "dark"].contains(theme) {
            config.theme = theme
        }
        config.useSystemLocation = root["use_system_location"] as? Bool ?? false
        config.showInDock = root["show_in_dock"] as? Bool ?? true
        if let glass = (root["glass"] as? NSNumber)?.doubleValue { config.glass = min(max(glass, 0), 1) }
        if let point = root["position"] as? [NSNumber], point.count == 2 {
            config.position = CGPoint(x: point[0].doubleValue, y: point[1].doubleValue)
        }
        if let places = root["places"] as? [[String: Any]] {
            config.places = places.compactMap { node in
                guard let name = node["name"] as? String,
                      let latitude = (node["latitude"] as? NSNumber)?.doubleValue,
                      let longitude = (node["longitude"] as? NSNumber)?.doubleValue else { return nil }
                return Place(name: name, detail: node["detail"] as? String ?? "",
                             latitude: latitude, longitude: longitude)
            }
        }
        return config
    }

    func save() {
        var root = extra
        func set(_ key: String, _ value: Any?) {
            if let value { root[key] = value } else { root.removeValue(forKey: key) }
        }
        set("city", city)
        set("detail", detail)
        set("latitude", latitude)
        set("longitude", longitude)
        set("units", units)
        set("theme", theme)
        set("use_system_location", useSystemLocation)
        set("show_in_dock", showInDock)
        set("glass", glass)
        // Older builds read only the blur sigma (shared/SPEC.md), so keep it in step.
        set("blur", Tokens.shared.blurSigma * glass)
        set("position", position.map { [Double($0.x), Double($0.y)] })
        set("places", places.map {
            ["name": $0.name, "detail": $0.detail, "latitude": $0.latitude, "longitude": $0.longitude] as [String: Any]
        })
        do {
            try FileManager.default.createDirectory(at: Self.fileURL.deletingLastPathComponent(),
                                                    withIntermediateDirectories: true)
            let data = try JSONSerialization.data(withJSONObject: root,
                                                  options: [.prettyPrinted, .sortedKeys])
            try data.write(to: Self.fileURL, options: .atomic)
        } catch {
            NSLog("horizon: could not save settings: \(error.localizedDescription)")
        }
    }
}
