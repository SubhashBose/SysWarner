namespace SysWarner.Tray;

/// <summary>
/// Tracks one value against its limit. The tray app combines all rules into a single warning
/// (see TrayApp.Tick); this class only says whether the value is high, and for how long.
/// <para>
/// A problem starts when the value reaches the limit and ends only when it drops below
/// (limit - hysteresis). So a value hovering around the limit is one problem, not many, and the
/// popup doesn't flicker closed and open. While the value is unknown (sensor dropout) nothing
/// changes: missing data doesn't count as "back to normal".
/// </para>
/// </summary>
internal sealed class AlertRule(bool isCritical = false)
{
    private DateTime? _highSince;

    /// <summary>This rule tracks a critical limit (otherwise a warning limit).</summary>
    public bool IsCritical { get; } = isCritical;

    /// <summary>Reached the limit and hasn't yet dropped below (limit - hysteresis).</summary>
    public bool IsHigh { get; private set; }

    /// <summary>High for at least the sustain time: belongs in the warning until the problem ends.</summary>
    public bool IsSustained { get; private set; }

    /// <summary>The latest known value is at/above the limit itself.</summary>
    public bool IsOverLimit { get; private set; }

    /// <summary>A value was available on the latest update.</summary>
    public bool HasValue { get; private set; }

    public void Update(bool enabled, double? value, double limit, double hysteresis, TimeSpan sustain, DateTime now)
    {
        if (!enabled)
        {
            Reset();
            HasValue = false;
            return;
        }

        HasValue = value is not null;
        if (value is null)
            return; // unknown: keep the current state

        IsOverLimit = value >= limit;
        if (IsOverLimit)
        {
            IsHigh = true;
            _highSince ??= now;
            // Must actually be over the limit when it first qualifies, not just inside the margin.
            if (now - _highSince.Value >= sustain)
                IsSustained = true;
        }
        else if (value < limit - hysteresis)
        {
            Reset();
        }
    }

    private void Reset()
    {
        IsHigh = false;
        IsSustained = false;
        IsOverLimit = false;
        _highSince = null;
    }
}
