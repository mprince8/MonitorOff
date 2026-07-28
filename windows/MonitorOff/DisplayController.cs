using System.Media;
using System.Runtime.InteropServices;

namespace MonitorOff;

public sealed class DisplayInfo
{
    public required string DeviceName { get; init; } // \\.\DISPLAY1
    public required string Key { get; init; }        // stable across detach/reattach
    public required string Name { get; init; }       // "DELL U2720Q"
    public bool IsActive { get; init; }
    public bool IsPrimary { get; init; }
    public bool IsInternal { get; init; }
}

/// <summary>
/// Attaches and detaches monitors — the Windows equivalent of the macOS build's
/// soft disconnect. Detaching writes a zeroed mode to the display and commits it;
/// reconnecting replays the mode we saved on the way out.
/// </summary>
public sealed class DisplayController
{
    public static readonly DisplayController Shared = new();

    /// <summary>Raised after a change lands, so the UI and tray menu can refresh.</summary>
    public event Action? Changed;

    private DisplayController() { }

    // MARK: Enumeration

    public List<DisplayInfo> Enumerate()
    {
        var names = QueryFriendlyNames();
        var list = new List<DisplayInfo>();

        for (uint i = 0; ; i++)
        {
            var adapter = new Native.DISPLAY_DEVICE { cb = (uint)Marshal.SizeOf<Native.DISPLAY_DEVICE>() };
            if (!Native.EnumDisplayDevices(null, i, ref adapter, 0)) break;

            if ((adapter.StateFlags & Native.DisplayDeviceStateFlags.MirroringDriver) != 0) continue;

            var deviceName = adapter.DeviceName;
            var attached = (adapter.StateFlags & Native.DisplayDeviceStateFlags.AttachedToDesktop) != 0;

            // A detached-but-present monitor still reports a child device; an
            // empty adapter port reports nothing and is not worth listing.
            var monitor = new Native.DISPLAY_DEVICE { cb = (uint)Marshal.SizeOf<Native.DISPLAY_DEVICE>() };
            var hasMonitor = Native.EnumDisplayDevices(deviceName, 0, ref monitor, 0)
                             && !string.IsNullOrEmpty(monitor.DeviceID);
            if (!attached && !hasMonitor) continue;

            names.TryGetValue(deviceName, out var info);

            var friendly = !string.IsNullOrWhiteSpace(info.Name) ? info.Name
                         : hasMonitor && !string.IsNullOrWhiteSpace(monitor.DeviceString) ? monitor.DeviceString
                         : DefaultName(deviceName);

            var key = !string.IsNullOrWhiteSpace(info.Path) ? info.Path
                    : hasMonitor ? monitor.DeviceID
                    : deviceName;

            list.Add(new DisplayInfo
            {
                DeviceName = deviceName,
                Key = key,
                Name = friendly,
                IsActive = attached,
                IsPrimary = (adapter.StateFlags & Native.DisplayDeviceStateFlags.PrimaryDevice) != 0,
                IsInternal = info.IsInternal,
            });
        }

        // \\.\DISPLAY10 must sort after \\.\DISPLAY2 — hotkeys address displays
        // by position in this list, so the order has to be stable and sane.
        list.Sort((a, b) => DeviceOrdinal(a.DeviceName).CompareTo(DeviceOrdinal(b.DeviceName)));
        return list;
    }

    private static string DefaultName(string deviceName)
        => $"Display {DeviceOrdinal(deviceName)}";

    private static int DeviceOrdinal(string deviceName)
    {
        var digits = new string(deviceName.Where(char.IsDigit).ToArray());
        return int.TryParse(digits, out var n) ? n : int.MaxValue;
    }

    public int ActiveCount() => Enumerate().Count(d => d.IsActive);

    private readonly record struct TargetInfo(string Name, string Path, bool IsInternal);

