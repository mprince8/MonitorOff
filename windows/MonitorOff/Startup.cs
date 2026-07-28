using Microsoft.Win32;

namespace MonitorOff;

/// <summary>
/// "Start with Windows" — a per-user Run entry, the equivalent of adding the
/// Mac app to Login Items. Never touches machine-wide state.
/// </summary>
public static class Startup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "MonitorOff";

    private static string ExecutablePath => Environment.ProcessPath ?? Application.ExecutablePath;

    public static bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(ValueName) != null;
            }
            catch
            {
                return false;
            }
        }
        set
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
                if (key == null) return;
                if (value) key.SetValue(ValueName, $"\"{ExecutablePath}\"");
                else key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            catch
            {
                // Locked-down machines can refuse this; not worth crashing over.
            }
        }
    }
}
