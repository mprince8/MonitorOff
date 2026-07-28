using System.Management;
using System.Runtime.InteropServices;

namespace MonitorOff;

/// <summary>
/// Per-display dimming, best method first: WMI for the built-in panel, DDC/CI
/// for externals that support it, and a gamma-ramp fallback for the ones that
/// don't. Hardware paths dim the actual backlight; gamma only darkens the image.
/// </summary>
public sealed class DimController
{
    public static readonly DimController Shared = new();

    public const float Minimum = 0.05f;

    private DimController() { }

    private enum Method { Unknown, Wmi, Ddc, Gamma }

    private readonly Dictionary<string, Method> _methods = new();
    private readonly Dictionary<string, float> _pending = new();
    private readonly object _lock = new();
    private System.Windows.Forms.Timer? _debounce;

    // MARK: Levels

    public float Level(DisplayInfo display)
    {
        if (Settings.Current.DimLevels.TryGetValue(display.Key, out var stored)) return stored;
        if (display.IsInternal && TryGetWmiBrightness(out var percent)) return percent / 100f;
        return 1f;
    }

    public void SetLevel(DisplayInfo display, float value)
    {
        value = Math.Clamp(value, Minimum, 1f);
        Settings.Current.DimLevels[display.Key] = value;

        // DDC/CI writes take tens of milliseconds — coalesce slider drags so the
        // UI never waits on the monitor.
        lock (_lock) _pending[display.Key] = value;
        ScheduleFlush(display);
    }

    private readonly Dictionary<string, DisplayInfo> _pendingDisplays = new();

    private void ScheduleFlush(DisplayInfo display)
    {
        lock (_lock) _pendingDisplays[display.Key] = display;

        _debounce ??= new System.Windows.Forms.Timer { Interval = 120 };
        _debounce.Tick -= FlushTick;
        _debounce.Tick += FlushTick;
        _debounce.Stop();
        _debounce.Start();
    }

    private void FlushTick(object? sender, EventArgs e)
    {
        _debounce?.Stop();

        List<(DisplayInfo Display, float Level)> work;
        lock (_lock)
        {
            work = _pending
                .Where(kv => _pendingDisplays.ContainsKey(kv.Key))
                .Select(kv => (_pendingDisplays[kv.Key], kv.Value))
                .ToList();
            _pending.Clear();
            _pendingDisplays.Clear();
        }

        Task.Run(() =>
        {
            foreach (var (display, level) in work) ApplyNow(display, level);
        });
        Settings.Save();
    }

    public void Apply(DisplayInfo display) => ApplyNow(display, Level(display));

    /// <summary>Reapplies stored levels — gamma resets whenever displays reconfigure.</summary>
    public void ReapplyAll()
    {
        // Snapshot the levels here: the background pass must not read the
        // settings dictionary while the UI thread may be writing to it.
        var work = DisplayController.Shared.Enumerate()
            .Where(d => d.IsActive && Settings.Current.DimLevels.ContainsKey(d.Key))
            .Select(d => (Display: d, Level: Level(d)))
            .ToList();
        if (work.Count == 0) return;

        Task.Run(() =>
        {
            foreach (var (display, level) in work) ApplyNow(display, level);
        });
    }

    public void ResetAll()
    {
        var displays = DisplayController.Shared.Enumerate().Where(d => d.IsActive).ToList();
        Settings.Current.DimLevels.Clear();
        Settings.Save();

        Task.Run(() =>
        {
            foreach (var display in displays)
            {
                ResetGamma(display);
                ApplyNow(display, 1f);
            }
        });
    }

    // MARK: Applying

    private void ApplyNow(DisplayInfo display, float level)
    {
        level = Math.Clamp(level, Minimum, 1f);

        Method method;
        lock (_lock) method = _methods.GetValueOrDefault(display.Key, Method.Unknown);

        if (method is Method.Unknown or Method.Wmi && display.IsInternal && TrySetWmiBrightness(level))
        {
            Remember(display, Method.Wmi);
            return;
        }

        if (method is Method.Unknown or Method.Ddc && TrySetDdcBrightness(display, level))
        {
            Remember(display, Method.Ddc);
            return;
        }

        if (TrySetGamma(display, level)) Remember(display, Method.Gamma);
    }

