using System.Reflection;

namespace MonitorOff;

/// <summary>Loads the app icon that is embedded in the executable.</summary>
public static class AppIcon
{
    private const string ResourceName = "MonitorOff.Resources.MonitorOff.ico";

    private static Icon? _app;
    private static Icon? _tray;

    public static Icon Load() => _app ??= Read(null) ?? SystemIcons.Application;

    /// <summary>Tray icons want the shell's small-icon size, not the 32px default.</summary>
    public static Icon LoadTray() => _tray ??= Read(SystemInformation.SmallIconSize) ?? Load();

    private static Icon? Read(Size? size)
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
            if (stream == null) return null;
            return size is { } s ? new Icon(stream, s) : new Icon(stream);
        }
        catch
        {
            return null;
        }
    }
}
