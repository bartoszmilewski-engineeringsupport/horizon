import SwiftUI
import XCTest
@testable import Horizon

/// Renders the card in its main states to PNGs, the macOS counterpart of
/// linux/tools/render_preview.py and `Horizon.exe --render-previews`. The
/// files land in the test host's sandbox temporary folder; the path is printed.
@MainActor
final class RenderPreviewsTests: XCTestCase {
    private func week(_ conditions: [String], night: Bool = false) -> Forecast {
        let start = Calendar.current.startOfDay(for: Date(timeIntervalSince1970: 1_790_035_200)) // a Tuesday
        let days = conditions.enumerated().map { index, condition in
            Day(date: start.addingTimeInterval(Double(index) * 86_400), condition: condition,
                highC: 17 - Double(index), lowC: 8 - Double(index) / 2, rainChance: 10 * index,
                sunrise: night ? Date().addingTimeInterval(-7_200) : nil,
                sunset: night ? Date().addingTimeInterval(-3_600) : nil)
        }
        return Forecast(currentC: 16.6, currentCondition: conditions[0], feelsLikeC: 15, humidity: 60,
                        windKmh: 12, days: days, timeZone: .current, fetched: Date())
    }

    private func render(_ name: String, model: AppModel, dark: Bool = false) throws -> URL {
        let view = CardView()
            .environment(model)
            .environment(\.colorScheme, dark ? .dark : .light)
            .environment(\.stillFrames, true)
        let renderer = ImageRenderer(content: view)
        renderer.scale = 2
        let image = try XCTUnwrap(renderer.nsImage)
        let tiff = try XCTUnwrap(image.tiffRepresentation)
        let png = try XCTUnwrap(NSBitmapImageRep(data: tiff)?.representation(using: .png, properties: [:]))
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent("horizon-previews")
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let url = folder.appendingPathComponent("\(name).png")
        try png.write(to: url)
        let attachment = XCTAttachment(contentsOfFile: url)
        attachment.name = name
        attachment.lifetime = .keepAlways
        add(attachment)
        return url
    }

    func testRenderStates() throws {
        let glasgow = Place(name: "Glasgow", detail: "Scotland", latitude: 55.86, longitude: -4.25)
        let conditions = ["sunny", "partly", "cloudy", "rain", "snow", "storm", "fog"]
        for condition in conditions {
            let rotated = Array(conditions.drop { $0 != condition }) + conditions.prefix { $0 != condition }
            _ = try render("card-\(condition)", model: AppModel(preview: week(rotated), place: glasgow))
        }
        _ = try render("card-dark-rain", model: AppModel(preview: week(["rain"] + conditions), place: glasgow), dark: true)

        _ = try render("card-night-clear", model: AppModel(preview: week(conditions, night: true), place: glasgow))
        _ = try render("card-night-partly", model: AppModel(preview: week(["partly"] + conditions, night: true), place: glasgow))

        let expanded = AppModel(preview: week(conditions), place: glasgow)
        expanded.expanded = true
        _ = try render("card-expanded", model: expanded)

        let lastDay = AppModel(preview: week(conditions), place: glasgow)
        lastDay.selectedDay = 4
        _ = try render("card-day5", model: lastDay)

        for (name, glass) in [("clear", 0.0), ("half", 0.5)] {
            let frosted = AppModel(preview: week(["rain"] + conditions), place: glasgow)
            frosted.setGlass(glass, save: false)
            _ = try render("card-glass-\(name)", model: frosted)
        }

        _ = try render("card-welcome", model: AppModel(preview: nil, place: nil))

        let locating = AppModel(preview: nil, place: nil)
        locating.previewLocationState(locating: true, error: nil)
        _ = try render("card-locating", model: locating)

        let denied = AppModel(preview: nil, place: nil)
        denied.previewLocationState(locating: false, error: .denied)
        _ = try render("card-location-denied", model: denied)
    }
}