    private void Remember(DisplayInfo display, Method method)
    {
        lock (_lock) _methods[display.Key] = method;
    }

    // MARK: WMI (built-in panel)

    private static bool TryGetWmiBrightness(out int percent)
    {
        percent = 100;
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\WMI",
                "SELECT CurrentBrightness FROM WmiMonitorBrightness");
            foreach (var item in searcher.Get())
            {
                using var obj = (ManagementObject)item;
                percent = Convert.ToInt32(obj["CurrentBrightness"]);
                return true;
            }
        }
        catch
        {
            // No WMI brightness support — desktops, most external panels.
        }
        return false;
    }

    private static bool TrySetWmiBrightness(float level)
    {
        try
        {
            var percent = (byte)Math.Clamp((int)MathF.Round(level * 100), 0, 100);
            using var searcher = new ManagementObjectSearcher(@"root\WMI",
                "SELECT * FROM WmiMonitorBrightnessMethods");
            var applied = false;
            foreach (var item in searcher.Get())
            {
                using var obj = (ManagementObject)item;
                obj.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, percent });
                applied = true;
            }
            return applied;
        }
        catch
        {
            return false;
        }
    }

    // MARK: DDC/CI (external monitors)

    private static bool TrySetDdcBrightness(DisplayInfo display, float level)
    {
        var hMonitor = FindMonitorHandle(display.DeviceName);
        if (hMonitor == IntPtr.Zero) return false;

        if (!Native.GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out var count) || count == 0)
            return false;

        var monitors = new Native.PHYSICAL_MONITOR[count];
        if (!Native.GetPhysicalMonitorsFromHMONITOR(hMonitor, count, monitors)) return false;

        try
        {
            var handle = monitors[0].hPhysicalMonitor;
            if (!Native.GetMonitorBrightness(handle, out var min, out _, out var max)) return false;
            if (max <= min) return false;

            var value = (uint)MathF.Round(min + level * (max - min));
            return Native.SetMonitorBrightness(handle, Math.Clamp(value, min, max));
        }
        finally
        {
            Native.DestroyPhysicalMonitors(count, monitors);
        }
    }

    private static IntPtr FindMonitorHandle(string deviceName)
    {
        var found = IntPtr.Zero;

        bool Callback(IntPtr hMonitor, IntPtr hdc, ref Native.RECT rect, IntPtr data)
        {
            var info = new Native.MONITORINFOEX
            {
                cbSize = (uint)Marshal.SizeOf<Native.MONITORINFOEX>(),
                szDevice = string.Empty,
            };
            if (Native.GetMonitorInfo(hMonitor, ref info)
                && string.Equals(info.szDevice, deviceName, StringComparison.OrdinalIgnoreCase))
            {
                found = hMonitor;
                return false; // stop enumerating
            }
            return true;
        }

        Native.MonitorEnumProc callback = Callback;
        Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        return found;
    }

    // MARK: Gamma (software fallback)

    private static bool TrySetGamma(DisplayInfo display, float level)
    {
        var hdc = Native.CreateDC(null, display.DeviceName, null, IntPtr.Zero);
        if (hdc == IntPtr.Zero) return false;

        try
        {
            var ramp = new Native.RAMP
            {
                Red = new ushort[256],
                Green = new ushort[256],
                Blue = new ushort[256],
            };
            for (var i = 0; i < 256; i++)
            {
                var value = (ushort)Math.Clamp((int)MathF.Round(i * 257 * level), 0, 65535);
                ramp.Red[i] = ramp.Green[i] = ramp.Blue[i] = value;
            }
            return Native.SetDeviceGammaRamp(hdc, ref ramp);
        }
        finally
        {
            Native.DeleteDC(hdc);
        }
    }

    private static void ResetGamma(DisplayInfo display) => TrySetGamma(display, 1f);
}
