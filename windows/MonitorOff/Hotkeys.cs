namespace MonitorOff;

/// <summary>
/// Global shortcut definitions and defaults. Action IDs match the macOS build:
/// 1–6 toggle a display, 0 reconnects everything, 10/11 dim all down/up.
/// </summary>
public static class HotkeySettings
{
    public static readonly int[] ActionIds = { 1, 2, 3, 4, 5, 6, 0, 10, 11 };

    // ⌃⌥⌘ has no clean Windows twin — Ctrl+Alt+Shift is the closest combo that
    // doesn't collide with the Win key's reserved shortcuts.
    private const uint DefaultMods = Native.MOD_CONTROL | Native.MOD_ALT | Native.MOD_SHIFT;

    private static readonly Dictionary<int, HotkeyDef> Defaults = new()
    {
        [0] = new HotkeyDef { Key = (uint)Keys.D0, Modifiers = DefaultMods },
        [1] = new HotkeyDef { Key = (uint)Keys.D1, Modifiers = DefaultMods },
        [2] = new HotkeyDef { Key = (uint)Keys.D2, Modifiers = DefaultMods },
        [3] = new HotkeyDef { Key = (uint)Keys.D3, Modifiers = DefaultMods },
        [4] = new HotkeyDef { Key = (uint)Keys.D4, Modifiers = DefaultMods },
        [5] = new HotkeyDef { Key = (uint)Keys.D5, Modifiers = DefaultMods },
        [6] = new HotkeyDef { Key = (uint)Keys.D6, Modifiers = DefaultMods },
        [10] = new HotkeyDef { Key = (uint)Keys.OemMinus, Modifiers = DefaultMods },
        [11] = new HotkeyDef { Key = (uint)Keys.Oemplus, Modifiers = DefaultMods },
    };

    public static HotkeyDef? Get(int actionId)
    {
        if (Settings.Current.Hotkeys.TryGetValue(actionId.ToString(), out var stored))
            return stored.Cleared ? null : stored;
        return Defaults.GetValueOrDefault(actionId);
    }

    public static void Set(int actionId, HotkeyDef? hotkey)
    {
        Settings.Current.Hotkeys[actionId.ToString()] =
            hotkey ?? new HotkeyDef { Cleared = true };
        Settings.Save();
    }

    public static string Title(int actionId) => actionId switch
    {
        0 => "Reconnect All Displays",
        10 => "Dim All Displays Down",
        11 => "Dim All Displays Up",
        _ => $"Toggle Display {actionId}",
    };

    public static string Describe(HotkeyDef hotkey)
    {
        var parts = new List<string>();
        if ((hotkey.Modifiers & Native.MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((hotkey.Modifiers & Native.MOD_ALT) != 0) parts.Add("Alt");
        if ((hotkey.Modifiers & Native.MOD_SHIFT) != 0) parts.Add("Shift");
        if ((hotkey.Modifiers & Native.MOD_WIN) != 0) parts.Add("Win");
        parts.Add(KeyName((Keys)hotkey.Key));
        return string.Join("+", parts);
    }

    public static string KeyName(Keys key) => key switch
    {
        >= Keys.D0 and <= Keys.D9 => ((char)('0' + (key - Keys.D0))).ToString(),
        >= Keys.NumPad0 and <= Keys.NumPad9 => $"Num{key - Keys.NumPad0}",
        Keys.OemMinus => "-",
        Keys.Oemplus => "=",
        Keys.OemOpenBrackets => "[",
        Keys.OemCloseBrackets => "]",
        Keys.OemSemicolon => ";",
        Keys.OemQuotes => "'",
        Keys.Oemcomma => ",",
        Keys.OemPeriod => ".",
        Keys.OemQuestion => "/",
        Keys.OemPipe => "\\",
        Keys.Oemtilde => "`",
        Keys.Space => "Space",
        Keys.Enter => "Enter",
        Keys.Tab => "Tab",
        Keys.Left => "←",
        Keys.Right => "→",
        Keys.Up => "↑",
        Keys.Down => "↓",
        _ => key.ToString(),
    };

    public static bool IsFunctionKey(Keys key) => key is >= Keys.F1 and <= Keys.F24;
}

/// <summary>
/// Owns the system-wide hotkey registrations. Messages arrive on a hidden
/// window, so shortcuts work no matter which app has focus.
/// </summary>
public sealed class HotkeyManager : IDisposable
{
    public static readonly HotkeyManager Shared = new();

    private const int IdBase = 0x1000;

    private readonly MessageWindow _window;
    private readonly List<int> _registered = new();

    /// <summary>Actions whose shortcut another app already owns.</summary>
    public HashSet<int> Conflicts { get; } = new();

    public event Action<int>? Triggered;

    private HotkeyManager()
    {
        _window = new MessageWindow();
        _window.HotkeyPressed += id => Triggered?.Invoke(id - IdBase);
    }

    public void RegisterAll()
    {
        UnregisterAll();
        foreach (var actionId in HotkeySettings.ActionIds)
        {
            var hotkey = HotkeySettings.Get(actionId);
            if (hotkey == null) continue;

            var id = IdBase + actionId;
            if (Native.RegisterHotKey(_window.Handle, id,
                                      hotkey.Modifiers | Native.MOD_NOREPEAT, hotkey.Key))
            {
                _registered.Add(id);
                Conflicts.Remove(actionId);
            }
            else
            {
                Conflicts.Add(actionId);
            }
        }
    }

    public void UnregisterAll()
    {
        foreach (var id in _registered) Native.UnregisterHotKey(_window.Handle, id);
        _registered.Clear();
    }

    public void Dispose()
    {
        UnregisterAll();
        _window.DestroyHandle();
    }

    private sealed class MessageWindow : NativeWindow
    {
        public event Action<int>? HotkeyPressed;

        public MessageWindow() => CreateHandle(new CreateParams());

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY) HotkeyPressed?.Invoke((int)m.WParam);
            base.WndProc(ref m);
        }
    }
}
