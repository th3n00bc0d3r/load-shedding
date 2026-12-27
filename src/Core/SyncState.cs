using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LoadShedding.Core;

/// <summary>A place saved on loadshedding.tech. Cuts are [start, length] in minutes, counted from Monday 00:00 in the place's own time zone.</summary>
public sealed class SyncedPlace
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Zone { get; set; } = "";
    /// <summary>official, old, verified, confirmed or open.</summary>
    public string Trust { get; set; } = "open";
    public string? Source { get; set; }
    public DateOnly? Edition { get; set; }
    public int[][]? Cuts { get; set; }
    /// <summary>One timetable per number of hours cut a day, for companies that work that way.</summary>
    public Dictionary<string, int[][]>? Levels { get; set; }

    [JsonIgnore] public bool IsTrusted => Trust is "official" or "verified" or "confirmed";

    public bool IsValid()
    {
        static bool Good(int[][] cuts) => cuts.Length <= 200 && cuts.All(c => c is [>= 0 and < SyncState.Week, > 0 and <= SyncState.Week]);
        return Id.Length is > 0 and < 160 && Name.Length is > 0 and < 200 && TimeZoneInfo.TryFindSystemTimeZoneById(Zone, out _)
            && (Cuts is not null || Levels is not null) && (Cuts is null || Good(Cuts)) && (Levels is null || (Levels.Count <= 12 && Levels.Keys.All(k => int.TryParse(k, out _)) && Levels.Values.All(Good)));
    }
}

/// <summary>What the user decided about a place on this PC.</summary>
public sealed class PlaceChoice
{
    public bool Use { get; set; }
    public string? Level { get; set; }
    /// <summary>The times last seen, when they arrived, and whether the user accepted them.</summary>
    public string? Times { get; set; }
    public DateTime TimesSince { get; set; }
    public bool Accepted { get; set; }
}

/// <summary>
/// Synced times and the rules that protect this PC from them. The server only sends times; everything here is decided locally,
/// so a wrong or malicious timetable can warn, but not power off a PC by itself.
/// </summary>
public sealed class SyncState
{
    public const int Week = 7 * 24 * 60, MaxPowerOffsPerDay = 4;
    /// <summary>New or changed times only warn for this long, unless the user accepts them.</summary>
    public static readonly TimeSpan Settling = TimeSpan.FromHours(12);
    public static readonly TimeSpan Outdated = TimeSpan.FromDays(14);

    public string? Version { get; set; }
    public DateTime? SyncedAt { get; set; }
    public List<SyncedPlace> Places { get; set; } = [];
    public Dictionary<string, PlaceChoice> Choices { get; set; } = [];
    /// <summary>Automatic power-offs caused by synced times in the last day (UTC).</summary>
    public List<DateTime> PowerOffs { get; set; } = [];

    [JsonIgnore] public TimeZoneInfo Here { get; set; } = TimeZoneInfo.Local;

    public PlaceChoice Choice(SyncedPlace p)
    {
        if (!Choices.TryGetValue(p.Id, out var c)) Choices[p.Id] = c = new();
        return c;
    }

    /// <summary>The cuts that apply, or null while the user has not said how many hours a day are cut.</summary>
    public int[][]? CutsOf(SyncedPlace p) => p.Levels is { } levels ? Choice(p).Level is { } l && levels.TryGetValue(l, out var cuts) ? cuts : null : p.Cuts;

