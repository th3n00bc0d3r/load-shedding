// Run with: dotnet run --project tests
// Only ever touches windows it opens itself. Never calls Power.*
using System.Diagnostics;
using LoadShedding.Core;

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
