import Foundation

struct Day: Identifiable, Equatable {
    let date: Date
    let condition: String
    let highC: Double
    let lowC: Double
    let rainChance: Int
    let sunrise: Date?
    let sunset: Date?
    var id: Date { date }
}

struct Forecast: Equatable {
    let currentC: Double
    let currentCondition: String
    let feelsLikeC: Double
    let humidity: Int
    let windKmh: Double
    let days: [Day]
    /// The place's own time zone, so "Tue, Sep 22" is the date where the weather is.
    let timeZone: TimeZone
    let fetched: Date
}

struct Place: Codable, Hashable, Identifiable {
    var name: String
    var detail: String
    var latitude: Double
    var longitude: Double
    var id: String { "\(name)|\(latitude)|\(longitude)" }
}

enum WeatherError: LocalizedError {
    case noSuchPlace(String)
    case badResponse

    var errorDescription: String? {
        switch self {
        case .noSuchPlace(let name): "No place called \u{201C}\(name)\u{201D} was found."
        case .badResponse: "The weather service sent an answer Horizon could not read."
        }
    }
}

/// Weather from Open-Meteo: keyless, and the same source the Linux and
/// Windows ports use, so the three show the same sky (shared/SPEC.md).
enum WeatherService {
    private static let forecastURL = URL(string: "https://api.open-meteo.com/v1/forecast")!
    private static let geocodeURL = URL(string: "https://geocoding-api.open-meteo.com/v1/search")!

    private static let session: URLSession = {
        let configuration = URLSessionConfiguration.default
        configuration.timeoutIntervalForRequest = 15
        configuration.httpAdditionalHeaders = ["User-Agent": "Horizon/1.1 (macOS weather card)"]
        return URLSession(configuration: configuration)
    }()

    // MARK: WMO code -> condition key (shared/SPEC.md; all ports must agree)

    static func condition(forCode code: Int) -> String {
        switch code {
        case 0, 1: "sunny"
        case 2: "partly"
        case 3: "cloudy"
        case 45, 48: "fog"
        case 51...57, 61...67, 80...82: "rain"
        case 71...77, 85, 86: "snow"
        case 95, 96, 99: "storm"
        default: "cloudy"
        }
    }

    // MARK: The reading on the face of the card

    /// Global models, polled together so no single one can be wrong on its own.
    static let consensusModels = ["ecmwf_ifs025", "gfs_seamless", "icon_seamless",
                                  "gem_seamless", "ukmo_seamless"]

    /// A majority must agree something is falling before the card says so;
    /// otherwise median cloud cover decides, because the WMO code cannot tell
    /// a few cumulus from a grey lid.
    static func conditionFrom(codes: [Int], cloudCover: Double, precipitation: Double) -> String {
        let wet = codes.map(condition(forCode:)).filter { ["rain", "snow", "storm", "fog"].contains($0) }
        if !codes.isEmpty, wet.count * 2 > codes.count {
            let counts = Dictionary(grouping: wet, by: { $0 }).mapValues(\.count)
            // Ties go to the more serious weather, so two ports never disagree on order.
            let severity = ["storm", "snow", "rain", "fog"]
            return severity.max { (counts[$0] ?? 0, -severity.firstIndex(of: $0)!) <
                                  (counts[$1] ?? 0, -severity.firstIndex(of: $1)!) }!
        }
        if precipitation >= 0.1 { return "rain" }
        return cloudCover < 20 ? "sunny" : cloudCover < 60 ? "partly" : "cloudy"
    }

    static func median(_ values: [Double]) -> Double {
        let sorted = values.filter { !$0.isNaN }.sorted()
        guard !sorted.isEmpty else { return 0 }
        let middle = sorted.count / 2
        return sorted.count % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2
    }

    private struct ModelNow: Decodable {
        struct Current: Decodable {
            let temperature_2m: Double?
            let weather_code: Int?
            let cloud_cover: Double?
            let precipitation: Double?
        }
        let current: Current
    }

    private static func consensusNow(latitude: Double, longitude: Double)
        async -> (temperature: Double, condition: String, precipitation: Double)? {
        let answers = await withTaskGroup(of: ModelNow.Current?.self) { group in
            for model in consensusModels {
                group.addTask {
                    let reply: ModelNow? = try? await get(forecastURL, [
                        "latitude": String(latitude), "longitude": String(longitude),
                        "current": "temperature_2m,weather_code,cloud_cover,precipitation",
                        "models": model, "timezone": "auto",
                    ])
                    guard let current = reply?.current, current.cloud_cover != nil,
                          current.temperature_2m != nil else { return nil }
                    return current
                }
            }
            var collected: [ModelNow.Current] = []
            for await answer in group { if let answer { collected.append(answer) } }
            return collected
        }
        guard !answers.isEmpty else { return nil }
        let cloud = median(answers.compactMap(\.cloud_cover))
        let rain = median(answers.map { $0.precipitation ?? 0 })
        let temperature = median(answers.compactMap(\.temperature_2m))
        let condition = conditionFrom(codes: answers.map { $0.weather_code ?? 3 },
                                      cloudCover: cloud, precipitation: rain)
        return (temperature, condition, rain)
    }

