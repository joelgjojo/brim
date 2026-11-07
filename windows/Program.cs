using System.Diagnostics;
using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace Brim;

static class Program
{
    [STAThread]
    static void Main()
    {
        using var mutex = new Mutex(true, @"Local\Brim.Windows.SingleInstance", out bool first);
        if (!first) return; // already running
        ApplicationConfiguration.Initialize();
        Application.ThreadException += (_, e) => Log.Write("UI exception: " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("unhandled: " + e.ExceptionObject);
        Application.Run(new BrimApp());
    }
}

/// Tray icon, menu and lifecycle.
sealed class BrimApp : ApplicationContext
{
    public const string RepoUrl = "https://github.com/joelgjojo/brim";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private readonly Control ui = new();
    private readonly Hud hud = new();
    private readonly Touchpad pad;
    private readonly GestureEngine engine;
    private readonly MouseHook hook;
    private readonly NotifyIcon tray;
    private readonly System.Windows.Forms.Timer watchdog = new() { Interval = 250 };

    private static string Version =>
        typeof(BrimApp).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "dev";

    public BrimApp()
    {
        ui.CreateControl();
        Log.Write($"Brim {Version} starting on {Environment.OSVersion}");

        var (config, error) = ConfigStore.Load();
        pad = new Touchpad();
        engine = new GestureEngine(pad, ui, hud) { Config = config };
        hook = new MouseHook(engine);

        tray = new NotifyIcon { Icon = MakeIcon(), Text = "Brim", Visible = true, ContextMenuStrip = new ContextMenuStrip() };
        tray.ContextMenuStrip.Opening += (_, _) => BuildMenu();
        BuildMenu();

        watchdog.Tick += (_, _) => engine.Watchdog();
        watchdog.Start();

        if (pad.DeviceCount == 0)
            Balloon("No Precision Touchpad found",
                "Brim needs a Windows Precision Touchpad (Settings → Bluetooth & devices → Touchpad). Older Synaptics/ELAN drivers aren't supported.");
        else if (!hook.IsInstalled)
            Balloon("Brim couldn't start", "The mouse hook could not be installed. See the log from the tray menu.");
        else if (error != null)
            Balloon("config.json has an error — using defaults", error);
        else
            Balloon("Brim is running", "Click and slide the right edge for volume, left for brightness, bottom to seek.");
    }

    private void Balloon(string title, string text) => tray.ShowBalloonTip(5000, title, text, ToolTipIcon.None);

    private void BuildMenu()
    {
        var m = tray.ContextMenuStrip!;
        m.Items.Clear();
        m.Items.Add(new ToolStripMenuItem($"Brim {Version} (beta)") { Enabled = false });
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(new ToolStripMenuItem("Enabled", null, (_, _) => ToggleEnabled()) { Checked = engine.Config.Enabled });
        m.Items.Add(new ToolStripMenuItem("Start with Windows", null, (_, _) => ToggleStartup()) { Checked = StartsWithWindows() });
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Edit Settings…", null, (_, _) => Open("notepad.exe", ConfigStore.FilePath));
        m.Items.Add("Reload Settings", null, (_, _) => Reload());
        m.Items.Add("Open Log", null, (_, _) => Open("notepad.exe", Log.FilePath));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Brim on GitHub", null, (_, _) => Open(RepoUrl));
        m.Items.Add("Quit Brim", null, (_, _) => Quit());
    }

    private void ToggleEnabled()
    {
        engine.Config.Enabled = !engine.Config.Enabled;
        if (!engine.Config.Enabled) engine.Reset();
        ConfigStore.Save(engine.Config);
    }

    private static bool StartsWithWindows()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue("Brim") != null;
    }

    private static void ToggleStartup()
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (k.GetValue("Brim") != null) k.DeleteValue("Brim");
        else if (Environment.ProcessPath is { } exe) k.SetValue("Brim", $"\"{exe}\"");
    }

    private void Reload()
    {
        var (config, error) = ConfigStore.Load();
        engine.Reset();
        engine.Config = config;
        if (error != null) Balloon("config.json has an error — using defaults", error);
    }

    private static void Open(string target, string? arg = null)
    {
        try
        {
            if (arg != null && !File.Exists(arg)) File.WriteAllText(arg, "");
            Process.Start(arg == null ? new ProcessStartInfo(target) { UseShellExecute = true } : new ProcessStartInfo(target, $"\"{arg}\""));
        }
        catch (Exception e) { Log.Write("open failed: " + e.Message); }
    }

    private void Quit()
    {
        engine.Reset();
        hook.Dispose();
        pad.Dispose();
        tray.Visible = false;
        tray.Dispose();
        ExitThread();
    }

    /// The Brim mark: a dashed rounded rectangle in the accent colour.
    private static Icon MakeIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var pen = new Pen(Color.FromArgb(200, 241, 105), 3f) { DashPattern = new[] { 2f, 1.2f } };
            using var path = Hud.Rounded(new RectangleF(3, 7, 26, 18), 5);
            g.DrawPath(pen, path);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }
}
