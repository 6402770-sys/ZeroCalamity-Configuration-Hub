using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;

namespace Zero.ConfigManager.Core.Configs;

/// <summary>Lets writers tell the watcher "this change was mine" so it is not reported as external.</summary>
public interface IConfigWriteNotifier
{
    /// <summary>Announces that the app is about to leave <paramref name="content"/> in the file (null = deleted).</summary>
    void NotifyWritten(string fileName, byte[]? content);
}

/// <summary>
/// Watches ModConfigs\*.json; debounces bursts (default 500 ms) and reports <see cref="ExternalChange"/> unless the
/// resulting file content matches what the app itself just wrote (content-hash suppression).
/// </summary>
public sealed class ConfigWatcher : IConfigWriteNotifier, IDisposable
{
    private static readonly TimeSpan SuppressionLifetime = TimeSpan.FromSeconds(10);
    private const string DeletedMarker = "<deleted>";

    private readonly ILogger<ConfigWatcher> _logger;
    private readonly TimeSpan _debounce;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<string, ITimer> _timers = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (string Hash, DateTimeOffset Expires)> _expected = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();
    private FileSystemWatcher? _watcher;
    private string? _dir;
    private bool _disposed;

    public ConfigWatcher(ILogger<ConfigWatcher> logger, TimeSpan? debounce = null, TimeProvider? timeProvider = null)
    {
        _logger = logger;
        _debounce = debounce ?? TimeSpan.FromMilliseconds(500);
        _time = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Raised (on a thread-pool thread) with the changed file name after the debounce window.</summary>
    public event EventHandler<string>? ExternalChange;

    public bool IsRunning { get { lock (_lock) return _watcher is not null; } }

    public void Start(string modConfigsDir)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modConfigsDir);
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            StopCore();
            if (!Directory.Exists(modConfigsDir))
            {
                _logger.LogInformation("ModConfigs folder {Dir} does not exist; watcher not started", modConfigsDir);
                return;
            }
            _dir = modConfigsDir;
            var w = new FileSystemWatcher(modConfigsDir, "*.json")
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
                IncludeSubdirectories = false,
                InternalBufferSize = 32 * 1024,
            };
            w.Changed += OnFsEvent;
            w.Created += OnFsEvent;
            w.Deleted += OnFsEvent;
            w.Renamed += (_, e) => { Schedule(e.OldName); Schedule(e.Name); };
            w.Error += (_, e) => _logger.LogWarning(e.GetException(), "ConfigWatcher error");
            w.EnableRaisingEvents = true;
            _watcher = w;
        }
    }

    public void Stop()
    {
        lock (_lock) StopCore();
    }

    public void NotifyWritten(string fileName, byte[]? content)
        => _expected[fileName] = (HashOf(content), _time.GetUtcNow() + SuppressionLifetime);

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            StopCore();
        }
    }

    private void StopCore()
    {
        if (_watcher is { } w)
        {
            w.EnableRaisingEvents = false;
            w.Dispose();
            _watcher = null;
        }
        foreach (var key in _timers.Keys.ToList())
            if (_timers.TryRemove(key, out var t)) t.Dispose();
    }

    private void OnFsEvent(object sender, FileSystemEventArgs e) => Schedule(e.Name);

    private void Schedule(string? name)
    {
        if (string.IsNullOrEmpty(name) || !name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return;
        name = Path.GetFileName(name);
        lock (_lock)
        {
            if (_disposed || _watcher is null) return;
            if (_timers.TryGetValue(name, out var existing))
            {
                existing.Change(_debounce, Timeout.InfiniteTimeSpan);
                return;
            }
            var file = name;
            _timers[name] = _time.CreateTimer(_ => Fire(file), null, _debounce, Timeout.InfiniteTimeSpan);
        }
    }

    private void Fire(string fileName)
    {
        string? dir;
        lock (_lock)
        {
            if (_timers.TryRemove(fileName, out var t)) t.Dispose();
            dir = _dir;
            if (_disposed || _watcher is null || dir is null) return;
        }
        try
        {
            var path = Path.Combine(dir, fileName);
            byte[]? content = null;
            if (File.Exists(path))
            {
                try { content = File.ReadAllBytes(path); }
                catch (IOException) { ExternalChange?.Invoke(this, fileName); return; } // locked: cannot compare, report it
            }
            if (_expected.TryGetValue(fileName, out var exp))
            {
                if (exp.Expires <= _time.GetUtcNow()) _expected.TryRemove(fileName, out _);
                else if (exp.Hash == HashOf(content)) return; // our own write
            }
            ExternalChange?.Invoke(this, fileName);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "ConfigWatcher failed to process {File}", fileName);
        }
    }

    private static string HashOf(byte[]? content)
        => content is null ? DeletedMarker : Convert.ToHexString(SHA256.HashData(content));
}
