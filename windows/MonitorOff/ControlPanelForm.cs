namespace MonitorOff;

/// <summary>
/// One row per display: name, connection status, dim slider, connect toggle.
/// Mirrors the macOS control panel.
/// </summary>
public sealed class ControlPanelForm : Form
{
    private static ControlPanelForm? _instance;

    private readonly TableLayoutPanel _table;
    private readonly Dictionary<string, TrackBar> _rowSliders = new();
    private readonly Dictionary<string, Label> _rowPercents = new();
    private TrackBar? _master;

    public static void ShowPanel()
    {
        if (_instance == null || _instance.IsDisposed)
        {
            _instance = new ControlPanelForm();
        }
        _instance.Rebuild();
        _instance.Show();
        if (_instance.WindowState == FormWindowState.Minimized)
            _instance.WindowState = FormWindowState.Normal;
        _instance.Activate();
    }

    public static void RefreshIfVisible()
    {
        if (_instance is { IsDisposed: false, Visible: true }) _instance.Rebuild();
    }

    private ControlPanelForm()
    {
        Text = "MonitorOff";
        Icon = AppIcon.Load();
        Font = SystemFonts.MessageBoxFont;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        // Gives MonitorOff a taskbar button whenever the panel is open, so it
        // can be alt-tabbed to and clicked like any other app.
        ShowInTaskbar = true;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(18);

        _table = new TableLayoutPanel
        {
            ColumnCount = 4,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Top,
        };
        _table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190));
        _table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 52));
        _table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 116));

        var layout = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
        };
        layout.Controls.Add(_table);
        layout.Controls.Add(BuildMasterDim());
        layout.Controls.Add(BuildButtonRow());
        Controls.Add(layout);

        // Closing the panel leaves the app running in the tray, like the Mac build.
        FormClosing += (_, e) =>
        {
            if (e.CloseReason != CloseReason.ApplicationExitCall)
            {
                e.Cancel = true;
                Hide();
            }
        };
    }

    /// <summary>One slider that moves every connected display at once.</summary>
    private Control BuildMasterDim()
    {
        var row = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Padding = new Padding(0, 10, 0, 0),
        };

        row.Controls.Add(new Label
        {
            Text = "Dim all",
            AutoSize = true,
            Margin = new Padding(0, 8, 8, 0),
        });

        _master = new TrackBar
        {
            Minimum = (int)(DimController.Minimum * 100),
            Maximum = 100,
            Value = 100,
            TickStyle = TickStyle.None,
            Width = 180,
            Margin = new Padding(0),
        };
        _master.ValueChanged += (_, _) => ApplyMasterDim(_master.Value);
        row.Controls.Add(_master);

        return row;
    }

    private void ApplyMasterDim(int percent)
    {
        foreach (var display in DisplayController.Shared.Enumerate().Where(d => d.IsActive))
        {
            DimController.Shared.SetLevel(display, percent / 100f);
            if (_rowSliders.TryGetValue(display.Key, out var slider) && slider.Value != percent)
                slider.Value = percent;
            if (_rowPercents.TryGetValue(display.Key, out var label))
                label.Text = $"{percent}%";
        }
    }

    private Control BuildButtonRow()
    {
        var row = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.LeftToRight,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            Padding = new Padding(0, 14, 0, 0),
        };

        row.Controls.Add(MakeButton("Reconnect All", (_, _) =>
        {
            DisplayController.Shared.ReconnectAll();
            ScheduleRebuild();
        }));
        row.Controls.Add(MakeButton("Sleep Displays", (_, _) => DisplayController.SleepDisplays()));
        row.Controls.Add(MakeButton("Reset Dimming", (_, _) =>
        {
            DimController.Shared.ResetAll();
            Rebuild();
        }));
        row.Controls.Add(MakeButton("Shortcuts…", (_, _) => ShortcutsForm.ShowPanel()));

        var startup = new CheckBox
        {
            Text = "Start with Windows",
            AutoSize = true,
            Checked = Startup.IsEnabled,
            Margin = new Padding(12, 6, 0, 0),
        };
        startup.CheckedChanged += (_, _) => Startup.IsEnabled = startup.Checked;
        row.Controls.Add(startup);

        return row;
    }

    private static Button MakeButton(string text, EventHandler onClick)
    {
        var button = new Button
        {
            Text = text,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(8, 3, 8, 3),
            Margin = new Padding(0, 0, 8, 0),
        };
        button.Click += onClick;
        return button;
    }

    public void Rebuild()
    {
        SuspendLayout();
        _table.SuspendLayout();

        // Disposing a control removes it from Controls, so snapshot before looping.
        foreach (var control in _table.Controls.Cast<Control>().ToArray()) control.Dispose();
        _table.Controls.Clear();
        _table.RowStyles.Clear();
        _rowSliders.Clear();
        _rowPercents.Clear();

        var displays = DisplayController.Shared.Enumerate();
        _table.RowCount = displays.Count;

        for (var i = 0; i < displays.Count; i++)
        {
            var display = displays[i];

            var name = new Label
            {
                Text = display.Name,
                Font = new Font(Font, FontStyle.Bold),
                AutoSize = true,
                Margin = new Padding(0),
            };
            var status = new Label
            {
                Text = display.IsActive ? "Connected" : "Disconnected",
                ForeColor = display.IsActive ? Color.SeaGreen : Color.IndianRed,
                AutoSize = true,
                Margin = new Padding(0),
            };
            var info = new FlowLayoutPanel
            {
                FlowDirection = FlowDirection.TopDown,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false,
                MinimumSize = new Size(170, 0),
                Margin = new Padding(0, 6, 12, 6),
            };
            info.Controls.Add(name);
            info.Controls.Add(status);

            var level = DimController.Shared.Level(display);

            var percent = new Label
            {
                Text = $"{(int)MathF.Round(level * 100)}%",
                TextAlign = ContentAlignment.MiddleLeft,
                AutoSize = false,
                Width = 46,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(4, 14, 4, 6),
            };

            var slider = new TrackBar
            {
                Minimum = (int)(DimController.Minimum * 100),
                Maximum = 100,
                Value = Math.Clamp((int)MathF.Round(level * 100), 5, 100),
                TickStyle = TickStyle.None,
                Width = 180,
                Enabled = display.IsActive,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 6, 0, 6),
            };
            var captured = display;
            slider.ValueChanged += (_, _) =>
            {
                DimController.Shared.SetLevel(captured, slider.Value / 100f);
                percent.Text = $"{slider.Value}%";
            };

            var toggle = new Button
            {
                Text = display.IsActive ? "Disconnect" : "Reconnect",
                Width = 108,
                AutoSize = false,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 10, 0, 6),
            };
            toggle.Click += (_, _) =>
            {
                toggle.Enabled = false;
                DisplayController.Shared.Toggle(captured);
                ScheduleRebuild();
            };

            _rowSliders[display.Key] = slider;
            _rowPercents[display.Key] = percent;

            _table.Controls.Add(info, 0, i);
            _table.Controls.Add(slider, 1, i);
            _table.Controls.Add(percent, 2, i);
            _table.Controls.Add(toggle, 3, i);
            _table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        if (displays.Count == 0)
        {
            _table.RowCount = 1;
            _table.Controls.Add(new Label { Text = "No displays found.", AutoSize = true }, 0, 0);
        }

        _table.ResumeLayout();
        ResumeLayout(true);
    }

    /// <summary>Windows takes a beat to reconfigure displays — rebuild after it settles.</summary>
    private void ScheduleRebuild()
    {
        var timer = new System.Windows.Forms.Timer { Interval = 1500 };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            timer.Dispose();
            if (!IsDisposed) Rebuild();
        };
        timer.Start();
    }
}
