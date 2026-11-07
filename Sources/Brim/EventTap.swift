import AppKit

/// Listens to left-mouse events so edge clicks can be swallowed before apps see them.
/// Needs the Accessibility permission.
final class EventTap {
    private var port: CFMachPort?
    private var source: CFRunLoopSource?

    var isRunning: Bool { port != nil }

    func start() -> Bool {
        if port != nil { return true }
        let types: [CGEventType] = [.leftMouseDown, .leftMouseUp, .leftMouseDragged]
        let mask = types.reduce(CGEventMask(0)) { $0 | (CGEventMask(1) << CGEventMask($1.rawValue)) }

        guard let port = CGEvent.tapCreate(
            tap: .cgSessionEventTap,
            place: .headInsertEventTap,
            options: .defaultTap,
            eventsOfInterest: mask,
            callback: brimTapCallback,
            userInfo: Unmanaged.passUnretained(self).toOpaque()
        ) else {
            log.error("could not create event tap (Accessibility not granted?)")
            return false
        }
        self.port = port
        source = CFMachPortCreateRunLoopSource(kCFAllocatorDefault, port, 0)
        CFRunLoopAddSource(CFRunLoopGetMain(), source, .commonModes)
        CGEvent.tapEnable(tap: port, enable: true)
        return true
    }

    fileprivate func reenable() {
        if let port { CGEvent.tapEnable(tap: port, enable: true) }
    }
}

/// Runs on the main run loop.
private func brimTapCallback(
    proxy: CGEventTapProxy,
    type: CGEventType,
    event: CGEvent,
    refcon: UnsafeMutableRawPointer?
) -> Unmanaged<CGEvent>? {
    if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
        log.notice("event tap was disabled (\(type.rawValue)), re-enabling")
        if let refcon { Unmanaged<EventTap>.fromOpaque(refcon).takeUnretainedValue().reenable() }
        return Unmanaged.passUnretained(event)
    }

    let swallow: Bool = MainActor.assumeIsolated {
        let engine = GestureEngine.shared
        switch type {
        case .leftMouseDown: return engine.mouseDown()
        case .leftMouseDragged: return engine.isSwallowing
        case .leftMouseUp: return engine.mouseUp()
        default: return false
        }
    }
    return swallow ? nil : Unmanaged.passUnretained(event)
}