    private string Fingerprint(SyncedPlace p) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(p.Zone + JsonSerializer.Serialize(CutsOf(p)))))[..16];

    /// <summary>Takes over what the server sent. Returns what to tell the user.</summary>
    public List<string> Receive(string version, IEnumerable<SyncedPlace> places, DateTime utcNow)
    {
        var fresh = places.Where(p => p.IsValid()).DistinctBy(p => p.Id).Take(50).ToList();
        var news = new List<string>();
        foreach (var gone in Places.Where(p => Choice(p).Use && fresh.All(f => f.Id != p.Id))) news.Add($"{gone.Name} is no longer among your saved places, so its times were removed.");
        foreach (var p in fresh)
        {
            var c = Choice(p);
            string times = Fingerprint(p);
            if (c.Times == times) continue;
            if (c.Use) news.Add($"The cut times for {p.Name} changed.");
            (c.Times, c.TimesSince, c.Accepted) = (times, utcNow, false);
        }
        foreach (var id in Choices.Keys.Where(id => fresh.All(f => f.Id != id)).ToList()) Choices.Remove(id);
        (Places, Version, SyncedAt) = (fresh, version, utcNow);
        return news;
    }

    /// <summary>The user looked at these times and chose them, so they need not settle.</summary>
    public void Choose(SyncedPlace p, bool use, string? level, DateTime utcNow)
    {
        var c = Choice(p);
        (c.Use, c.Level) = (use, level);
        (c.Times, c.TimesSince, c.Accepted) = (Fingerprint(p), utcNow, use);
    }

    public bool IsSettling(SyncedPlace p, DateTime utcNow)
    {
        var c = Choice(p);
        return !c.Accepted && (utcNow - c.TimesSince < Settling || utcNow < c.TimesSince);
    }

    /// <summary>Whether these times may power off this PC, if the user allowed that for synced times at all.</summary>
    public bool MayPowerOff(SyncedPlace p, DateTime utcNow) =>
        p.IsTrusted && !IsSettling(p, utcNow) && PowerOffs.Count(t => t > utcNow.AddDays(-1)) < MaxPowerOffsPerDay;

    public void CountPowerOff(DateTime utcNow)
    {
        PowerOffs.RemoveAll(t => t <= utcNow.AddDays(-1));
        PowerOffs.Add(utcNow);
    }

    /// <summary>Outages of the chosen places from a week ago to a week ahead, in this PC's time.</summary>
    public IEnumerable<Outage> Outages(DateTime now, bool allowPowerOff, SyncedPlace? only = null)
    {
        var utc = ToUtc(now, Here);
        foreach (var p in Places)
        {
            if ((only is not null && only != p) || !Choice(p).Use || CutsOf(p) is not { } cuts) continue;
            var zone = TimeZoneInfo.FindSystemTimeZoneById(p.Zone);
            var there = TimeZoneInfo.ConvertTimeFromUtc(utc, zone);
            var monday = there.Date.AddDays(-(((int)there.DayOfWeek + 6) % 7));
            bool may = allowPowerOff && MayPowerOff(p, utc);
            for (int week = -1; week <= 1; week++)
                foreach (var c in cuts)
                {
                    if (c[1] >= Week) continue; // no power at all: nothing to warn about
                    var start = ToUtc(monday.AddDays(7 * week).AddMinutes(c[0]), zone);
                    yield return new(TimeZoneInfo.ConvertTimeFromUtc(start, Here), TimeZoneInfo.ConvertTimeFromUtc(start.AddMinutes(c[1]), Here), may, p.Name);
                }
        }
    }

    private static DateTime ToUtc(DateTime t, TimeZoneInfo zone)
    {
        t = DateTime.SpecifyKind(t, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(t)) t = t.AddHours(1); // the hour that summer time skips
        return TimeZoneInfo.ConvertTimeToUtc(t, zone);
    }

    // Storage: synced.json, next to settings.json. The last good times stay in use without the internet.
    public static string FilePath => Path.Combine(AppSettings.Folder, "synced.json");
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    public static SyncState Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new();
            var s = JsonSerializer.Deserialize<SyncState>(File.ReadAllText(FilePath), Json) ?? new();
            s.Places.RemoveAll(p => !p.IsValid());
            return s;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { Log.Write("synced.json was unreadable; starting without synced times."); return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(AppSettings.Folder);
        File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(this, Json));
        File.Move(FilePath + ".tmp", FilePath, overwrite: true);
    }
}
