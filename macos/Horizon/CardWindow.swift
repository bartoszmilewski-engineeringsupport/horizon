import AppKit
import SwiftUI

/// The card's window, owned by AppKit rather than a SwiftUI scene.
///
/// A SwiftUI `Window` resizes itself to its content, from the bottom-left
/// corner where AppKit keeps the origin, and it resizes back whenever the app
/// tries to size it: opening the week made the top of the card jump, and a
/// window sized by hand snapped straight back. Here the window is a plain
/// borderless one that only this class sizes, and the top-left corner never
/// moves. Opening the week grows the window first (the new part is
/// transparent) and the card animates down into it; folding animates the card
/// up first and shrinks the window afterwards.
@MainActor
final class CardWindow {
    static let shared = CardWindow()

    private var window: NSWindow?
    private var observers: [NSObjectProtocol] = []
    private var saveTask: Task<Void, Never>?
    private weak var model: AppModel?

    private let tokens = Tokens.shared

    /// Borderless windows refuse to become key unless told otherwise, and the
    /// card has buttons and a keyboard shortcut.
    private final class Panel: NSWindow {
        override var canBecomeKey: Bool { true }
        override var canBecomeMain: Bool { true }
    }

    var isVisible: Bool { window?.isVisible ?? false }

    func show(model: AppModel) {
        self.model = model
        let window = self.window ?? makeWindow(model: model)
        self.window = window
        NSApp.activate(ignoringOtherApps: true)
        window.makeKeyAndOrderFront(nil)
    }

    func hide() {
        window?.orderOut(nil)
    }

    func toggle(model: AppModel) {
        if isVisible { hide() } else { show(model: model) }
    }

    private func makeWindow(model: AppModel) -> NSWindow {
        let size = NSSize(width: tokens.cardWidth, height: tokens.cardHeight)
        let window = Panel(contentRect: NSRect(origin: .zero, size: size),
                           styleMask: [.borderless], backing: .buffered, defer: false)
        window.isOpaque = false
        window.backgroundColor = .clear
        window.hasShadow = true
        window.isReleasedWhenClosed = false
        window.collectionBehavior = [.fullScreenNone, .managed]
        window.title = "Horizon"

        let root = CardRoot()
            .environment(model)
            .environment(\.cardWindow, self)
        let host = NSHostingView(rootView: root)
        // The window is sized here, never by the SwiftUI content.
        host.sizingOptions = []
        host.frame = NSRect(origin: .zero, size: size)
        host.autoresizingMask = [.width, .height]
        window.contentView = host

        if let point = model.savedPosition, Self.isOnScreen(point) {
            window.setFrameTopLeftPoint(point)
        } else if let screen = NSScreen.main {
            // First launch: the top right corner, clear of the menu bar.
            let visible = screen.visibleFrame
            window.setFrameTopLeftPoint(CGPoint(x: visible.maxX - size.width - 24, y: visible.maxY - 24))
        }

        observers.append(NotificationCenter.default.addObserver(
            forName: NSWindow.didMoveNotification, object: window, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.moved() }
        })
        return window
    }

    /// Resize to `height`, keeping the top-left corner where it is.
    func setHeight(_ height: CGFloat) {
        guard let window else { return }
        var frame = window.frame
        guard abs(frame.height - height) > 0.5 else { return }
        let top = frame.maxY
        frame.size.height = height
        frame.origin.y = top - height
        window.setFrame(frame, display: true, animate: false)
        window.invalidateShadow()
    }

    /// The shadow follows the opaque pixels, so it must be recomputed once the
    /// card has finished changing shape.
    func refreshShadow() {
        window?.invalidateShadow()
    }

    /// If the open card would run off the bottom of the screen, glide it up
    /// just enough. The only time the card moves without being dragged.
    func keepOnScreen() {
        guard let window, let screen = window.screen ?? NSScreen.main else { return }
        let visible = screen.visibleFrame
        var frame = window.frame
        guard frame.minY < visible.minY else { return }
        frame.origin.y = visible.minY
        window.setFrame(frame, display: true, animate: true)
    }

    /// The theme applies to the whole window, so system controls in the card
    /// follow it too.
    func apply(theme: String) {
        switch theme {
        case "light": window?.appearance = NSAppearance(named: .aqua)
        case "dark": window?.appearance = NSAppearance(named: .darkAqua)
        default: window?.appearance = nil
        }
    }

    private func moved() {
        guard let window else { return }
        let topLeft = CGPoint(x: window.frame.minX, y: window.frame.maxY)
        saveTask?.cancel()
        saveTask = Task { @MainActor [weak self] in
            try? await Task.sleep(for: .milliseconds(600))
            guard !Task.isCancelled else { return }
            self?.model?.savePosition(topLeft)
        }
    }

    private static func isOnScreen(_ point: CGPoint) -> Bool {
        NSScreen.screens.contains { $0.visibleFrame.insetBy(dx: -40, dy: -40).contains(point) }
    }
}

/// The card hung from the top of its window, which may be taller than the
/// card while the week opens or folds.
private struct CardRoot: View {
    @Environment(AppModel.self) private var model
    @Environment(\.cardWindow) private var cardWindow

    var body: some View {
        CardView()
            .frame(width: Tokens.shared.cardWidth)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
            .onAppear { cardWindow?.apply(theme: model.theme) }
            .onChange(of: model.theme) { _, theme in cardWindow?.apply(theme: theme) }
    }
}

extension EnvironmentValues {
    @Entry var cardWindow: CardWindow? = nil
}

/// Opens the Settings window from views that live outside a SwiftUI scene,
/// where the `openSettings` action has nothing to open.
@MainActor
func openHorizonSettings() {
    NSApp.activate(ignoringOtherApps: true)
    NSApp.sendAction(Selector(("showSettingsWindow:")), to: nil, from: nil)
}
