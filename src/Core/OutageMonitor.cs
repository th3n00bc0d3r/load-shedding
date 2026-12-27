namespace LoadShedding.Core;

public enum Step { Wait, Warn, Act }

public readonly record struct TickResult(Step Step, Outage? Next, DateTime? ActAt);

/// <summary>Decides, once per second, whether it is time to warn or to power off. No side effects.</summary>
public sealed class OutageMonitor
{
    /// <summary>The user always gets at least this long to press Skip, even if the PC was just switched on.</summary>
    public static readonly TimeSpan MinimumWarning = TimeSpan.FromSeconds(60);

    private DateTime? _current, _warnedAt, _lastTick;

    public TickResult Tick(DateTime now, AppSettings s)
    {
        // A gap means the PC slept or the clock changed: warn again before acting.
        if (_lastTick is { } last && (now - last > TimeSpan.FromSeconds(60) || now < last)) _warnedAt = null;
        _lastTick = now;

        var next = Schedule.Next(s.Slots, now);
        if (next?.Start != _current) { _current = next?.Start; _warnedAt = null; }

        if (next is not { } o) return new(Step.Wait, null, null);
        if (s.HandledOutage == o.Start) _warnedAt = null; // if the skip is undone, warn again before acting
        if (s.HandledOutage == o.Start || now < o.Start.AddMinutes(-s.NotifyMinutes))
            return new(Step.Wait, next, null);

        bool first = _warnedAt is null;
        _warnedAt ??= now;
        DateTime planned = o.Start.AddMinutes(-s.ShutdownMinutes), earliest = _warnedAt.Value + MinimumWarning;
        DateTime? actAt = s.AutoPowerOff ? (planned > earliest ? planned : earliest) : null;

        if (first) return new(Step.Warn, next, actAt);
        return new(now >= actAt ? Step.Act : Step.Wait, next, actAt);
    }
}
