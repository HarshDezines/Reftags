namespace RefTags;

/// The main window: projects, adding faces, and all saved characters.
public class LibraryForm : Form
{
    readonly RefStore store = RefStore.Shared;
    readonly ComboBox projectBox;
    readonly FlowLayoutPanel grid;
    readonly PictureBox pendingPic;
    readonly TextBox tagBox;
    readonly Label pendingHint, storageLabel, emptyLabel;
    readonly CheckBox enabledBox, labelBox;
    List<Image> pending = new();
    bool updatingProjects;

    public LibraryForm()
    {
        Text = "RefTags — Character References";
        Icon = App.AppIcon;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 9.5f);
        Size = new Size(760, 620);
        MinimumSize = new Size(560, 460);
        KeyPreview = true;
        AllowDrop = true;

        // ---- project bar ----
        var projectBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(10, 8, 10, 4), WrapContents = false };
        projectBar.Controls.Add(new Label { Text = "Project:", AutoSize = true, Margin = new Padding(0, 6, 4, 0) });
        projectBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
        projectBox.SelectedIndexChanged += (_, _) =>
        {
            if (updatingProjects || projectBox.SelectedIndex < 0) return;
            var p = Settings.Projects[projectBox.SelectedIndex];
            if (p.Id != store.Project.Id) store.SwitchTo(p);
        };
        projectBar.Controls.Add(projectBox);
        projectBar.Controls.Add(MakeButton("New Project", (_, _) => ProjectActions.NewProject(this)));
        projectBar.Controls.Add(MakeButton("Link Shared Folder", (_, _) => ProjectActions.LinkSharedFolder(this)));
        var more = MakeButton("More ▾", null);
        var moreMenu = new ContextMenuStrip();
        moreMenu.Opening += (_, _) =>
        {
            moreMenu.Items.Clear();
            moreMenu.Items.Add("Rename Project…", null, (_, _) => ProjectActions.RenameProject(this));
            moreMenu.Items.Add("Show in Explorer", null, (_, _) => App.OpenFolder(store.Dir));
            moreMenu.Items.Add(new ToolStripSeparator());
            var rm = moreMenu.Items.Add(store.Project.Shared ? "Unlink Shared Folder…" : "Delete Project…", null,
                (_, _) => ProjectActions.RemoveProject(this));
            rm.Enabled = Settings.Projects.Count > 1;
        };
        more.Click += (_, _) => moreMenu.Show(more, new Point(0, more.Height));
        projectBar.Controls.Add(more);

        // ---- add bar ----
        var addBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 104, Padding = new Padding(10, 6, 10, 6), WrapContents = false };
        pendingPic = new PictureBox
        {
            Width = 84, Height = 84, SizeMode = PictureBoxSizeMode.Zoom, BorderStyle = BorderStyle.FixedSingle,
            Cursor = Cursors.Hand, BackColor = Color.FromArgb(245, 244, 250)
        };
        pendingPic.Click += (_, _) => GrabClipboard();
        addBar.Controls.Add(pendingPic);
        var addCol = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(10, 4, 10, 0) };
        var tagRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        tagRow.Controls.Add(new Label
        {
            Text = Settings.Prefix, AutoSize = true, ForeColor = UI.Accent,
            Font = new Font("Segoe UI", 13f, FontStyle.Bold), Margin = new Padding(0, 2, 0, 0)
        });
        tagBox = new TextBox { Width = 230, Font = new Font("Segoe UI", 12f), PlaceholderText = "tag name (e.g. bharat)" };
        tagBox.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Save(); } };
        tagRow.Controls.Add(tagBox);
        addCol.Controls.Add(tagRow);
        pendingHint = new Label { AutoSize = true, ForeColor = Color.DimGray, MaximumSize = new Size(330, 0) };
        addCol.Controls.Add(pendingHint);
        addBar.Controls.Add(addCol);
        var btnCol = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 0) };
        btnCol.Controls.Add(MakeButton("Paste Image", (_, _) => GrabClipboard()));
        btnCol.Controls.Add(MakeButton("Save", (_, _) => Save()));
        addBar.Controls.Add(btnCol);

        // ---- footer ----
        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(10, 6, 10, 4), WrapContents = false };
        enabledBox = new CheckBox { Text = "On", AutoSize = true, Checked = Settings.Enabled, Margin = new Padding(0, 6, 12, 0) };
        enabledBox.CheckedChanged += (_, _) => Settings.Enabled = enabledBox.Checked;
        labelBox = new CheckBox { Text = "Name label under pasted images", AutoSize = true, Checked = Settings.LabelImages, Margin = new Padding(0, 6, 16, 0) };
        labelBox.CheckedChanged += (_, _) => Settings.LabelImages = labelBox.Checked;
        storageLabel = new Label { AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(0, 8, 12, 0) };
        footer.Controls.Add(enabledBox);
        footer.Controls.Add(labelBox);
        footer.Controls.Add(storageLabel);
        footer.Controls.Add(MakeButton("Clear All", (_, _) => App.ClearAll(this)));
        footer.Controls.Add(MakeButton("Copy tag list for prompt", (_, _) => CopyTagList()));

        // ---- grid ----
        grid = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(10), BackColor = Color.White };
        emptyLabel = new Label
        {
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.DimGray, BackColor = Color.White,
            Text = $"No characters yet.\n\nCopy a face image and press {Hotkeys.QuickAddLabel} anywhere (or drag one into this window).\n" +
                   $"Then type {Settings.Prefix}name in ChatGPT and press {Hotkeys.AcceptLabel} to paste the face."
        };

        Controls.Add(grid);
        Controls.Add(emptyLabel);
        Controls.Add(footer);
        Controls.Add(addBar);
        Controls.Add(projectBar);

        KeyDown += (_, e) =>
        {
            if (e.Control && e.Shift && e.KeyCode == Keys.V) { e.SuppressKeyPress = true; GrabClipboard(); }
        };
        DragEnter += (_, e) =>
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.Bitmap))
                e.Effect = DragDropEffects.Copy;
        };
        DragDrop += (_, e) => LoadDropped(e.Data);

        store.Changed += OnStoreChanged;
        FormClosed += (_, _) => store.Changed -= OnStoreChanged;
        Shown += (_, _) =>
        {
            var imgs = Imaging.FromClipboard();
            if (imgs.Count > 0) SetPending(imgs.Cast<Image>().ToList());
            tagBox.Focus();
        };
        RefreshAll();
    }

    static Button MakeButton(string text, EventHandler click)
    {
        var b = new Button { Text = text, AutoSize = true, Margin = new Padding(6, 0, 0, 4) };
        if (click != null) b.Click += click;
        return b;
    }

    void OnStoreChanged() { if (!IsDisposed) RefreshAll(); }

    public void RefreshAll()
    {
        updatingProjects = true;
        projectBox.Items.Clear();
        foreach (var p in Settings.Projects) projectBox.Items.Add(p.Name + (p.Shared ? "  (shared)" : ""));
        projectBox.SelectedIndex = Math.Max(0, Settings.Projects.FindIndex(p => p.Id == store.Project.Id));
        updatingProjects = false;

        enabledBox.Checked = Settings.Enabled;
        labelBox.Checked = Settings.LabelImages;
        storageLabel.Text = $"{store.Entries.Count} characters · {store.StorageText}";
        UpdatePendingHint();

        grid.SuspendLayout();
        var old = grid.Controls.Cast<Control>().ToList();
        grid.Controls.Clear();
        foreach (var c in old) c.Dispose();
        foreach (var e in store.Entries) grid.Controls.Add(MakeCard(e));
        grid.ResumeLayout();
        emptyLabel.Visible = store.Entries.Count == 0;
        grid.Visible = store.Entries.Count > 0;
    }

    Control MakeCard(RefEntry e)
    {
        var card = new Panel { Width = 160, Height = 190, Margin = new Padding(6), BackColor = Color.FromArgb(244, 242, 252) };
        var pic = new PictureBox
        {
            Image = store.Thumbnail(e), SizeMode = PictureBoxSizeMode.Zoom, Width = 148, Height = 148,
            Location = new Point(6, 6), BackColor = Color.FromArgb(230, 227, 245)
        };
        var label = new Label
        {
            Text = Settings.Prefix + e.Tag + (e.Files.Count > 1 ? $"  (+{e.Files.Count - 1})" : ""),
            Font = new Font("Segoe UI", 10f, FontStyle.Bold), AutoSize = false, Width = 148, Height = 26,
            Location = new Point(6, 158), AutoEllipsis = true
        };
        card.Controls.Add(pic);
        card.Controls.Add(label);

        var menu = new ContextMenuStrip();
        menu.Items.Add($"Add copied image to {Settings.Prefix + e.Tag}", null, (_, _) =>
        {
            var imgs = Imaging.FromClipboard();
            if (imgs.Count == 0) System.Media.SystemSounds.Beep.Play();
            else store.Add(imgs, e.Tag);
        });
        menu.Items.Add("Copy tag", null, (_, _) => Clipboard.SetText(Settings.Prefix + e.Tag));
        menu.Items.Add("Rename…", null, (_, _) =>
        {
            var name = Prompt.Ask(this, $"Rename {Settings.Prefix + e.Tag}", $"New tag name (without the \"{Settings.Prefix}\"):", e.Tag);
            if (name != null) store.Rename(e.Tag, name);
        });
        if (e.Files.Count > 1)
        {
            var sub = new ToolStripMenuItem("Remove one image");
            for (int i = 0; i < e.Files.Count; i++)
            {
                var f = e.Files[i];
                sub.DropDownItems.Add($"Image {i + 1}", null, (_, _) => store.RemoveImage(f));
            }
            menu.Items.Add(sub);
        }
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add($"Delete {Settings.Prefix + e.Tag}", null, (_, _) => store.Remove(e.Tag));
        card.ContextMenuStrip = menu;
        pic.ContextMenuStrip = menu;
        label.ContextMenuStrip = menu;
        return card;
    }

    // ---- adding ----

    void SetPending(List<Image> imgs)
    {
        pending = imgs;
        pendingPic.Image = imgs.FirstOrDefault();
        UpdatePendingHint();
        tagBox.Focus();
    }

    void UpdatePendingHint()
    {
        pendingHint.Text = pending.Count == 0
            ? $"Copy a face, press Ctrl+Shift+V here (or {Hotkeys.QuickAddLabel} from any app)."
            : $"{pending.Count} image{(pending.Count == 1 ? "" : "s")} ready. Type a tag and press Enter.";
    }

    void GrabClipboard()
    {
        var imgs = Imaging.FromClipboard();
        if (imgs.Count > 0) SetPending(imgs.Cast<Image>().ToList());
        else System.Media.SystemSounds.Beep.Play();
    }

    void Save()
    {
        if (pending.Count == 0 || RefStore.Clean(tagBox.Text).Length == 0) return;
        if (store.Add(pending, tagBox.Text))
        {
            pending = new();
            pendingPic.Image = null;
            tagBox.Text = "";
            UpdatePendingHint();
        }
    }

    void LoadDropped(IDataObject data)
    {
        var imgs = new List<Image>();
        if (data.GetData(DataFormats.FileDrop) is string[] files)
            foreach (var f in files.Where(Imaging.IsImageFile))
            {
                var b = Imaging.Load(f);
                if (b != null) imgs.Add(b);
            }
        else if (data.GetData(DataFormats.Bitmap) is Image img) imgs.Add(new Bitmap(img));
        if (imgs.Count > 0) SetPending(imgs);
    }

    void CopyTagList()
    {
        if (store.Entries.Count == 0) return;
        var list = string.Join(", ", store.Entries.Select(e => Settings.Prefix + e.Tag));
        Clipboard.SetText($"Characters (reference images attached, each labeled with its tag): {list}");
    }
}

