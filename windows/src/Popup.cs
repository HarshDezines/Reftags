using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace RefTags;

/// The little floating bubble: "Include rsherlock?  Ctrl+Alt+V", or a list of
/// autocomplete suggestions. It never takes focus away from the app you're typing in.
public class Popup : Form
{
    public static Popup Shared { get; private set; }

    public enum Kind { Typed, Pasted }

    public class Row
    {
        public string Id;      // tag
        public string Label;   // "rsherlock"
        public int Typed;      // leading characters that match what you typed
        public Image Thumb;
        public int Count;
    }

    string title = "", subtitle = "";
    List<Image> images = new();
    List<Row> rows = new();
    int selected;
    Action onAcceptSingle;
    Action<int> onAcceptRow;
    readonly System.Windows.Forms.Timer hideTimer = new();

    public Kind CurrentKind { get; private set; } = Kind.Typed;
    public string CurrentKey { get; private set; } = "";
    public bool IsShowing { get; private set; }
    public bool IsList => IsShowing && rows.Count > 1;

    float S => DeviceDpi / 96f;

    public static void Create() { Shared = new Popup(); var _ = Shared.Handle; }

    Popup()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = UI.Bg;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        hideTimer.Tick += (_, _) => HidePopup();
        MouseDown += OnClick;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 /* WS_EX_NOACTIVATE */ | 0x00000080 /* WS_EX_TOOLWINDOW */ | 0x00000008 /* TOPMOST */;
            cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
            return cp;
        }
    }

    // ---- API ----

    public void ShowSingle(Kind kind, string key, string title, string subtitle, List<Image> images, Action onAccept)
    {
        rows = new();
        this.title = title;
        this.subtitle = subtitle;
        this.images = images;
        selected = 0;
        onAcceptSingle = onAccept;
        onAcceptRow = null;
        Present(kind, key);
    }

    public void ShowList(string key, List<Row> newRows, Action<int> onAccept)
    {
        string prev = IsShowing && CurrentKey.StartsWith("typed:") && selected < rows.Count ? rows[selected].Id : null;
        rows = newRows;
        images = new();
        int keep = prev == null ? -1 : rows.FindIndex(r => r.Id == prev);
        selected = keep >= 0 ? keep : 0;
        onAcceptRow = onAccept;
        onAcceptSingle = null;
        Present(Kind.Typed, key);
    }

    public void MoveSelection(int delta)
    {
        if (rows.Count == 0) return;
        selected = (selected + delta + rows.Count) % rows.Count;
        RestartTimer();
        Invalidate();
    }

    public void Accept()
    {
        var single = onAcceptSingle;
        var row = onAcceptRow;
        int index = selected;
        HidePopup();
        if (row != null) row(index); else single?.Invoke();
    }

    public void HidePopup()
    {
        hideTimer.Stop();
        if (Visible) Hide();
        IsShowing = false;
        onAcceptSingle = null;
        onAcceptRow = null;
        CurrentKey = "";
    }

    public bool ContainsMouse() => IsShowing && Bounds.Contains(Cursor.Position);

    // ---- layout & window ----

    void Present(Kind kind, string key)
    {
        CurrentKind = kind;
        CurrentKey = key;
        bool wasShowing = IsShowing;
        var size = Measure();
        Point origin;
        if (wasShowing) origin = new Point(Left, Top);
        else origin = Position(size);
        Bounds = new Rectangle(origin, size);
        using (var path = Imaging.RoundRect(new RectangleF(0, 0, size.Width, size.Height), 12 * S))
            Region = new Region(path);
        if (!Visible) Show();
        IsShowing = true;
        Invalidate();
        RestartTimer();
    }

    void RestartTimer()
    {
        hideTimer.Stop();
        hideTimer.Interval = CurrentKind == Kind.Typed ? 6000 : 8000;
        hideTimer.Start();
    }

    Size Measure()
    {
        using var g = CreateGraphics();
        using var fTitle = new Font("Segoe UI", 10f, FontStyle.Bold);
        using var fSub = new Font("Segoe UI", 8.5f);
        using var fKey = new Font("Segoe UI", 8.5f, FontStyle.Bold);
        float keyW = g.MeasureString(Hotkeys.AcceptLabel, fKey).Width + 14 * S;
        if (rows.Count == 0)
        {
            int n = Math.Min(images.Count, 5);
            float thumbs = n == 0 ? 0 : (36 + (n - 1) * 26) * S + 10 * S;
            float text = Math.Max(g.MeasureString(title, fTitle).Width, Math.Min(260 * S, g.MeasureString(subtitle, fSub).Width));
            float w = 12 * S + thumbs + text + 16 * S + keyW + 12 * S;
            return new Size((int)Math.Max(w, 250 * S), (int)(56 * S));
        }
        float widest = rows.Max(r => g.MeasureString(r.Label, fTitle).Width);
        float wList = 8 * S + 8 * S + 28 * S + 9 * S + widest + 34 * S + keyW + 8 * S + 8 * S;
        float h = 6 * S + rows.Count * 38 * S + (rows.Count > 1 ? 18 * S : 0) + 6 * S;
        return new Size((int)Math.Max(wList, 240 * S), (int)h);
    }

    /// Just under the text cursor if Windows tells us where it is, otherwise next to the mouse.
    Point Position(Size size)
    {
        Point pt;
        var caret = CaretScreenRect();
        if (caret.HasValue) pt = new Point(caret.Value.Left, caret.Value.Bottom + (int)(6 * S));
        else { var m = Cursor.Position; pt = new Point(m.X + (int)(12 * S), m.Y + (int)(16 * S)); }
        var wa = Screen.FromPoint(pt).WorkingArea;
        if (pt.Y + size.Height > wa.Bottom) pt.Y = (caret?.Top ?? pt.Y) - size.Height - (int)(6 * S);
        pt.X = Math.Min(Math.Max(pt.X, wa.Left + 4), wa.Right - size.Width - 4);
        pt.Y = Math.Min(Math.Max(pt.Y, wa.Top + 4), wa.Bottom - size.Height - 4);
        return pt;
    }

    static Rectangle? CaretScreenRect()
    {
        var fg = Native.GetForegroundWindow();
        uint thread = Native.GetWindowThreadProcessId(fg, out _);
        var info = new Native.GUITHREADINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.GUITHREADINFO>() };
        if (!Native.GetGUIThreadInfo(thread, ref info) || info.hwndCaret == IntPtr.Zero) return null;
        var r = info.rcCaret;
        if (r.Bottom - r.Top <= 0) return null;
        var p = new Native.POINT { X = r.Left, Y = r.Top };
        Native.ClientToScreen(info.hwndCaret, ref p);
        return new Rectangle(p.X, p.Y, Math.Max(1, r.Right - r.Left), r.Bottom - r.Top);
    }

    // ---- drawing ----

    protected override void OnPaint(PaintEventArgs e)
    {
        try { Draw(e.Graphics); } catch { }
    }

    void Draw(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.Clear(UI.Bg);
        using var fTitle = new Font("Segoe UI", 10f, FontStyle.Bold);
        using var fRow = new Font("Segoe UI", 10f, FontStyle.Bold);
        using var fRowDim = new Font("Segoe UI", 10f);
        using var fSub = new Font("Segoe UI", 8.5f);
        using var fKey = new Font("Segoe UI", 8.5f, FontStyle.Bold);
        using var white = new SolidBrush(Color.White);
        using var muted = new SolidBrush(UI.Muted);

        if (rows.Count == 0)
        {
            float x = 12 * S;
            int n = Math.Min(images.Count, 5);
            for (int i = 0; i < n; i++)
                Imaging.DrawThumb(g, images[i], new RectangleF(x + i * 26 * S, 10 * S, 36 * S, 36 * S), 8 * S);
            if (n > 0) x += (36 + (n - 1) * 26) * S + 10 * S;
            g.DrawString(title, fTitle, white, x, 9 * S);
            var subRect = new RectangleF(x, 29 * S, Width - x - 90 * S, 18 * S);
            g.DrawString(subtitle, fSub, muted, subRect, new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });
            DrawKeycap(g, fKey, Width - 12 * S, Height / 2f);
            return;
        }

        float y = 6 * S;
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var rowRect = new RectangleF(6 * S, y, Width - 12 * S, 36 * S);
            if (i == selected)
            {
                using var path = Imaging.RoundRect(rowRect, 8 * S);
                using var sel = new SolidBrush(Color.FromArgb(70, UI.Accent));
                g.FillPath(sel, path);
            }
            float x = rowRect.X + 6 * S;
            if (r.Thumb != null) Imaging.DrawThumb(g, r.Thumb, new RectangleF(x, y + 4 * S, 28 * S, 28 * S), 6 * S);
            x += 28 * S + 9 * S;
            string typed = r.Label.Substring(0, Math.Min(r.Typed, r.Label.Length));
            string rest = r.Label.Substring(typed.Length);
            float ty = y + 8 * S;
            if (typed.Length > 0)
            {
                g.DrawString(typed, fRowDim, muted, x, ty);
                x += g.MeasureString(typed, fRowDim, PointF.Empty, StringFormat.GenericTypographic).Width + 1;
            }
            g.DrawString(rest, fRow, white, x, ty);
            if (r.Count > 1)
            {
                float rx = x + g.MeasureString(rest, fRow).Width + 2 * S;
                g.DrawString(r.Count.ToString(), fSub, muted, rx, ty + 2 * S);
            }
            if (i == selected) DrawKeycap(g, fKey, rowRect.Right - 6 * S, y + 18 * S);
            y += 38 * S;
        }
        if (rows.Count > 1) g.DrawString("↑ ↓ choose", fSub, muted, 12 * S, y);
    }

    void DrawKeycap(Graphics g, Font f, float right, float midY)
    {
        var size = g.MeasureString(Hotkeys.AcceptLabel, f);
        var rect = new RectangleF(right - size.Width - 12 * S, midY - (size.Height + 6 * S) / 2, size.Width + 12 * S, size.Height + 6 * S);
        using var path = Imaging.RoundRect(rect, 5 * S);
        using var b = new SolidBrush(UI.Accent);
        g.FillPath(b, path);
        g.DrawString(Hotkeys.AcceptLabel, f, Brushes.White, rect.X + 6 * S, rect.Y + 3 * S);
    }

    void OnClick(object sender, MouseEventArgs e)
    {
        if (rows.Count > 0)
        {
            int i = (int)((e.Y - 6 * S) / (38 * S));
            if (i >= 0 && i < rows.Count) selected = i;
        }
        Accept();
    }
}
