using System.Text.Json;
using System.Text.Json.Serialization;

namespace Brim;

/// What a corner click does. Same shape as the Mac config.json.
///   { "type": "mute" }   { "type": "playPause" }
///   { "type": "app",  "value": "C:\\Windows\\notepad.exe" }   (any path, or a name Windows can run, e.g. "calc")
///   { "type": "url",  "value": "https://github.com", "browser": "chrome" }
///   { "type": "keys", "key": "s", "modifiers": ["win", "shift"] }
///   { "type": "run",  "value": "explorer.exe shell:Downloads" }   (Windows only: any command line)
sealed class ActionSpec
{
    public string Type { get; set; } = "";
    public string? Value { get; set; }
    public string? Key { get; set; }
    public List<string>? Modifiers { get; set; }
    public string? Browser { get; set; }
    public override string ToString() => JsonSerializer.Serialize(this, ConfigStore.Options);
}

sealed class CornerMap
{
    public Dictionary<string, ActionSpec> TopLeft { get; set; } = new() { ["1"] = new ActionSpec { Type = "mute" } };
    public Dictionary<string, ActionSpec> TopRight { get; set; } = new()
    {
        ["1"] = new ActionSpec { Type = "keys", Key = "s", Modifiers = new() { "win", "shift" } }, // Snipping Tool
        ["2"] = new ActionSpec { Type = "keys", Key = "tab", Modifiers = new() { "win" } },         // Task View
    };
}

sealed class BrimConfig
{
    public bool Enabled { get; set; } = true;
    /// Width of the left/right strips, as a fraction of touchpad width.
    public double EdgeWidth { get; set; } = 0.10;
    /// Height of the bottom (timeline) strip.
    public double BottomHeight { get; set; } = 0.12;
    /// Size of each top corner.
    public double CornerSize { get; set; } = 0.15;
    /// Finger travel per volume/brightness step. One volume step = one volume key press (2%).
    public double StepDistance { get; set; } = 0.035;
    /// Finger travel per scrub step (one arrow key).
    public double ScrubStepDistance { get; set; } = 0.035;
    /// Only used for the on-screen label; most players seek 5 s per arrow key.
    public double ScrubSecondsPerStep { get; set; } = 5;
    /// Brightness change per step, in percent.
    public int BrightnessStep { get; set; } = 5;
    /// Put volume on the left and brightness on the right.
    public bool SwapSides { get; set; }
    public CornerMap Corners { get; set; } = new();

    public void Clamp()
    {
        EdgeWidth = Math.Clamp(EdgeWidth, 0.04, 0.3);
        BottomHeight = Math.Clamp(BottomHeight, 0.04, 0.3);
        CornerSize = Math.Clamp(CornerSize, 0.05, 0.4);
        StepDistance = Math.Clamp(StepDistance, 0.01, 0.3);
        ScrubStepDistance = Math.Clamp(ScrubStepDistance, 0.01, 0.3);
        BrightnessStep = Math.Clamp(BrightnessStep, 1, 25);
        Corners ??= new CornerMap();
        Corners.TopLeft ??= new();
        Corners.TopRight ??= new();
    }
}

static class ConfigStore
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Brim");
    public static string FilePath => Path.Combine(Dir, "config.json");

    /// Loads config.json, writing the defaults on first run. Returns an error message if the file is invalid.
    public static (BrimConfig config, string? error) Load()
    {
        try
        {
            if (!File.Exists(FilePath)) { var d = new BrimConfig(); Save(d); return (d, null); }
            var c = JsonSerializer.Deserialize<BrimConfig>(File.ReadAllText(FilePath), Options) ?? new BrimConfig();
            c.Clamp();
            return (c, null);
        }
        catch (Exception e)
        {
            return (new BrimConfig(), $"{FilePath}\n\n{e.Message}");
        }
    }

    public static void Save(BrimConfig c)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(c, Options));
        }
        catch (Exception e) { Log.Write("could not save config: " + e.Message); }
    }
}

static class Log
{
    public static string FilePath => Path.Combine(ConfigStore.Dir, "brim.log");
    private static readonly object gate = new();

    public static void Write(string message)
    {
        try
        {
            lock (gate)
            {
                Directory.CreateDirectory(ConfigStore.Dir);
                var f = new FileInfo(FilePath);
                if (f.Exists && f.Length > 512 * 1024) f.Delete(); // keep it small
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {message}{Environment.NewLine}");
            }
        }
        catch { /* logging must never crash the app */ }
    }
}
