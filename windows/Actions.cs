using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using static Brim.Native;

namespace Brim;

static class Keys2
{
    public const ushort VOLUME_MUTE = 0xAD, VOLUME_DOWN = 0xAE, VOLUME_UP = 0xAF, MEDIA_PLAY_PAUSE = 0xB3;
    public const ushort LEFT = 0x25, UP = 0x26, RIGHT = 0x27, DOWN = 0x28;

    private static readonly HashSet<ushort> Extended = new()
    {
        VOLUME_MUTE, VOLUME_DOWN, VOLUME_UP, MEDIA_PLAY_PAUSE, LEFT, UP, RIGHT, DOWN,
        0x21, 0x22, 0x23, 0x24, 0x2D, 0x2E, 0x5B, 0x5C, // page up/down, end, home, insert, delete, win keys
    };

    private static INPUT Key(ushort vk, bool up) => new()
    {
        type = INPUT_KEYBOARD,
        U = new InputUnion { ki = new KEYBDINPUT {
            wVk = vk, dwFlags = (up ? KEYEVENTF_KEYUP : 0) | (Extended.Contains(vk) ? KEYEVENTF_EXTENDEDKEY : 0) } },
    };

    /// Presses a key (optionally with modifiers held) in one atomic SendInput call.
    public static void Press(ushort vk, IReadOnlyList<ushort>? modifiers = null, int repeat = 1)
    {
        var mods = modifiers ?? Array.Empty<ushort>();
        var list = new List<INPUT>();
        foreach (var m in mods) list.Add(Key(m, false));
        for (int i = 0; i < repeat; i++) { list.Add(Key(vk, false)); list.Add(Key(vk, true)); }
        for (int i = mods.Count - 1; i >= 0; i--) list.Add(Key(mods[i], true));
        if (list.Count == 0) return;
        var arr = list.ToArray();
        if (SendInput((uint)arr.Length, arr, Marshal.SizeOf<INPUT>()) != arr.Length)
            Log.Write($"SendInput sent fewer keys than asked (error {Marshal.GetLastWin32Error()})");
    }

    public static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    public static readonly Dictionary<string, ushort> Names = BuildNames();
    private static Dictionary<string, ushort> BuildNames()
    {
        var d = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase);
        for (char c = 'a'; c <= 'z'; c++) d[c.ToString()] = (ushort)char.ToUpperInvariant(c);
        for (char c = '0'; c <= '9'; c++) d[c.ToString()] = c;
        for (int i = 1; i <= 12; i++) d["f" + i] = (ushort)(0x6F + i);
        foreach (var (k, v) in new (string, ushort)[] {
            ("-", 0xBD), ("=", 0xBB), ("[", 0xDB), ("]", 0xDD), (";", 0xBA), ("'", 0xDE), (",", 0xBC), (".", 0xBE),
            ("/", 0xBF), ("\\", 0xDC), ("`", 0xC0), ("return", 0x0D), ("enter", 0x0D), ("tab", 0x09), ("space", 0x20),
            ("delete", 0x08), ("backspace", 0x08), ("forwarddelete", 0x2E), ("del", 0x2E), ("escape", 0x1B), ("esc", 0x1B),
            ("left", LEFT), ("right", RIGHT), ("up", UP), ("down", DOWN), ("home", 0x24), ("end", 0x23),
            ("pageup", 0x21), ("pagedown", 0x22), ("printscreen", 0x2C), ("insert", 0x2D) })
            d[k] = v;
        return d;
    }

    public static List<ushort> Modifiers(IEnumerable<string> names)
    {
        var list = new List<ushort>();
        foreach (var n in names)
        {
            switch (n.ToLowerInvariant())
            {
                case "ctrl": case "control": case "cmd": case "command": case "⌘": case "⌃": list.Add(VK_CONTROL); break;
                case "shift": case "⇧": list.Add(VK_SHIFT); break;
                case "alt": case "opt": case "option": case "⌥": list.Add(VK_MENU); break;
                case "win": case "windows": case "super": list.Add(VK_LWIN); break;
                default: Log.Write("unknown modifier " + n); break;
            }
        }
        return list;
    }
}

static class ActionRunner
{
    public static void Run(ActionSpec a)
    {
        try
        {
            switch (a.Type.ToLowerInvariant())
            {
                case "mute": Keys2.Press(Keys2.VOLUME_MUTE); break;
                case "playpause": Keys2.Press(Keys2.MEDIA_PLAY_PAUSE); break;
                case "app":
                    if (!string.IsNullOrWhiteSpace(a.Value)) Shell(Environment.ExpandEnvironmentVariables(a.Value));
                    break;
                case "url":
                    if (string.IsNullOrWhiteSpace(a.Value)) break;
                    if (!string.IsNullOrWhiteSpace(a.Browser))
                        Process.Start(new ProcessStartInfo(a.Browser, a.Value) { UseShellExecute = true });
                    else Shell(a.Value);
                    break;
                case "keys":
                    if (a.Key != null && Keys2.Names.TryGetValue(a.Key, out var vk))
                        Keys2.Press(vk, Keys2.Modifiers(a.Modifiers ?? new()));
                    else Log.Write("unknown key in action " + a);
                    break;
                case "run":
                    if (!string.IsNullOrWhiteSpace(a.Value))
                        Process.Start(new ProcessStartInfo("cmd.exe", "/c " + a.Value) { CreateNoWindow = true, UseShellExecute = false });
                    break;
                case "shortcut":
                    Log.Write("\"shortcut\" actions are macOS-only; use \"run\" on Windows");
                    break;
                default: Log.Write("unknown action type " + a.Type); break;
            }
        }
        catch (Exception e) { Log.Write($"action {a} failed: {e.Message}"); }
    }

    private static void Shell(string target) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
}

/// Laptop display brightness through WMI. WMI calls are slow, so they run on a worker thread;
/// steps that arrive while one is in flight are merged into the next call.
static class Brightness
{
    private static readonly object gate = new();
    private static int pending;
    private static int? current;
    private static bool running;
    public static bool Unsupported { get; private set; }

    /// Changes brightness by `delta` percent. `onLevel` is called on the UI thread with the new level (0..100), or -1 if unsupported.
    public static void Nudge(int delta, Control ui, Action<int> onLevel)
    {
        lock (gate)
        {
            pending += delta;
            if (running) return;
            running = true;
        }
        Task.Run(() =>
        {
            while (true)
            {
                int d;
                lock (gate)
                {
                    d = pending; pending = 0;
                    if (d == 0) { running = false; return; }
                }
                int level = Apply(d);
                try { ui.BeginInvoke(() => onLevel(level)); } catch { }
            }
        });
    }

    /// Forget the cached level so the next slide re-reads it (the user may have used the keys meanwhile).
    public static void Invalidate() { lock (gate) current = null; }

    private static int Apply(int delta)
    {
        try
        {
            if (current == null)
            {
                using var s = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
                foreach (ManagementObject o in s.Get()) { current = Convert.ToInt32(o["CurrentBrightness"]); break; }
                if (current == null) { Unsupported = true; return -1; }
            }
            int target = Math.Clamp(current.Value + delta, 0, 100);
            using var m = new ManagementObjectSearcher(@"root\WMI", "SELECT * FROM WmiMonitorBrightnessMethods");
            foreach (ManagementObject o in m.Get()) o.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)target });
            current = target;
            return target;
        }
        catch (Exception e)
        {
            Log.Write("brightness: " + e.Message);
            Unsupported = true;
            return -1;
        }
    }
}
