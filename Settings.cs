// Z32 KVM by soybean_alien
using System.Text.Json;

namespace Z32KVM;

/// <summary>Per-monitor names and state, saved in %APPDATA%\Z32KVM\settings.json.</summary>
sealed class MonitorSettings
{
    public Dictionary<string, string> InputNames { get; set; } = new();   // "17" -> "Work laptop"
    // VGA and DVI are hidden to start with: Realtek-based monitors like the Z32 list them in their
    // capabilities even when the ports don't exist. "Show hidden inputs" brings them back.
    public List<int> HiddenInputs { get; set; } = new() { 0x01, 0x03, 0x04 };
    public List<int> KnownInputs { get; set; } = new();   // last good capabilities list, used when a reply fails
    public int? DayBrightness { get; set; }               // restored when evening dim ends
    public int? TestBrightness { get; set; }              // put back after a monitor test, even if the app was closed midway
    public int[]? DayColor { get; set; }                  // preset, red, green, blue: restored when night mode ends
}

/// <summary>One click sets several monitors' inputs. Scene N also runs from Ctrl+Alt+N.</summary>
sealed class Scene
{
    public string Name { get; set; } = "Scene";
    public Dictionary<string, int> Inputs { get; set; } = new();   // monitor instance key -> VCP 0x60 value
}

sealed class DimSettings
{
    public bool Enabled { get; set; }
    public string Start { get; set; } = "21:00";
    public string End { get; set; } = "07:00";
    public int Level { get; set; } = 25;
    public bool Active { get; set; }                       // dimmed right now (survives a restart)
}

sealed class AppSettings
{
    public Dictionary<string, MonitorSettings> Monitors { get; set; } = new();
    public List<Scene> Scenes { get; set; } = new();
    public DimSettings Dim { get; set; } = new();
    public bool NightMode { get; set; }
    public bool TrayShowsInputs { get; set; } = true;

    public static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Z32KVM");
    static string FilePath => Path.Combine(Folder, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new();
        }
        catch { }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    public MonitorSettings For(Monitor m)
    {
        if (!Monitors.TryGetValue(m.InstanceKey, out var s)) Monitors[m.InstanceKey] = s = new();
        return s;
    }

    public string InputName(Monitor m, int code) =>
        For(m).InputNames.TryGetValue(code.ToString(), out var n) && !string.IsNullOrWhiteSpace(n)
            ? n : MonitorScanner.DefaultInputName(code);
}
