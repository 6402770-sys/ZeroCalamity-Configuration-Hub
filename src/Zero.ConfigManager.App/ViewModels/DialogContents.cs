using CommunityToolkit.Mvvm.ComponentModel;
using Zero.ConfigManager.App.Services;
using Zero.ConfigManager.Core.Profiles;

namespace Zero.ConfigManager.App.ViewModels;

/// <summary>Dialog content with a required name and an optional description (save, rename).</summary>
public sealed partial class ProfileDetailsDialogViewModel(bool showDescription, string name = "", string description = "")
    : ObservableObject, IDialogContent
{
    public const int MaxNameLength = 80;

    public bool ShowDescription { get; } = showDescription;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanConfirm))]
    private string _name = name;

    [ObservableProperty]
    private string _description = description;

    public bool CanConfirm => !string.IsNullOrWhiteSpace(Name);
}

/// <summary>Dialog content of the import flow: errors block, warnings inform, the change list shows what applying would do.</summary>
public sealed class ImportPreviewViewModel : ObservableObject, IDialogContent
{
    public ImportPreviewViewModel(ProfileImportPreview preview)
    {
        Preview = preview;
        Errors = preview.Errors;
        Warnings = preview.Warnings;
        Items = ApplyFlow.PreviewItems(preview.Plan);
        ProfileName = preview.Profile?.Name is { Length: > 0 } n ? n : "Imported profile";
        Summary = preview.CanImport
            ? (Items.Count == 0
                ? "Applying this profile would not change any setting right now."
                : $"Applying this profile would change {Items.Count} setting{(Items.Count == 1 ? "" : "s")}. A backup is created before anything is written.")
            : "This file cannot be imported.";
    }

    public ProfileImportPreview Preview { get; }

    public string ProfileName { get; }

    public string Summary { get; }

    public IReadOnlyList<string> Errors { get; }

    public IReadOnlyList<string> Warnings { get; }

    public IReadOnlyList<PreviewItemViewModel> Items { get; }

    public bool HasErrors => Errors.Count > 0;

    public bool HasWarnings => Warnings.Count > 0;

    public bool HasItems => Items.Count > 0;

    public bool CanConfirm => Preview.CanImport;
}
