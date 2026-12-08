using System.ComponentModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Zero.ConfigManager.App.Infrastructure;

namespace Zero.ConfigManager.App.Services;

/// <summary>Optional contract for dialog content that can block the primary button (e.g. while invalid).</summary>
public interface IDialogContent : INotifyPropertyChanged
{
    bool CanConfirm { get; }
}

/// <summary>Which button closed a dialog.</summary>
public enum DialogChoice { Cancel, Primary, Secondary }

public interface IDialogService
{
    /// <summary>Standard confirm dialog. Returns true when the primary button was pressed.</summary>
    Task<bool> ConfirmAsync(string title, string message, string confirmText, bool isDanger = false);

    /// <summary>
    /// Shows custom content (a view model rendered through an implicit DataTemplate, or plain text).
    /// Returns true when the primary button was pressed; <paramref name="cancelText"/> null hides the cancel button.
    /// </summary>
    Task<bool> ShowAsync(string title, object content, string primaryText, string? cancelText = "Cancel", bool isDanger = false);

    /// <summary>Like <see cref="ShowAsync"/> with an extra secondary button (shown left of the primary one).</summary>
    Task<DialogChoice> ShowChoiceAsync(string title, object content, string primaryText, string secondaryText, string cancelText = "Cancel");

    Task<string?> PickFolderAsync(string title, string? initialDirectory = null);

    Task<string?> PickOpenFileAsync(string title, string filter);

    Task<string?> PickSaveFileAsync(string title, string filter, string? suggestedName = null);
}

public sealed partial class DialogViewModel : ObservableObject
{
    private readonly Action<DialogViewModel> _closed;

    public DialogViewModel(string title, object content, string primaryText, string? cancelText, bool isDanger, Action<DialogViewModel> closed,
        string? secondaryText = null)
    {
        Title = title;
        Content = content;
        PrimaryText = primaryText;
        CancelText = cancelText;
        SecondaryText = secondaryText;
        IsDanger = isDanger;
        _closed = closed;
        if (content is IDialogContent dc) dc.PropertyChanged += OnContentChanged;
    }

    public string Title { get; }

    public object Content { get; }

    public string PrimaryText { get; }

    public string? CancelText { get; }

    public bool IsDanger { get; }

    public string? SecondaryText { get; }

    public bool HasSecondary => SecondaryText is not null;

    public bool HasCancel => CancelText is not null;

    public bool CanConfirm => (Content as IDialogContent)?.CanConfirm ?? true;

    public TaskCompletionSource<DialogChoice> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private void OnContentChanged(object? sender, PropertyChangedEventArgs e)
    {
        OnPropertyChanged(nameof(CanConfirm));
        ConfirmCommand.NotifyCanExecuteChanged();
        SecondaryCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private void Confirm() => Close(DialogChoice.Primary);

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private void Secondary() => Close(DialogChoice.Secondary);

    [RelayCommand]
    private void Cancel() => Close(DialogChoice.Cancel);

    private void Close(DialogChoice result)
    {
        if (Content is IDialogContent dc) dc.PropertyChanged -= OnContentChanged;
        if (Completion.TrySetResult(result)) _closed(this);
    }
}

/// <summary>Modal dialogs shown inside the main window (one at a time, queued) plus the native file/folder pickers.</summary>
public sealed partial class DialogService(IUiDispatcher ui) : ObservableObject, IDialogService
{
    private readonly Queue<DialogViewModel> _queue = new();

    [ObservableProperty]
    private DialogViewModel? _current;

    public Task<bool> ConfirmAsync(string title, string message, string confirmText, bool isDanger = false)
        => ShowAsync(title, message, confirmText, "Cancel", isDanger);

    public async Task<bool> ShowAsync(string title, object content, string primaryText, string? cancelText = "Cancel", bool isDanger = false)
        => await Enqueue(new DialogViewModel(title, content, primaryText, cancelText, isDanger, OnClosed)) == DialogChoice.Primary;

    public Task<DialogChoice> ShowChoiceAsync(string title, object content, string primaryText, string secondaryText, string cancelText = "Cancel")
        => Enqueue(new DialogViewModel(title, content, primaryText, cancelText, false, OnClosed, secondaryText));

    private Task<DialogChoice> Enqueue(DialogViewModel vm)
    {
        ui.Post(() =>
        {
            if (Current is null) Current = vm;
            else _queue.Enqueue(vm);
        });
        return vm.Completion.Task;
    }

    private void OnClosed(DialogViewModel vm)
    {
        ui.Post(() =>
        {
            if (!ReferenceEquals(Current, vm)) return;
            Current = _queue.Count > 0 ? _queue.Dequeue() : null;
        });
    }

    public Task<string?> PickFolderAsync(string title, string? initialDirectory = null)
        => ui.InvokeAsync(() =>
        {
            var dialog = new OpenFolderDialog { Title = title, Multiselect = false };
            if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
                dialog.InitialDirectory = initialDirectory;
            return dialog.ShowDialog(Application.Current?.MainWindow) == true ? dialog.FolderName : null;
        });

    public Task<string?> PickOpenFileAsync(string title, string filter)
        => ui.InvokeAsync(() =>
        {
            var dialog = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true };
            return dialog.ShowDialog(Application.Current?.MainWindow) == true ? dialog.FileName : null;
        });

    public Task<string?> PickSaveFileAsync(string title, string filter, string? suggestedName = null)
        => ui.InvokeAsync(() =>
        {
            var dialog = new SaveFileDialog { Title = title, Filter = filter, OverwritePrompt = true };
            if (!string.IsNullOrWhiteSpace(suggestedName)) dialog.FileName = suggestedName;
            return dialog.ShowDialog(Application.Current?.MainWindow) == true ? dialog.FileName : null;
        });
}
