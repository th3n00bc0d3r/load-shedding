using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LoadShedding.Core;

public enum SyncResult { Updated, Unchanged, SignedOut, Offline }

/// <summary>Talks to loadshedding.tech. Sends only the sign-in token and, once, the name of this PC.</summary>
public sealed class SyncClient
{
    private sealed record TokenReply(string Token);
    private sealed record SyncReply(string Version, List<SyncedPlace> Places);

    public static string Server { get; } = Environment.GetEnvironmentVariable("LOADSHEDDING_SERVER") is { } test && test.StartsWith("http://localhost:") ? test : "https://loadshedding.tech";
    private static string TokenPath => Path.Combine(AppSettings.Folder, "account.dat");

    private readonly HttpClient _http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        BaseAddress = new(Server), Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 2_000_000,
        DefaultRequestHeaders = { UserAgent = { new ProductInfoHeaderValue("LoadShedding", typeof(SyncClient).Assembly.GetName().Version?.ToString(3)) } },
    };
    private string? _token = ReadToken();

    public bool SignedIn => _token is not null;

    /// <summary>Opens the normal browser, where the user signs in and agrees. The site then sends a one-time code to this PC only.</summary>
    public async Task SignInAsync(Action<string> openBrowser, string pcName, CancellationToken ct)
    {
        string verifier = Base64Url(RandomNumberGenerator.GetBytes(32)), state = Base64Url(RandomNumberGenerator.GetBytes(24));
        string challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        openBrowser($"{Server}/app/connect?port={port}&challenge={challenge}&state={state}&name={Uri.EscapeDataString(pcName)}");

        string? code = null;
        while (code is null)
        {
            using var client = await listener.AcceptTcpClientAsync(ct);
            try { code = await AnswerAsync(client, state, ct); }
            catch (Exception e) when (e is IOException or SocketException || (e is OperationCanceledException && !ct.IsCancellationRequested)) { /* a stray or slow connection: keep waiting */ }
        }
        using var reply = await _http.PostAsync("/api/v1/app/token", new FormUrlEncodedContent(new Dictionary<string, string> { ["code"] = code, ["verifier"] = verifier }), ct);
        reply.EnsureSuccessStatusCode();
        _token = (await reply.Content.ReadFromJsonAsync<TokenReply>(SyncState.Json, ct))!.Token;
        Directory.CreateDirectory(AppSettings.Folder);
        await File.WriteAllBytesAsync(TokenPath, ProtectedData.Protect(Encoding.ASCII.GetBytes(_token), null, DataProtectionScope.CurrentUser), ct);
    }

    /// <summary>Reads one browser request. Returns the code if it carries our own state, otherwise null.</summary>
    private static async Task<string?> AnswerAsync(TcpClient client, string state, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(5)); // browsers may open a spare connection and send nothing
        var stream = client.GetStream();
        var buffer = new byte[8192];
        int length = 0;
        while (length < buffer.Length && !Encoding.ASCII.GetString(buffer, 0, length).Contains("\r\n\r\n"))
        {
            int n = await stream.ReadAsync(buffer.AsMemory(length), limit.Token);
            if (n == 0) break;
            length += n;
        }
        var m = Regex.Match(Encoding.ASCII.GetString(buffer, 0, length), @"^GET /\?code=([0-9a-f]{64})&state=([A-Za-z0-9_-]+) HTTP/1\.");
        bool ok = m.Success && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(m.Groups[2].Value), Encoding.ASCII.GetBytes(state));
        string page = "<!DOCTYPE html><meta charset=utf-8><title>Load Shedding</title><body style=\"background:#070b16;color:#fff;font:18px system-ui;display:grid;place-items:center;height:90vh\">"
            + (ok ? "<div><h1>Connected</h1><p>You can close this tab and go back to Load Shedding.</p></div>" : "<p>Nothing here.</p>");
        byte[] body = Encoding.UTF8.GetBytes(page);
        string head = $"HTTP/1.1 {(ok ? "200 OK" : "404 Not Found")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head), limit.Token);
        await stream.WriteAsync(body, limit.Token);
        return ok ? m.Groups[1].Value : null;
    }

    /// <summary>Fetches the times if they changed. "news" is what to tell the user.</summary>
    public async Task<(SyncResult Result, List<string> News)> SyncAsync(SyncState state)
    {
        if (_token is null) return (SyncResult.SignedOut, []);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/app/sync?have=" + Uri.EscapeDataString(state.Version ?? ""));
            request.Headers.Authorization = new("Bearer", _token);
            using var reply = await _http.SendAsync(request);
            if (reply.StatusCode == HttpStatusCode.Unauthorized) { Forget(); return (SyncResult.SignedOut, []); }
            if (reply.StatusCode == HttpStatusCode.NoContent) { state.SyncedAt = DateTime.UtcNow; return (SyncResult.Unchanged, []); }
            if (reply.StatusCode != HttpStatusCode.OK) return (SyncResult.Offline, []);
            var body = await reply.Content.ReadFromJsonAsync<SyncReply>(SyncState.Json);
            if (body?.Places is null || body.Version is null) return (SyncResult.Offline, []);
            return (SyncResult.Updated, state.Receive(body.Version, body.Places, DateTime.UtcNow));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { return (SyncResult.Offline, []); }
    }

    public async Task SignOutAsync()
    {
        string? token = _token;
        Forget();
        if (token is null) return;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/app/signout") { Headers = { Authorization = new("Bearer", token) } };
            using var _ = await _http.SendAsync(request);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { /* it can still be removed on the website */ }
    }

    private void Forget() { _token = null; File.Delete(TokenPath); }

    private static string? ReadToken()
    {
        try { return File.Exists(TokenPath) ? Encoding.ASCII.GetString(ProtectedData.Unprotect(File.ReadAllBytes(TokenPath), null, DataProtectionScope.CurrentUser)) : null; }
        catch (Exception e) when (e is CryptographicException or IOException) { return null; } // copied from another PC or user
    }

    private static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
