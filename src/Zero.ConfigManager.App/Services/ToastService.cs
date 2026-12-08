using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Zero.ConfigManager.App.Infrastructure;

namespace Zero.ConfigManager.App.Services;

public enum ToastKind { Info, Success, Warning, Error }

public interface IToastService
{
    /// <summary>Shows a toast; safe to call from any thread.</summary>
    void Show(ToastKind kind, string message, string? title = null);

    void Info(string message, string? title = null) => Show(ToastKind.Info, message, title);

    void Success(string message, string? title = null) => Show(ToastKind.Success, message, title);

    void Warning(string message, string? title = null) => Show(ToastKind.Warning, message, title);

    void Error(string message, string? title = null) => Show(ToastKind.Error, message, title);
}

public sealed partial class ToastViewModel(ToastKind kind, string message, string? title, Action<ToastViewModel> dismiss) : ObservableObject
{
    public ToastKind Kind { get; } = kind;

    public string Message { get; } = message;

    public string? Title { get; } = title;

    [RelayCommand]
    private void Dismiss() => dismiss(this);
}

/// <summary>Top-right toast stack: 4 s auto-dismiss, newest on top, at most 5 visible.</summary>
public sealed class ToastService(IUiDispatcher ui) : IToastService
{
    private const int MaxToasts = 5;
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(4);

    public ObservableCollection<ToastViewModel> Toasts { get; } = [];

    public void Show(ToastKind kind, string message, string? title = null)
    {
        ui.Post(() =>
        {
            var toast = new ToastViewModel(kind, message, title, Remove);
            Toasts.Insert(0, toast);
            while (Toasts.Count > MaxToasts) Toasts.RemoveAt(Toasts.Count - 1);
            _ = DismissLaterAsync(toast);
        });
    }

    private async Task DismissLaterAsync(ToastViewModel toast)
    {
        await Task.Delay(Lifetime).ConfigureAwait(false);
        ui.Post(() => Remove(toast));
    }

    private void Remove(ToastViewModel toast) => Toasts.Remove(toast);
}
