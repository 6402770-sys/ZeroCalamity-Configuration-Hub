using Zero.ConfigManager.App.Infrastructure;
using Zero.ConfigManager.App.Services;
using Zero.ConfigManager.Core.Discovery;
using Zero.ConfigManager.Core.Process;

namespace Zero.ConfigManager.App.Tests.Support;

/// <summary>Runs everything inline on the calling thread (there is no WPF dispatcher in tests).</summary>
public sealed class InlineDispatcher : IUiDispatcher
{
    public bool CheckAccess() => true;

    public void Post(Action action) => action();

    public Task InvokeAsync(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    public Task<T> InvokeAsync<T>(Func<T> func) => Task.FromResult(func());

    public Task InvokeAsync(Func<Task> func) => func();
}

public sealed record ConfirmCall(string Title, string Message, string ConfirmText, bool IsDanger);

public sealed record ShowCall(string Title, object Content, string PrimaryText, string? CancelText, bool IsDanger);

public sealed record ChoiceCall(string Title, object Content, string PrimaryText, string SecondaryText, string CancelText);

public sealed record PickCall(string Title, string? Filter, string? Suggested);

/// <summary>Scriptable dialogs: every call is recorded, the answer comes from a delegate the test sets (default: yes / primary / null).</summary>
public sealed class FakeDialogService : IDialogService
{
    public List<ConfirmCall> Confirms { get; } = [];
    public List<ShowCall> Shows { get; } = [];
    public List<ChoiceCall> Choices { get; } = [];
    public List<PickCall> FolderPicks { get; } = [];
    public List<PickCall> OpenPicks { get; } = [];
    public List<PickCall> SavePicks { get; } = [];

    public Func<ConfirmCall, bool> ConfirmAnswer { get; set; } = _ => true;

    /// <summary>May edit the dialog content (e.g. type a profile name) before answering.</summary>
    public Func<ShowCall, bool> ShowAnswer { get; set; } = _ => true;

    public Func<ChoiceCall, DialogChoice> ChoiceAnswer { get; set; } = _ => DialogChoice.Cancel;

    public Func<PickCall, string?> FolderAnswer { get; set; } = _ => null;

    public Func<PickCall, string?> OpenFileAnswer { get; set; } = _ => null;

    public Func<PickCall, string?> SaveFileAnswer { get; set; } = _ => null;

    public int TotalDialogs => Confirms.Count + Shows.Count + Choices.Count;

    public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool isDanger = false)
    {
        var call = new ConfirmCall(title, message, confirmText, isDanger);
        Confirms.Add(call);
        return Task.FromResult(ConfirmAnswer(call));
    }

    public Task<bool> ShowAsync(string title, object content, string primaryText, string? cancelText = "Cancel", bool isDanger = false)
    {
        var call = new ShowCall(title, content, primaryText, cancelText, isDanger);
        Shows.Add(call);
        return Task.FromResult(ShowAnswer(call));
    }

    public Task<DialogChoice> ShowChoiceAsync(string title, object content, string primaryText, string secondaryText, string cancelText = "Cancel")
    {
        var call = new ChoiceCall(title, content, primaryText, secondaryText, cancelText);
        Choices.Add(call);
        return Task.FromResult(ChoiceAnswer(call));
    }

    public Task<string?> PickFolderAsync(string title, string? initialDirectory = null)
    {
        var call = new PickCall(title, null, initialDirectory);
        FolderPicks.Add(call);
        return Task.FromResult(FolderAnswer(call));
    }

    public Task<string?> PickOpenFileAsync(string title, string filter)
    {
        var call = new PickCall(title, filter, null);
        OpenPicks.Add(call);
        return Task.FromResult(OpenFileAnswer(call));
    }

    public Task<string?> PickSaveFileAsync(string title, string filter, string? suggestedName = null)
    {
        var call = new PickCall(title, filter, suggestedName);
        SavePicks.Add(call);
        return Task.FromResult(SaveFileAnswer(call));
    }
}

public sealed record ToastEntry(ToastKind Kind, string Message, string? Title);

public sealed class FakeToastService : IToastService
{
    private readonly object _lock = new();
    private readonly List<ToastEntry> _toasts = [];

    public IReadOnlyList<ToastEntry> Toasts
    {
        get { lock (_lock) return _toasts.ToArray(); }
    }

    public void Show(ToastKind kind, string message, string? title = null)
    {
        lock (_lock) _toasts.Add(new ToastEntry(kind, message, title));
    }

    public bool Has(ToastKind kind, string messagePart)
        => Toasts.Any(t => t.Kind == kind && t.Message.Contains(messagePart, StringComparison.OrdinalIgnoreCase));

    public bool HasMessage(string messagePart) => Toasts.Any(t => t.Message.Contains(messagePart, StringComparison.OrdinalIgnoreCase));

    public string Dump() => string.Join(" | ", Toasts.Select(t => $"{t.Kind}: {t.Message}"));
}

public sealed class FakeShellService : IShellService
{
    public List<string?> Opened { get; } = [];

    public bool OpenFolder(string? path)
    {
        Opened.Add(path);
        return true;
    }
}

/// <summary>Game state the test drives by hand; no polling.</summary>
public sealed class FakeGameMonitor : IGameProcessMonitor
{
    public bool IsGameRunning { get; private set; }

    public event EventHandler<bool>? StateChanged;

    public void RefreshNow() { }

    public void SetRunning(bool running)
    {
        IsGameRunning = running;
        StateChanged?.Invoke(this, running);
    }
}

/// <summary>No Steam on the test machine, whatever the real one has.</summary>
public sealed class NoRegistryReader : IRegistryReader
{
    public string? GetString(RegistryRoot root, string subKey, string valueName) => null;
}

/// <summary>Documents folders that point at an empty temp folder, so automatic discovery finds nothing real.</summary>
public sealed class SandboxUserFolders(string documentsRoot) : IUserFolders
{
    public string? MyDocuments => documentsRoot;

    public string? UserProfile => documentsRoot;

    public string? OneDrive => null;
}
