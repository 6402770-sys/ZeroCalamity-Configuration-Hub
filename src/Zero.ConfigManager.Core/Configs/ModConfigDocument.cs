using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Zero.ConfigManager.Core.Configs;

/// <summary>
/// One mod config file as an editable JSON object. Edits are property-level on the parsed node, so unknown
/// properties and their order are preserved. A missing file is an empty object; an unparsable file is corrupt
/// and must never be rewritten by normal edits.
/// </summary>
public sealed class ModConfigDocument
{
    private static readonly JsonDocumentOptions ParseOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    private static readonly JsonWriterOptions WriterOptions = new()
    {
        Indented = true,
        IndentSize = 2,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private ModConfigDocument(string fileName, bool exists, bool isCorrupt, string? parseError, JsonObject root)
    {
        FileName = fileName;
        Exists = exists;
        IsCorrupt = isCorrupt;
        ParseError = parseError;
        Root = root;
    }

    public string FileName { get; }
    public bool Exists { get; }
    public bool IsCorrupt { get; }
    public string? ParseError { get; }
    public JsonObject Root { get; }

    /// <summary>True once an edit actually changed the document.</summary>
    public bool IsDirty { get; private set; }

    /// <summary>Document for a file that does not exist (all defaults).</summary>
    public static ModConfigDocument Missing(string fileName) => new(fileName, false, false, null, new JsonObject());

    /// <summary>Parses file content. null = file absent. Empty/whitespace content counts as an empty object.</summary>
    public static ModConfigDocument FromBytes(string fileName, byte[]? content)
    {
        if (content is null) return Missing(fileName);
        var span = content.AsSpan();
        if (span.StartsWith(Encoding.UTF8.Preamble)) span = span[Encoding.UTF8.Preamble.Length..];
        if (span.IsEmpty || IsAllWhitespace(span))
            return new ModConfigDocument(fileName, true, false, null, new JsonObject());
        try
        {
            var node = JsonNode.Parse(span, nodeOptions: null, ParseOptions);
            return node is JsonObject obj
                ? new ModConfigDocument(fileName, true, false, null, obj)
                : new ModConfigDocument(fileName, true, true, "The file does not contain a JSON object.", new JsonObject());
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException)
        {
            return new ModConfigDocument(fileName, true, true, ex.Message, new JsonObject());
        }
    }

    public static ModConfigDocument Parse(string fileName, string json) => FromBytes(fileName, Encoding.UTF8.GetBytes(json));

    /// <summary>Reads the file from disk (missing file = empty document). IO errors propagate.</summary>
    public static async Task<ModConfigDocument> LoadAsync(string path, CancellationToken ct = default)
    {
        var name = Path.GetFileName(path);
        if (!File.Exists(path)) return Missing(name);
        try
        {
            return FromBytes(name, await AppData.AtomicFile.ReadAllBytesSharedAsync(path, ct).ConfigureAwait(false));
        }
        catch (FileNotFoundException) { return Missing(name); }
        catch (DirectoryNotFoundException) { return Missing(name); }
    }

    public static ModConfigDocument Load(string path) => LoadAsync(path).GetAwaiter().GetResult();

    public bool Contains(string path) => TryGet(path, out _);

    /// <summary>Value at a dot path, or null when absent (or a JSON null).</summary>
    public JsonNode? Get(string path) => TryGet(path, out var node) ? node : null;

    public bool TryGet(string path, out JsonNode? node)
    {
        node = null;
        var segments = Split(path);
        JsonNode? current = Root;
        foreach (var seg in segments)
        {
            if (current is not JsonObject obj || !obj.TryGetPropertyValue(seg, out current))
            {
                node = null;
                return false;
            }
        }
        node = current;
        return true;
    }

    /// <summary>First segment of the path that exists but is not an object (blocks creating the path), if any.</summary>
    public string? FindShapeConflict(string path)
    {
        var segments = Split(path);
        JsonNode? current = Root;
        var walked = new List<string>();
        for (var i = 0; i < segments.Length; i++)
        {
            if (current is not JsonObject obj) return string.Join('.', walked);
            if (!obj.TryGetPropertyValue(segments[i], out var child) || child is null) return null;
            walked.Add(segments[i]);
            if (i < segments.Length - 1 && child is not JsonObject) return string.Join('.', walked);
            current = child;
        }
        return null;
    }

    /// <summary>Sets the value at a dot path, creating intermediate objects; existing order is kept, new properties append.</summary>
    public void Set(string path, JsonNode? value)
    {
        EnsureEditable();
        var segments = Split(path);
        if (TryGet(path, out var existing) && ValuesIdentical(existing, value)) return;

        var current = Root;
        for (var i = 0; i < segments.Length - 1; i++)
        {
            if (current.TryGetPropertyValue(segments[i], out var child) && child is not null)
            {
                current = child as JsonObject
                    ?? throw new InvalidOperationException($"Cannot set '{path}': '{string.Join('.', segments.Take(i + 1))}' is not an object.");
            }
            else
            {
                var created = new JsonObject();
                current[segments[i]] = created;
                current = created;
            }
        }
        current[segments[^1]] = value?.DeepClone();
        IsDirty = true;
    }

    /// <summary>Removes the property at a dot path; returns whether something was removed.</summary>
    public bool Remove(string path)
    {
        EnsureEditable();
        var segments = Split(path);
        JsonNode? current = Root;
        for (var i = 0; i < segments.Length - 1; i++)
        {
            if (current is not JsonObject obj || !obj.TryGetPropertyValue(segments[i], out current)) return false;
        }
        if (current is not JsonObject parent || !parent.Remove(segments[^1])) return false;
        IsDirty = true;
        return true;
    }

    /// <summary>2-space indented JSON with relaxed escaping.</summary>
    public string ToJson() => Encoding.UTF8.GetString(ToBytes());

    /// <summary>UTF-8 (no BOM) bytes of <see cref="ToJson"/>.</summary>
    public byte[] ToBytes()
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, WriterOptions))
            Root.WriteTo(writer);
        return stream.ToArray();
    }

    private void EnsureEditable()
    {
        if (IsCorrupt)
            throw new InvalidOperationException($"'{FileName}' is corrupt and cannot be edited: {ParseError}");
    }

    private static bool ValuesIdentical(JsonNode? a, JsonNode? b)
        => (a is null && b is null) || (a is not null && b is not null && SettingValueConverter.JsonEquals(a, b));

    private static string[] Split(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var segments = path.Split('.');
        if (segments.Any(string.IsNullOrEmpty)) throw new ArgumentException($"Invalid setting path '{path}'.", nameof(path));
        return segments;
    }

    private static bool IsAllWhitespace(ReadOnlySpan<byte> span)
    {
        foreach (var b in span)
            if (b is not (0x20 or 0x09 or 0x0A or 0x0D)) return false;
        return true;
    }
}
