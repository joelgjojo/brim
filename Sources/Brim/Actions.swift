import AppKit

@MainActor
enum ActionRunner {
    static func run(_ action: ActionSpec) {
        switch action.type.lowercased() {
        case "mute":
            SystemKeys.press(.mute)
        case "playpause":
            SystemKeys.press(.play)
        case "app":
            toggleApp(action.value)
        case "url":
            open(action.value, browser: action.browser)
        case "keys":
            guard let name = action.key, let code = KeyMap.code(for: name) else {
                log.error("unknown key in action \(String(describing: action), privacy: .public)")
                return
            }
            SystemKeys.key(code, flags: KeyMap.flags(action.modifiers ?? []))
        case "shortcut":
            runShortcut(action.value)
        default:
            log.error("unknown action type \(action.type, privacy: .public)")
        }
    }

    /// Opens an app, or hides it if it's already in front.
    private static func toggleApp(_ value: String?) {
        guard let value else { return }
        let appURL: URL? = value.hasPrefix("/") || value.hasPrefix("~")
            ? URL(fileURLWithPath: (value as NSString).expandingTildeInPath)
            : NSWorkspace.shared.urlForApplication(withBundleIdentifier: value)
        guard let appURL else {
            log.error("app not found: \(value, privacy: .public)")
            return
        }
        if let front = NSWorkspace.shared.frontmostApplication,
           front.bundleURL?.standardizedFileURL == appURL.standardizedFileURL {
            front.hide()
            return
        }
        NSWorkspace.shared.openApplication(at: appURL, configuration: NSWorkspace.OpenConfiguration())
    }

    /// Opens a web link, file, folder or app link — optionally in a specific browser.
    private static func open(_ value: String?, browser: String?) {
        guard let value else { return }
        let target: URL?
        if value.hasPrefix("/") || value.hasPrefix("~") {
            target = URL(fileURLWithPath: (value as NSString).expandingTildeInPath)
        } else {
            target = URL(string: value)
        }
        guard let target else { return }
        if let browser, let browserURL = NSWorkspace.shared.urlForApplication(withBundleIdentifier: browser) {
            NSWorkspace.shared.open([target], withApplicationAt: browserURL, configuration: NSWorkspace.OpenConfiguration())
        } else {
            NSWorkspace.shared.open(target)
        }
    }

    /// Runs a shortcut from the Shortcuts app in the background.
    private static func runShortcut(_ name: String?) {
        guard let name, !name.isEmpty else { return }
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/shortcuts")
        process.arguments = ["run", name]
        do { try process.run() } catch { log.error("shortcut failed: \(String(describing: error), privacy: .public)") }
    }
}

@MainActor
enum Haptics {
    static func tick() {
        NSHapticFeedbackManager.defaultPerformer.perform(.alignment, performanceTime: .now)
    }
}
