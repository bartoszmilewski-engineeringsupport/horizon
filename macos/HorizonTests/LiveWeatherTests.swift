import XCTest
@testable import Horizon

/// Calls the real Open-Meteo service with the app's own code. Needs the network.
final class LiveWeatherTests: XCTestCase {
    func testForecastLoadsForSeveralPlaces() async throws {
        for (name, lat, lon) in [("Glasgow", 55.86, -4.25), ("Warsaw", 52.23, 21.01), ("New York", 40.71, -74.01)] {
            do {
                let forecast = try await WeatherService.forecast(latitude: lat, longitude: lon)
                XCTAssertEqual(forecast.days.count, 7, name)
            } catch {
                XCTFail("\(name): \(String(describing: error))")
            }
        }
    }
}
