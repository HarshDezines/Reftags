using System.Runtime.InteropServices;
using System.Text;

namespace RefTags;

/// Watches the keyboard system-wide to spot tags as you type them and prompts when you paste them.
/// Runs on the UI thread (low-level hooks call back on the thread that installed them);
/// anything slow is posted so typing never lags.
public class KeyMonitor
{
    readonly RefStore store;
    public Action OnQuickAdd;

    Native.LowLevelProc kbProc, msProc; // kept alive so the GC doesn't collect the callbacks
    IntPtr kbHook, msHook;
    string buffer = "";
    readonly uint myPid = (uint)Environment.ProcessId;

    public KeyMonitor(RefStore store) { this.store = store; }

    public bool Start()
    {
        kbProc = KeyboardCallback;
        msProc = MouseCallback;
        var mod = Native.GetModuleHandle(null);
        kbHook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, kbProc, mod, 0);
        msHook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, msProc, mod, 0);
        return kbHook != IntPtr.Zero;
    }

    public void Stop()
    {
        if (kbHook != IntPtr.Zero) Native.UnhookWindowsHookEx(kbHook);
        if (msHook != IntPtr.Zero) Native.UnhookWindowsHookEx(msHook);
        kbHook = msHook = IntPtr.Zero;
    }

    static readonly IntPtr Swallow = new IntPtr(1);

    IntPtr MouseCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            if (msg == Native.WM_LBUTTONDOWN || msg == Native.WM_RBUTTONDOWN)
            {
                buffer = "";
                var popup = Popup.Shared;
                if (popup.IsShowing && !popup.ContainsMouse()) UI.Post(popup.HidePopup);
            }
        }
        return Native.CallNextHookEx(msHook, nCode, wParam, lParam);
    }

    IntPtr KeyboardCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0) return Native.CallNextHookEx(kbHook, nCode, wParam, lParam);
        try
        {
            if (Handle(wParam.ToInt32(), Marshal.PtrToStructure<Native.KBDLLHOOKSTRUCT>(lParam))) return Swallow;
        }
        catch { }
        return Native.CallNextHookEx(kbHook, nCode, wParam, lParam);
    }

    static bool IsModifierKey(int vk) =>
        vk is Native.VK_SHIFT or Native.VK_CONTROL or Native.VK_MENU or Native.VK_LSHIFT or Native.VK_RSHIFT
            or Native.VK_LCONTROL or Native.VK_RCONTROL or Native.VK_LMENU or Native.VK_RMENU
            or Native.VK_LWIN or Native.VK_RWIN or Native.VK_CAPITAL;

    /// Returns true to swallow the key.
    bool Handle(int msg, Native.KBDLLHOOKSTRUCT k)
    {
        if (msg != Native.WM_KEYDOWN && msg != Native.WM_SYSKEYDOWN) return false;
        if (k.dwExtraInfo == Paster.Marker) return false;
        int vk = (int)k.vkCode;
        if (IsModifierKey(vk)) return false;

        bool ctrl = Native.IsDown(Native.VK_CONTROL);
        bool alt = Native.IsDown(Native.VK_MENU);
        bool shift = Native.IsDown(Native.VK_SHIFT);
        bool win = Native.IsDown(Native.VK_LWIN) || Native.IsDown(Native.VK_RWIN);
        bool ctrlAltOnly = ctrl && alt && !shift && !win;
        var popup = Popup.Shared;

        // Ctrl+Alt+R — save a face, works everywhere
        if (ctrlAltOnly && vk == Hotkeys.QuickAddKey)
        {
            UI.Post(() => OnQuickAdd?.Invoke());
            return true;
        }

        if (!Settings.Enabled) return false;

        // ↑ ↓ — move through autocomplete suggestions (only while a list is showing)
        if (popup.IsList && !ctrl && !alt && (vk == Native.VK_DOWN || vk == Native.VK_UP))
        {
            int d = vk == Native.VK_DOWN ? 1 : -1;
            UI.Post(() => popup.MoveSelection(d));
            return true;
        }

        // Ctrl+Alt+V — accept the popup (only grabbed while the popup is showing)
        if (ctrlAltOnly && vk == Hotkeys.AcceptKey && popup.IsShowing)
        {
            buffer = "";
            UI.Post(popup.Accept);
            return true;
        }

        // Don't react to typing inside RefTags itself (e.g. naming a tag).
        if (Native.ForegroundProcessId() == myPid) return false;

        // Normal Ctrl+V — check the pasted text for tags.
        if (ctrl && !alt && !win && vk == 0x56)
        {
            buffer = "";
            UI.After(250, CheckPaste);
            return false;
        }
        if (ctrl || alt || win)
        {
            buffer = "";
            HideTypedPopup();
            return false;
        }

        switch (vk)
        {
            case Native.VK_ESCAPE:
            case Native.VK_RETURN:
                buffer = "";
                if (popup.IsShowing) UI.Post(popup.HidePopup);
                return false;
            case Native.VK_BACK:
                if (buffer.Length > 0) buffer = buffer.Substring(0, buffer.Length - 1);
                CheckTyped();
                return false;
            case Native.VK_TAB:
            case Native.VK_DELETE:
            case Native.VK_HOME:
            case Native.VK_END:
            case Native.VK_PRIOR:
            case Native.VK_NEXT:
            case Native.VK_LEFT:
            case Native.VK_RIGHT:
            case Native.VK_UP:
            case Native.VK_DOWN:
                buffer = "";
                HideTypedPopup();
                return false;
        }

        var typed = CharFor(k, shift);
        if (typed.Length > 0)
        {
            buffer += typed;
            if (buffer.Length > 80) buffer = buffer.Substring(buffer.Length - 80);
        }
        CheckTyped();
        return false;
    }

    static string CharFor(Native.KBDLLHOOKSTRUCT k, bool shift)
    {
        var state = new byte[256];
        if (shift) state[Native.VK_SHIFT] = 0x80;
        if ((Native.GetKeyState(Native.VK_CAPITAL) & 1) != 0) state[Native.VK_CAPITAL] = 0x01;
        uint thread = Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out _);
        var layout = Native.GetKeyboardLayout(thread);
        var sb = new StringBuilder(8);
        // flag 4: don't change the keyboard state (keeps dead keys working in the app)
        int n = Native.ToUnicodeEx(k.vkCode, k.scanCode, state, sb, sb.Capacity, 4, layout);
        return n > 0 ? sb.ToString(0, n) : "";
    }

    /// The word you're in the middle of typing.
    string TrailingToken()
    {
        int i = buffer.Length;
        while (i > 0 && (char.IsLetterOrDigit(buffer[i - 1]) || buffer[i - 1] == '_')) i--;
        return buffer.Substring(i);
    }

    void HideTypedPopup()
    {
        var popup = Popup.Shared;
        if (popup.IsShowing && popup.CurrentKind == Popup.Kind.Typed) UI.Post(popup.HidePopup);
    }

    void CheckTyped()
    {
        string token = TrailingToken();
        var popup = Popup.Shared;
        string prefix = Settings.Prefix;
        var matches = store.Suggestions(token);

        if (matches.Count > 0)
        {
            string typedLower = token.ToLowerInvariant();
            string key = "typed:" + typedLower;
            if (popup.IsShowing && popup.CurrentKind == Popup.Kind.Typed && popup.CurrentKey == key) return;

            // Exactly what you typed and nothing else → the simple "Include rsherlock?" bubble.
            if (matches.Count == 1 && prefix + matches[0].Tag == typedLower)
            {
                var entry = matches[0];
                UI.Post(() =>
                {
                    var images = store.Images(entry).Cast<Image>().ToList();
                    int n = images.Count;
                    popup.ShowSingle(Popup.Kind.Typed, key, $"Include {prefix + entry.Tag}?",
                        n == 1 ? "1 reference image" : $"{n} reference images", images,
                        () => Paster.Paste(new List<RefEntry> { entry }));
                });
                return;
            }

            // Otherwise a suggestion list. Accepting completes the tag text, then pastes the face.
            int typedCount = token.Length;
            UI.Post(() =>
            {
                var rows = matches.Select(e =>
                {
                    string label = prefix + e.Tag;
                    return new Popup.Row
                    {
                        Id = e.Tag, Label = label,
                        Typed = label.StartsWith(typedLower, StringComparison.Ordinal) ? typedLower.Length : 0,
                        Thumb = store.Thumbnail(e), Count = e.Files.Count
                    };
                }).ToList();
                popup.ShowList(key, rows, i =>
                {
                    if (i >= matches.Count) return;
                    var entry = matches[i];
                    string full = prefix + entry.Tag;
                    buffer = "";
                    if (full == typedLower) Paster.Paste(new List<RefEntry> { entry });
                    else Paster.ReplaceTyped(typedCount, full, () => Paster.Paste(new List<RefEntry> { entry }));
                });
            });
            return;
        }
        // Typing a space/comma right after the tag keeps the popup up for a moment;
        // starting a new word closes it.
        if (popup.IsShowing && popup.CurrentKind == Popup.Kind.Typed && token.Length > 0)
            UI.Post(popup.HidePopup);
    }

    void CheckPaste()
    {
        if (Paster.IsPasting) return;
        string text;
        try { text = Clipboard.ContainsText() ? Clipboard.GetText() : ""; } catch { return; }
        if (string.IsNullOrEmpty(text)) return;
        var found = store.TagsMentioned(text);
        if (found.Count == 0) return;
        string prefix = Settings.Prefix;
        string names = string.Join(" · ", found.Select(e => prefix + e.Tag));
        var thumbs = found.Select(e => (Image)store.Thumbnail(e)).Where(t => t != null).ToList();
        string title = found.Count == 1
            ? $"Paste reference for {prefix + found[0].Tag}?"
            : $"Paste all {found.Count} {prefix}-tags?";
        Popup.Shared.ShowSingle(Popup.Kind.Pasted, "paste:" + names, title, names, thumbs, () => Paster.Paste(found));
    }
}