    /// <summary>Maps \\.\DISPLAYn to the monitor's marketing name via the CCD API.</summary>
    private static Dictionary<string, TargetInfo> QueryFriendlyNames()
    {
        var map = new Dictionary<string, TargetInfo>(StringComparer.OrdinalIgnoreCase);

        Native.DISPLAYCONFIG_PATH_INFO[] paths;
        Native.DISPLAYCONFIG_MODE_INFO[] modes;
        uint pathCount, modeCount;

        // The topology can change between sizing and querying; a couple of
        // retries is the documented way to ride that out.
        var attempt = 0;
        while (true)
        {
            if (Native.GetDisplayConfigBufferSizes(Native.QDC_ALL_PATHS, out pathCount, out modeCount)
                != Native.ERROR_SUCCESS) return map;

            paths = new Native.DISPLAYCONFIG_PATH_INFO[pathCount];
            modes = new Native.DISPLAYCONFIG_MODE_INFO[modeCount];

            var result = Native.QueryDisplayConfig(Native.QDC_ALL_PATHS, ref pathCount, paths,
                                                   ref modeCount, modes, IntPtr.Zero);
            if (result == Native.ERROR_SUCCESS) break;
            if (++attempt >= 5) return map;
        }

        for (var i = 0; i < pathCount; i++)
        {
            var path = paths[i];

            var source = new Native.DISPLAYCONFIG_SOURCE_DEVICE_NAME
            {
                header = new Native.DISPLAYCONFIG_DEVICE_INFO_HEADER
                {
                    type = Native.DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME,
                    size = (uint)Marshal.SizeOf<Native.DISPLAYCONFIG_SOURCE_DEVICE_NAME>(),
                    adapterId = path.sourceInfo.adapterId,
                    id = path.sourceInfo.id,
                },
                viewGdiDeviceName = string.Empty,
            };
            if (Native.DisplayConfigGetDeviceInfo(ref source) != Native.ERROR_SUCCESS) continue;
            if (string.IsNullOrEmpty(source.viewGdiDeviceName)) continue;

            var target = new Native.DISPLAYCONFIG_TARGET_DEVICE_NAME
            {
                header = new Native.DISPLAYCONFIG_DEVICE_INFO_HEADER
                {
                    type = Native.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME,
                    size = (uint)Marshal.SizeOf<Native.DISPLAYCONFIG_TARGET_DEVICE_NAME>(),
                    adapterId = path.targetInfo.adapterId,
                    id = path.targetInfo.id,
                },
                monitorFriendlyDeviceName = string.Empty,
                monitorDevicePath = string.Empty,
            };
            if (Native.DisplayConfigGetDeviceInfo(ref target) != Native.ERROR_SUCCESS) continue;

            var tech = target.outputTechnology;
            var info = new TargetInfo(
                target.monitorFriendlyDeviceName ?? string.Empty,
                target.monitorDevicePath ?? string.Empty,
                tech is Native.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_INTERNAL
                     or Native.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_LVDS
                     or Native.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_DISPLAYPORT_EMBEDDED
                     or Native.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_UDI_EMBEDDED);

            // An active path is the truth; keep it over a stale inactive one.
            var isActivePath = (path.flags & 1) != 0;
            if (isActivePath || !map.ContainsKey(source.viewGdiDeviceName))
                map[source.viewGdiDeviceName] = info;
        }

        return map;
    }

    // MARK: Attach / detach

    private static void Commit() =>
        Native.ChangeDisplaySettingsEx(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);

