using System.Media;
using System.Windows;
using System.Windows.Threading;
using LoadShedding.Core;
using Forms = System.Windows.Forms;

namespace LoadShedding;

public partial class App : Application
{
    // One instance per settings folder; a custom folder (used for testing) gets its own.
    private static readonly string InstanceName = "LoadShedding.SingleInstance"
        + Environment.GetEnvironmentVariable("LOADSHEDDING_DATA")?.Replace('\\', '/');
    private readonly OutageMonitor _monitor = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private Mutex? _mutex;
    private EventWaitHandle? _showSignal, _quitSignal;
    private Forms.NotifyIcon? _tray;
    private MainWindow? _main;
    private AboutWindow? _about;
    private AlertWindow? _alert;
    private DateTime? _alertFor;
    private bool _busy, _syncing;
    private DateTime _nextSync, _nextUpdateCheck = DateTime.UtcNow.AddSeconds(Updates.Testing ? 2 : 120); // UTC
    private CancellationTokenSource? _signIn;
    private readonly SyncClient _client = new();

    public AppSettings Settings { get; private set; } = new();
    public SyncState Sync { get; private set; } = new();
    public bool SignedIn => _client.SignedIn;
    public bool SigningIn => _signIn is not null;
    /// <summary>How the last sync went, for the main window.</summary>
    public string SyncStatus { get; private set; } = "";
    /// <summary>A newer version than this one, once found.</summary>
    public Version? NewVersion { get; private set; }
    public bool Exiting { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Contains("--quit")) // used by the installer
        {
            if (EventWaitHandle.TryOpenExisting(InstanceName + ".Quit", out var running)) running.Set();
            Shutdown();
            return;
        }
        _mutex = new Mutex(true, InstanceName, out bool isFirst);
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName + ".Show");
        if (!isFirst) { _showSignal.Set(); Shutdown(); return; }
        ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) => Dispatcher.BeginInvoke(ShowMain), null, -1, false);
        _quitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName + ".Quit");
        ThreadPool.RegisterWaitForSingleObject(_quitSignal, (_, _) => Dispatcher.BeginInvoke(Quit), null, -1, true);

        SessionEnding += (_, _) => Exiting = true;
        Settings = AppSettings.Load();
        Clock.Use12 = Settings.TwelveHourClock ?? Clock.WindowsUses12;
        Sync = SyncState.Load();
        Microsoft.Win32.SystemEvents.PowerModeChanged += (_, m) => { if (m.Mode == Microsoft.Win32.PowerModes.Resume) _nextSync = DateTime.UtcNow.AddSeconds(15); };
        using var icon = GetResourceStream(new Uri("pack://application:,,,/app.ico")).Stream;
        _tray = new Forms.NotifyIcon { Icon = new System.Drawing.Icon(icon, Forms.SystemInformation.SmallIconSize), Text = "Load Shedding", Visible = true };
        _tray.MouseUp += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) ShowMain();
            if (e.Button == Forms.MouseButtons.Right) TrayMenu.Open(this, Schedule.Next(Settings, Sync, DateTime.Now));
        };

        _ = TrayVisibility.ShowByClockAsync();

        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        if (!e.Args.Contains("--tray")) ShowMain();
        Tick();
    }

    protected override void OnExit(ExitEventArgs e) { _tray?.Dispose(); base.OnExit(e); }

    public void Quit() { Exiting = true; Shutdown(); }

    /// <summary>Applies a change made from the tray menu.</summary>
    public void Change(Action change)
    {
        try { change(); Settings.Save(); }
        catch (Exception e) { Log.Write(e.ToString()); Toast("Could not save that change", e.Message); }
        _main?.SyncToggles();
        Tick();
    }

    /// <summary>Looks for a newer version. Returns false when GitHub could not be reached.</summary>
    public async Task<bool> CheckForUpdatesAsync()
    {
        _nextUpdateCheck = DateTime.UtcNow.AddHours(3);
        if (await Updates.NewestAsync() is not { } newest) return false;
        _nextUpdateCheck = DateTime.UtcNow.AddHours(23 + Random.Shared.NextDouble() * 2);
        NewVersion = newest > Updates.Current ? newest : null;
        return true;
    }

    private async Task CheckQuietlyAsync()
    {
        try
        {
            if (!await CheckForUpdatesAsync() || NewVersion is not { } v || Settings.AnnouncedVersion == v.ToString()) return;
            Settings.AnnouncedVersion = v.ToString();
            Settings.Save();
            Toast($"Version {v} is ready", "Right-click the Load Shedding icon to download it.");
        }
        catch (Exception e) { Log.Write(e.ToString()); }
    }

    public void DownloadUpdate() => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Updates.Download) { UseShellExecute = true });

    /// <summary>Signs in through the browser. Pressing the button again while waiting cancels.</summary>
    public async Task SignInAsync()
    {
        if (_signIn is not null) { _signIn.Cancel(); return; }
        using var cancel = _signIn = new CancellationTokenSource(TimeSpan.FromMinutes(20));
        SyncStatus = "Finish signing in in your browser, then choose Connect.";
        _main?.RefreshSync();
        try
        {
            await _client.SignInAsync(url => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }), Environment.MachineName, cancel.Token);
            SyncStatus = "Connected.";
            Sync.Version = null;
        }
        catch (OperationCanceledException) { SyncStatus = "Sign-in was cancelled."; }
        catch (Exception e) { Log.Write(e.ToString()); SyncStatus = "Sign-in did not work. Check your internet connection and try again."; }
        _signIn = null;
        if (SignedIn) { await SyncNowAsync(); ShowMain(); }
        _main?.RefreshSync();
    }

    public async Task SignOutAsync()
    {
        await _client.SignOutAsync();
        Sync = new();
        SaveSync();
        SyncStatus = "Signed out. Synced times were removed from this PC.";
        _main?.RefreshSync();
    }

    public async Task SyncNowAsync()
    {
        if (_syncing) return;
        _syncing = true;
        _nextSync = DateTime.UtcNow.AddMinutes(13 + Random.Shared.NextDouble() * 4); // spread out, so PCs do not all ask at once
        try
        {
            var asked = Sync;
            var (result, news) = await _client.SyncAsync(asked);
            if (asked != Sync) return; // signed out meanwhile
            SyncStatus = result switch
            {
                SyncResult.SignedOut => "You were signed out. The last times stay in use; sign in again to keep them up to date.",
                SyncResult.Offline => "Could not reach loadshedding.tech. The last times stay in use.",
                _ => $"Up to date, {Clock.Show(DateTime.Now)}.",
            };
            if (result is SyncResult.Updated or SyncResult.Unchanged) SaveSync();
            if (news.Count > 0) { Log.Write(string.Join(" ", news)); Toast("Synced times changed", string.Join(" ", news) + " New times only warn for 12 hours, unless you accept them in the app."); }
            _main?.RefreshSync();
        }
        catch (Exception e) { Log.Write(e.ToString()); }
        finally { _syncing = false; }
    }

    public void SaveSync()
    {
        try { Sync.Save(); } catch (Exception e) { Log.Write("Could not save synced times: " + e.Message); }
    }

    public void SetSkipped(Outage o, bool skip)
    {
        Change(() => Settings.HandledOutage = skip ? o.Start : null);
        if (skip) Toast("Outage skipped", $"This PC stays on for the {Clock.Show(o.Start)} outage.");
    }

    public void ShowAbout(bool check = false)
    {
        if (_about is null)
        {
            _about = new AboutWindow(this);
            _about.Closed += (_, _) => _about = null;
            _about.Show();
        }
        _about.Activate();
        if (check) _about.Check();
    }

    public void ShowMain()
    {
        _main ??= new MainWindow(this);
        _main.Show();
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = WindowState.Normal;
        _main.Activate();
    }

    public void Toast(string heading, string text)
    {
        var toast = new AlertWindow();
        toast.Message(heading, text, TimeSpan.FromSeconds(6));
        toast.Show();
    }

    private void Tick()
    {
        if (_busy) return;
        var now = DateTime.Now;
        if (SignedIn && DateTime.UtcNow >= _nextSync) _ = SyncNowAsync();
        if (Settings.CheckForUpdates && _alert is null && DateTime.UtcNow >= _nextUpdateCheck) { _nextUpdateCheck = DateTime.MaxValue; _ = CheckQuietlyAsync(); }
        var r = _monitor.Tick(now, Settings, Sync);
        bool handled = r.Next is { } n && Settings.HandledOutage == n.Start;
        _main?.ShowNext(r.Next, now, handled);
        _tray!.Text = r.Next is { } o ? $"Load Shedding: next outage {o.Start:ddd} {Clock.Show(o.Start)}" : "Load Shedding: no outages scheduled";

        // The outage began, was skipped, or the schedule was edited.
        if (_alert is not null && (_alertFor != r.Next?.Start || handled)) CloseAlert();

        if (r.Step == Step.Warn) Warn(r.Next!.Value);
        if (r.Step == Step.Act)
        {
            var due = r.Next!.Value;
            if (due.Place is not null && !Settings.PracticeMode) { Sync.CountPowerOff(DateTime.UtcNow); SaveSync(); }
            _ = PowerOffAsync(due);
            return;
        }
        if (_alert is not null) _alert.Countdown(r.Next!.Value, r.ActAt, Settings, now);
    }

    private void Warn(Outage o)
    {
        CloseAlert();
        Log.Write($"Warning shown for outage at {o.Start:g}{(o.Place is null ? "" : ", synced")}.");
        _alertFor = o.Start;
        _alert = NewAlert();
        _alert.SkipClicked += () => { MarkHandled(o); Log.Write("Skipped by user."); CloseAlert(); };
        _alert.NowClicked += () => _ = PowerOffAsync(o);
        _alert.Show();
        SystemSounds.Exclamation.Play();
    }

    private AlertWindow NewAlert()
    {
        var alert = new AlertWindow();
        // Closing the warning with X only hides it; a closed WPF window can never be shown again.
        alert.Closed += (_, _) => { if (_alert == alert) _alert = null; };
        return alert;
    }

    private void CloseAlert() { _alert?.Close(); _alert = null; _alertFor = null; }

    private void MarkHandled(Outage o)
    {
        Settings.HandledOutage = o.Start;
        try { Settings.Save(); } catch (Exception e) { Log.Write("Could not save settings: " + e.Message); }
    }

    private async Task PowerOffAsync(Outage o)
    {
        if (_busy) return;
        _busy = true;
        MarkHandled(o);
        using var cancel = new CancellationTokenSource();
        var alert = _alert ??= NewAlert();
        alert.Working(cancel);
        alert.Show();
        string? problem = null;
        try { problem = await SaveAndPowerOffAsync(alert, cancel.Token); }
        catch (OperationCanceledException) { Log.Write("Cancelled by user."); }
        catch (Exception e) { Log.Write(e.ToString()); problem = "Something went wrong: " + e.Message; }

        if (problem is not null)
        {
            Log.Write(problem);
            SystemSounds.Hand.Play();
            if (!alert.IsLoaded) { alert = NewAlert(); alert.Show(); }
            alert.Message(Settings.PracticeMode ? "Practice run finished" : "Please check your PC", problem);
            _alert = null; // stays on screen until the user closes it
        }
        else CloseAlert();
        _busy = false;
    }

    /// <summary>Returns a message to show the user, or null when done.</summary>
    private async Task<string?> SaveAndPowerOffAsync(AlertWindow alert, CancellationToken ct)
    {
        var progress = new Progress<string>(alert.Status);
        var saver = new WorkloadSaver(Settings);
        if (Settings.PracticeMode)
        {
            var apps = saver.OpenWindows().Select(w => w.Process).Distinct().ToList();
            return $"Nothing was closed. For real, I would now save your work and {(Settings.Mode == PowerMode.Shutdown ? "shut down" : "hibernate")}. "
                 + $"Open apps: {(apps.Count == 0 ? "none" : string.Join(", ", apps))}.";
        }

        await saver.SaveAsync(progress, ct);
        if (Settings.Mode == PowerMode.Shutdown)
        {
            var stuck = await saver.CloseAsync(progress, ct);
            ct.ThrowIfCancellationRequested();
            if (stuck.Count == 0)
            {
                Log.Write("All apps closed; shutting down.");
                return Power.Shutdown() ? null : "Windows refused to shut down. Please shut down manually.";
            }
            Log.Write("Still open, so hibernating instead: " + string.Join(", ", stuck.Select(w => w.Process).Distinct()));
        }

        ct.ThrowIfCancellationRequested();
        alert.Status("Hibernating. Your open apps will be back when you switch on.");
        await Task.Delay(1500, ct);
        return Power.CanHibernate && Power.Hibernate() ? null
            : "Some apps are still open and this PC could not hibernate. Save your work and shut down manually now.";
    }
}
