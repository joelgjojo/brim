import AppKit

/// Small floating label used while scrubbing. Volume and brightness use the real macOS HUD instead.
@MainActor
final class HUD {
    static let shared = HUD()

    private lazy var label: NSTextField = {
        let l = NSTextField(labelWithString: "")
        l.font = .monospacedDigitSystemFont(ofSize: 20, weight: .semibold)
        l.alignment = .center
        l.textColor = .labelColor
        return l
    }()

    private lazy var panel: NSPanel = {
        let size = NSSize(width: 200, height: 60)
        let p = NSPanel(contentRect: NSRect(origin: .zero, size: size),
                        styleMask: [.borderless, .nonactivatingPanel],
                        backing: .buffered, defer: true)
        p.isOpaque = false
        p.backgroundColor = .clear
        p.level = .statusBar
        p.ignoresMouseEvents = true
        p.hasShadow = true
        p.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary]

        let fx = NSVisualEffectView(frame: NSRect(origin: .zero, size: size))
        fx.material = .hudWindow
        fx.blendingMode = .behindWindow
        fx.state = .active
        fx.wantsLayer = true
        fx.layer?.cornerRadius = 16
        fx.layer?.masksToBounds = true

        label.frame = NSRect(x: 8, y: (size.height - 26) / 2, width: size.width - 16, height: 26)
        label.autoresizingMask = [.width]
        fx.addSubview(label)
        p.contentView = fx
        return p
    }()

    private var hideItem: DispatchWorkItem?

    func show(_ text: String) {
        hideItem?.cancel()
        label.stringValue = text
        let mouse = NSEvent.mouseLocation
        let screen = NSScreen.screens.first { NSMouseInRect(mouse, $0.frame, false) } ?? NSScreen.main
        if let frame = screen?.visibleFrame {
            panel.setFrameOrigin(NSPoint(x: frame.midX - panel.frame.width / 2, y: frame.minY + 120))
        }
        panel.orderFrontRegardless()
    }

    func hide(after delay: TimeInterval = 0) {
        hideItem?.cancel()
        let item = DispatchWorkItem {
            MainActor.assumeIsolated { HUD.shared.panel.orderOut(nil) }
        }
        hideItem = item
        DispatchQueue.main.asyncAfter(deadline: .now() + delay, execute: item)
    }
}
