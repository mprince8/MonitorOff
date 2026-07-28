namespace MonitorOff;

/// <summary>
/// Click a shortcut, press a new combo. Esc cancels, Delete clears.
/// Global hotkeys are suspended while recording so the combo reaches this form
/// instead of firing the action it is bound to.
/// </summary>
public sealed class ShortcutsForm : Form
{
    private static ShortcutsForm? _instance;

    private readonly Dictionary<int, Button> _buttons = new();
    private int? _recording;

    public static void ShowPanel()
    {
        if (_instance == null || _instance.IsDisposed) _instance = new ShortcutsForm();
        _instance.Refresh_();
        _instance.Show();
        _instance.Activate();
    }

    private ShortcutsForm()
    {
        Text = "MonitorOff Shortcuts";
        Icon = AppIcon.Load();
        Font = SystemFonts.MessageBoxFont;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(18);
        KeyPreview = true;

        var table = new TableLayoutPanel
        {
            ColumnCount = 2,
            RowCount = HotkeySettings.ActionIds.Length,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Top,
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190));

        for (var i = 0; i < HotkeySettings.ActionIds.Length; i++)
        {
            var actionId = HotkeySettings.ActionIds[i];

            var label = new Label
            {
                Text = HotkeySettings.Title(actionId),
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 8, 18, 8),
            };
            var button = new Button
            {
                Width = 182,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 4, 0, 4),
            };
            button.Click += (_, _) => ToggleRecording(actionId);
            _buttons[actionId] = button;

            table.Controls.Add(label, 0, i);
            table.Controls.Add(button, 1, i);
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        var hint = new Label
        {
            Text = "Click a shortcut, then press the new key combo.\n"
                 + "Esc cancels · Delete removes the shortcut.",
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0, 14, 0, 0),
        };

        var layout = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
        };
        layout.Controls.Add(table);
        layout.Controls.Add(hint);
        Controls.Add(layout);

        KeyDown += OnKeyDown;
        FormClosing += (_, e) =>
        {
            StopRecording();
            if (e.CloseReason != CloseReason.ApplicationExitCall)
            {
                e.Cancel = true;
                Hide();
            }
        };
    }

    private void Refresh_()
    {
        foreach (var (actionId, button) in _buttons)
        {
            if (_recording == actionId)
            {
                button.Text = "Type shortcut…";
                continue;
            }

            var hotkey = HotkeySettings.Get(actionId);
            if (hotkey == null)
            {
                button.Text = "None";
            }
            else
            {
                var conflict = HotkeyManager.Shared.Conflicts.Contains(actionId);
                button.Text = HotkeySettings.Describe(hotkey) + (conflict ? "  (in use)" : "");
            }
        }
    }

    private void ToggleRecording(int actionId)
    {
        if (_recording == actionId)
        {
            StopRecording();
            Refresh_();
            return;
        }

        StopRecording();
        _recording = actionId;
        HotkeyManager.Shared.UnregisterAll();
        Refresh_();
    }

    private void StopRecording()
    {
        if (_recording == null) return;
        _recording = null;
        HotkeyManager.Shared.RegisterAll();
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (_recording is not { } actionId) return;

        e.Handled = true;
        e.SuppressKeyPress = true;

        var key = e.KeyCode;
        if (key is Keys.ControlKey or Keys.Menu or Keys.ShiftKey or Keys.LWin or Keys.RWin) return;

        if (key == Keys.Escape)
        {
            StopRecording();
            Refresh_();
            return;
        }

        if (key is Keys.Delete or Keys.Back)
        {
            HotkeySettings.Set(actionId, null);
            StopRecording();
            Refresh_();
            return;
        }

        var modifiers = ToHotkeyModifiers(e.Modifiers);
        if (modifiers == 0 && !HotkeySettings.IsFunctionKey(key))
        {
            System.Media.SystemSounds.Beep.Play(); // needs a modifier, except F-keys
            return;
        }

        HotkeySettings.Set(actionId, new HotkeyDef { Key = (uint)key, Modifiers = modifiers });
        StopRecording();
        Refresh_();
    }

    private static uint ToHotkeyModifiers(Keys modifiers)
    {
        uint result = 0;
        if ((modifiers & Keys.Control) != 0) result |= Native.MOD_CONTROL;
        if ((modifiers & Keys.Alt) != 0) result |= Native.MOD_ALT;
        if ((modifiers & Keys.Shift) != 0) result |= Native.MOD_SHIFT;
        return result;
    }
}
