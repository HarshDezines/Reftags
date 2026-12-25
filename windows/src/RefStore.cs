using System.Text;

namespace RefTags;

public class RefEntry
{
    public string Tag;            // without the prefix, lowercase: "bharat"
    public List<string> Files;    // image file names inside the project folder
}

/// The faces of the active project. The folder itself is the source of truth:
/// every image file "<tag>-<anything>.jpg" belongs to that tag, so a project inside
/// a shared Google Drive / Dropbox / OneDrive folder syncs between people for free.
public class RefStore
{
    public static RefStore Shared { get; } = new RefStore();

    public List<RefEntry> Entries { get; private set; } = new();
    public Project Project { get; private set; }
    public string Dir => Project.Path;
    public event Action Changed;

    readonly Dictionary<string, Bitmap> cache = new();
    string lastSignature = "";
    System.Windows.Forms.Timer watch;

    RefStore() { }

    public void Start()
    {
        Project = Settings.Active;
        Reload(true);
        watch = new System.Windows.Forms.Timer { Interval = 3000 };
        watch.Tick += (_, _) => Reload(false);
        watch.Start();
    }

    // ---- projects ----

    public void SwitchTo(Project p)
    {
        Settings.SetActive(p);
        Project = p;
        ClearCache();
        lastSignature = "";
        Reload(true);
    }

    public void RefreshProject()
    {
        var p = Settings.Active;
        if (p != Project) SwitchTo(p); else { lastSignature = ""; Reload(true); }
    }

    // ---- scanning ----

    public static string TagFromFileName(string name)
    {
        var stem = System.IO.Path.GetFileNameWithoutExtension(name);
        int dash = stem.IndexOf('-');
        return Clean(dash >= 0 ? stem.Substring(0, dash) : stem);
    }

    public static List<RefEntry> Scan(string folder)
    {
        var byTag = new Dictionary<string, List<(string name, DateTime date)>>();
        try
        {
            foreach (var f in Directory.EnumerateFiles(folder))
            {
                var info = new FileInfo(f);
                if ((info.Attributes & FileAttributes.Hidden) != 0 || !Imaging.IsImageFile(f)) continue;
                var tag = TagFromFileName(info.Name);
                if (tag.Length == 0) continue;
                if (!byTag.TryGetValue(tag, out var list)) byTag[tag] = list = new();
                list.Add((info.Name, info.CreationTimeUtc));
            }
        }
        catch { }
        return byTag
            .Select(kv => new RefEntry { Tag = kv.Key, Files = kv.Value.OrderBy(x => x.date).Select(x => x.name).ToList() })
            .OrderBy(e => e.Tag, StringComparer.Ordinal)
            .ToList();
    }

    public void Reload(bool force)
    {
        try { Directory.CreateDirectory(Dir); } catch { }
        var found = Scan(Dir);
        var sig = string.Join("|", found.Select(e => e.Tag + ":" + string.Join(",", e.Files)));
        if (!force && sig == lastSignature) return;
        lastSignature = sig;
        Entries = found;
        bool any = false;
        foreach (var e in found)
            if (Settings.LastUsed(Project.Id, e.Tag) == null) { Settings.SetLastUsed(Project.Id, e.Tag, false); any = true; }
        if (any) Settings.Save();
        Changed?.Invoke();
    }

    // ---- storage ----

    public void MarkUsed(IEnumerable<string> tags)
    {
        foreach (var t in tags) Settings.SetLastUsed(Project.Id, t, false);
        Settings.Save();
    }

    /// Deletes tags not used for AutoDeleteDays days, in your own projects only (never shared folders).
    public void CleanUpUnused()
    {
        int days = Settings.AutoDeleteDays;
        if (days <= 0) return;
        var cutoff = DateTime.UtcNow.AddDays(-days);
        foreach (var p in Settings.Projects.Where(p => !p.Shared).ToList())
        {
            foreach (var e in Scan(p.Path))
            {
                var last = Settings.LastUsed(p.Id, e.Tag);
                if (last == null) { Settings.SetLastUsed(p.Id, e.Tag, false); continue; }
                if (last < cutoff)
                    foreach (var f in e.Files) TryDelete(System.IO.Path.Combine(p.Path, f));
            }
        }
        Settings.Save();
        ClearCache();
        Reload(true);
    }

    public void ClearAll()
    {
        foreach (var e in Entries) foreach (var f in e.Files) DeleteFile(f);
        Reload(true);
    }

