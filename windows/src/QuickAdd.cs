using System.Drawing.Drawing2D;

namespace RefTags;

/// Ctrl+Alt+R:
///  • an image is copied → small box shows it, type a tag, Enter
///  • nothing copied → drag a box around any part of the screen
///  • box already open → Ctrl+Alt+R again switches to capturing an area instead
public class QuickAdd
{
    public static QuickAdd Shared { get; } = new QuickAdd();
    QuickAddForm form;
    IntPtr previous;
    bool capturing;

    public bool IsShowing => form != null && !form.IsDisposed && form.Visible;

    public void HandleHotkey()
    {
        if (capturing) return;
        if (IsShowing) { StartCapture(); return; }
        previous = Native.GetForegroundWindow();
        var images = Imaging.FromClipboard();
        if (images.Count == 0) StartCapture();
        else Show(images.Cast<Image>().ToList(), true);
    }

    public void StartCapture()
    {
        capturing = true;
        if (IsShowing) form.Close();
        // give the box a moment to disappear before the screen is grabbed
        UI.After(150, () =>
        {
            var overlay = new CaptureOverlay();
            overlay.Done += img =>
            {
                capturing = false;
                if (img != null) Show(new List<Image> { img }, false);
                else Restore();
            };
            overlay.Show();
            Native.ForceForeground(overlay.Handle);
            overlay.Activate();
        });
    }

    public void Show(List<Image> images, bool fromClipboard)
    {
        if (IsShowing) form.Close();
        form = new QuickAddForm(images, fromClipboard);
        form.Saved += tag =>
        {
            RefStore.Shared.Add(images, tag);
            form.Close();
            Restore();
        };
        form.Cancelled += () => { form.Close(); Restore(); };
        form.CaptureRequested += StartCapture;
        form.Show();
        Native.ForceForeground(form.Handle);
        form.Activate();
    }

    void Restore()
    {
        if (previous != IntPtr.Zero) Native.SetForegroundWindow(previous);
        previous = IntPtr.Zero;
    }
}

public class QuickAddForm : Form
{
    public event Action<string> Saved;
    public event Action Cancelled;
    public event Action CaptureRequested;

    readonly TextBox box;
    readonly Label hint;

    public QuickAddForm(List<Image> images, bool fromClipboard)
    {
        Text = "RefTags — Save a face";
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        ShowInTaskbar = false;
        BackColor = UI.Bg;
        ForeColor = Color.White;
        KeyPreview = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 10f);
        Padding = new Padding(16);

        var layout = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, Dock = DockStyle.Fill, WrapContents = false,
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink
        };

        var pics = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 10) };
        int size = images.Count == 1 ? 160 : 84;
        foreach (var img in images.Take(4))
            pics.Controls.Add(new PictureBox
            {
                Image = img, SizeMode = PictureBoxSizeMode.Zoom, Width = size, Height = size,
                BackColor = UI.BgRow, Margin = new Padding(0, 0, 8, 0)
            });
        layout.Controls.Add(pics);

        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = UI.BgRow, Padding = new Padding(8, 6, 8, 6) };
        row.Controls.Add(new Label
        {
            Text = Settings.Prefix, AutoSize = true, ForeColor = UI.Accent,
            Font = new Font("Segoe UI", 14f, FontStyle.Bold), Margin = new Padding(0, 2, 0, 0)
        });
        box = new TextBox
        {
            Width = 220, BorderStyle = BorderStyle.None, BackColor = UI.BgRow, ForeColor = Color.White,
            Font = new Font("Segoe UI", 14f, FontStyle.Bold), PlaceholderText = "tag name"
        };
        row.Controls.Add(box);
        layout.Controls.Add(row);

        hint = new Label { AutoSize = true, ForeColor = UI.Muted, Margin = new Padding(0, 8, 0, 0) };
        layout.Controls.Add(hint);

        if (fromClipboard)
        {
            var link = new LinkLabel
            {
                Text = $"Capture an area instead ({Hotkeys.QuickAddLabel})", AutoSize = true,
                LinkColor = UI.Muted, ActiveLinkColor = Color.White, Margin = new Padding(0, 6, 0, 0)
            };
            link.LinkClicked += (_, _) => CaptureRequested?.Invoke();
            layout.Controls.Add(link);
        }

        Controls.Add(layout);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        box.TextChanged += (_, _) => UpdateHint();
        UpdateHint();
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                if (RefStore.Clean(box.Text).Length > 0) Saved?.Invoke(box.Text);
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                Cancelled?.Invoke();
            }
        };
        Shown += (_, _) => box.Focus();
    }

    void UpdateHint()
    {
        var e = RefStore.Shared.Entry(RefStore.Clean(box.Text));
        hint.Text = e != null
            ? $"Adds to existing {Settings.Prefix + e.Tag} ({e.Files.Count} image{(e.Files.Count == 1 ? "" : "s")})"
            : $"Enter to save to {RefStore.Shared.Project.Name}  ·  Esc to cancel";
    }
}

