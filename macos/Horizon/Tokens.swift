import SwiftUI

/// A colour that can be mixed. SwiftUI's `Color` cannot be taken apart again,
/// and the card needs to blend dome colours during a cross-fade and sink them
/// toward the card colour in dark mode (shared/SPEC.md).
struct RGBA: Equatable {
    var r: Double, g: Double, b: Double, a: Double

    static let clear = RGBA(r: 0, g: 0, b: 0, a: 0)

    var color: Color { Color(.sRGB, red: r, green: g, blue: b, opacity: a) }

    func mixed(with other: RGBA, _ amount: Double) -> RGBA {
        let t = min(max(amount, 0), 1)
        return RGBA(r: r + (other.r - r) * t, g: g + (other.g - g) * t,
                    b: b + (other.b - b) * t, a: a + (other.a - a) * t)
    }

    func alpha(scaledBy factor: Double) -> RGBA { RGBA(r: r, g: g, b: b, a: a * factor) }

    /// `#RRGGBB`, `rgba(r, g, b, a)` or `transparent`, as design-tokens.json writes them.
    init?(css text: String) {
        let value = text.trimmingCharacters(in: .whitespaces).lowercased()
        if value == "transparent" { self = .clear; return }
        if value.hasPrefix("#"), value.count == 7, let number = UInt32(value.dropFirst(), radix: 16) {
            self.init(r: Double((number >> 16) & 0xFF) / 255,
                      g: Double((number >> 8) & 0xFF) / 255,
                      b: Double(number & 0xFF) / 255, a: 1)
            return
        }
        if value.hasPrefix("rgba("), value.hasSuffix(")") {
            let parts = value.dropFirst(5).dropLast().split(separator: ",")
                .compactMap { Double($0.trimmingCharacters(in: .whitespaces)) }
            guard parts.count == 4 else { return nil }
            self.init(r: parts[0] / 255, g: parts[1] / 255, b: parts[2] / 255, a: parts[3])
            return
        }
        return nil
    }

    init(r: Double, g: Double, b: Double, a: Double) {
        self.r = r; self.g = g; self.b = b; self.a = a
    }
}

/// shared/design-tokens.json, the one source of the card's look on every
/// platform. The file is copied into the app bundle at build time, so this
/// port hard-codes no colour or size that the tokens carry.
struct Tokens {
    struct Condition {
        let label: String
        let domeTop, domeBottom, skyTint, nightTop, nightBottom: RGBA
    }

    struct Palette {
        let cardBackground, skyTop, ink, muted, faint: RGBA
        let glassFill, glassHighlight, pill, track, rowLine, pillShadow: RGBA
    }

    let cardWidth, cardHeight, radius: CGFloat
    let skyHeight, dayStripHeight, glassLine, domeRadius, domeCenterY, padding, weekRowHeight: CGFloat
    let blurSigma: CGFloat
    let citySize, dateSize, tempSize, conditionSize, daySize: CGFloat
    let transitionMs, riseMs, expandMs: Double
    let conditions: [String: Condition]
    let light, dark: Palette

    static let shared: Tokens = {
        guard let url = Bundle.main.url(forResource: "design-tokens", withExtension: "json"),
              let data = try? Data(contentsOf: url),
              let tokens = Tokens(json: data) else {
            fatalError("design-tokens.json is missing from the app bundle")
        }
        return tokens
    }()

    func palette(dark isDark: Bool) -> Palette { isDark ? dark : light }

    func condition(_ key: String) -> Condition { conditions[key] ?? conditions["cloudy"]! }

    init?(json data: Data) {
        guard let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
              let card = root["card"] as? [String: Any],
              let layout = root["layout"] as? [String: Any],
              let glass = root["glass"] as? [String: Any],
              let type = root["type"] as? [String: Any],
              let animation = root["animation"] as? [String: Any],
              let conditions = root["conditions"] as? [String: [String: Any]],
              let themes = root["themes"] as? [String: [String: String]],
              let light = themes["light"].flatMap(Tokens.palette),
              let dark = themes["dark"].flatMap(Tokens.palette) else { return nil }

        func number(_ node: [String: Any], _ key: String) -> CGFloat {
            CGFloat((node[key] as? NSNumber)?.doubleValue ?? 0)
        }

        cardWidth = number(card, "width")
        cardHeight = number(card, "height")
        radius = number(card, "radius")
        skyHeight = number(layout, "skyHeight")
        dayStripHeight = number(layout, "dayStripHeight")
        glassLine = number(layout, "glassLine")
        domeRadius = number(layout, "domeRadius")
        domeCenterY = number(layout, "domeCenterY")
        padding = number(layout, "padding")
        weekRowHeight = number(layout, "weekRowHeight")
        blurSigma = number(glass, "blurSigma")
        citySize = number(type, "citySize")
        dateSize = number(type, "dateSize")
        tempSize = number(type, "tempSize")
        conditionSize = number(type, "conditionSize")
        daySize = number(type, "daySize")
        transitionMs = Double(number(animation, "transitionMs"))
        riseMs = Double(number(animation, "riseMs"))
        expandMs = Double(number(animation, "expandMs"))
        self.light = light
        self.dark = dark

        var parsed: [String: Condition] = [:]
        for (key, node) in conditions {
            func color(_ name: String) -> RGBA? { (node[name] as? String).flatMap(RGBA.init(css:)) }
            let top = color("domeTop") ?? .clear, bottom = color("domeBottom") ?? .clear
            // Night colours arrived later in the tokens; an older file falls back to day.
            parsed[key] = Condition(label: node["label"] as? String ?? key.capitalized,
                                    domeTop: top, domeBottom: bottom,
                                    skyTint: color("skyTint") ?? .clear,
                                    nightTop: color("nightTop") ?? top,
                                    nightBottom: color("nightBottom") ?? bottom)
        }
        guard parsed["cloudy"] != nil else { return nil }
        self.conditions = parsed
    }

    private static func palette(_ node: [String: String]) -> Palette? {
        func color(_ key: String) -> RGBA? { node[key].flatMap(RGBA.init(css:)) }
        guard let card = color("cardBackground"), let skyTop = color("skyTop"),
              let ink = color("ink"), let muted = color("muted"), let faint = color("faint"),
              let glassFill = color("glassFill"), let glassHighlight = color("glassHighlight"),
              let pill = color("pill"), let track = color("track"),
              let rowLine = color("rowLine"), let pillShadow = color("pillShadow") else { return nil }
        return Palette(cardBackground: card, skyTop: skyTop, ink: ink, muted: muted, faint: faint,
                       glassFill: glassFill, glassHighlight: glassHighlight, pill: pill,
                       track: track, rowLine: rowLine, pillShadow: pillShadow)
    }
}

/// The easing the tokens name for every transition.
func easeOutCubic(_ t: Double) -> Double {
    let clamped = min(max(t, 0), 1)
    return 1 - pow(1 - clamped, 3)
}
