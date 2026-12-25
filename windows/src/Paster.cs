using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace RefTags;

/// Pastes reference images into whatever app is focused (ChatGPT in the browser, etc.)
/// by putting each image on the clipboard and sending Ctrl+V. Your clipboard
/// (e.g. the prompt text) is put back afterwards.
public static class Paster
{
    /// Marks our own synthetic key events so the keyboard hook ignores them.
    public static readonly IntPtr Marker = new IntPtr(0x52454654); // "REFT"
    public static bool IsPasting { get; private set; }

    public static void Paste(List<RefEntry> entries)
    {
        var store = RefStore.Shared;
        store.MarkUsed(entries.Select(e => e.Tag));
        var items = new List<(Image img, string tag)>();
        foreach (var e in entries)
            foreach (var img in store.Images(e)) items.Add((img, Settings.Prefix + e.Tag));
        Paste(items);
    }

    static void Paste(List<(Image img, string tag)> items)
    {
        if (items.Count == 0 || IsPasting) return;
        IsPasting = true;
        DataObject saved = Snapshot();
        bool label = Settings.LabelImages;
        var payloads = items.Select(i => label ? Imaging.Labeled(i.img, i.tag) : new Bitmap(i.img)).ToList();
        // wait until you've let go of Ctrl/Alt so the paste isn't mixed with your keys
        WhenModifiersReleased(() => Step(payloads, 0, saved));
    }

    static void Step(List<Bitmap> payloads, int i, DataObject saved)
    {
        if (i >= payloads.Count)
        {
            UI.After(600, () =>
            {
                Restore(saved);
                foreach (var p in payloads) p.Dispose();
                IsPasting = false;
            });
            return;
        }
        SetImage(payloads[i]);
        SendCtrlV();
        UI.After(400, () => Step(payloads, i + 1, saved));
    }

    static void SetImage(Bitmap bmp)
    {
        var data = new DataObject();
        data.SetData(DataFormats.Bitmap, true, bmp);
        var png = new MemoryStream();
        bmp.Save(png, ImageFormat.Png);
        data.SetData("PNG", false, png);
        TryClipboard(() => Clipboard.SetDataObject(data, true, 5, 60));
    }

    static void TryClipboard(Action a)
    {
        try { a(); } catch { }
    }

    /// Copies what's on the clipboard now so it can be put back after pasting.
    static DataObject Snapshot()
    {
        var copy = new DataObject();
        try
        {
            var d = Clipboard.GetDataObject();
            if (d == null) return copy;
            string[] keep = { DataFormats.UnicodeText, DataFormats.Text, DataFormats.Rtf, DataFormats.Html,
                              DataFormats.FileDrop, DataFormats.Bitmap, "PNG" };
            foreach (var f in d.GetFormats(false).Where(keep.Contains))
            {
                try
                {
                    var v = d.GetData(f, false);
                    if (v == null) continue;
                    if (v is Stream s)
                    {
                        var ms = new MemoryStream();
                        if (s.CanSeek) s.Position = 0;
                        s.CopyTo(ms);
                        ms.Position = 0;
                        v = ms;
                    }
                    copy.SetData(f, false, v);
                }
                catch { }
            }
        }
        catch { }
        return copy;
    }

    static void Restore(DataObject saved)
    {
        TryClipboard(() =>
        {
            if (saved.GetFormats().Length == 0) Clipboard.Clear();
            else Clipboard.SetDataObject(saved, true, 5, 60);
        });
    }

    // ---- synthetic keys ----

    static Native.INPUT Key(ushort vk, bool up, ushort scan = 0, bool unicode = false)
    {
        uint flags = (up ? Native.KEYEVENTF_KEYUP : 0) | (unicode ? Native.KEYEVENTF_UNICODE : 0);
        return new Native.INPUT
        {
            type = Native.INPUT_KEYBOARD,
            U = new Native.InputUnion
            {
                ki = new Native.KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags, dwExtraInfo = Marker }
            }
        };
    }

    static void Send(List<Native.INPUT> inputs)
    {
        if (inputs.Count == 0) return;
        Native.SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<Native.INPUT>());
    }

    public static void SendCtrlV()
    {
        Send(new List<Native.INPUT>
        {
            Key(Native.VK_CONTROL, false), Key(0x56, false), Key(0x56, true), Key(Native.VK_CONTROL, true)
        });
    }

    /// Deletes what you typed ("rsh") and types the full tag ("rsherlock") in its place.
    public static void ReplaceTyped(int deleteCount, string text, Action then)
    {
        WhenModifiersReleased(() =>
        {
            var inputs = new List<Native.INPUT>();
            for (int i = 0; i < deleteCount; i++)
            {
                inputs.Add(Key(Native.VK_BACK, false));
                inputs.Add(Key(Native.VK_BACK, true));
            }
            foreach (var ch in text)
            {
                inputs.Add(Key(0, false, ch, true));
                inputs.Add(Key(0, true, ch, true));
            }
            Send(inputs);
            UI.After(150, then);
        });
    }

    /// Runs `a` once Ctrl / Alt / Shift / Win are released (max ~1 s).
    public static void WhenModifiersReleased(Action a, int tries = 0)
    {
        if (!Native.AnyModifierDown() || tries >= 20) UI.After(50, a);
        else UI.After(50, () => WhenModifiersReleased(a, tries + 1));
    }
}
