
using System.Text;
using Microsoft.Extensions.Logging;

namespace Zero.ConfigManager.App.Infrastructure;

/// <summary>Writes one log file per day (<c>zcm-yyyyMMdd.log</c>) and keeps only the newest few files.</summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly string _directory;
    private readonly int _keepFiles;
    private readonly object _lock = new();
    private string? _currentDay;
    private StreamWriter? _writer;

    public FileLoggerProvider(string directory, int keepFiles = 7)
    {
        _directory = directory;
        _keepFiles = Math.Max(1, keepFiles);
        try { Directory.CreateDirectory(directory); Prune(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* logging must never break the app */ }
    }

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    public void Dispose()
    {
        lock (_lock)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }

    internal void Write(string line)
    {
        lock (_lock)
        {
            try
            {
                var day = DateTime.Now.ToString("yyyyMMdd");
                if (_writer is null || _currentDay != day)
                {
                    _writer?.Dispose();
                    var stream = new FileStream(Path.Combine(_directory, $"zcm-{day}.log"), FileMode.Append, FileAccess.Write,
                        FileShare.ReadWrite | FileShare.Delete);
                    _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
                    _currentDay = day;
                    Prune();
                }
                _writer.WriteLine(line);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
            {
                _writer = null;
            }
        }
    }

    private void Prune()
    {
        var files = Directory.GetFiles(_directory, "zcm-*.log").OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase).Skip(_keepFiles);
        foreach (var f in files)
        {
            try { File.Delete(f); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* in use; next time */ }
        }
    }

    private sealed class FileLogger(FileLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            owner.Write(LogFormat.Format(logLevel, category, formatter(state, exception), exception));
        }
    }
}

/// <summary>Writes to the debugger output window.</summary>
public sealed class DebugLoggerProvider : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new DebugLogger(categoryName);

    public void Dispose() { }

    private sealed class DebugLogger(string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None && System.Diagnostics.Debugger.IsAttached;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            System.Diagnostics.Debug.WriteLine(LogFormat.Format(logLevel, category, formatter(state, exception), exception));
        }
    }
}

internal static class LogFormat
{
    public static string Format(LogLevel level, string category, string message, Exception? exception)
    {
        var tag = level switch
        {
            LogLevel.Trace => "TRC",
            LogLevel.Debug => "DBG",
            LogLevel.Information => "INF",
            LogLevel.Warning => "WRN",
            LogLevel.Error => "ERR",
            _ => "CRT",
        };
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{tag}] {category}: {message}";
        return exception is null ? line : line + Environment.NewLine + exception;
    }
}
