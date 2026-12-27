namespace LoadShedding.Core;

public readonly record struct Outage(DateTime Start, DateTime End);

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
        return $"{Start:HH\\:mm} – {Start.AddMinutes(DurationMinutes):HH\\:mm}   {when}";
    }
}

public static class Schedule
{
    public static Outage? Next(IEnumerable<OutageSlot> slots, DateTime now) =>
        slots.Select(s => s.NextAfter(now)).Where(o => o is not null).OrderBy(o => o!.Value.Start).FirstOrDefault();
}
