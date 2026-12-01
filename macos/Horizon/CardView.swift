import SwiftUI

/// The card: the sky, the reading on the glass, the day strip, and the week
/// that opens below it when the sky is clicked.
struct CardView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.colorScheme) private var scheme
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Environment(\.cardWindow) private var cardWindow

    private let tokens = Tokens.shared
    @State private var stripOffset = 0

    private var dark: Bool { scheme == .dark }
    private var palette: Tokens.Palette { tokens.palette(dark: dark) }

    var body: some View {
        let height = tokens.cardHeight + (model.expanded && model.forecast != nil ? weekHeight : 0)
        ZStack(alignment: .top) {
            SkyView(look: look, dark: dark, glass: model.glass)
                .frame(width: tokens.cardWidth, height: height)

            VStack(spacing: 0) {
                sky
                    .frame(height: tokens.skyHeight)
                dayStrip
                    .frame(height: tokens.dayStripHeight)
                if model.expanded, let forecast = model.forecast {
                    week(forecast)
                        .transition(.opacity)
                }
            }

            if model.locating || model.locationError != nil {
                locationPanel
                    .transition(.opacity)
            }
        }
        .frame(width: tokens.cardWidth, height: height, alignment: .top)
        .background(palette.cardBackground.color)
        .clipShape(RoundedRectangle(cornerRadius: tokens.radius, style: .continuous))
        .animation(.easeOut(duration: 0.2), value: model.locating)
        .animation(.easeOut(duration: 0.2), value: model.locationError?.errorDescription)
        .foregroundStyle(palette.ink.color)
        #if DEBUG
        // For checking the window from a script: -HorizonDemoToggle YES opens
        // and folds the week every two seconds, ten times.
        .task {
            guard UserDefaults.standard.bool(forKey: "HorizonDemoToggle") else { return }
            model.showDemoWeekIfEmpty()
            for _ in 0..<10 {
                try? await Task.sleep(for: .seconds(2))
                toggleWeek()
            }
        }
        #endif
        .onChange(of: model.forecast == nil) { _, gone in
            // A new place starts folded; the window follows at once.
            if gone {
                model.expanded = false
                cardWindow?.setHeight(tokens.cardHeight)
                cardWindow?.refreshShadow()
            }
        }
    }

    /// Open or fold the week with the window's top edge held still: the
    /// window grows before the card does and shrinks after it has finished.
    private func toggleWeek() {
        guard model.forecast != nil else { return }
        let motion: Animation? = reduceMotion ? nil : .easeInOut(duration: tokens.expandMs / 1000)
        if !model.expanded {
            cardWindow?.setHeight(tokens.cardHeight + weekHeight)
            cardWindow?.keepOnScreen()
            withAnimation(motion) {
                model.expanded = true
            } completion: {
                cardWindow?.refreshShadow()
            }
        } else {
            withAnimation(motion) {
                model.expanded = false
            } completion: {
                // Unless it was opened again while folding.
                if !model.expanded { cardWindow?.setHeight(tokens.cardHeight) }
                cardWindow?.refreshShadow()
            }
        }
    }

    // MARK: What is on show

    private var selectedDay: Day? {
        guard let days = model.forecast?.days, model.selectedDay < days.count else { return nil }
        return days[model.selectedDay]
    }

    private var isNight: Bool {
        guard model.selectedDay == 0, let today = model.forecast?.days.first,
              let sunrise = today.sunrise, let sunset = today.sunset else { return false }
        let now = Date()
        return now < sunrise || now > sunset
    }

    private var look: SkyLook {
        guard let forecast = model.forecast else { return SkyLook(condition: "sunny", night: false) }
        if model.selectedDay == 0 { return SkyLook(condition: forecast.currentCondition, night: isNight) }
        return SkyLook(condition: selectedDay?.condition ?? "cloudy", night: false)
    }

    private var temperatureText: String {
        guard let forecast = model.forecast else { return "--°" }
        let celsius = model.selectedDay == 0 ? forecast.currentC : (selectedDay?.highC ?? forecast.currentC)
        return "\(displayTemperature(celsius, units: model.units))°"
    }

    private var weekHeight: CGFloat { tokens.weekRowHeight * 7 + 44 }

    // MARK: Sky

    private var sky: some View {
        ZStack(alignment: .topLeading) {
            // The whole sky is the handle for moving the card and the button that opens the week.
            Color.clear
                .contentShape(Rectangle())
                .gesture(WindowDragGesture())
                .onTapGesture {
                    toggleWeek()
                }
                .accessibilityAddTraits(.isButton)
                .accessibilityLabel(model.expanded ? "Hide the 7-day forecast" : "Show the 7-day forecast")

            header
                .padding(.horizontal, tokens.padding)
                .padding(.top, tokens.padding * 0.9)

            if model.place == nil {
                welcome
                    .padding(.horizontal, tokens.padding)
                    .padding(.top, tokens.glassLine + 10)
            } else {
                reading
                    .padding(.horizontal, tokens.padding)
                    .padding(.top, tokens.glassLine + 8)
            }
        }
    }

    private var header: some View {
        HStack(alignment: .top) {
            VStack(alignment: .leading, spacing: 2) {
                Text(model.place?.name ?? "Horizon")
                    .font(.system(size: tokens.citySize, weight: .semibold))
                    .lineLimit(1)
                Text(dateLine)
                    .font(.system(size: tokens.dateSize))
                    .foregroundStyle(palette.muted.color)
            }
            Spacer(minLength: 8)
            if model.place != nil { unitsToggle }
        }
        .allowsHitTesting(model.place != nil)
    }

    private var dateLine: String {
        guard model.place != nil else { return "Choose a place to begin" }
        let format = DateFormatter()
        format.locale = Locale(identifier: "en_US")
        format.timeZone = model.forecast?.timeZone ?? .current
        format.dateFormat = "EEE, MMM d"
        return format.string(from: selectedDay?.date ?? Date())
    }

    private var unitsToggle: some View {
        HStack(spacing: 2) {
            ForEach(["F", "C"], id: \.self) { unit in
                Button {
                    model.setUnits(unit)
                } label: {
                    Text("°\(unit)")
                        .font(.system(size: 10, weight: .semibold))
                        .frame(width: 26, height: 18)
                        .background(Capsule().fill(model.units == unit ? palette.pill.color : .clear))
                        .foregroundStyle(model.units == unit ? Color.accentColor : palette.muted.color)
                }
                .buttonStyle(.plain)
                .accessibilityLabel(unit == "F" ? "Fahrenheit" : "Celsius")
            }
        }
        .padding(2)
        .background(Capsule().fill(palette.track.color))
    }

    private var reading: some View {
        HStack(alignment: .center) {
            VStack(alignment: .leading, spacing: 0) {
                Text(temperatureText)
                    .font(.system(size: tokens.tempSize, weight: .semibold))
                    .contentTransition(.numericText())
                Text(model.forecast == nil
                     ? (model.weatherError ?? "Loading the weather…")
                     : tokens.condition(look.condition).label)
                    .font(.system(size: tokens.conditionSize))
                    .lineLimit(2)
            }
            Spacer()
            WeatherGlyph(condition: look.condition, night: look.night, color: palette.ink)
                .frame(width: 36, height: 36)
        }
        .allowsHitTesting(false)
        .animation(.easeOut(duration: tokens.transitionMs / 1000), value: model.selectedDay)
    }

    private var welcome: some View {
        VStack(alignment: .leading, spacing: 8) {
            Button {
                Task { await model.useMyLocation() }
            } label: {
                Label("Use My Location", systemImage: "location.fill")
                    .frame(maxWidth: .infinity)
            }
            .controlSize(.large)
            .buttonStyle(.borderedProminent)
            .disabled(model.locating)

            Button {
                openHorizonSettings()
            } label: {
                Label("Search for a City…", systemImage: "magnifyingglass")
                    .frame(maxWidth: .infinity)
            }
            .controlSize(.large)
        }
    }

    // MARK: Day strip

    /// Four days spread edge to edge: the first pill starts on the card's left
    /// margin and the last ends on its right margin, the same edges as the city
    /// and the weather glyph above, with equal gaps between. Choosing the first
    /// or last visible day slides the window one day, so every day can be
    /// reached by clicking. Five do not fit: at the token font size five
    /// labels and their pills need about 270 points of the 224 between margins.
    private static let visibleDays = 4

    private var dayStrip: some View {
        let days = model.forecast?.days ?? []
        let start = stripStart(count: days.count)
        let window = Array(days.enumerated()).dropFirst(start).prefix(Self.visibleDays)
        return HStack(spacing: 0) {
            ForEach(Array(window.enumerated()), id: \.element.offset) { position, item in
                if position > 0 { Spacer(minLength: 2) }
                dayPill(index: item.offset, day: item.element)
            }
        }
        .frame(width: tokens.cardWidth - tokens.padding * 2)
        .frame(maxWidth: .infinity)
        .animation(reduceMotion ? nil : .easeOut(duration: tokens.transitionMs / 1000), value: start)
        .gesture(DragGesture(minimumDistance: 12).onEnded { drag in
            // A swipe shows the other end of the week.
            guard days.count > Self.visibleDays else { return }
            if drag.translation.width < -20 { stripOffset = days.count - Self.visibleDays }
            if drag.translation.width > 20 { stripOffset = 0 }
        })
        .onChange(of: model.selectedDay) { _, day in
            let count = days.count
            guard count > Self.visibleDays else { return }
            let current = stripStart(count: count)
            if day <= current { stripOffset = max(day - 1, 0) }
            if day >= current + Self.visibleDays - 1 {
                stripOffset = min(day - Self.visibleDays + 2, count - Self.visibleDays)
            }
        }
    }

    private func dayPill(index: Int, day: Day) -> some View {
        let selected = index == model.selectedDay
        return Button {
            model.selectedDay = index
        } label: {
            Text(pillLabel(day.date))
                .font(.system(size: tokens.daySize, weight: selected ? .semibold : .regular))
                .foregroundStyle(selected ? Color.accentColor : palette.muted.color)
                .lineLimit(1)
                .fixedSize()
                .padding(.horizontal, 7)
                .frame(height: 24)
                .background(Capsule().fill(selected ? Color.accentColor.opacity(0.14) : .clear))
                .contentShape(Capsule())
        }
        .buttonStyle(.plain)
        .accessibilityLabel(accessibleDay(day.date))
        .accessibilityAddTraits(selected ? .isSelected : [])
    }

    /// The first day shown: where the strip was slid to, moved if need be so
    /// the selected day is always in view.
    private func stripStart(count: Int) -> Int {
        let last = max(count - Self.visibleDays, 0)
        var start = min(max(stripOffset, 0), last)
        let selected = model.selectedDay
        if selected < start { start = selected }
        if selected >= start + Self.visibleDays { start = selected - Self.visibleDays + 1 }
        return min(max(start, 0), last)
    }

    private func accessibleDay(_ date: Date) -> String {
        let format = DateFormatter()
        format.locale = Locale(identifier: "en_US")
        format.timeZone = model.forecast?.timeZone ?? .current
        format.dateFormat = "EEEE d MMMM"
        return format.string(from: date)
    }

    private func pillLabel(_ date: Date) -> String {
        let format = DateFormatter()
        format.locale = Locale(identifier: "en_US")
        format.timeZone = model.forecast?.timeZone ?? .current
        format.dateFormat = "EEE d"
        return format.string(from: date)
    }

    // MARK: Week

    private func week(_ forecast: Forecast) -> some View {
        let low = forecast.days.map(\.lowC).min() ?? 0
        let high = forecast.days.map(\.highC).max() ?? 1
        let span = max(high - low, 1)
        return VStack(spacing: 0) {
            Rectangle().fill(palette.rowLine.color).frame(height: 1)
                .padding(.bottom, 4)
            ForEach(Array(forecast.days.enumerated()), id: \.offset) { index, day in
                HStack(spacing: 8) {
                    Text(index == 0 ? "Today" : weekday(day.date, forecast.timeZone))
                        .font(.system(size: 12, weight: index == model.selectedDay ? .semibold : .regular))
                        .frame(width: 44, alignment: .leading)
                    WeatherGlyph(condition: day.condition, night: false, color: palette.ink, animated: false)
                        .frame(width: 18, height: 18)
                    Text("\(displayTemperature(day.lowC, units: model.units))°")
                        .font(.system(size: 12))
                        .foregroundStyle(palette.muted.color)
                        .frame(width: 30, alignment: .trailing)
                    GeometryReader { box in
                        let start = (day.lowC - low) / span
                        let end = (day.highC - low) / span
                        ZStack(alignment: .leading) {
                            Capsule().fill(palette.track.color)
                            Capsule()
                                .fill(LinearGradient(colors: [barColor(day.lowC), barColor(day.highC)],
                                                     startPoint: .leading, endPoint: .trailing))
                                .frame(width: max(box.size.width * (end - start), 6))
                                .offset(x: box.size.width * start)
                        }
                        .frame(height: 4)
                        .frame(maxHeight: .infinity)
                    }
                    Text("\(displayTemperature(day.highC, units: model.units))°")
                        .font(.system(size: 12, weight: .medium))
                        .frame(width: 30, alignment: .trailing)
                }
                .frame(height: tokens.weekRowHeight)
                .contentShape(Rectangle())
                .onTapGesture { model.selectedDay = index }
            }
            attribution
                .padding(.top, 6)
        }
        .padding(.horizontal, tokens.padding)
    }

    private func weekday(_ date: Date, _ zone: TimeZone) -> String {
        let format = DateFormatter()
        format.locale = Locale(identifier: "en_US")
        format.timeZone = zone
        format.dateFormat = "EEE"
        return format.string(from: date)
    }

    /// Bars are coloured by absolute temperature, so the week compares at a glance.
    private func barColor(_ celsius: Double) -> Color {
        let stops: [(Double, RGBA)] = [
            (-10, RGBA(r: 0.42, g: 0.62, b: 0.95, a: 1)),
            (5, RGBA(r: 0.45, g: 0.80, b: 0.85, a: 1)),
            (15, RGBA(r: 0.98, g: 0.80, b: 0.35, a: 1)),
            (28, RGBA(r: 0.93, g: 0.42, b: 0.20, a: 1)),
        ]
        guard let upper = stops.firstIndex(where: { $0.0 >= celsius }) else { return stops.last!.1.color }
        guard upper > 0 else { return stops[0].1.color }
        let (t0, c0) = stops[upper - 1], (t1, c1) = stops[upper]
        return c0.mixed(with: c1, (celsius - t0) / (t1 - t0)).color
    }

    private var attribution: some View {
        Link(destination: URL(string: "https://open-meteo.com/")!) {
            Text("Weather data by Open-Meteo.com")
                .font(.system(size: 10))
                .foregroundStyle(palette.muted.color)
                .underline()
        }
        .accessibilityLabel("Weather data by Open-Meteo.com, opens in your browser")
    }

    // MARK: Use My Location, never silent

    private var locationPanel: some View {
        VStack {
            Spacer()
            VStack(alignment: .leading, spacing: 10) {
                if model.locating {
                    HStack(spacing: 8) {
                        ProgressView().controlSize(.small)
                        Text("Finding your location…")
                            .font(.system(size: 12, weight: .medium))
                    }
                } else if let error = model.locationError {
                    Label("Location not available", systemImage: "location.slash")
                        .font(.system(size: 12, weight: .semibold))
                    Text(error.errorDescription ?? "")
                        .font(.system(size: 11))
                        .foregroundStyle(palette.muted.color)
                        .fixedSize(horizontal: false, vertical: true)
                    HStack {
                        if error.opensSettings {
                            Button("Settings…") { LocationProvider.openLocationSettings() }
                        }
                        Button("Find City…") {
                            model.dismissLocationError()
                            openHorizonSettings()
                        }
                        Spacer()
                        Button("OK") { model.dismissLocationError() }
                            .keyboardShortcut(.defaultAction)
                    }
                    .controlSize(.small)
                }
            }
            .padding(12)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(RoundedRectangle(cornerRadius: 14, style: .continuous)
                .fill(.regularMaterial))
            .padding(8)
        }
        .frame(height: tokens.cardHeight)
    }
}

