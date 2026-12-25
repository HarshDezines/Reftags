using Microsoft.Win32;

namespace RefTags;

/// Lives in the system tray (bottom-right, next to the clock).
public class App : ApplicationContext
{
    public static Icon AppIcon { get; private set; }
    static App instance;

    readonly NotifyIcon tray;
    readonly KeyMonitor monitor;
    LibraryForm library;

    public App()
    {
        instance = this;
        try { AppIcon = Icon.ExtractAssociatedIcon(Environment.ProcessPath); } catch { AppIcon = SystemIcons.Application; }

        Popup.Create();
        RefStore.Shared.Start();

        tray = new NotifyIcon { Icon = AppIcon, Text = "RefTags", Visible = true, ContextMenuStrip = new ContextMenuStrip() };
        tray.ContextMenuStrip.Opening += (_, e) => { BuildMenu(); e.Cancel = false; };
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) OpenLibrary(); };
        BuildMenu();

        monitor = new KeyMonitor(RefStore.Shared) { OnQuickAdd = QuickAdd.Shared.HandleHotkey };
        if (!monitor.Start())
            MessageBox.Show("RefTags couldn't start watching the keyboard. Try restarting it.", "RefTags",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);

        // delete old unused tags now and every few hours
        RefStore.Shared.CleanUpUnused();
        var cleanup = new System.Windows.Forms.Timer { Interval = 6 * 3600 * 1000 };
        cleanup.Tick += (_, _) => RefStore.Shared.CleanUpUnused();
        cleanup.Start();

        if (!Settings.Data.WelcomeShown)
        {
            Settings.Data.WelcomeShown = true;
            Settings.Save();
            tray.ShowBalloonTip(8000, "RefTags is running",
                $"It lives here in the tray. Copy a face and press {Hotkeys.QuickAddLabel} to save it.", ToolTipIcon.Info);
        }
        if (RefStore.Shared.Entries.Count == 0) OpenLibrary();
    }

    void BuildMenu()
    {
        var m = tray.ContextMenuStrip;
        m.Items.Clear();
        var store = RefStore.Shared;

        m.Items.Add("Open Library", null, (_, _) => OpenLibrary());
        m.Items.Add($"Add Face (copied image or screen area)    {Hotkeys.QuickAddLabel}", null, (_, _) => QuickAdd.Shared.HandleHotkey());
        m.Items.Add(new ToolStripSeparator());

        var proj = new ToolStripMenuItem($"Project: {store.Project.Name}{(store.Project.Shared ? "  (shared)" : "")}");
        foreach (var p in Settings.Projects.ToList())
        {
            var it = new ToolStripMenuItem(p.Name + (p.Shared ? "  (shared)" : "")) { Checked = p.Id == store.Project.Id };
            it.Click += (_, _) => store.SwitchTo(p);
            proj.DropDownItems.Add(it);
        }
        proj.DropDownItems.Add(new ToolStripSeparator());
        proj.DropDownItems.Add("New Project…", null, (_, _) => ProjectActions.NewProject(null));
        proj.DropDownItems.Add("Link Shared Folder…", null, (_, _) => ProjectActions.LinkSharedFolder(null));
        m.Items.Add(proj);

        int count = store.Entries.Count;
        m.Items.Add(new ToolStripMenuItem($"{count} character{(count == 1 ? "" : "s")} saved · {store.StorageText}") { Enabled = false });

        var on = new ToolStripMenuItem("Enabled") { Checked = Settings.Enabled };
        on.Click += (_, _) => { Settings.Enabled = !Settings.Enabled; library?.RefreshAll(); };
        m.Items.Add(on);
        var label = new ToolStripMenuItem("Name Label Under Pasted Images") { Checked = Settings.LabelImages };
        label.Click += (_, _) => { Settings.LabelImages = !Settings.LabelImages; library?.RefreshAll(); };
        m.Items.Add(label);
        var login = new ToolStripMenuItem("Start with Windows") { Checked = StartWithWindows };
        login.Click += (_, _) => StartWithWindows = !StartWithWindows;
        m.Items.Add(login);

        var auto = new ToolStripMenuItem("Auto-Delete Unused Tags");
        foreach (var days in new[] { 3, 7, 14, 30, 0 })
        {
            var it = new ToolStripMenuItem(days == 0 ? "Never" : $"After {days} days") { Checked = Settings.AutoDeleteDays == days };
            it.Click += (_, _) => { Settings.AutoDeleteDays = days; store.CleanUpUnused(); };
            auto.DropDownItems.Add(it);
        }
        m.Items.Add(auto);
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Clear All Tags…", null, (_, _) => ClearAll(null));
        m.Items.Add("Show Images Folder", null, (_, _) => OpenFolder(store.Dir));
        m.Items.Add("Quit RefTags", null, (_, _) => Quit());
    }

    void OpenLibrary()
    {
        if (library == null || library.IsDisposed)
        {
            library = new LibraryForm();
            library.FormClosed += (_, _) => library = null;
        }
        library.Show();
        if (library.WindowState == FormWindowState.Minimized) library.WindowState = FormWindowState.Normal;
        Native.ForceForeground(library.Handle);
        library.Activate();
    }

    public static void ClearAll(IWin32Window owner)
    {
        var store = RefStore.Shared;
        var p = store.Project;
        var msg = p.Shared
            ? $"Delete all characters in {p.Name}?\n\nThis is a shared folder: the faces will be deleted for everyone using it ({store.StorageText})."
            : $"Delete all characters in {p.Name}?\n\nThis removes every tag and its images ({store.StorageText}).";
        if (MessageBox.Show(owner, msg, "RefTags", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) == DialogResult.OK)
            store.ClearAll();
    }

    public static void OpenFolder(string path)
    {
        try { System.Diagnostics.Process.Start("explorer.exe", $"\"{path}\""); } catch { }
    }

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    static bool StartWithWindows
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey);
            return k?.GetValue("RefTags") != null;
        }
        set
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) k.SetValue("RefTags", $"\"{Environment.ProcessPath}\"");
            else k.DeleteValue("RefTags", false);
        }
    }

    void Quit()
    {
        monitor.Stop();
        tray.Visible = false;
        tray.Dispose();
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { monitor?.Stop(); tray?.Dispose(); }
        base.Dispose(disposing);
    }
}
