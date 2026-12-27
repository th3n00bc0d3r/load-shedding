using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LoadShedding.Core;

public enum PowerMode { Shutdown, Hibernate }

public sealed class AppSettings
{
    public List<OutageSlot> Slots { get; set; } = [];
    public int NotifyMinutes { get; set; } = 15;
    public int ShutdownMinutes { get; set; } = 10;
    public bool AutoPowerOff { get; set; } = true;
    /// <summary>Whether times synced from loadshedding.tech may power off this PC. Otherwise they only warn.</summary>
    public bool SyncedPowerOff { get; set; }
    public PowerMode Mode { get; set; } = PowerMode.Shutdown;
    /// <summary>Practice mode: go through the motions, but touch no app and never power off.</summary>
    public bool PracticeMode { get; set; }
    /// <summary>Show times as 2:00 PM (true) or 14:00 (false). Null: as Windows does.</summary>
    public bool? TwelveHourClock { get; set; }
    /// <summary>Ask GitHub once a day whether there is a newer version.</summary>
    public bool CheckForUpdates { get; set; } = true;
    /// <summary>The version the user was already told about.</summary>
    public string? AnnouncedVersion { get; set; }
    /// <summary>How long apps get to close before falling back to hibernation.</summary>
    public int CloseTimeoutSeconds { get; set; } = 90;
    /// <summary>Start time of the outage already skipped or acted on.</summary>
    public DateTime? HandledOutage { get; set; }

    /// <summary>Process name -> save shortcut (SendKeys syntax: ^ = Ctrl, + = Shift).</summary>
    public Dictionary<string, string> SaveShortcuts { get; set; } = new()
    {
        ["WINWORD"] = "^s", ["EXCEL"] = "^s", ["POWERPNT"] = "^s", ["Notepad"] = "^s", ["notepad++"] = "^s",
        ["Photoshop"] = "^s", ["Illustrator"] = "^s", ["Adobe Premiere Pro"] = "^s", ["AfterFX"] = "^s",
        ["blender"] = "^s", ["UnrealEditor"] = "^+s", ["Unity"] = "^s", ["devenv"] = "^+s", ["Code"] = "^s",
    };

    /// <summary>Processes whose windows never hold up a shutdown.</summary>
    public List<string> IgnoredProcesses { get; set; } =
        ["explorer", "TextInputHost", "ShellExperienceHost", "StartMenuExperienceHost", "SearchHost", "LockApp"];

    public static string Folder { get; } = Environment.GetEnvironmentVariable("LOADSHEDDING_DATA")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LoadShedding");
    public static string FilePath => Path.Combine(Folder, "settings.json");

    private static readonly JsonSerializerOptions Json =
        new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public static AppSettings Load()
    {
        if (!File.Exists(FilePath)) return new();
        try { return Parse(File.ReadAllText(FilePath)); }
        catch (JsonException)
        {
            // Keep the unreadable file so the schedule can be recovered by hand.
            File.Copy(FilePath, FilePath + ".bad", overwrite: true);
            Log.Write("settings.json was unreadable; copied to settings.json.bad and started fresh.");
            return new();
        }
    }

    public static AppSettings Parse(string json) => JsonSerializer.Deserialize<AppSettings>(json, Json) ?? new();
    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        // Replace in one step, so a power cut cannot leave a half-written file.
        File.WriteAllText(FilePath + ".tmp", ToJson());
        File.Move(FilePath + ".tmp", FilePath, overwrite: true);
    }
}

public static class Log
{
    public static string FilePath => Path.Combine(AppSettings.Folder, "log.txt");
    public static void Write(string message)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.Folder);
            File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {message}{Environment.NewLine}");
        }
        catch (IOException) { /* logging must never stop a shutdown */ }
    }
}
