using System.Text.Json;
using System.Text.Json.Serialization;

namespace MonitorOff;

/// <summary>A display mode worth restoring when a monitor is reconnected.</summary>
public sealed class SavedMode
{
    public uint Width { get; set; }
    public uint Height { get; set; }
    public uint Frequency { get; set; }
    public uint BitsPerPel { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public uint Orientation { get; set; }
}

/// <summary>A user-assigned global shortcut. Cleared means "deliberately none".</summary>
public sealed class HotkeyDef
{
    public uint Key { get; set; }
    public uint Modifiers { get; set; }
    public bool Cleared { get; set; }
}

public sealed class AppSettings
{
    public Dictionary<string, float> DimLevels { get; set; } = new();
    public Dictionary<string, SavedMode> SavedModes { get; set; } = new();
    public List<string> DisabledKeys { get; set; } = new();
    public Dictionary<string, HotkeyDef> Hotkeys { get; set; } = new();
}

/// <summary>
/// JSON-backed settings in %APPDATA%\MonitorOff\settings.json — the Windows
/// counterpart to UserDefaults on the macOS build.
/// </summary>
public static class Settings
{
    private static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MonitorOff");

    private static readonly string File_ = Path.Combine(Dir, "settings.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static AppSettings? _current;

    public static AppSettings Current
    {
        get
        {
            if (_current != null) return _current;
            try
            {
                if (File.Exists(File_))
                {
                    _current = JsonSerializer.Deserialize<AppSettings>(
                        File.ReadAllText(File_), JsonOptions) ?? new AppSettings();
                }
            }
            catch
            {
                // A corrupt settings file must never stop the app from starting.
            }
            return _current ??= new AppSettings();
        }
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            var temp = File_ + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Current, JsonOptions));
            File.Move(temp, File_, overwrite: true);
        }
        catch
        {
            // Losing a preference is not worth crashing over.
        }
    }
}
