using System.Diagnostics;
using System.Management;
using Microsoft.Extensions.Options;

namespace AudioAffinityService;

public sealed class Worker : BackgroundService
{
    private readonly ILogger<Worker> _log;
    private readonly AffinityOptions _opt;
    private ManagementEventWatcher? _watcher;

    public Worker(ILogger<Worker> log, IOptions<AffinityOptions> opt)
    {
        _log = log;
        _opt = opt.Value;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _log.LogInformation(
            "AudioAffinityService starting with {Count} rule(s); reconcile every {Sec}s; watcher={Watcher}.",
            _opt.Targets.Count, _opt.ReconcileIntervalSeconds, _opt.UseProcessWatcher);

        foreach (var t in _opt.Targets)
            _log.LogInformation("Rule: {Name} -> cores [{Cores}] @ {Priority}",
                t.ProcessName, string.Join(",", t.Cores), t.Priority);

        if (_opt.UseProcessWatcher && _opt.Targets.Count > 0)
            StartWatcher();

        var interval = TimeSpan.FromSeconds(Math.Max(1, _opt.ReconcileIntervalSeconds));
        while (!stoppingToken.IsCancellationRequested)
        {
            ReconcileAll();
            try { await Task.Delay(interval, stoppingToken); }
            catch (TaskCanceledException) { break; }
        }
    }

    // ---- fast path: react to process creation -----------------------------

    private void StartWatcher()
    {
        try
        {
            var names = _opt.Targets
                .Select(t => $"TargetInstance.Name = '{t.ProcessName}.exe'");
            var condition =
                "TargetInstance ISA 'Win32_Process' AND (" + string.Join(" OR ", names) + ")";

            var query = new WqlEventQuery(
                "__InstanceCreationEvent", TimeSpan.FromSeconds(1), condition);

            _watcher = new ManagementEventWatcher(query);
            _watcher.EventArrived += OnProcessCreated;
            _watcher.Start();
            _log.LogInformation("Process-creation watcher started.");
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex,
                "Could not start WMI watcher; periodic reconcile will still apply rules.");
        }
    }

    private void OnProcessCreated(object sender, EventArrivedEventArgs e)
    {
        try
        {
            var target = (ManagementBaseObject)e.NewEvent["TargetInstance"];
            var name = (string)target["Name"];
            var baseName = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                ? name[..^4] : name;

            var rule = _opt.Targets.FirstOrDefault(t =>
                string.Equals(t.ProcessName, baseName, StringComparison.OrdinalIgnoreCase));
            if (rule is null) return;

            var pid = Convert.ToInt32(target["ProcessId"]);

            // Give the process a moment to finish initializing before we touch it.
            _ = Task.Run(async () =>
            {
                await Task.Delay(150);
                ApplyToPid(pid, rule);
            });
        }
        catch (Exception ex)
        {
            _log.LogDebug(ex, "Watcher event handling failed.");
        }
    }

    // ---- safety net: periodic full sweep ----------------------------------

    private void ReconcileAll()
    {
        foreach (var rule in _opt.Targets)
        {
            Process[] procs;
            try { procs = Process.GetProcessesByName(rule.ProcessName); }
            catch (Exception ex)
            {
                _log.LogDebug(ex, "Enumerating {Name} failed.", rule.ProcessName);
                continue;
            }

            foreach (var p in procs)
                using (p)
                    Apply(p, rule);
        }
    }

    private void ApplyToPid(int pid, TargetRule rule)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            Apply(p, rule);
        }
        catch (ArgumentException) { /* already exited */ }
        catch (Exception ex) { _log.LogDebug(ex, "ApplyToPid {Pid} failed.", pid); }
    }

    // ---- the actual Win32 work --------------------------------------------

    private void Apply(Process p, TargetRule rule)
    {
        var desiredMask = ComputeMask(rule.Cores);
        var desiredPriority = ParsePriority(rule.Priority);

        if (desiredMask != 0)
        {
            try
            {
                if ((long)p.ProcessorAffinity != desiredMask)
                {
                    p.ProcessorAffinity = (IntPtr)desiredMask;
                    _log.LogInformation("{Name} (pid {Pid}) affinity -> 0x{Mask:X}",
                        rule.ProcessName, p.Id, desiredMask);
                }
            }
            catch (Exception ex)
            {
                // Most common cause: target is a protected process (PPL) or already exited.
                _log.LogWarning("{Name} (pid {Pid}) affinity set failed: {Msg}",
                    rule.ProcessName, p.Id, ex.Message);
            }
        }

        try
        {
            if (p.PriorityClass != desiredPriority)
            {
                p.PriorityClass = desiredPriority;
                _log.LogInformation("{Name} (pid {Pid}) priority -> {Priority}",
                    rule.ProcessName, p.Id, desiredPriority);
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning("{Name} (pid {Pid}) priority set failed: {Msg}",
                rule.ProcessName, p.Id, ex.Message);
        }
    }

    private static long ComputeMask(IEnumerable<int> cores)
    {
        long mask = 0;
        foreach (var c in cores)
            if (c is >= 0 and < 64) mask |= 1L << c;
        return mask;
    }

    private static ProcessPriorityClass ParsePriority(string s) => s.Trim().ToLowerInvariant() switch
    {
        "idle" => ProcessPriorityClass.Idle,
        "belownormal" => ProcessPriorityClass.BelowNormal,
        "normal" => ProcessPriorityClass.Normal,
        "abovenormal" => ProcessPriorityClass.AboveNormal,
        "high" => ProcessPriorityClass.High,
        "realtime" => ProcessPriorityClass.RealTime,
        _ => ProcessPriorityClass.High
    };

    public override void Dispose()
    {
        try { _watcher?.Stop(); } catch { /* ignore */ }
        _watcher?.Dispose();
        base.Dispose();
    }
}
