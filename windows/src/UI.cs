namespace RefTags;

/// Runs work on the UI thread, now or after a delay.
public static class UI
{
    static SynchronizationContext ctx;

    public static void Init() => ctx = SynchronizationContext.Current;

    public static void Post(Action a) => ctx.Post(_ => a(), null);

    public static void After(int ms, Action a)
    {
        var t = new System.Windows.Forms.Timer { Interval = Math.Max(1, ms) };
        t.Tick += (_, _) => { t.Stop(); t.Dispose(); a(); };
        t.Start();
    }

    public static readonly Color Bg = Color.FromArgb(28, 24, 52);
    public static readonly Color BgRow = Color.FromArgb(44, 38, 80);
    public static readonly Color Accent = Color.FromArgb(139, 92, 246);
    public static readonly Color Muted = Color.FromArgb(189, 182, 224);
}
