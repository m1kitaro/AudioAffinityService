namespace AudioAffinityService;

/// <summary>Root config bound from the "Affinity" section of appsettings.json.</summary>
public sealed class AffinityOptions
{
    /// <summary>How often (seconds) to re-check and re-apply rules. Self-heals if something resets affinity/priority.</summary>
    public int ReconcileIntervalSeconds { get; set; } = 3;

    /// <summary>If true, also subscribe to process-creation events for instant reaction (e.g. audiodg restart).</summary>
    public bool UseProcessWatcher { get; set; } = true;

    /// <summary>One rule per target process.</summary>
    public List<TargetRule> Targets { get; set; } = new();
}

public sealed class TargetRule
{
    /// <summary>Process name WITHOUT the ".exe" suffix (e.g. "audiodg").</summary>
    public string ProcessName { get; set; } = "";

    /// <summary>CPU core indices to pin to (logical processors). e.g. [0] or [2,3].</summary>
    public List<int> Cores { get; set; } = new();

    /// <summary>Idle | BelowNormal | Normal | AboveNormal | High | RealTime.</summary>
    public string Priority { get; set; } = "High";
}
