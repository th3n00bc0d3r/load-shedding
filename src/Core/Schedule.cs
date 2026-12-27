namespace LoadShedding.Core;

/// <param name="MayPowerOff">False for synced times that only warn.</param>
/// <param name="Place">The place a synced outage belongs to, or null for the user's own times.</param>
public readonly record struct Outage(DateTime Start, DateTime End, bool MayPowerOff = true, string? Place = null)
{
    public bool Overlaps(Outage o) => Start < o.End && o.Start < End;
}

/// <summary>A planned outage: either weekly on the given days, or once on a date.</summary>
public sealed class OutageSlot
{
    public List<DayOfWeek> Days { get; set; } = [];
    public DateOnly? Date { get; set; }
    public TimeOnly Start { get; set; }
    public int DurationMinutes { get; set; } = 60;

    public Outage? NextAfter(DateTime now)
    {
        if (Date is { } d)
        {
            var once = d.ToDateTime(Start);
            return once > now ? Make(once) : null;
        }
        for (int i = 0; i <= 7; i++)
        {
            var start = DateOnly.FromDateTime(now).AddDays(i).ToDateTime(Start);
            if (start > now && Days.Contains(start.DayOfWeek)) return Make(start);
        }
        return null;
    }

    private Outage Make(DateTime start) => new(start, start.AddMinutes(DurationMinutes));

    public override string ToString()
    {
        string when = Date is { } d ? d.ToString("ddd d MMM yyyy")
            : Days.Count == 7 ? "Every day"
            : string.Join(", ", Days.OrderBy(x => ((int)x + 6) % 7).Select(x => x.ToString()[..3]));
        return $"{Clock.Show(Start)} – {Clock.Show(Start.AddMinutes(DurationMinutes))}   {when}";
    }
}

public static class Schedule
{
    public static Outage? Next(IEnumerable<OutageSlot> slots, DateTime now) =>
        slots.Select(s => s.NextAfter(now)).Where(o => o is not null).OrderBy(o => o!.Value.Start).FirstOrDefault();

    /// <summary>The next outage from the user's own times and the synced ones. Where they overlap, the user's own win.</summary>
    public static Outage? Next(AppSettings s, SyncState? sync, DateTime now)
    {
        var own = Next(s.Slots, now);
        if (sync is null) return own;
        var mine = s.Slots.SelectMany(slot => Around(slot, now)).ToList();
        Outage? synced = sync.Outages(now, s.SyncedPowerOff).Where(o => o.Start > now && !mine.Any(o.Overlaps))
            .OrderBy(o => o.Start).ThenByDescending(o => o.MayPowerOff).Select(o => (Outage?)o).FirstOrDefault();
        return own is { } a && (synced is not { } b || a.Start <= b.Start) ? own : synced;
    }

    private static IEnumerable<Outage> Around(OutageSlot slot, DateTime now)
    {
        for (var o = slot.NextAfter(now.AddDays(-1)); o is { } x && x.Start < now.AddDays(8); o = slot.NextAfter(x.Start)) yield return x;
    }
}
