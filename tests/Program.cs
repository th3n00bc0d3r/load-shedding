// Run with: dotnet run --project tests
// Only ever touches windows it opens itself. Never calls Power.*
using System.Diagnostics;
using LoadShedding.Core;

// "sync": signs in to the server in LOADSHEDDING_SERVER and prints what arrives. Prints the address instead of opening a browser.
if (args is ["sync"])
{
    var (client, state) = (new SyncClient(), SyncState.Load());
    if (!client.SignedIn) await client.SignInAsync(url => { Console.WriteLine(url); Console.Out.Flush(); }, "Test PC", new CancellationTokenSource(60_000).Token);
    var (result, _) = await client.SyncAsync(state);
    Console.WriteLine($"{result} {string.Join(" | ", state.Places.Select(p => $"{p.Name} [{p.Trust}] {p.Zone} cuts:{p.Cuts?.Length.ToString() ?? "-"} levels:{p.Levels?.Count.ToString() ?? "-"}"))}");
    state.Save();
    return 0;
}
Environment.SetEnvironmentVariable("LOADSHEDDING_DATA", Path.Combine(Path.GetTempPath(), "loadshedding-test-log"));
if (args is ["window", var kind, var file]) { DummyWindow(kind, file); return 0; }
if (args is ["list"]) { foreach (var g in new WorkloadSaver(new()).OpenWindows().GroupBy(w => w.Process)) Console.WriteLine($"{g.Key} x{g.Count()}"); return 0; }

int failed = 0;
void Check(string name, bool ok) { Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name}"); if (!ok) failed++; }

var day = new DateTime(2027, 1, 4); // a Monday
DateTime At(int h, int m, int s = 0) => day.AddHours(h).AddMinutes(m).AddSeconds(s);
AppSettings Cfg() => new() { Slots = [new() { Start = new(14, 0), Days = [DayOfWeek.Monday] }] };

Check("next is today", Schedule.Next(Cfg().Slots, At(9, 0))?.Start == At(14, 0));
Check("next rolls a week", Schedule.Next(Cfg().Slots, At(14, 0))?.Start == At(14, 0).AddDays(7));
Check("past one-off ignored", Schedule.Next([new() { Date = new(2027, 1, 3), Start = new(14, 0) }], At(9, 0)) is null);
Check("overnight end", new OutageSlot { Start = new(23, 30), DurationMinutes = 60, Days = [DayOfWeek.Monday] }.NextAfter(At(9, 0))?.End == At(24, 30));

List<(Step, DateTime)> Run(AppSettings s, DateTime from, DateTime to)
{
    var m = new OutageMonitor(); var log = new List<(Step, DateTime)>();
    for (var t = from; t < to; t = t.AddSeconds(1))
    {
        var r = m.Tick(t, s);
        if (r.Step == Step.Act) s.HandledOutage = r.Next!.Value.Start;
        if (r.Step != Step.Wait) log.Add((r.Step, t));
    }
    return log;
}
Check("warn at -15, act at -10, once each", Run(Cfg(), At(13, 0), At(15, 0)).SequenceEqual([(Step.Warn, At(13, 45)), (Step.Act, At(13, 50))]));
Check("started late: 60s grace", Run(Cfg(), At(13, 55), At(15, 0)).SequenceEqual([(Step.Warn, At(13, 55)), (Step.Act, At(13, 56))]));
Check("on during outage: no action", Run(Cfg(), At(14, 5), At(15, 0)).Count == 0);
var skipped = Cfg(); skipped.HandledOutage = At(14, 0);
Check("skipped: no action", Run(skipped, At(13, 0), At(15, 0)).Count == 0);
var manual = Cfg(); manual.AutoPowerOff = false;
Check("auto off: warn only", Run(manual, At(13, 0), At(15, 0)).SequenceEqual([(Step.Warn, At(13, 45))]));
var sleeper = new OutageMonitor(); sleeper.Tick(At(13, 45), Cfg());
Check("woke from sleep: warns again first", sleeper.Tick(At(13, 55), Cfg()).Step == Step.Warn);
var undo = new OutageMonitor(); var u = Cfg();
undo.Tick(At(13, 49, 30), u); u.HandledOutage = At(14, 0); undo.Tick(At(13, 50, 10), u); u.HandledOutage = null;
Check("undoing a skip warns again first", undo.Tick(At(13, 50, 40), u) is { Step: Step.Warn } w && w.ActAt == At(13, 51, 40));

// Synced times. The place is in Karachi (UTC+5), the PC in Dubai (UTC+4), so 14:00 there is 13:00 here.
SyncedPlace Area(string trust = "confirmed", params int[][] cuts) => new() { Id = "area/1", Name = "Saddar", Zone = "Asia/Karachi", Trust = trust, Cuts = cuts.Length > 0 ? cuts : [[14 * 60, 60]] };
SyncState State(SyncedPlace p, bool accepted = true)
{
    var st = new SyncState { Here = TimeZoneInfo.FindSystemTimeZoneById("Asia/Dubai") };
    st.Receive("v1", [p], Utc(day.AddDays(-3)));
    st.Choice(p).Use = true; st.Choice(p).Accepted = accepted;
    return st;
}
DateTime Utc(DateTime t) => DateTime.SpecifyKind(t, DateTimeKind.Utc);
AppSettings Synced(bool powerOff = true) => new() { SyncedPowerOff = powerOff };
Outage? NextOf(AppSettings s, SyncState st, DateTime now) => Schedule.Next(s, st, now);