/// Small text-input dialog.
public static class Prompt
{
    public static string Ask(IWin32Window owner, string title, string message, string initial = "")
    {
        using var f = new Form
        {
            Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterScreen,
            MinimizeBox = false, MaximizeBox = false, AutoScaleMode = AutoScaleMode.Dpi, Font = new Font("Segoe UI", 9.5f),
            ClientSize = new Size(380, 130), ShowInTaskbar = false, TopMost = true
        };
        var lbl = new Label { Text = message, Location = new Point(12, 12), AutoSize = true, MaximumSize = new Size(356, 0) };
        var box = new TextBox { Text = initial, Location = new Point(12, 48), Width = 356 };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Location = new Point(212, 88), Width = 75 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Location = new Point(293, 88), Width = 75 };
        f.Controls.AddRange(new Control[] { lbl, box, ok, cancel });
        f.AcceptButton = ok;
        f.CancelButton = cancel;
        if (f.ShowDialog(owner) != DialogResult.OK) return null;
        var v = box.Text.Trim();
        return v.Length == 0 ? null : v;
    }
}

public static class ProjectActions
{
    public static void NewProject(IWin32Window owner)
    {
        var name = Prompt.Ask(owner, "New Project", "Name it after your video, e.g. Monsoon Run.");
        if (name == null) return;
        var p = Settings.CreateProject(name);
        if (p != null) RefStore.Shared.SwitchTo(p);
    }

