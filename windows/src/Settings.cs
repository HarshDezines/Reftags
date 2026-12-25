using System.Text.Json;

namespace RefTags;

/// One project = one folder of face images. A shared project is a folder you linked
/// (e.g. inside Google Drive / Dropbox / OneDrive) so collaborators see the same tags.
public class Project
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public bool Shared { get; set; }
}

public class SettingsData
{
    public bool Enabled { get; set; } = true;
    public bool LabelImages { get; set; } = true;
    public string Prefix { get; set; } = "r";
    public int AutoDeleteDays { get; set; } = 14;
    public List<Project> Projects { get; set; } = new();
    public string ActiveProject { get; set; } = "";
    public Dictionary<string, long> LastUsed { get; set; } = new();
    public bool WelcomeShown { get; set; }
}

/// Settings live in %APPDATA%\RefTags\settings.json.
public static class Settings
{
    public static string BaseDir { get; } =
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RefTags");

    static string FilePath => System.IO.Path.Combine(BaseDir, "settings.json");
    public static SettingsData Data { get; private set; } = new();

    public static void Load()
    {
        Directory.CreateDirectory(BaseDir);
        try
        {
            if (File.Exists(FilePath))
                Data = JsonSerializer.Deserialize<SettingsData>(File.ReadAllText(FilePath)) ?? new SettingsData();
        }
        catch { Data = new SettingsData(); }

        if (Data.Projects.Count == 0)
        {
            var dir = System.IO.Path.Combine(BaseDir, "Projects", "My Characters");
            Directory.CreateDirectory(dir);
            Data.Projects.Add(new Project { Id = "default", Name = "My Characters", Path = dir, Shared = false });
            Data.ActiveProject = "default";
            Save();
        }
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(BaseDir);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Data, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, FilePath, true);
        }
        catch { }
    }

    public static bool Enabled { get => Data.Enabled; set { Data.Enabled = value; Save(); } }
    public static bool LabelImages { get => Data.LabelImages; set { Data.LabelImages = value; Save(); } }
    public static int AutoDeleteDays { get => Data.AutoDeleteDays; set { Data.AutoDeleteDays = value; Save(); } }

    /// The letter(s) in front of every tag. "r" → rbharat, rmeera …
    public static string Prefix => string.IsNullOrWhiteSpace(Data.Prefix) ? "r" : Data.Prefix.ToLowerInvariant();

    // ---- projects ----

    public static List<Project> Projects => Data.Projects;

    public static Project Active =>
        Data.Projects.FirstOrDefault(p => p.Id == Data.ActiveProject) ?? Data.Projects[0];

    public static void SetActive(Project p) { Data.ActiveProject = p.Id; Save(); }

    public static Project CreateProject(string raw)
    {
        var name = (raw ?? "").Trim();
        if (name.Length == 0) return null;
        var safe = string.Join("-", name.Split(System.IO.Path.GetInvalidFileNameChars()));
        var parent = System.IO.Path.Combine(BaseDir, "Projects");
        var dir = System.IO.Path.Combine(parent, safe);
        int n = 2;
        while (Directory.Exists(dir)) dir = System.IO.Path.Combine(parent, $"{safe} {n++}");
        Directory.CreateDirectory(dir);
        var p = new Project { Id = Guid.NewGuid().ToString(), Name = name, Path = dir, Shared = false };
        Data.Projects.Add(p);
        Save();
        return p;
    }

    /// Use an existing folder (e.g. a shared Google Drive folder) as a project.
    public static Project LinkFolder(string folder)
    {
        var existing = Data.Projects.FirstOrDefault(p =>
            string.Equals(p.Path, folder, StringComparison.OrdinalIgnoreCase));
        if (existing != null) return existing;
        var p = new Project { Id = Guid.NewGuid().ToString(), Name = new DirectoryInfo(folder).Name, Path = folder, Shared = true };
        Data.Projects.Add(p);
        Save();
        return p;
    }

    public static void RenameProject(Project p, string raw)
    {
        var name = (raw ?? "").Trim();
        if (name.Length == 0) return;
        p.Name = name;
        Save();
    }

    /// Own projects' images are deleted; shared folders are only unlinked.
    public static void RemoveProject(Project p)
    {
        if (Data.Projects.Count < 2) return;
        bool wasActive = Active.Id == p.Id;
        Data.Projects.RemoveAll(x => x.Id == p.Id);
        if (!p.Shared)
        {
            try { Directory.Delete(p.Path, true); } catch { }
        }
        if (wasActive) Data.ActiveProject = Data.Projects[0].Id;
        Save();
    }

    // ---- last used (kept locally, never written into shared folders) ----

    static string UsedKey(string projectId, string tag) => projectId + "|" + tag;

    public static DateTime? LastUsed(string projectId, string tag) =>
        Data.LastUsed.TryGetValue(UsedKey(projectId, tag), out var t)
            ? DateTimeOffset.FromUnixTimeSeconds(t).UtcDateTime : null;

    public static void SetLastUsed(string projectId, string tag, bool save = true)
    {
        Data.LastUsed[UsedKey(projectId, tag)] = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (save) Save();
    }
}

public static class Hotkeys
{
    /// Accept the popup and paste the reference images. Only grabbed while the popup is showing.
    public const string AcceptLabel = "Ctrl+Alt+V";
    public const int AcceptKey = 0x56; // V
    /// Save the copied image (or a screen area) under a new tag.
    public const string QuickAddLabel = "Ctrl+Alt+R";
    public const int QuickAddKey = 0x52; // R
}
