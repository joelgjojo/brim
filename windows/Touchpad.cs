using System.Runtime.InteropServices;
using static Brim.Native;

namespace Brim;

/// One finger on the touchpad, normalised 0..1 with the origin at the top-left.
sealed class Touch
{
    public int Id;
    public PointF Start;
    public PointF Current;
    public long StartTick;
}

/// A quick single-finger tap that just ended (Windows turns taps into clicks *after* the lift).
sealed record Tap(PointF Start, PointF End, long LiftTick);

/// Reads raw finger positions from Windows Precision Touchpads via Raw Input + the HID parser.
/// Runs on the UI thread (WM_INPUT arrives on a hidden window), so no locking is needed.
sealed class Touchpad : NativeWindow, IDisposable
{
    public event Action? Frame;
    public readonly Dictionary<int, Touch> Touches = new();
    public Tap? LastTap;
    public long LastFrameTick;
    public int DeviceCount { get; private set; }

    private readonly Dictionary<IntPtr, Device?> devices = new();
    private IntPtr activeDevice;
    private int sessionMaxFingers;
    private IntPtr buffer = IntPtr.Zero;
    private int bufferSize;

    public Touchpad()
    {
        CreateHandle(new CreateParams { Caption = "BrimTouchpad" });
        var rid = new[] { new RAWINPUTDEVICE {
            usUsagePage = HID_PAGE_DIGITIZER, usUsage = HID_USAGE_TOUCHPAD, dwFlags = RIDEV_INPUTSINK, hwndTarget = Handle } };
        if (!RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf<RAWINPUTDEVICE>()))
            Log.Write($"RegisterRawInputDevices failed: {Marshal.GetLastWin32Error()}");
        DeviceCount = CountTouchpads();
        Log.Write($"precision touchpads found: {DeviceCount}");
    }

    public void ConsumeTap() => LastTap = null;

    /// Number of HID devices that identify as a Precision Touchpad (digitizer page, touch pad usage).
    public static int CountTouchpads()
    {
        uint count = 0, size = (uint)Marshal.SizeOf<RAWINPUTDEVICELIST>();
        GetRawInputDeviceList(null, ref count, size);
        if (count == 0) return 0;
        var list = new RAWINPUTDEVICELIST[count];
        if (GetRawInputDeviceList(list, ref count, size) == uint.MaxValue) return 0;
        int found = 0;
        foreach (var d in list)
        {
            if (d.dwType != RIM_TYPEHID) continue;
            uint infoSize = (uint)Marshal.SizeOf<RID_DEVICE_INFO_HID>();
            var p = Marshal.AllocHGlobal((int)infoSize);
            try
            {
                Marshal.StructureToPtr(new RID_DEVICE_INFO_HID { cbSize = infoSize }, p, false);
                if (GetRawInputDeviceInfo(d.hDevice, RIDI_DEVICEINFO, p, ref infoSize) == uint.MaxValue) continue;
                var info = Marshal.PtrToStructure<RID_DEVICE_INFO_HID>(p);
                if (info.usUsagePage == HID_PAGE_DIGITIZER && info.usUsage == HID_USAGE_TOUCHPAD) found++;
            }
            finally { Marshal.FreeHGlobal(p); }
        }
        return found;
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_INPUT)
        {
            try { OnInput(m.LParam); }
            catch (Exception e) { Log.Write("WM_INPUT: " + e.Message); }
        }
        base.WndProc(ref m);
    }

    private unsafe void OnInput(IntPtr hRawInput)
    {
        uint headerSize = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
        uint size = 0;
        GetRawInputData(hRawInput, RID_INPUT, IntPtr.Zero, ref size, headerSize);
        if (size == 0) return;
        if (size > bufferSize)
        {
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            buffer = Marshal.AllocHGlobal((int)size);
            bufferSize = (int)size;
        }
        if (GetRawInputData(hRawInput, RID_INPUT, buffer, ref size, headerSize) != size) return;

        var header = Marshal.PtrToStructure<RAWINPUTHEADER>(buffer);
        if (header.dwType != RIM_TYPEHID) return;
        var hid = Marshal.PtrToStructure<RAWHID>(buffer + (int)headerSize);
        var dev = GetDevice(header.hDevice);
        if (dev == null) return;

        var data = buffer + (int)headerSize + Marshal.SizeOf<RAWHID>();
        for (int i = 0; i < hid.dwCount; i++)
        {
            var frame = dev.Parse(data + (int)(i * hid.dwSizeHid), hid.dwSizeHid);
            if (frame != null) Ingest(header.hDevice, frame);
        }
    }

    private Device? GetDevice(IntPtr h)
    {
        if (devices.TryGetValue(h, out var d)) return d;
        d = Device.Create(h);
        devices[h] = d;
        Log.Write(d == null ? $"device {h}: not a usable touchpad" : $"device {h}: {d.Fingers.Count} finger slots");
        return d;
    }

    private void Ingest(IntPtr device, List<Contact> contacts)
    {
        long now = Environment.TickCount64;
        // With two touchpads, whichever was touched first is in charge until all fingers lift.
        if (activeDevice != IntPtr.Zero && activeDevice != device && Touches.Count > 0) return;
        activeDevice = device;

        var seen = new HashSet<int>();
        foreach (var c in contacts)
        {
            if (!c.Tip) continue;
            seen.Add(c.Id);
            var p = new PointF(c.X, c.Y);
            if (Touches.TryGetValue(c.Id, out var t)) t.Current = p;
            else Touches[c.Id] = new Touch { Id = c.Id, Start = p, Current = p, StartTick = now };
        }
        sessionMaxFingers = Math.Max(sessionMaxFingers, Touches.Count(kv => seen.Contains(kv.Key)));

        foreach (var id in Touches.Keys.Where(k => !seen.Contains(k)).ToList())
        {
            var t = Touches[id];
            Touches.Remove(id);
            if (Touches.Count == 0 && sessionMaxFingers == 1 && now - t.StartTick < 300 && Dist(t.Start, t.Current) < 0.04f)
                LastTap = new Tap(t.Start, t.Current, now);
        }
        if (Touches.Count == 0) { sessionMaxFingers = 0; activeDevice = IntPtr.Zero; }

        LastFrameTick = now;
        Frame?.Invoke();
    }

    private static float Dist(PointF a, PointF b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    public void Dispose()
    {
        foreach (var d in devices.Values) d?.Dispose();
        devices.Clear();
        if (buffer != IntPtr.Zero) { Marshal.FreeHGlobal(buffer); buffer = IntPtr.Zero; }
        DestroyHandle();
    }

    // ---------------------------------------------------------------------------------

    internal sealed record Contact(int Id, bool Tip, float X, float Y);
    internal sealed record Finger(ushort Link, int MinX, int MaxX, int MinY, int MaxY);

    /// One Precision Touchpad: its HID layout and the frame being assembled.
    /// In "hybrid" mode a frame with many fingers is split over several reports; the first carries the contact count.
    internal sealed class Device : IDisposable
    {
        public readonly List<Finger> Fingers = new();
        private IntPtr pp;
        private int expected, received;
        private List<Contact> pending = new();
        private readonly ushort[] usages = new ushort[32];

        public static Device? Create(IntPtr h)
        {
            uint size = 0;
            GetRawInputDeviceInfo(h, RIDI_PREPARSEDDATA, IntPtr.Zero, ref size);
            if (size == 0) return null;
            var pp = Marshal.AllocHGlobal((int)size);
            if (GetRawInputDeviceInfo(h, RIDI_PREPARSEDDATA, pp, ref size) == uint.MaxValue) { Marshal.FreeHGlobal(pp); return null; }

            var caps = new HIDP_CAPS { Reserved = new ushort[17] };
            if (HidP_GetCaps(pp, ref caps) != HIDP_STATUS_SUCCESS || caps.NumberInputValueCaps == 0) { Marshal.FreeHGlobal(pp); return null; }
            ushort n = caps.NumberInputValueCaps;
            var vcaps = new HIDP_VALUE_CAPS[n];
            if (HidP_GetValueCaps(HidP_Input, vcaps, ref n, pp) != HIDP_STATUS_SUCCESS) { Marshal.FreeHGlobal(pp); return null; }

            var xs = new Dictionary<ushort, (int, int)>();
            var ys = new Dictionary<ushort, (int, int)>();
            for (int i = 0; i < n; i++)
            {
                var c = vcaps[i];
                if (c.UsagePage != HID_PAGE_GENERIC) continue;
                if (c.UsageMinOrUsage == HID_USAGE_X) xs[c.LinkCollection] = (c.LogicalMin, c.LogicalMax);
                else if (c.UsageMinOrUsage == HID_USAGE_Y) ys[c.LinkCollection] = (c.LogicalMin, c.LogicalMax);
            }
            var d = new Device { pp = pp };
            foreach (var (link, (minX, maxX)) in xs.OrderBy(kv => kv.Key))
                if (ys.TryGetValue(link, out var y) && maxX > minX && y.Item2 > y.Item1)
                    d.Fingers.Add(new Finger(link, minX, maxX, y.Item1, y.Item2));
            if (d.Fingers.Count == 0) { d.Dispose(); return null; }
            return d;
        }

        /// Returns the completed list of contacts when this report finishes a frame, else null.
        public List<Contact>? Parse(IntPtr report, uint length)
        {
            if (HidP_GetUsageValue(HidP_Input, HID_PAGE_DIGITIZER, 0, HID_USAGE_CONTACT_COUNT, out uint count, pp, report, length) == HIDP_STATUS_SUCCESS
                && count > 0)
            {
                expected = (int)count; received = 0; pending = new List<Contact>();
            }
            else if (expected == 0)
            {
                // No frame in progress and no contact count: treat this report as a whole frame.
                expected = Fingers.Count; received = 0; pending = new List<Contact>();
            }

            foreach (var f in Fingers)
            {
                if (received >= expected) break;
                uint len = (uint)usages.Length;
                bool tip = false;
                if (HidP_GetUsages(HidP_Input, HID_PAGE_DIGITIZER, f.Link, usages, ref len, pp, report, length) == HIDP_STATUS_SUCCESS)
                    for (int i = 0; i < len; i++) if (usages[i] == HID_USAGE_TIP_SWITCH) { tip = true; break; }
                if (HidP_GetUsageValue(HidP_Input, HID_PAGE_DIGITIZER, f.Link, HID_USAGE_CONTACT_ID, out uint id, pp, report, length) != HIDP_STATUS_SUCCESS) id = f.Link;
                HidP_GetUsageValue(HidP_Input, HID_PAGE_GENERIC, f.Link, HID_USAGE_X, out uint x, pp, report, length);
                HidP_GetUsageValue(HidP_Input, HID_PAGE_GENERIC, f.Link, HID_USAGE_Y, out uint y, pp, report, length);
                float nx = Math.Clamp(((int)x - f.MinX) / (float)(f.MaxX - f.MinX), 0f, 1f);
                float ny = Math.Clamp(((int)y - f.MinY) / (float)(f.MaxY - f.MinY), 0f, 1f);
                pending.Add(new Contact((int)id, tip, nx, ny));
                received++;
            }

            if (received < expected) return null;
            expected = 0;
            return pending;
        }

        public void Dispose()
        {
            if (pp != IntPtr.Zero) { Marshal.FreeHGlobal(pp); pp = IntPtr.Zero; }
        }
    }
}
