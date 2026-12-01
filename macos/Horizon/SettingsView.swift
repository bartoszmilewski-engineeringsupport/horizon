import ServiceManagement
import SwiftUI

struct SettingsView: View {
    @Environment(AppModel.self) private var model
    @State private var query = ""
    @State private var results: [Place] = []
    @State private var searching = false
    @State private var searchError: String?

    var body: some View {
        Form {
            Section("Place") {
                LabeledContent("Showing") {
                    Text(model.place.map { model.usesSystemLocation ? "\($0.name) (your location)" : $0.name }
                         ?? "No place chosen")
                }

                HStack {
                    Button {
                        Task { await model.useMyLocation() }
                    } label: {
                        Label("Use My Location", systemImage: "location.fill")
                    }
                    .disabled(model.locating)
                    if model.locating {
                        ProgressView().controlSize(.small)
                        Text("Finding your location…").foregroundStyle(.secondary)
                    }
                }

                if let error = model.locationError {
                    VStack(alignment: .leading, spacing: 6) {
                        Text(error.errorDescription ?? "")
                            .foregroundStyle(.secondary)
                            .fixedSize(horizontal: false, vertical: true)
                        HStack {
                            if error.opensSettings {
                                Button("Open Location Settings") { LocationProvider.openLocationSettings() }
                            }
                            Button("Dismiss") { model.dismissLocationError() }
                        }
                    }
                }

                TextField("Search for a city", text: $query)
                    .onSubmit { Task { await search() } }
                    .task(id: query) {
                        // Type-ahead, debounced.
                        try? await Task.sleep(for: .milliseconds(350))
                        guard !Task.isCancelled else { return }
                        await search()
                    }
                if searching {
                    ProgressView().controlSize(.small)
                } else if let searchError {
                    Text(searchError).foregroundStyle(.secondary)
                }
                ForEach(results) { place in
                    Button {
                        model.choose(place)
                        query = ""
                        results = []
                    } label: {
                        VStack(alignment: .leading) {
                            Text(place.name)
                            if !place.detail.isEmpty {
                                Text(place.detail).font(.caption).foregroundStyle(.secondary)
                            }
                        }
                    }
                    .buttonStyle(.plain)
                }
            }

            if !model.config.places.isEmpty {
                Section("Saved places") {
                    ForEach(model.config.places) { place in
                        HStack {
                            Button(place.name) { model.choose(place) }
                                .buttonStyle(.plain)
                            if !place.detail.isEmpty {
                                Text(place.detail).font(.caption).foregroundStyle(.secondary)
                            }
                            Spacer()
                            Button {
                                model.forget(place)
                            } label: {
                                Image(systemName: "minus.circle")
                            }
                            .buttonStyle(.borderless)
                            .accessibilityLabel("Remove \(place.name)")
                        }
                    }
                }
            }

            Section {
                Toggle("Open at Login", isOn: Binding(get: { model.opensAtLogin },
                                                      set: { model.setOpensAtLogin($0) }))
                if model.loginStatus == .requiresApproval {
                    VStack(alignment: .leading, spacing: 6) {
                        Text("macOS needs your approval before Horizon can open at login.")
                            .foregroundStyle(.secondary)
                        Button("Open Login Items Settings") { SMAppService.openSystemSettingsLoginItems() }
                    }
                }
                if let error = model.loginError {
                    Text(error).foregroundStyle(.secondary)
                        .fixedSize(horizontal: false, vertical: true)
                }
                Toggle("Show in Dock", isOn: Binding(get: { model.showInDock },
                                                     set: { model.setShowInDock($0) }))
            } header: {
                Text("General")
            } footer: {
                Text("Horizon stays in the menu bar either way.")
                    .foregroundStyle(.secondary)
            }

            Section("Appearance") {
                LabeledContent("Frosted glass") {
                    HStack(spacing: 8) {
                        Image(systemName: "circle.dotted").foregroundStyle(.secondary)
                            .accessibilityHidden(true)
                        Slider(value: Binding(get: { model.glass },
                                              set: { model.setGlass($0, save: false) }),
                               in: 0...1) { editing in
                            if !editing { model.setGlass(model.glass, save: true) }
                        }
                        .accessibilityLabel("Frosted glass")
                        .accessibilityValue("\(Int(model.glass * 100)) percent")
                        Image(systemName: "circle.fill").foregroundStyle(.secondary)
                            .accessibilityHidden(true)
                    }
                    .frame(width: 200)
                }
                Picker("Units", selection: Binding(get: { model.units }, set: { model.setUnits($0) })) {
                    Text("Celsius").tag("C")
                    Text("Fahrenheit").tag("F")
                }
                Picker("Theme", selection: Binding(get: { model.theme }, set: { model.setTheme($0) })) {
                    Text("Follow System").tag("system")
                    Text("Light").tag("light")
                    Text("Dark").tag("dark")
                }
            }

            Section("About") {
                LabeledContent("Version", value: Self.version)
                Link("Weather data by Open-Meteo.com (CC BY 4.0)",
                     destination: URL(string: "https://open-meteo.com/")!)
                Link("Privacy Policy",
                     destination: URL(string: "https://bartoszmilewski-engineeringsupport.github.io/horizon/privacy/")!)
            }
        }
        .formStyle(.grouped)
        .onAppear { model.refreshLoginStatus() }
        .frame(width: 420, height: 520)
    }

    private func search() async {
        let text = query.trimmingCharacters(in: .whitespaces)
        guard text.count >= 2 else {
            results = []
            searchError = nil
            return
        }
        searching = true
        defer { searching = false }
        do {
            results = try await WeatherService.searchPlaces(text)
            searchError = results.isEmpty ? "No places match \u{201C}\(text)\u{201D}." : nil
        } catch is CancellationError {
        } catch let error as URLError where error.code == .cancelled {
        } catch {
            searchError = "Places could not be searched. Check the connection."
        }
    }

    private static var version: String {
        let info = Bundle.main.infoDictionary
        let short = info?["CFBundleShortVersionString"] as? String ?? "?"
        let build = info?["CFBundleVersion"] as? String ?? "?"
        return "\(short) (\(build))"
    }
}