    public bool Disconnect(DisplayInfo display)
    {
        // Failsafe: never detach the last attached display.
        if (ActiveCount() <= 1)
        {
            SystemSounds.Beep.Play();
            return false;
        }

        RememberMode(display);

        var dm = Native.DEVMODE.Create();
        dm.dmFields = Native.DM_PELSWIDTH | Native.DM_PELSHEIGHT | Native.DM_BITSPERPEL
                    | Native.DM_DISPLAYFREQUENCY | Native.DM_POSITION;

        var result = Native.ChangeDisplaySettingsEx(display.DeviceName, ref dm, IntPtr.Zero,
                                                    Native.CDS_UPDATEREGISTRY | Native.CDS_NORESET,
                                                    IntPtr.Zero);
        if (result != Native.DISP_CHANGE_SUCCESSFUL)
        {
            SystemSounds.Beep.Play();
            return false;
        }

        Commit();

        if (!Settings.Current.DisabledKeys.Contains(display.Key))
            Settings.Current.DisabledKeys.Add(display.Key);
        Settings.Save();

        Changed?.Invoke();
        return true;
    }

    public bool Connect(DisplayInfo display)
    {
        if (!ApplySavedMode(display))
        {
            SystemSounds.Beep.Play();
            return false;
        }
        Commit();
        VerifyAttached(new[] { display.Key }, attempt: 0);
        return true;
    }

    public void Toggle(DisplayInfo display)
    {
        if (display.IsActive) Disconnect(display);
        else Connect(display);
    }

    public void ReconnectAll()
    {
        var displays = Enumerate();
        var targets = displays.Where(d => !d.IsActive).ToList();
        if (targets.Count == 0)
        {
            // Nothing looks detached, but our own records may disagree — if so,
            // let the verify pass fall through to the topology rescue.
            if (Settings.Current.DisabledKeys.Count == 0) return;
        }

        foreach (var display in targets) ApplySavedMode(display);
        Commit();

        var keys = targets.Select(d => d.Key).Concat(Settings.Current.DisabledKeys).Distinct().ToArray();
        VerifyAttached(keys, attempt: 0);
    }

    private void RememberMode(DisplayInfo display)
    {
        var dm = Native.DEVMODE.Create();
        if (!Native.EnumDisplaySettings(display.DeviceName, Native.ENUM_CURRENT_SETTINGS, ref dm)) return;
        if (dm.dmPelsWidth == 0 || dm.dmPelsHeight == 0) return;

        Settings.Current.SavedModes[display.Key] = new SavedMode
        {
            Width = dm.dmPelsWidth,
            Height = dm.dmPelsHeight,
            Frequency = dm.dmDisplayFrequency,
            BitsPerPel = dm.dmBitsPerPel,
            X = dm.dmPositionX,
            Y = dm.dmPositionY,
            Orientation = dm.dmDisplayOrientation,
        };
    }

    /// <summary>Stages the display's mode with CDS_NORESET. Caller commits.</summary>
    private bool ApplySavedMode(DisplayInfo display)
    {
        var mode = Settings.Current.SavedModes.GetValueOrDefault(display.Key) ?? RecoverMode(display);
        if (mode == null) return false;

        var dm = Native.DEVMODE.Create();
        dm.dmFields = Native.DM_PELSWIDTH | Native.DM_PELSHEIGHT | Native.DM_BITSPERPEL
                    | Native.DM_DISPLAYFREQUENCY | Native.DM_POSITION | Native.DM_DISPLAYORIENTATION;
        dm.dmPelsWidth = mode.Width;
        dm.dmPelsHeight = mode.Height;
        dm.dmDisplayFrequency = mode.Frequency;
        dm.dmBitsPerPel = mode.BitsPerPel == 0 ? 32 : mode.BitsPerPel;
        dm.dmPositionX = mode.X;
        dm.dmPositionY = mode.Y;
        dm.dmDisplayOrientation = mode.Orientation;

        var result = Native.ChangeDisplaySettingsEx(display.DeviceName, ref dm, IntPtr.Zero,
                                                     Native.CDS_UPDATEREGISTRY | Native.CDS_NORESET,
                                                     IntPtr.Zero);
        return result == Native.DISP_CHANGE_SUCCESSFUL;
    }

