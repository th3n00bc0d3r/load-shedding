using System.Net.Http;
using System.Text.Json;

namespace LoadShedding.Core;

/// <summary>Asks GitHub for the newest release. Nothing is downloaded or installed by itself.</summary>
public static class Updates
{
    /// <summary>A fixed address, so a reply can never send the user somewhere else.</summary>
    public const string Download = "https://github.com/th3n00bc0d3r/load-shedding/releases/latest/download/LoadSheddingSetup.exe";

    public static bool Testing { get; } = Environment.GetEnvironmentVariable("LOADSHEDDING_UPDATES")?.StartsWith("http://localhost:") == true;
    private static string Source => Testing ? Environment.GetEnvironmentVariable("LOADSHEDDING_UPDATES")! : "https://api.github.com/repos/th3n00bc0d3r/load-shedding/releases/latest";

    public static Version Current { get; } = Short(typeof(Updates).Assembly.GetName().Version!);

    private static Version Short(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    /// <summary>The version of a release such as "v1.4.0", or null when the reply is not one.</summary>
    public static Version? Read(string json)
    {
        try
        {
            using var reply = JsonDocument.Parse(json);
            return reply.RootElement.ValueKind == JsonValueKind.Object && reply.RootElement.TryGetProperty("tag_name", out var tag) && tag.ValueKind == JsonValueKind.String
                && Version.TryParse(tag.GetString()!.TrimStart('v'), out var v) ? Short(v) : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>The newest version, or null when it could not be found out.</summary>
    public static async Task<Version?> NewestAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 1_000_000 };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("LoadShedding/" + Current);
            return Read(await http.GetStringAsync(Source));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return null; }
    }
}