    // MARK: Forecast

    private struct ForecastReply: Decodable {
        struct Current: Decodable {
            let temperature_2m: Double
            let weather_code: Int?
            let apparent_temperature: Double?
            let relative_humidity_2m: Double?
            let wind_speed_10m: Double?
        }
        struct Daily: Decodable {
            let time: [String]
            let weather_code: [Int?]
            let temperature_2m_max: [Double?]
            let temperature_2m_min: [Double?]
            let precipitation_probability_max: [Int?]?
            let sunrise: [String?]?
            let sunset: [String?]?
        }
        let utc_offset_seconds: Int
        let current: Current
        let daily: Daily
    }

    static func forecast(latitude: Double, longitude: Double) async throws -> Forecast {
        async let consensus = consensusNow(latitude: latitude, longitude: longitude)
        let reply: ForecastReply = try await get(forecastURL, [
            "latitude": String(latitude), "longitude": String(longitude),
            "current": "temperature_2m,weather_code,apparent_temperature,relative_humidity_2m,wind_speed_10m",
            "daily": "weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max,sunrise,sunset",
            "timezone": "auto", "forecast_days": "7",
        ])

        let zone = TimeZone(secondsFromGMT: reply.utc_offset_seconds) ?? .current
        let dayFormat = DateFormatter()
        dayFormat.locale = Locale(identifier: "en_US_POSIX")
        dayFormat.timeZone = zone
        dayFormat.dateFormat = "yyyy-MM-dd"
        let timeFormat = DateFormatter()
        timeFormat.locale = Locale(identifier: "en_US_POSIX")
        timeFormat.timeZone = zone
        timeFormat.dateFormat = "yyyy-MM-dd'T'HH:mm"

        let daily = reply.daily
        var days: [Day] = []
        for (index, stamp) in daily.time.enumerated() {
            guard let date = dayFormat.date(from: stamp) else { continue }
            func cell<T>(_ column: [T?]?) -> T? {
                guard let column, index < column.count else { return nil }
                return column[index]
            }
            days.append(Day(
                date: date,
                condition: condition(forCode: cell(daily.weather_code) ?? 3),
                highC: cell(daily.temperature_2m_max) ?? 0,
                lowC: cell(daily.temperature_2m_min) ?? 0,
                rainChance: cell(daily.precipitation_probability_max) ?? 0,
                sunrise: cell(daily.sunrise).flatMap(timeFormat.date(from:)),
                sunset: cell(daily.sunset).flatMap(timeFormat.date(from:))))
        }
        guard !days.isEmpty else { throw WeatherError.badResponse }

        var currentC = reply.current.temperature_2m
        var currentCondition = condition(forCode: reply.current.weather_code ?? 3)
        // Only the reading anybody checks against the window goes to a vote;
        // the daily rows stay with the model Open-Meteo picks for the place.
        if let agreed = await consensus {
            currentC = agreed.temperature
            currentCondition = agreed.condition
        }

        return Forecast(currentC: currentC, currentCondition: currentCondition,
                        feelsLikeC: reply.current.apparent_temperature ?? currentC,
                        humidity: Int(reply.current.relative_humidity_2m ?? 0),
                        windKmh: reply.current.wind_speed_10m ?? 0,
                        days: days, timeZone: zone, fetched: Date())
    }

    // MARK: Places

    private struct GeocodeReply: Decodable {
        struct Hit: Decodable {
            let name: String
            let latitude: Double
            let longitude: Double
            let admin1: String?
            let country: String?
        }
        let results: [Hit]?
    }

    static func searchPlaces(_ query: String, limit: Int = 6) async throws -> [Place] {
        let reply: GeocodeReply = try await get(geocodeURL, [
            "name": query, "count": String(limit), "language": "en", "format": "json",
        ])
        return (reply.results ?? []).map { hit in
            Place(name: hit.name,
                  detail: [hit.admin1, hit.country].compactMap { $0 }.filter { !$0.isEmpty }
                      .joined(separator: ", "),
                  latitude: hit.latitude, longitude: hit.longitude)
        }
    }

    // MARK: Requests

    private static func get<T: Decodable>(_ base: URL, _ parameters: [String: String]) async throws -> T {
        var components = URLComponents(url: base, resolvingAgainstBaseURL: false)!
        components.queryItems = parameters.sorted { $0.key < $1.key }
            .map { URLQueryItem(name: $0.key, value: $0.value) }
        let (data, response) = try await session.data(from: components.url!)
        guard let http = response as? HTTPURLResponse, (200..<300).contains(http.statusCode) else {
            throw WeatherError.badResponse
        }
        return try JSONDecoder().decode(T.self, from: data)
    }
}

/// °F = round(C × 9/5 + 32), °C = round(C) (shared/SPEC.md).
func displayTemperature(_ celsius: Double, units: String) -> Int {
    Int((units == "F" ? celsius * 9 / 5 + 32 : celsius).rounded(.toNearestOrAwayFromZero))
}