    /// <summary>
    /// No saved mode — the display was detached before we ever saw it. Fall back
    /// to what the registry remembers, then to the monitor's largest mode, and
    /// park it to the right of everything else.
    /// </summary>
    private static SavedMode? RecoverMode(DisplayInfo display)
    {
        var dm = Native.DEVMODE.Create();
        if (Native.EnumDisplaySettings(display.DeviceName, Native.ENUM_REGISTRY_SETTINGS, ref dm)
            && dm.dmPelsWidth > 0)
        {
            return new SavedMode
            {
                Width = dm.dmPelsWidth,
                Height = dm.dmPelsHeight,
                Frequency = dm.dmDisplayFrequency,
                BitsPerPel = dm.dmBitsPerPel,
                X = SystemInformation.VirtualScreen.Right,
                Y = 0,
                Orientation = dm.dmDisplayOrientation,
            };
        }

        Native.DEVMODE best = default;
        var found = false;
        for (var i = 0; ; i++)
        {
            var candidate = Native.DEVMODE.Create();
            if (!Native.EnumDisplaySettings(display.DeviceName, i, ref candidate)) break;
            if (candidate.dmBitsPerPel < 32) continue;

            var better = !found
                || candidate.dmPelsWidth * candidate.dmPelsHeight > best.dmPelsWidth * best.dmPelsHeight
                || (candidate.dmPelsWidth == best.dmPelsWidth
                    && candidate.dmPelsHeight == best.dmPelsHeight
                    && candidate.dmDisplayFrequency > best.dmDisplayFrequency);
            if (better) { best = candidate; found = true; }
        }
        if (!found) return null;

        return new SavedMode
        {
            Width = best.dmPelsWidth,
            Height = best.dmPelsHeight,
            Frequency = best.dmDisplayFrequency,
            BitsPerPel = best.dmBitsPerPel,
            X = SystemInformation.VirtualScreen.Right,
            Y = 0,
            Orientation = best.dmDisplayOrientation,
        };
    }

    // MARK: Self-healing reconnect

    /// <summary>
    /// Reattaching can silently not take. Check after a moment, retry twice, then
    /// fall back to letting Windows restore its own extended-desktop topology.
    /// </summary>
    private void VerifyAttached(IReadOnlyCollection<string> keys, int attempt)
    {
        var timer = new System.Windows.Forms.Timer { Interval = 1200 };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            timer.Dispose();

            var displays = Enumerate();
            var stillDetached = displays
                .Where(d => keys.Contains(d.Key) && !d.IsActive)
                .ToList();

            var recovered = keys.Except(stillDetached.Select(d => d.Key)).ToHashSet();
            Settings.Current.DisabledKeys.RemoveAll(recovered.Contains);
            Settings.Save();

            if (stillDetached.Count == 0)
            {
                Changed?.Invoke();
                return;
            }

            if (attempt < 2)
            {
                foreach (var display in stillDetached) ApplySavedMode(display);
                Commit();
                VerifyAttached(stillDetached.Select(d => d.Key).ToArray(), attempt + 1);
            }
            else
            {
                // Rescue hatch: ask Windows to rebuild the extended desktop.
                Native.SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero,
                                        Native.SDC_APPLY | Native.SDC_TOPOLOGY_EXTEND);
                Settings.Current.DisabledKeys.Clear();
                Settings.Save();
                Changed?.Invoke();
            }
        };
        timer.Start();
    }

    // MARK: Display power

    /// <summary>Puts every display to sleep; any key or mouse move wakes them.</summary>
    public static void SleepDisplays()
    {
        // Let the keystroke that triggered this finish first, or the release
        // event wakes the displays straight back up.
        var timer = new System.Windows.Forms.Timer { Interval = 600 };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            timer.Dispose();
            Native.SendMessageTimeout(Native.HWND_BROADCAST, Native.WM_SYSCOMMAND,
                                      new IntPtr(Native.SC_MONITORPOWER),
                                      new IntPtr(Native.MONITOR_OFF),
                                      0x0002 /* SMTO_ABORTIFHUNG */, 1000, out _);
        };
        timer.Start();
    }
}
