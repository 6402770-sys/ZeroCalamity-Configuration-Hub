using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Zero.ConfigManager.Core.Configs;
using Zero.ConfigManager.Core.Registry;

namespace Zero.ConfigManager.Core.Changes;

/// <summary>Outcome of reading pending.json: the entries that parsed, how many were malformed, or a reason when the file is unusable.</summary>
public sealed record PendingFileContent(IReadOnlyList<ConfigChange> Changes, int Malformed, string? Error)
{
    public bool IsUsable => Error is null;
}

/// <summary>Outcome of <see cref="PendingChangeSerializer.Filter"/>.</summary>
public sealed record PendingRestoreResult(IReadOnlyList<ConfigChange> Restored, int Dropped);

/// <summary>
/// pending.json: <c>{ "version":1, "changes":[{ "mod","config","key","kind":"set|remove","value" }] }</c>.
/// Pure functions (no disk access) so the format and the restore rules are unit-testable.
/// </summary>
public static class PendingChangeSerializer
{
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    private static readonly JsonDocumentOptions ReadOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    public static byte[] Serialize(IEnumerable<ConfigChange> changes)
    {
        var array = new JsonArray();
        foreach (var change in changes)
        {
            if (change.Kind == ChangeKind.Set && change.NewValue is null) continue; // cannot be restored
            var entry = new JsonObject
            {
                ["mod"] = change.Ref.Mod,
                ["config"] = change.Ref.Config,
                ["key"] = change.Ref.Key,
                ["kind"] = change.Kind == ChangeKind.Set ? "set" : "remove",
            };
            if (change.Kind == ChangeKind.Set) entry["value"] = change.NewValue!.DeepClone();
            array.Add(entry);
        }
        var root = new JsonObject { ["version"] = CurrentVersion, ["changes"] = array };
        return new UTF8Encoding(false).GetBytes(root.ToJsonString(WriteOptions));
    }

    /// <summary>Parses the file. A wrong version, bad JSON or a missing list gives an unusable result; single bad entries are counted and skipped.</summary>
    public static PendingFileContent Deserialize(byte[] bytes)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(bytes, null, ReadOptions); }
        catch (JsonException ex) { return new([], 0, "Not valid JSON: " + ex.Message); }

        if (root is not JsonObject obj) return new([], 0, "The root is not an object.");
        if (!TryGetInt(obj["version"], out var version) || version != CurrentVersion)
            return new([], 0, $"Unsupported version '{obj["version"]?.ToJsonString()}'.");
        if (obj["changes"] is not JsonArray array) return new([], 0, "The 'changes' list is missing.");

        var changes = new List<ConfigChange>();
        var malformed = 0;
        foreach (var node in array)
        {
            if (node is JsonObject entry && TryReadEntry(entry) is { } change) changes.Add(change);
            else malformed++;
        }
        return new(changes, malformed, null);
    }

    private static ConfigChange? TryReadEntry(JsonObject entry)
    {
        if (Text(entry["mod"]) is not { Length: > 0 } mod
            || Text(entry["config"]) is not { Length: > 0 } config
            || Text(entry["key"]) is not { Length: > 0 } key)
            return null;
        var reference = new SettingRef(mod, config, key);
        switch (Text(entry["kind"]))
        {
            case "set":
                return entry["value"] is { } value && value is not JsonObject and not JsonArray ? ConfigChange.Set(reference, value.DeepClone()) : null;
            case "remove":
                return ConfigChange.Remove(reference);
            default:
                return null;
        }
    }

    /// <summary>
    /// Keeps only entries that still make sense: the setting exists in the registry, a set value passes validation, and the
    /// change would actually alter something (a set equal to the effective value, or a remove of a property the file does not
    /// hold at a non-default value, is dropped). Later entries for the same setting replace earlier ones.
    /// </summary>
    public static PendingRestoreResult Filter(IEnumerable<ConfigChange> changes, CompatibilityRegistry registry, ConfigStore store)
    {
        var latest = new Dictionary<SettingRef, ConfigChange>();
        var order = new List<SettingRef>();
        var total = 0;
        foreach (var change in changes)
        {
            total++;
            if (!latest.ContainsKey(change.Ref)) order.Add(change.Ref);
            latest[change.Ref] = change;
        }

        var kept = new List<ConfigChange>();
        foreach (var reference in order)
        {
            var change = latest[reference];
            if (!registry.TryResolve(reference, out var resolved)) continue;
            var setting = resolved.Setting;
            var effective = store.GetEffective(resolved);

            if (change.Kind == ChangeKind.Set)
            {
                if (!SettingValidator.ValidateValue(setting, change.NewValue).IsValid) continue;
                if (!effective.IsUnknown && SettingValueConverter.ValuesEqual(setting, effective.Value, change.NewValue)) continue;
            }
            else
            {
                var document = store.GetDocument(resolved.FileName);
                var fileHolds = !document.IsCorrupt && document.Contains(setting.Key);
                if (!(fileHolds && (effective.IsModified || !setting.DefaultKnown))) continue;
            }
            kept.Add(change);
        }
        return new PendingRestoreResult(kept, total - kept.Count);
    }

    private static string? Text(JsonNode? node)
        => node is JsonValue v && v.TryGetValue(out string? s) ? s : null;

    private static bool TryGetInt(JsonNode? node, out int value)
    {
        value = 0;
        return node is JsonValue v && v.TryGetValue(out value);
    }
}