/// Full-screen overlay: drag a box around any part of the screen to grab it.
public class CaptureOverlay : Form
{
    public event Action<Image> Done;
    readonly Bitmap shot;
    readonly Rectangle virt;
    Point start;
    Rectangle sel;
    bool dragging, finished;

    public CaptureOverlay()
    {
        virt = SystemInformation.VirtualScreen;
        shot = new Bitmap(virt.Width, virt.Height);
        using (var g = Graphics.FromImage(shot))
            g.CopyFromScreen(virt.Location, Point.Empty, virt.Size);

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        Bounds = virt;
        TopMost = true;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        Cursor = Cursors.Cross;
        KeyPreview = true;

        MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) { dragging = true; start = e.Location; sel = Rectangle.Empty; } else Finish(null); };
        MouseMove += (_, e) => { if (dragging) { sel = Normalize(start, e.Location); Invalidate(); } };
        MouseUp += (_, e) =>
        {
            if (!dragging) return;
            dragging = false;
            if (sel.Width < 8 || sel.Height < 8) { Finish(null); return; }
            var crop = new Bitmap(sel.Width, sel.Height);
            using (var g = Graphics.FromImage(crop))
                g.DrawImage(shot, new Rectangle(0, 0, sel.Width, sel.Height), sel, GraphicsUnit.Pixel);
            Finish(crop);
        };
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Finish(null); };
        Deactivate += (_, _) => { if (!dragging) Finish(null); };
    }

    static Rectangle Normalize(Point a, Point b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    void Finish(Image img)
    {
        if (finished) return;
        finished = true;
        Hide();
        Done?.Invoke(img);
        Close();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.DrawImage(shot, 0, 0);
        using var dim = new SolidBrush(Color.FromArgb(110, 0, 0, 0));
        using var region = new Region(new Rectangle(0, 0, Width, Height));
        if (sel.Width > 0 && sel.Height > 0) region.Exclude(sel);
        g.FillRegion(dim, region);
        if (sel.Width > 0 && sel.Height > 0)
        {
            using var pen = new Pen(Color.White, 2) { DashStyle = DashStyle.Dash };
            g.DrawRectangle(pen, sel);
        }
        else
        {
            using var f = new Font("Segoe UI", 14f, FontStyle.Bold);
            var msg = "Drag a box around the face  ·  Esc to cancel";
            var screen = Screen.FromPoint(Cursor.Position).Bounds;
            var sz = g.MeasureString(msg, f);
            float x = screen.Left - virt.Left + (screen.Width - sz.Width) / 2;
            float y = screen.Top - virt.Top + 40;
            using var bg = new SolidBrush(Color.FromArgb(200, 28, 24, 52));
            g.FillRectangle(bg, x - 14, y - 8, sz.Width + 28, sz.Height + 16);
            g.DrawString(msg, f, Brushes.White, x, y);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) shot.Dispose();
        base.Dispose(disposing);
    }
}
