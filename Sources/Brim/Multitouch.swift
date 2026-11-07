import Foundation
import CMultitouch

/// One finger on the trackpad, in normalized 0...1 coordinates (origin bottom-left).
struct TouchPoint {
    let id: Int32
    var start: CGPoint   // where the finger landed
    var current: CGPoint // where it is now
}

/// Thread-safe store of the fingers currently on the trackpad.
/// Written from the MultitouchSupport callback thread, read on main.
final class TouchTracker {
    static let shared = TouchTracker()

    private let lock = NSLock()
    private var touches: [Int32: TouchPoint] = [:]
    private var activeDevice: UnsafeMutableRawPointer?
    private var _wantsFrames = false

    /// When true, every touch frame triggers a GestureEngine update on main.
    var wantsFrames: Bool {
        get { lock.lock(); defer { lock.unlock() }; return _wantsFrames }
        set { lock.lock(); _wantsFrames = newValue; lock.unlock() }
    }

    func snapshot() -> [TouchPoint] {
        lock.lock(); defer { lock.unlock() }
        return Array(touches.values)
    }

    fileprivate func ingest(device: UnsafeMutableRawPointer?, raw: UnsafeMutablePointer<MTTouch>?, count: Int) {
        lock.lock()

        // With two trackpads connected, the one that was touched first is in charge.
        if let active = activeDevice, active != device, !touches.isEmpty {
            lock.unlock()
            return
        }

        if count == 0 || raw == nil {
            if device == activeDevice || activeDevice == nil {
                touches.removeAll()
                activeDevice = nil
            }
        } else {
            activeDevice = device
            var seen = Set<Int32>()
            for i in 0..<count {
                let t = raw![i]
                guard (3...5).contains(t.state) else { continue } // make / touching / break
                let p = CGPoint(x: CGFloat(t.normalized.position.x), y: CGFloat(t.normalized.position.y))
                seen.insert(t.identifier)
                if var existing = touches[t.identifier] {
                    existing.current = p
                    touches[t.identifier] = existing
                } else {
                    touches[t.identifier] = TouchPoint(id: t.identifier, start: p, current: p)
                }
            }
            touches = touches.filter { seen.contains($0.key) }
        }

        let notify = _wantsFrames
        lock.unlock()

        if notify {
            DispatchQueue.main.async {
                MainActor.assumeIsolated { GestureEngine.shared.update() }
            }
        }
    }
}

/// C callback handed to MultitouchSupport. Runs on a private framework thread.
private let contactCallback: MTContactCallback = { device, touches, count, _, _ in
    TouchTracker.shared.ingest(device: device, raw: touches, count: Int(count))
    return 0
}

/// Loads the private MultitouchSupport framework at runtime and starts every trackpad.
final class MultitouchBridge {
    private typealias CreateListFn = @convention(c) () -> Unmanaged<CFMutableArray>?
    private typealias RegisterFn = @convention(c) (UnsafeMutableRawPointer?, MTContactCallback?) -> Void
    private typealias StartFn = @convention(c) (UnsafeMutableRawPointer?, Int32) -> Void
    private typealias StopFn = @convention(c) (UnsafeMutableRawPointer?) -> Void

    private var createList: CreateListFn?
    private var register: RegisterFn?
    private var unregister: RegisterFn?
    private var startDevice: StartFn?
    private var stopDevice: StopFn?

    private var list: CFMutableArray?
    private var devices: [UnsafeMutableRawPointer] = []

    private func loadFramework() -> Bool {
        if createList != nil { return true }
        let path = "/System/Library/PrivateFrameworks/MultitouchSupport.framework/MultitouchSupport"
        guard let handle = dlopen(path, RTLD_NOW),
              let c = dlsym(handle, "MTDeviceCreateList"),
              let r = dlsym(handle, "MTRegisterContactFrameCallback"),
              let u = dlsym(handle, "MTUnregisterContactFrameCallback"),
              let s = dlsym(handle, "MTDeviceStart"),
              let st = dlsym(handle, "MTDeviceStop")
        else {
            log.error("could not load MultitouchSupport")
            return false
        }
        createList = unsafeBitCast(c, to: CreateListFn.self)
        register = unsafeBitCast(r, to: RegisterFn.self)
        unregister = unsafeBitCast(u, to: RegisterFn.self)
        startDevice = unsafeBitCast(s, to: StartFn.self)
        stopDevice = unsafeBitCast(st, to: StopFn.self)
        return true
    }

    /// Returns false when no trackpad was found.
    @discardableResult
    func start() -> Bool {
        guard loadFramework(), let createList, let register, let startDevice else { return false }
        guard let array = createList()?.takeRetainedValue() else { return false }
        list = array
        for i in 0..<CFArrayGetCount(array) {
            guard let raw = CFArrayGetValueAtIndex(array, i) else { continue }
            let device = UnsafeMutableRawPointer(mutating: raw)
            register(device, contactCallback)
            startDevice(device, 0)
            devices.append(device)
        }
        log.notice("listening to \(self.devices.count) trackpad(s)")
        return !devices.isEmpty
    }

    func stop() {
        for d in devices {
            unregister?(d, contactCallback)
            stopDevice?(d)
        }
        devices.removeAll()
        list = nil
    }

    /// Trackpads can go quiet after sleep, and a Magic Trackpad may have been plugged in.
    @discardableResult
    func restart() -> Bool {
        stop()
        return start()
    }
}
