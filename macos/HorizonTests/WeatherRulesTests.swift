import XCTest
@testable import Horizon

/// The rules shared/SPEC.md fixes for every port. If these drift, the same
/// sky shows different colours on two machines.
final class WeatherRulesTests: XCTestCase {
    func testWmoCodesMapToTheSharedKeys() {
        let expected: [Int: String] = [
            0: "sunny", 1: "sunny", 2: "partly", 3: "cloudy", 45: "fog", 48: "fog",
            51: "rain", 57: "rain", 61: "rain", 67: "rain", 80: "rain", 82: "rain",
            71: "snow", 77: "snow", 85: "snow", 86: "snow", 95: "storm", 96: "storm", 99: "storm",
            42: "cloudy",
        ]
        for (code, key) in expected {
            XCTAssertEqual(WeatherService.condition(forCode: code), key, "code \(code)")
        }
    }

    func testCloudCoverDecidesWhenNothingIsFalling() {
        XCTAssertEqual(WeatherService.conditionFrom(codes: [3, 3, 1, 0, 2], cloudCover: 12, precipitation: 0), "sunny")
        XCTAssertEqual(WeatherService.conditionFrom(codes: [0, 0, 0], cloudCover: 40, precipitation: 0), "partly")
        XCTAssertEqual(WeatherService.conditionFrom(codes: [0, 1, 2], cloudCover: 82, precipitation: 0), "cloudy")
    }

    func testAMajorityMustAgreeOnRain() {
        XCTAssertEqual(WeatherService.conditionFrom(codes: [61, 63, 3, 2, 80], cloudCover: 90, precipitation: 0.4), "rain")
        // Two of five is not a majority, and nothing measurable is falling.
        XCTAssertEqual(WeatherService.conditionFrom(codes: [61, 63, 3, 2, 1], cloudCover: 30, precipitation: 0), "partly")
        XCTAssertEqual(WeatherService.conditionFrom(codes: [71, 73, 61, 3, 75], cloudCover: 95, precipitation: 1), "snow")
    }

    func testMedian() {
        XCTAssertEqual(WeatherService.median([3, 1, 2]), 2)
        XCTAssertEqual(WeatherService.median([4, 1, 3, 2]), 2.5)
        XCTAssertEqual(WeatherService.median([]), 0)
    }

    func testTemperatureRounding() {
        XCTAssertEqual(displayTemperature(16.5, units: "C"), 17)
        XCTAssertEqual(displayTemperature(-0.4, units: "C"), 0)
        XCTAssertEqual(displayTemperature(20, units: "F"), 68)
    }

    func testTokensParse() throws {
        let url = try XCTUnwrap(Bundle.main.url(forResource: "design-tokens", withExtension: "json"))
        let tokens = try XCTUnwrap(Tokens(json: Data(contentsOf: url)))
        XCTAssertEqual(tokens.cardWidth, 260)
        XCTAssertEqual(tokens.glassLine, 150)
        XCTAssertEqual(tokens.conditions.count, 7)
        XCTAssertEqual(RGBA(css: "rgba(255,255,255,0.55)")?.a, 0.55)
    }
}