Check("synced: shown in this PC's time", NextOf(Synced(), State(Area()), At(9, 0)) is { Place: "Saddar", MayPowerOff: true } z && z.Start == At(13, 0) && z.End == At(14, 0));
Check("synced: only warns by default", NextOf(Synced(false), State(Area()), At(9, 0)) is { MayPowerOff: false });
foreach (var t in new[] { "open", "old", "nonsense" }) Check($"synced: '{t}' never powers off", NextOf(Synced(), State(Area(t)), At(9, 0)) is { MayPowerOff: false });
foreach (var t in new[] { "official", "verified" }) Check($"synced: '{t}' may power off", NextOf(Synced(), State(Area(t)), At(9, 0)) is { MayPowerOff: true });
var unused = State(Area()); unused.Choice(unused.Places[0]).Use = false;
Check("synced: a place not chosen does nothing", NextOf(Synced(), unused, At(9, 0)) is null);

var moved = State(Area());
var news = moved.Receive("v2", [Area("confirmed", [15 * 60, 60])], Utc(At(4, 0)));
Check("changed times: user is told", news.Count == 1);
Check("changed times: only warn at first", NextOf(Synced(), moved, At(9, 0)) is { MayPowerOff: false } mv && mv.Start == At(14, 0));
Check("changed times: allowed after 12 hours", moved.MayPowerOff(moved.Places[0], Utc(At(16, 0))) && !moved.MayPowerOff(moved.Places[0], Utc(At(15, 59))));
Check("changed times: clock set back does not help", !moved.MayPowerOff(moved.Places[0], Utc(At(3, 0))));
moved.Choose(moved.Places[0], true, null, Utc(At(4, 0)));
Check("changed times: allowed once accepted", NextOf(Synced(), moved, At(9, 0)) is { MayPowerOff: true });
Check("same times again: still accepted, no news", moved.Receive("v3", [Area("verified", [15 * 60, 60])], Utc(At(5, 0))).Count == 0 && moved.MayPowerOff(moved.Places[0], Utc(At(5, 0))));
Check("removed place: user is told, times gone", moved.Receive("v4", [], Utc(At(6, 0))).Count == 1 && NextOf(Synced(), moved, At(9, 0)) is null);

var capped = State(Area()); for (int i = 0; i < SyncState.MaxPowerOffsPerDay; i++) capped.CountPowerOff(Utc(At(1 + i, 0)));
Check("daily cap: then only warns", NextOf(Synced(), capped, At(9, 0)) is { MayPowerOff: false });
Check("daily cap: ends after a day", capped.MayPowerOff(capped.Places[0], Utc(At(1, 1).AddDays(1))));

var both = Synced(); both.Slots = [new() { Start = new(13, 30), DurationMinutes = 60, Days = [DayOfWeek.Monday] }];
Check("own times win where they overlap", NextOf(both, State(Area()), At(9, 0)) is { Place: null } ow && ow.Start == At(13, 30));
Check("synced times elsewhere still count", NextOf(both, State(Area("confirmed", [10 * 60 + 60, 30])), At(9, 0)) is { Place: "Saddar" });

var level = new SyncedPlace { Id = "feeder/x", Name = "Banni", Zone = "Asia/Karachi", Trust = "official", Levels = new() { ["2"] = [[14 * 60, 60]], ["6"] = [[12 * 60, 60]] } };
var lev = State(level);
Check("unknown level: no times are guessed", NextOf(Synced(), lev, At(9, 0)) is null);
lev.Choose(level, true, "6", Utc(At(1, 0)));
Check("chosen level is used", NextOf(Synced(), lev, At(9, 0))?.Start == At(11, 0));

Check("over Sunday midnight", NextOf(Synced(), State(Area("confirmed", [7 * 1440 - 60, 120])), At(9, 0)) is { } sun && sun.Start == day.AddDays(6).AddHours(22) && sun.End == day.AddDays(7));
var ny = Area(); ny.Zone = "America/New_York";
Check("summer time follows the place", NextOf(Synced(), State(ny), new(2027, 3, 13, 0, 0, 0))?.Start == new DateTime(2027, 3, 15, 22, 0, 0) && NextOf(Synced(), State(ny), new(2027, 3, 2, 0, 0, 0))?.Start == new DateTime(2027, 3, 8, 23, 0, 0));
Check("bad data is dropped", new[] { Area("confirmed", [-1, 60]), Area("confirmed", [0, 0]), Area("confirmed", [20000, 5]), Area("confirmed", [5]), new SyncedPlace { Id = "a", Name = "b", Zone = "Mars/Base", Cuts = [] }, new SyncedPlace { Id = "a", Name = "b", Zone = "UTC" } }.All(p => !p.IsValid()));
Check("no power at all: nothing to warn about", NextOf(Synced(), State(Area("confirmed", [0, SyncState.Week])), At(9, 0)) is null);

