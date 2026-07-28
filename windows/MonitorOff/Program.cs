namespace MonitorOff;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        // A second copy would fight the first one for the global hotkeys.
        using var single = new Mutex(true, @"Local\MonitorOff.SingleInstance", out var isFirst);
        if (!isFirst)
        {
            MessageBox.Show("MonitorOff is already running — look for it in the notification area.",
                            "MonitorOff", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        // Applies the DPI mode, visual styles and text rendering set in the .csproj.
        ApplicationConfiguration.Initialize();

        Application.Run(new TrayApp());
    }
}
