import SwiftUI

extension EnvironmentValues {
    /// Draw a single settled frame: Reduce Motion, or a rendered still.
    @Entry var stillFrames = false
}

/// What the sky is showing: a condition key, and whether the sun is down.
struct SkyLook: Equatable {
    var condition: String
    var night: Bool
}

/// How much of each kind of weather is in the dome. Numbers rather than a
/// key, so a cross-fade from rain to sun thins the cloud and stops the rain
/// gradually instead of swapping one picture for another.
struct WeatherMix {
    var coverage = 0.0, darkness = 0.0, rain = 0.0, snow = 0.0, fog = 0.0, storm = 0.0, night = 0.0

    init(_ look: SkyLook) {
        switch look.condition {
        case "partly": coverage = 0.6; darkness = 0.05
        case "cloudy": coverage = 0.86; darkness = 0.35
        case "rain": coverage = 0.93; darkness = 0.6; rain = 1
        case "storm": coverage = 0.97; darkness = 0.85; rain = 1.4; storm = 1
        case "snow": coverage = 0.8; darkness = 0.2; snow = 1
        case "fog": coverage = 0.45; darkness = 0.1; fog = 1
        default: break
        }
        night = look.night ? 1 : 0
    }

    func blended(to other: WeatherMix, _ t: Double) -> WeatherMix {
        func mix(_ a: Double, _ b: Double) -> Double { a + (b - a) * t }
        var out = self
        out.coverage = mix(coverage, other.coverage)
        out.darkness = mix(darkness, other.darkness)
        out.rain = mix(rain, other.rain)
        out.snow = mix(snow, other.snow)
        out.fog = mix(fog, other.fog)
        out.storm = mix(storm, other.storm)
        out.night = mix(night, other.night)
        return out
    }
}

/// The dome behind the frosted glass.
///
/// The weather inside the dome is a Metal shader (WeatherSky.metal): noise
/// clouds lit from the sun's side, rain and snow at three depths, fog banks,
/// lightning and stars. The dome is drawn twice, as in the other ports: sharp
/// above the glass line, and again blurred and clipped to the band below it,
/// with the frosted fill over the top and a 1px highlight at the seam
/// (shared/SPEC.md, Rendering notes).
struct SkyView: View {
    let look: SkyLook
    let dark: Bool
    /// 0 clear glass to 1 full frost (the `glass` setting): scales the blur,
    /// the milky fill and the seam highlight together, so clear glass leaves
    /// no stray line behind.
    var glass: Double = 1

    @Environment(\.accessibilityReduceMotion) private var systemReduceMotion
    @Environment(\.stillFrames) private var stillFrames
    private var reduceMotion: Bool { systemReduceMotion || stillFrames }
    @State private var from: SkyLook?
    @State private var fadeStart = Date.distantPast
    @State private var riseStart = Date()
    @State private var settling = true

    private let tokens = Tokens.shared
    private static let moving: Set<String> = ["partly", "cloudy", "rain", "storm", "snow", "fog"]

    var body: some View {
        let paused = (stillFrames || systemReduceMotion && !settling)
            || (!settling && !Self.moving.contains(look.condition) && !look.night)
        TimelineView(.animation(minimumInterval: 1.0 / 30, paused: paused)) { timeline in
            let now = timeline.date
            let fade = reduceMotion ? 1 : easeOutCubic(now.timeIntervalSince(fadeStart) * 1000 / tokens.transitionMs)
            let rise = reduceMotion ? 1 : easeOutCubic(now.timeIntervalSince(riseStart) * 1000 / tokens.riseMs)
            // Reduce Motion freezes the weather but keeps a representative frame.
            let clock = reduceMotion ? 41.3 : now.timeIntervalSinceReferenceDate.truncatingRemainder(dividingBy: 3600)
            let colors = blendedColors(fade: fade)
            let weather = blendedWeather(fade: fade)

            ZStack(alignment: .topLeading) {
                Canvas { context, size in
                    paintWash(&context, size: size, tint: colors.tint)
                }
                dome(colors: colors, weather: weather, rise: rise, clock: clock)
                    .mask(alignment: .top) {
                        Color.black.frame(height: tokens.glassLine)
                    }
                dome(colors: colors, weather: weather, rise: rise, clock: clock)
                    .blur(radius: tokens.blurSigma * glass)
                    .mask(alignment: .top) {
                        VStack(spacing: 0) {
                            Color.clear.frame(height: tokens.glassLine)
                            Color.black
                        }
                    }
                Canvas { context, size in paintGlass(&context, size: size) }
            }
        }
        .onChange(of: look) { old, _ in
            from = old
            fadeStart = Date()
            settle(for: tokens.transitionMs)
        }
        .onAppear {
            riseStart = Date()
            settle(for: tokens.riseMs)
        }
        .accessibilityHidden(true)
    }