var watch = new OutageMonitor(); var ws = Synced(false); var wsync = State(Area());
watch.Tick(At(12, 45), ws, wsync);
Check("warn-only times never act", Enumerable.Range(1, 14 * 60).All(i => watch.Tick(At(12, 45).AddSeconds(i), ws, wsync).Step == Step.Wait));
ws.SyncedPowerOff = true;
Check("allowing power-off late warns again first", watch.Tick(At(12, 59, 1), ws, wsync) is { Step: Step.Warn } late && late.ActAt == At(13, 0, 1));

string? Read(string s, bool twelve) { Clock.Use12 = twelve; return Clock.TryRead(s, out var t) ? t.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) : null; }
string Shown(int h, int m, bool twelve) { Clock.Use12 = twelve; return Clock.Show(new TimeOnly(h, m)); }
Check("clock: shows both ways", (Shown(14, 5, false), Shown(14, 5, true), Shown(0, 0, true), Shown(12, 30, true)) == ("14:05", "2:05 PM", "12:00 AM", "12:30 PM"));
foreach (var twelve in new[] { false, true })
    Check($"clock: reads clear times ({(twelve ? 12 : 24)}-hour)", (Read("14:00", twelve), Read("2:00 PM", twelve), Read(" 2pm ", twelve), Read("12 a.m.", twelve), Read("12:15pm", twelve), Read("0:30", twelve)) == ("14:00", "14:00", "14:00", "00:00", "12:15", "00:30"));
Check("clock: 2:00 alone is 2 in the morning on the 24-hour clock", Read("2:00", false) == "02:00");
Check("clock: 2:00 alone is refused on the 12-hour clock", Read("2:00", true) is null && Read("12:30", true) is null);
Check("clock: nonsense is refused", new[] { "", "25:00", "14:60", "14 PM", "0 AM", "13:00 PM", "2", "abc", "2:0" }.All(x => Read(x, false) is null && Read(x, true) is null));
Check("clock: every minute reads back", new[] { false, true }.All(c => Enumerable.Range(0, 1440).All(i => Read(Shown(i / 60, i % 60, c), c) == Shown(i / 60, i % 60, false))));

Check("update: reads a release", Updates.Read("""{"tag_name":"v1.10.0"}""") == new Version(1, 10, 0) && Updates.Read("""{"tag_name":"v1.10.0"}""") > new Version(1, 9, 9));
Check("update: this version is not newer than itself", Updates.Read($"{{\"tag_name\":\"v{Updates.Current}\"}}") == Updates.Current);
Check("update: anything else is ignored", new[] { "", "[]", "{}", "<html>", """{"tag_name":5}""", """{"tag_name":"nightly"}""" }.All(j => Updates.Read(j) is null));

Check("settings round-trip", AppSettings.Parse(Cfg().ToJson()).ToJson() == Cfg().ToJson());

var dir = Directory.CreateTempSubdirectory("loadshedding-test").FullName;
Process Open(string kind) => Process.Start(Environment.ProcessPath!, ["window", kind, Path.Combine(dir, kind)]);
var mine = new[] { Open("saves"), Open("closes"), Open("unsaved") };
try
{
    var ids = mine.Select(p => p.Id).ToHashSet();
    var cfg = new AppSettings { CloseTimeoutSeconds = 4, SaveShortcuts = new() { [Process.GetCurrentProcess().ProcessName] = "^s" } };
    var saver = new WorkloadSaver(cfg, w => ids.Contains(w.Pid));
    for (int i = 0; i < 50 && saver.OpenWindows().Count < 3; i++) await Task.Delay(200);
    Check("finds the 3 windows", saver.OpenWindows().Count == 3);
    await saver.SaveAsync(null, default);
    Check("Ctrl+S reached the app", File.Exists(Path.Combine(dir, "saves")));
    var stuck = await saver.CloseAsync(null, default);
    Check("only the unsaved app stays open", stuck.Count == 1 && stuck[0].Pid == mine[2].Id);
    Check("unsaved app was not killed", !mine[2].HasExited);
}
finally { foreach (var p in mine) if (!p.HasExited) p.Kill(); Directory.Delete(dir, true); }

Console.WriteLine(failed == 0 ? "All passed." : $"{failed} FAILED");
return failed;

static void DummyWindow(string kind, string file)
{
    var t = new Thread(() =>
    {
        var f = new Form { Text = "LoadShedding test " + kind, KeyPreview = true, Width = 300, Height = 120 };
        f.KeyDown += (_, e) => { if (e.Control && e.KeyCode == Keys.S) File.WriteAllText(file, "saved"); };
        f.FormClosing += (_, e) => e.Cancel = kind == "unsaved";
        Application.Run(f);
    });
    t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
}