/// The condition as a glyph in the ink colour. The sun turns and clouds
/// drift, as in the other ports, unless Reduce Motion is on.
struct WeatherGlyph: View {
    let condition: String
    let night: Bool
    let color: RGBA
    var animated = true

    @Environment(\.accessibilityReduceMotion) private var systemReduceMotion
    @Environment(\.stillFrames) private var stillFrames
    private var reduceMotion: Bool { systemReduceMotion || stillFrames }

    private var symbol: String {
        switch condition {
        case "sunny": night ? "moon.stars" : "sun.max"
        case "partly": night ? "cloud.moon" : "cloud.sun"
        case "cloudy": "cloud"
        case "rain": "cloud.rain"
        case "snow": "cloud.snow"
        case "storm": "cloud.bolt.rain"
        case "fog": "cloud.fog"
        default: "cloud"
        }
    }

    var body: some View {
        let moving = animated && !reduceMotion
        TimelineView(.animation(minimumInterval: 1.0 / 30, paused: !moving)) { timeline in
            let clock = moving ? timeline.date.timeIntervalSinceReferenceDate.truncatingRemainder(dividingBy: 3600) : 0
            Image(systemName: symbol)
                .resizable()
                .scaledToFit()
                .fontWeight(.light)
                .foregroundStyle(color.color)
                .rotationEffect(.radians(condition == "sunny" && !night ? clock * 0.35 : 0))
                .scaleEffect(condition == "sunny" && !night ? 1 + 0.03 * sin(clock * 1.6) : 1)
                .offset(x: condition == "sunny" ? 0 : sin(clock * 0.6) * 1.5)
        }
        .accessibilityHidden(true)
    }
}