    /// Keep frames coming until a cross-fade or the sunrise has finished.
    private func settle(for milliseconds: Double) {
        settling = true
        Task {
            try? await Task.sleep(for: .milliseconds(Int(milliseconds) + 50))
            settling = false
        }
    }

    // MARK: The dome

    private func dome(colors: Colors, weather: WeatherMix, rise: Double, clock: Double) -> some View {
        let radius = tokens.domeRadius
        let restY = tokens.domeCenterY
        let startY = tokens.glassLine + radius
        let centerY = restY + (1 - rise) * (startY - restY)
        let sky = ShaderLibrary.weatherSky(
            .boundingRect,
            .float(clock),
            .color(colors.top.color),
            .color(colors.bottom.color),
            .float(weather.coverage),
            .float(weather.darkness),
            .float(weather.rain),
            .float(weather.snow),
            .float(weather.fog),
            .float(weather.storm),
            .float(weather.night),
            // The clouds are drawn, not taken from the palette, so dark mode
            // sinks them the way it sinks the dome.
            .float(dark ? 0.72 : 1.0))
        // Padding, not offset: the masks that follow work in layout space.
        return Circle()
            .fill(sky)
            .frame(width: radius * 2, height: radius * 2)
            .padding(.leading, tokens.cardWidth / 2 - radius)
            .padding(.top, centerY - radius)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
    }

    // MARK: Colours

    struct Colors {
        var top: RGBA, bottom: RGBA, tint: RGBA
    }

    private func colors(for look: SkyLook) -> Colors {
        let condition = tokens.condition(look.condition)
        let palette = tokens.palette(dark: dark)
        var top = look.night ? condition.nightTop : condition.domeTop
        var bottom = look.night ? condition.nightBottom : condition.domeBottom
        var tint = condition.skyTint
        if dark {
            // Full-brightness sky glares against a dark card (shared/SPEC.md).
            top = top.mixed(with: palette.cardBackground, 0.30)
            bottom = bottom.mixed(with: palette.cardBackground, 0.34)
            tint = tint.mixed(with: palette.cardBackground, 0.82)
        }
        return Colors(top: top, bottom: bottom, tint: tint)
    }

    private func blendedColors(fade: Double) -> Colors {
        let target = colors(for: look)
        guard let from, fade < 1 else { return target }
        let start = colors(for: from)
        return Colors(top: start.top.mixed(with: target.top, fade),
                      bottom: start.bottom.mixed(with: target.bottom, fade),
                      tint: start.tint.mixed(with: target.tint, fade))
    }

    private func blendedWeather(fade: Double) -> WeatherMix {
        let target = WeatherMix(look)
        guard let from, fade < 1 else { return target }
        return WeatherMix(from).blended(to: target, fade)
    }

    // MARK: Painting

    private func paintWash(_ context: inout GraphicsContext, size: CGSize, tint: RGBA) {
        let palette = tokens.palette(dark: dark)
        context.fill(Path(CGRect(origin: .zero, size: size)), with: .linearGradient(
            Gradient(colors: [palette.skyTop.color, tint.color]),
            startPoint: .zero, endPoint: CGPoint(x: 0, y: size.height)))
    }

    /// The frosted fill ramps from 55% at the seam to full over the first
    /// third of the band, so the glass edge reads as a transition, not a cut.
    private func paintGlass(_ context: inout GraphicsContext, size: CGSize) {
        let palette = tokens.palette(dark: dark)
        let top = tokens.glassLine
        let band = size.height - top
        guard band > 0 else { return }
        // A third of the collapsed band, in points, so opening the week does not stretch the ramp.
        let feather = min(0.35 * (tokens.cardHeight - top) / band, 1)
        context.fill(Path(CGRect(x: 0, y: top, width: size.width, height: band)), with: .linearGradient(
            Gradient(stops: [
                .init(color: palette.glassFill.alpha(scaledBy: 0.55 * glass).color, location: 0),
                .init(color: palette.glassFill.alpha(scaledBy: glass).color, location: feather),
                .init(color: palette.glassFill.alpha(scaledBy: glass).color, location: 1),
            ]),
            startPoint: CGPoint(x: 0, y: top), endPoint: CGPoint(x: 0, y: size.height)))
        context.fill(Path(CGRect(x: 0, y: top, width: size.width, height: 1)),
                     with: .color(palette.glassHighlight.alpha(scaledBy: glass).color))
    }
}
