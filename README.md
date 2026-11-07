# Brim

**Free, open-source edge controls for your Mac trackpad.** Now in beta for [Windows](#windows-beta) and [Linux](#linux-beta) too.

Click and slide along the edges of your trackpad to change volume and brightness, scrub through videos, and give the top corners a job. The middle of the trackpad works exactly as before.

| Zone | What it does |
| --- | --- |
| **Right edge** | Click, slide up/down → system volume (real macOS HUD, same steps as the keys) |
| **Left edge** | Click, slide up/down → display brightness |
| **Bottom edge** | Click, slide left/right, release → seek the video/music in the front app |
| **Top corners** | Click 1–4 times → mute, open an app or link, press a key combo, run a Shortcut |

- **Never in the way** — a gesture needs one finger that *lands* in a strip *and* a physical click. Palms, typing, scrolling and multi-finger gestures are ignored.
- **Feels native** — haptic tick per step, the pointer freezes while you slide, Shift+Option for quarter steps.
- **Private** — no network at all. Touches never leave your Mac.
- **Tiny** — a single Swift menu bar app, no Dock icon, no dependencies.

---

## Requirements

- Apple silicon Mac, macOS 14 Sonoma or later
- Built-in Force Touch trackpad or a Magic Trackpad
- Accessibility permission (asked on first launch)

## Install

### One line (easiest)

```bash
curl -fsSL https://joelgjojo.github.io/brim/install.sh | bash
```

Downloads the latest release into `/Applications` and opens it — no "can't verify" warning, because files fetched with `curl` aren't quarantined. Then grant **Accessibility** (System Settings → Privacy & Security → Accessibility → Brim). [Read the script](docs/install.sh) first if you like; it's short.

### Download

1. Download `Brim.zip` from [Releases](../../releases/latest), unzip it and move `Brim.app` to `/Applications`.
2. Open Brim. Releases aren't notarized yet, so the first time macOS says it *can't verify* the app. Click **Done** (not Move to Trash).
3. Open **System Settings → Privacy & Security**, scroll down and click **Open Anyway** next to "Brim was blocked", then confirm.
4. Grant **Accessibility** when asked (System Settings → Privacy & Security → Accessibility → Brim).

Prefer Terminal? This skips steps 2–3:

```bash
xattr -dr com.apple.quarantine /Applications/Brim.app && open /Applications/Brim.app
```

> On macOS 15 and later, right-click → Open no longer bypasses this warning — use **Open Anyway** as above.

### Build from source

Needs the Xcode command line tools (`xcode-select --install`).

```bash
git clone https://github.com/joelgjojo/brim.git
cd brim
./scripts/build-app.sh --install
```

Then grant Accessibility when asked (System Settings → Privacy & Security → Accessibility → Brim).

> **Rebuilt and gestures stopped working?** Each ad-hoc build has a new signature, so macOS silently drops the old permission. Remove Brim from the Accessibility list with **–** and add it again. To avoid this, sign with a stable identity: `SIGN_ID="Apple Development: you@example.com" ./scripts/build-app.sh --install`.

## Windows (beta)

Brim also runs on Windows 10/11 laptops. Same gestures, same `config.json`; it lives in the system tray. **Beta:** please report anything odd.

### Install on Windows

1. **Check your touchpad.** Open **Settings → Bluetooth & devices → Touchpad**. It should say *"Your PC has a precision touchpad"*. If it doesn't, Brim can't read your fingers (older Synaptics/ELAN drivers aren't supported).
2. **Install.** Open **PowerShell** (Start → type *PowerShell*) and paste:

   ```powershell
   irm https://joelgjojo.github.io/brim/install.ps1 | iex
   ```

   It installs to your user folder (no admin), adds Brim to the Start menu and starts it.

   *Or by hand:* download `Brim-Windows-x64.zip` (most laptops) or `Brim-Windows-arm64.zip` (Snapdragon / Copilot+ PCs) from the [Windows release](../../releases?q=windows&expanded=true), unzip, double-click `Brim.exe`. If SmartScreen says *"Windows protected your PC"* → **More info → Run anyway** (Brim isn't code-signed).
3. **Find it in the tray.** Click **^** next to the clock — the dashed green rectangle is Brim. Right-click it → **Start with Windows** so it's always on.

### Use it

Every edge gesture is **click, hold, slide** — one finger, starting inside the strip. A normal click in the middle of the touchpad still works as before.

| Edge | Steps |
| --- | --- |
| **Right edge → volume** | Put one finger on the right edge, press down to click, keep holding and slide **up** (louder) or **down** (quieter). The Windows volume popup shows each step. |
| **Left edge → brightness** | Same on the left edge. A small Brim pill shows the level. Works on the laptop's own screen, not external monitors. |
| **Bottom edge → scrub (seek a video)** | 1. Play a video and click on it once so its window is in front. 2. Put one finger on the bottom edge, click and hold. 3. Slide **right** to go forward or **left** to go back — a pill shows how far, e.g. **▶▶ +30s** (5 s per step). 4. **Let go** and the video jumps. Slide out of the strip before letting go to cancel. |
| **Top corners → shortcuts** | **Click or tap** a top corner. Top-left: mute. Top-right: once = Snipping Tool, twice = Task View. Change them in settings. |
| **Finer steps** | Hold **Shift + Alt** while sliding. |

**Scrub works with** YouTube, Netflix and most video sites in Chrome/Edge (click the video first), plus any player that seeks with the ← → arrow keys. Some desktop players (e.g. VLC) use Shift/Alt/Ctrl + arrows instead, so plain scrubbing may do nothing there — tell us which player and we'll add it.

### Settings, help, uninstall

- **Settings:** tray → **Edit Settings…** opens `%APPDATA%\Brim\config.json`; save, then tray → **Reload Settings**. Key combos use `ctrl`, `shift`, `alt`, `win` (`cmd` is treated as `ctrl`), and there's a Windows-only `run` action: `{ "type": "run", "value": "explorer.exe shell:Downloads" }`.
- **Something wrong?** Tray → **Open Log**, and paste it into a [GitHub issue](../../issues).
- **Uninstall:** tray → Quit Brim, then delete `%LOCALAPPDATA%\Programs\Brim` and the *Brim* Start menu shortcut (and untick *Start with Windows* first if you turned it on).
- **Not supported on Windows:** haptic ticks, older non-Precision touchpads, and controlling apps that run as administrator (Windows blocks that).

Source: [`windows/`](windows) (C# / .NET 8; the exe is self-contained, nothing else to install).

## Linux (beta)

Works on X11 **and** Wayland (GNOME, KDE Plasma, and others), on any laptop touchpad that can physically click. It's a single Python file with no dependencies (Python 3.8+, which every distro has).

### Install on Linux

1. **Install.** Open a terminal and paste:

   ```bash
   curl -fsSL https://joelgjojo.github.io/brim/install-linux.sh | bash
   ```

   It asks for your password **once**, to add a small udev rule. That rule lets your logged-in user read the **touchpad only** (not the keyboard) and create virtual input devices — the same method Steam uses for game controllers. Brim then starts now and at every login.
2. **If it says "log out and back in"**, do that once; Brim starts by itself after.

### Use it

Same as everywhere else — one finger, **click, hold, slide**, starting inside the strip:

| Edge | Steps |
| --- | --- |
| **Right edge → volume** | Click and hold on the right edge, slide **up** (louder) or **down**. Your desktop shows its normal volume popup. |
| **Left edge → brightness** | Same on the left edge (your desktop's brightness popup). |
| **Bottom edge → scrub** | Click the video once so it's in front. Click and hold the bottom edge, slide **right** (forward) or **left** (back), **let go** — it jumps 5 s per step. Slide out of the strip first to cancel. |
| **Top corners → shortcuts** | **Click** a top corner. Top-left: mute. Top-right: once = screenshot (Print Screen), twice = Super (Activities / app launcher). |

Differences from the Mac: no on-screen scrub label, no Shift+Option fine steps, and corners need a physical click (tap-to-click happens inside your desktop, after Brim). Tip: to keep the cursor from moving while you slide, Brim holds it still until you lift your finger.

### Settings, help, uninstall

- **Settings:** `~/.config/brim/config.json` (same format as the Mac; key combos use `ctrl`, `shift`, `alt`, `super`; `app` / `run` take a command line). Reload with `pkill -HUP -f brim.py`.
- **Something wrong?** The log is at `~/.local/state/brim/brim.log` — paste it into a [GitHub issue](../../issues). `~/.local/bin/brim --list` shows which touchpad Brim found.
- **Uninstall:** `pkill -f brim.py; rm -rf ~/.local/share/brim ~/.local/bin/brim ~/.config/autostart/brim.desktop`, then `sudo rm /etc/udev/rules.d/70-brim.rules /etc/modules-load.d/brim.conf`.
- **How it works:** Brim grabs the touchpad and re-creates it as an identical virtual touchpad, passing everything through except edge clicks; volume/brightness/arrows go out through a virtual keyboard. If Brim stops, the kernel hands the real touchpad straight back. Source: [`linux/brim.py`](linux/brim.py), with an [end-to-end test](linux/tests/e2e.py) that drives a simulated touchpad in CI.

## Settings

Menu bar icon → **Edit Settings…** opens `~/Library/Application Support/Brim/config.json`. Save it, then **Reload Settings**.

```json
{
  "enabled": true,
  "edgeWidth": 0.10,
  "bottomHeight": 0.12,
  "cornerSize": 0.15,
  "stepDistance": 0.045,
  "scrubStepDistance": 0.035,
  "scrubSecondsPerStep": 5,
  "swapSides": false,
  "haptics": true,
  "corners": {
    "topLeft":  { "1": { "type": "mute" } },
    "topRight": {
      "1": { "type": "keys", "key": "5", "modifiers": ["cmd", "shift"] },
      "2": { "type": "keys", "key": "up", "modifiers": ["ctrl"] },
      "3": { "type": "app",  "value": "com.apple.Notes" }
    }
  }
}
```

All sizes are fractions of the trackpad (0.10 = 10%). Missing keys fall back to the defaults.

**Corner action types**

| `type` | Fields | Example |
| --- | --- | --- |
| `mute` | — | `{ "type": "mute" }` |
| `playPause` | — | `{ "type": "playPause" }` |
| `app` | `value`: bundle id or `.app` path. Clicking again while it's in front hides it. | `{ "type": "app", "value": "com.microsoft.VSCode" }` |
| `url` | `value`: URL, file or folder path. Optional `browser` bundle id. | `{ "type": "url", "value": "https://github.com", "browser": "com.google.Chrome" }` |
| `keys` | `key` + `modifiers` (`cmd`, `shift`, `option`, `ctrl`, `fn`) | `{ "type": "keys", "key": "q", "modifiers": ["ctrl", "cmd"] }` (lock screen) |
| `shortcut` | `value`: name in the Shortcuts app | `{ "type": "shortcut", "value": "Focus On" }` |

A corner with no actions stays a normal part of the trackpad.

## How it works

```
MultitouchSupport (private framework, loaded with dlopen)
        │  raw finger positions, ~100 Hz
        ▼
  TouchTracker ── where each finger landed / is now
        │
CGEventTap (left mouse down/drag/up)  ──►  GestureEngine
        │                                     │ decides: edge gesture or normal click?
        │ swallowed if it's a gesture         ├─ volume / brightness → NX media key events (native HUD)
        ▼                                     ├─ timeline → arrow keys to the front app on release
    your apps                                 └─ corners → ActionRunner
```

| File | Role |
| --- | --- |
| `Multitouch.swift` | Loads MultitouchSupport, tracks fingers per trackpad |
| `EventTap.swift` | Intercepts clicks so edge gestures never reach apps |
| `GestureEngine.swift` | Zones, slide → steps, corner multi-click |
| `SystemKeys.swift` | Media keys and key combos |
| `Actions.swift` | Corner actions, haptics |
| `HUD.swift` | Scrub overlay |
| `Config.swift` | `config.json` model |
| `AppDelegate.swift` | Menu bar, permissions, lifecycle |

## Known limitations / roadmap

PRs welcome on any of these:

- [ ] **Absolute scrubbing** — the bottom edge currently sends arrow keys (works in YouTube, QuickTime, IINA, VLC, Spotify). True position seeking needs MediaRemote, which Apple locked down in macOS 15.4.
- [ ] **Physical distances** — steps use a fraction of the trackpad, so a Magic Trackpad needs a longer slide than a MacBook. Should use millimetres.
- [ ] **Settings window** — replace hand-editing JSON with a SwiftUI settings + welcome flow.
- [ ] **Hot-plug** — a Magic Trackpad connected after launch is picked up only after Reload Settings or wake.
- [ ] **Require a modifier key** option, "bottom quarter only" option.
- [ ] App icon.
- [ ] Notarized releases.

## Contributing

1. Fork, branch, `swift build` to check it compiles.
2. Test on a real trackpad — `./scripts/build-app.sh --install`. Watch the log with `log stream --predicate 'subsystem == "com.vyqodsgn.brim"'`.
3. Open a PR describing what you tested on (MacBook model / Magic Trackpad, macOS version).

## Credits

Inspired by [MacEdge](https://macedge.site) by Aaditya Kumar Sah — a polished paid app with the same idea. If you want a supported, notarized version with a proper settings UI, go buy it.

Brim is an independent, from-scratch implementation. It uses Apple's private MultitouchSupport framework, which may change in future macOS releases.

## License

[MIT](LICENSE) © 2026 Joel G Jojo · [VYQO DSGN](https://vyqo-dsgn.vercel.app)
