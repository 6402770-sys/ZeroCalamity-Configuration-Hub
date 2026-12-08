using Microsoft.Extensions.Logging;
using Zero.ConfigManager.Core.Discovery;

namespace Zero.ConfigManager.Core.Process;

public interface IGameProcessMonitor
{
    bool IsGameRunning { get; }

    /// <summary>Raised when running/stopped changes; the argument is the new state. Fired on a background thread.</summary>
    event EventHandler<bool>? StateChanged;

    /// <summary>Probes now (synchronously) and updates <see cref="IsGameRunning"/>.</summary>
    void RefreshNow();

    /// <summary>Starts background polling. Monitors that need no polling (fakes) keep the default no-op.</summary>
    void Start() { }

    /// <summary>Stops background polling.</summary>
    void Stop() { }
}

/// <summary>Detection rules, separated so they are trivially testable.</summary>
public static class GameProcessDetector
{
    public static bool IsGameProcess(ProcessInfo p, string? installDir)
    {
        var name = NormalizeName(p.ProcessName);
        if (name.Equals("tModLoader", StringComparison.OrdinalIgnoreCase)) return true;

        if (name.Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            && p.MainWindowTitle is { Length: > 0 } title
            && (title.StartsWith("tModLoader", StringComparison.OrdinalIgnoreCase)
                || title.StartsWith("Terraria", StringComparison.OrdinalIgnoreCase)))
            return true;

        return IsUnder(p.MainModulePath, installDir);
    }

    private static string NormalizeName(string name)
        => name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

    private static bool IsUnder(string? path, string? dir)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(dir)) return false;
        try
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { return false; }
        catch (NotSupportedException) { return false; }
    }
}

/// <summary>Polls the process list (default every 2 s) and tells whether tModLoader is running.</summary>
public sealed class GameProcessMonitor : IGameProcessMonitor, IDisposable
{
    private readonly IProcessProbe _probe;
    private readonly TmlEnvironment _environment;
    private readonly ILogger<GameProcessMonitor> _logger;
    private readonly TimeProvider _time;
    private readonly TimeSpan _interval;
    private readonly object _lock = new();
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private volatile bool _running;

    public GameProcessMonitor(IProcessProbe probe, TmlEnvironment environment, ILogger<GameProcessMonitor> logger,
        TimeSpan? pollInterval = null, TimeProvider? timeProvider = null)
    {
        _probe = probe;
        _environment = environment;
        _logger = logger;
        _interval = pollInterval ?? TimeSpan.FromSeconds(2);
        _time = timeProvider ?? TimeProvider.System;
    }

    public bool IsGameRunning => _running;

    public event EventHandler<bool>? StateChanged;

    public void RefreshNow()
    {
        bool now;
        try
        {
            var install = _environment.InstallDir;
            now = _probe.Snapshot().Any(p => GameProcessDetector.IsGameProcess(p, install));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Process probe failed; keeping previous state");
            return;
        }

        bool changed;
        lock (_lock)
        {
            changed = _running != now;
            _running = now;
        }
        if (!changed) return;
        _logger.LogInformation("tModLoader is now {State}", now ? "running" : "stopped");
        try { StateChanged?.Invoke(this, now); }
        catch (Exception ex) { _logger.LogWarning(ex, "A StateChanged handler threw"); }
    }

    public void Start()
    {
        lock (_lock)
        {
            if (_loop is not null) return;
            _cts = new CancellationTokenSource();
            _loop = Task.Run(() => PollAsync(_cts.Token));
        }
    }

    public void Stop()
    {
        Task? loop;
        CancellationTokenSource? cts;
        lock (_lock) { loop = _loop; cts = _cts; _loop = null; _cts = null; }
        if (cts is null) return;
        cts.Cancel();
        try { loop?.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
        cts.Dispose();
    }

    public void Dispose() => Stop();

    private async Task PollAsync(CancellationToken ct)
    {
        RefreshNow();
        using var timer = new PeriodicTimer(_interval, _time);
        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
                RefreshNow();
        }
        catch (OperationCanceledException) { }
    }
}
