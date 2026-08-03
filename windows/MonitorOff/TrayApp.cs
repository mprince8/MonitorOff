using Microsoft.Win32;

namespace MonitorOff;

/// <summary>
/// The tray icon and its menu — the Windows counterpart to the macOS menu bar
/// item. The app has no main window; this context keeps it alive.
/// </summary>
public sealed class TrayApp : ApplicationContext
{
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu = new();

    public TrayApp()
    {
        _menu.Opening += (_, _) => RebuildMenu();

        _tray = new NotifyIcon
        {
            Icon = AppIcon.LoadTray(),
            Text = "MonitorOff",
            Visible = true,
            ContextMenuStrip = _menu,
        };
        // Left-click opens the panel; right-click gets the menu automatically.
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) ControlPanelForm.ShowPanel();
        };
        _tray.DoubleClick += (_, _) => ControlPanelForm.ShowPanel();

        HotkeyManager.Shared.Triggered += HandleHotkey;
        HotkeyManager.Shared.RegisterAll();

        DisplayController.Shared.Changed += ControlPanelForm.RefreshIfVisible;

        // Gamma dimming is dropped whenever the desktop is reconfigured — put it back.
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        // Launching should show something, not just add a tray icon.
        ControlPanelForm.ShowPanel();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        DimController.Shared.ReapplyAll();
        ControlPanelForm.RefreshIfVisible();
    }

    // MARK: Menu

    private void RebuildMenu()
    {
        _menu.Items.Clear();

        _menu.Items.Add(MakeItem("Open Control Panel…", (_, _) => ControlPanelForm.ShowPanel()));
        _menu.Items.Add(new ToolStripSeparator());

        var displays = DisplayController.Shared.Enumerate();
        for (var i = 0; i < displays.Count; i++)
        {
            var display = displays[i];
            var text = display.IsActive ? display.Name : $"{display.Name} — disconnected";

            var item = MakeItem(text, (_, _) =>
            {
                DisplayController.Shared.Toggle(display);
                ControlPanelForm.RefreshIfVisible();
            });
            item.Checked = display.IsActive;
            ShowShortcut(item, i + 1);
            _menu.Items.Add(item);
        }

        _menu.Items.Add(new ToolStripSeparator());

        var reconnect = MakeItem("Reconnect All Displays", (_, _) =>
        {
            DisplayController.Shared.ReconnectAll();
            ControlPanelForm.RefreshIfVisible();
        });
        ShowShortcut(reconnect, 0);
        _menu.Items.Add(reconnect);

        _menu.Items.Add(MakeItem("Sleep Displays", (_, _) => DisplayController.SleepDisplays()));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(MakeItem("Set Shortcuts…", (_, _) => ShortcutsForm.ShowPanel()));
        _menu.Items.Add(MakeItem("Quit MonitorOff", (_, _) => Quit()));
    }

    private static ToolStripMenuItem MakeItem(string text, EventHandler onClick)
    {
        var item = new ToolStripMenuItem(text);
        item.Click += onClick;
        return item;
    }

    /// <summary>Shows the configured shortcut alongside the menu item.</summary>
    private static void ShowShortcut(ToolStripMenuItem item, int actionId)
    {
        var hotkey = HotkeySettings.Get(actionId);
        if (hotkey == null) return;
        item.ShortcutKeyDisplayString = HotkeySettings.Describe(hotkey);
    }

    // MARK: Hotkeys

    private void HandleHotkey(int actionId)
    {
        switch (actionId)
        {
            case 0:
                DisplayController.Shared.ReconnectAll();
                ControlPanelForm.RefreshIfVisible();
                break;

            case 10:
            case 11:
                var delta = actionId == 10 ? -0.1f : 0.1f;
                foreach (var display in DisplayController.Shared.Enumerate().Where(d => d.IsActive))
                {
                    var level = Math.Clamp(DimController.Shared.Level(display) + delta,
                                           DimController.Minimum, 1f);
                    DimController.Shared.SetLevel(display, level);
                }
                ControlPanelForm.RefreshIfVisible();
                break;

            default:
                var displays = DisplayController.Shared.Enumerate();
                var index = actionId - 1;
                if (index < 0 || index >= displays.Count)
                {
                    System.Media.SystemSounds.Beep.Play();
                    return;
                }
                DisplayController.Shared.Toggle(displays[index]);
                ControlPanelForm.RefreshIfVisible();
                break;
        }
    }

    // MARK: Shutdown

    private void Quit()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        HotkeyManager.Shared.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tray.Visible = false;
            _tray.Dispose();
            _menu.Dispose();
        }
        base.Dispose(disposing);
    }
}
