using System.Windows;
using System.Windows.Threading;

namespace Zero.ConfigManager.App.Infrastructure;

/// <summary>Marshals work to the UI thread so Core events (raised on pool threads) can touch view models.</summary>
public interface IUiDispatcher
{
    bool CheckAccess();

    /// <summary>Runs inline when already on the UI thread, otherwise queues it (fire and forget).</summary>
    void Post(Action action);

    Task InvokeAsync(Action action);

    Task<T> InvokeAsync<T>(Func<T> func);

    Task InvokeAsync(Func<Task> func);
}

public sealed class WpfUiDispatcher : IUiDispatcher
{
    private static Dispatcher? Current => Application.Current?.Dispatcher;

    public bool CheckAccess() => Current?.CheckAccess() ?? true;

    public void Post(Action action)
    {
        var d = Current;
        if (d is null || d.HasShutdownStarted) return;
        if (d.CheckAccess()) action();
        else d.BeginInvoke(action);
    }

    public Task InvokeAsync(Action action)
    {
        var d = Current;
        if (d is null || d.HasShutdownStarted) return Task.CompletedTask;
        if (d.CheckAccess()) { action(); return Task.CompletedTask; }
        return d.InvokeAsync(action).Task;
    }

    public Task<T> InvokeAsync<T>(Func<T> func)
    {
        var d = Current;
        if (d is null || d.HasShutdownStarted) return Task.FromResult(default(T)!);
        if (d.CheckAccess()) return Task.FromResult(func());
        return d.InvokeAsync(func).Task;
    }

    public async Task InvokeAsync(Func<Task> func)
    {
        var d = Current;
        if (d is null || d.HasShutdownStarted) return;
        if (d.CheckAccess()) { await func(); return; }
        await await d.InvokeAsync(func);
    }
}