    /// Pick a folder inside Google Drive / Dropbox / OneDrive that you share with your team.
    public static void LinkSharedFolder(IWin32Window owner)
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "Choose a folder in Google Drive, Dropbox or OneDrive that you share with your team. " +
                          "Everyone who links the same folder uses the same faces.",
            UseDescriptionForTitle = true, ShowNewFolderButton = true
        };
        if (dlg.ShowDialog(owner) != DialogResult.OK || string.IsNullOrEmpty(dlg.SelectedPath)) return;
        RefStore.Shared.SwitchTo(Settings.LinkFolder(dlg.SelectedPath));
    }

    public static void RenameProject(IWin32Window owner)
    {
        var p = RefStore.Shared.Project;
        var name = Prompt.Ask(owner, "Rename Project", "New name:", p.Name);
        if (name == null) return;
        Settings.RenameProject(p, name);
        RefStore.Shared.RefreshProject();
    }

    public static void RemoveProject(IWin32Window owner)
    {
        var p = RefStore.Shared.Project;
        if (Settings.Projects.Count < 2) return;
        var msg = p.Shared
            ? $"Unlink {p.Name}?\n\nThe shared folder and everyone's faces stay as they are. RefTags just stops using it."
            : $"Delete {p.Name}?\n\nThis deletes the project and all its faces from this PC.";
        if (MessageBox.Show(owner, msg, "RefTags", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
        Settings.RemoveProject(p);
        RefStore.Shared.SwitchTo(Settings.Active);
    }
}
