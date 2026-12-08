using System.Text.Json.Nodes;
using Zero.ConfigManager.Core.Changes;
using Zero.ConfigManager.Core.Transactions;

namespace Zero.ConfigManager.Core.Profiles;

/// <summary>On-disk profile document (<c>*.zcprofile.json</c>).</summary>
public sealed record ProfileDocument
{
    public const string FormatName = "zero-config-profile";
    public const int CurrentFormatVersion = 1;
    public const string TypePersonal = "personal";
    public const string TypeOfficial = "official";

    public string Format { get; init; } = FormatName;
    public int FormatVersion { get; init; } = CurrentFormatVersion;
    public int ConfigSchemaVersion { get; init; }
    public string ModpackId { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";
    public string Type { get; init; } = TypePersonal;
    public DateTimeOffset? CreatedUtc { get; init; }
    public string AppVersion { get; init; } = "";
    public Dictionary<string, string> ModVersions { get => field ??= []; init; }
    /// <summary>"Mod/ConfigClass" entries this profile speaks for; their unlisted settings are reset on apply.</summary>
    public List<string> Coverage { get => field ??= []; init; }
    /// <summary>"Mod/ConfigClass" to { key: value }.</summary>
    public Dictionary<string, Dictionary<string, JsonNode?>> Settings { get => field ??= []; init; }
}

/// <summary>A personal profile in the Profiles folder; invalid files are listed with <see cref="Error"/>.</summary>
public sealed record ProfileInfo(string Id, string Path, ProfileDocument? Document, string? Error)
{
    public bool IsValid => Document is not null;
    public string Name => Document?.Name is { Length: > 0 } n ? n : Id;
}

/// <summary>Read-only profile backed by a preset.</summary>
public sealed record OfficialProfile(string Id, string PresetId, string Name, string Description);

public sealed record ProfileApplyResult(ConfigTransactionResult Result, ChangePlan Plan)
{
    public bool IsSuccess => Result.IsSuccess;
}

public sealed record ProfileImportPreview(
    ProfileDocument? Profile,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings,
    ChangePlan Plan)
{
    public bool CanImport => Errors.Count == 0 && Profile is not null;
}

public sealed record ProfileImportResult(ProfileInfo Saved, ProfileApplyResult? Applied);
