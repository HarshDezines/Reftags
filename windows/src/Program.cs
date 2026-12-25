namespace RefTags;

internal static class Program
{
    [STAThread]
    static void Main()
    {
        using var mutex = new Mutex(true, "RefTags-single-instance", out bool first);
        if (!first)
        {
            MessageBox.Show("RefTags is already running. Look for its icon in the tray, next to the clock.",
                "RefTags", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        // A WindowsFormsSynchronizationContext exists once a control has been created.
        using (var bootstrap = new Control()) { var _ = bootstrap.Handle; }
        if (SynchronizationContext.Current == null)
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        UI.Init();
        Settings.Load();
        Application.Run(new App());
    }
}