    public string StorageText
    {
        get
        {
            long bytes = 0;
            foreach (var e in Entries)
                foreach (var f in e.Files)
                    try { bytes += new FileInfo(System.IO.Path.Combine(Dir, f)).Length; } catch { }
            if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0} KB";
            return $"{bytes / (1024.0 * 1024.0):0.0} MB";
        }
    }

    // ---- tags ----

    /// "Bharat Kumar!" → "bharatkumar"
    public static string Clean(string raw)
    {
        var sb = new StringBuilder();
        foreach (var ch in (raw ?? "").ToLowerInvariant())
            if (char.IsLetterOrDigit(ch) || ch == '_') sb.Append(ch);
        return sb.ToString();
    }

    public RefEntry Entry(string tag) => Entries.FirstOrDefault(e => e.Tag == tag);

    /// "rbharat" → entry "bharat" (if it exists)
    public RefEntry EntryForToken(string token)
    {
        var t = (token ?? "").ToLowerInvariant();
        var p = Settings.Prefix;
        if (t.Length <= p.Length || !t.StartsWith(p, StringComparison.Ordinal)) return null;
        return Entry(t.Substring(p.Length));
    }

    /// Autocomplete: "rsh" → [sherlock, shiva …]. Needs the prefix + at least 2 letters.
    public List<RefEntry> Suggestions(string token, int limit = 6)
    {
        var t = (token ?? "").ToLowerInvariant();
        var p = Settings.Prefix;
        if (!t.StartsWith(p, StringComparison.Ordinal)) return new();
        var typed = t.Substring(p.Length);
        if (typed.Length < 2) return new();
        var exact = Entries.Where(e => e.Tag == typed);
        var starts = Entries.Where(e => e.Tag != typed && e.Tag.StartsWith(typed, StringComparison.Ordinal));
        var contains = typed.Length >= 3
            ? Entries.Where(e => !e.Tag.StartsWith(typed, StringComparison.Ordinal) && e.Tag.Contains(typed))
            : Enumerable.Empty<RefEntry>();
        return exact.Concat(starts).Concat(contains).Take(limit).ToList();
    }

    /// Every saved tag mentioned in a block of text, in order of first appearance.
    public List<RefEntry> TagsMentioned(string text)
    {
        var seen = new HashSet<string>();
        var outList = new List<RefEntry>();
        var word = new StringBuilder();
        void Flush()
        {
            var e = EntryForToken(word.ToString());
            if (e != null && seen.Add(e.Tag)) outList.Add(e);
            word.Clear();
        }
        foreach (var ch in text ?? "")
        {
            if (char.IsLetterOrDigit(ch) || ch == '_') word.Append(ch); else Flush();
        }
        Flush();
        return outList;
    }

    // ---- editing ----

    public bool Add(IEnumerable<Image> images, string raw)
    {
        var tag = Clean(raw);
        if (tag.Length == 0) return false;
        try { Directory.CreateDirectory(Dir); } catch { }
        bool saved = false;
        foreach (var img in images)
        {
            try
            {
                using var small = Imaging.Downscaled(img, 1536);
                var name = $"{tag}-{Guid.NewGuid().ToString("N").Substring(0, 8)}.jpg";
                Imaging.SaveJpeg(small, System.IO.Path.Combine(Dir, name));
                saved = true;
            }
            catch { }
        }
        if (!saved) return false;
        Settings.SetLastUsed(Project.Id, tag);
        Reload(true);
        return true;
    }

    public void Remove(string tag)
    {
        var e = Entry(tag);
        if (e == null) return;
        foreach (var f in e.Files) DeleteFile(f);
        Reload(true);
    }

    public void RemoveImage(string file)
    {
        DeleteFile(file);
        Reload(true);
    }

    public bool Rename(string tag, string raw)
    {
        var newTag = Clean(raw);
        var e = Entry(tag);
        if (newTag.Length == 0 || newTag == tag || e == null) return false;
        foreach (var f in e.Files)
        {
            var ext = System.IO.Path.GetExtension(f);
            var to = $"{newTag}-{Guid.NewGuid().ToString("N").Substring(0, 8)}{ext}";
            try { File.Move(System.IO.Path.Combine(Dir, f), System.IO.Path.Combine(Dir, to)); } catch { }
            DropCache(f);
        }
        Settings.SetLastUsed(Project.Id, newTag);
        Reload(true);
        return true;
    }

    void DeleteFile(string f)
    {
        DropCache(f);
        TryDelete(System.IO.Path.Combine(Dir, f));
    }

    static void TryDelete(string path) { try { File.Delete(path); } catch { } }

    // ---- images ----

    public Bitmap GetImage(string file)
    {
        if (cache.TryGetValue(file, out var c)) return c;
        var img = Imaging.Load(System.IO.Path.Combine(Dir, file));
        if (img != null) cache[file] = img;
        return img;
    }

    public List<Bitmap> Images(RefEntry e) => e.Files.Select(GetImage).Where(i => i != null).ToList();

    public Bitmap Thumbnail(RefEntry e) => e.Files.Count > 0 ? GetImage(e.Files[0]) : null;

    void DropCache(string f)
    {
        if (cache.TryGetValue(f, out var b)) { cache.Remove(f); b.Dispose(); }
    }

    void ClearCache()
    {
        foreach (var b in cache.Values) b.Dispose();
        cache.Clear();
    }
}
