using System.Text.Json.Nodes;
using Zero.ConfigManager.Core.Configs;

namespace Zero.ConfigManager.Core.ServerConfig;

public enum PropertyChangeKind
{
    /// <summary>Se escribe un valor no por defecto.</summary>
    Set,
    /// <summary>Se elimina la propiedad: vuelve al valor por defecto del mod.</summary>
    Reset,
}

public sealed record PropertyChange(string Path, JsonNode? Current, JsonNode? New, PropertyChangeKind Kind, JsonNode? Default);

/// <summary>Plan para un archivo de configuración de servidor (solo lectura hasta que se aplica).</summary>
public sealed class FilePlan
{
    public required ServerConfigMeta Config { get; init; }
    public required string FilePath { get; init; }
    public bool Exists { get; init; }
    public bool IsCorrupt { get; init; }
    public string? ParseError { get; init; }
    public byte[]? CurrentContent { get; init; }
    public List<PropertyChange> Changes { get; } = [];
    /// <summary>Contenido final (null si no hay cambios).</summary>
    public byte[]? NewContent { get; set; }
    /// <summary>Valores esperados tras aplicar (para verificar) y rutas que deben quedar ausentes.</summary>
    public List<(string Path, JsonNode Value)> Expected { get; } = [];
    public List<string> ExpectedAbsent { get; } = [];
    public bool HasChanges => Changes.Count > 0;
    public string FileName => Config.FileName;
}

/// <summary>
/// Calcula, para cada config de servidor gestionada, qué cambia entre el archivo actual y el estado deseado.
/// Semántica declarativa: claves deseadas = valor indicado; resto de miembros conocidos = por defecto (se eliminan);
/// propiedades desconocidas se conservan y el orden existente se mantiene.
/// </summary>
public static class ServerConfigPlanner
{
    public static List<FilePlan> Build(ServerConfigMetadata metadata, ServerConfigValidation validation, string modConfigsDir)
    {
        if (!validation.IsValid) throw new InvalidOperationException("El archivo deseado no es válido; no se puede planificar.");
        var plans = new List<FilePlan>();
        foreach (var cfg in metadata.ManagedServerConfigs)
        {
            var desired = validation.Resolved.GetValueOrDefault(cfg.Key) ?? [];
            plans.Add(BuildOne(cfg, desired, Path.Combine(modConfigsDir, cfg.FileName)));
        }
        return plans;
    }

    public static FilePlan BuildOne(ServerConfigMeta cfg, IReadOnlyList<(string Path, JsonNode Value)> desired, string filePath)
    {
        byte[]? bytes = File.Exists(filePath) ? File.ReadAllBytes(filePath) : null;
        var doc = ModConfigDocument.FromBytes(cfg.FileName, bytes);
        var plan = new FilePlan
        {
            Config = cfg, FilePath = filePath, Exists = bytes is not null,
            IsCorrupt = doc.IsCorrupt, ParseError = doc.ParseError, CurrentContent = bytes,
        };
        // Un archivo corrupto nunca se reescribe: se informa y se deja intacto.
        if (doc.IsCorrupt) return plan;

        // 1) Valores deseados (en el orden del archivo deseado; las propiedades nuevas se añaden al final).
        foreach (var (path, value) in desired)
        {
            plan.Expected.Add((path, value));
            var exists = doc.TryGet(path, out var current);
            if (exists && SettingValueConverter.JsonEquals(current, value)) continue;
            var conflict = doc.FindShapeConflict(path);
            if (conflict is not null)
                throw new InvalidOperationException($"{cfg.FileName}: no se puede escribir '{path}' porque '{conflict}' no es un objeto.");
            plan.Changes.Add(new PropertyChange(path, exists ? current?.DeepClone() : null, value, PropertyChangeKind.Set,
                cfg.Members[path].Default));
            doc.Set(path, value);
        }

        // 2) Miembros conocidos presentes en el archivo pero no deseados: se restablecen (se eliminan).
        var desiredPaths = new HashSet<string>(desired.Select(d => d.Path), StringComparer.Ordinal);
        foreach (var path in KnownLeafPathsPresent(doc.Root, cfg, ""))
        {
            if (desiredPaths.Contains(path)) continue;
            doc.TryGet(path, out var current);
            plan.Changes.Add(new PropertyChange(path, current?.DeepClone(), null, PropertyChangeKind.Reset,
                cfg.Members.GetValueOrDefault(path)?.Default));
            plan.ExpectedAbsent.Add(path);
            doc.Remove(path);
            RemoveEmptiedParents(doc, path);
        }

        // Un archivo que no existe y no necesita valores no se crea (ausente = todo por defecto).
        if (plan.HasChanges)
        {
            // Orden determinista: así el resultado no depende del historial (RELAXED -> CHALLENGE -> STANDARD = STANDARD directo).
            CanonicalizeOrder(doc.Root, desired);
            plan.NewContent = doc.ToBytes();
        }
        return plan;
    }

    /// <summary>
    /// Las propiedades de primer nivel que no gestiona el estado deseado (desconocidas, objetos con restos) conservan su orden relativo
    /// y van primero; después van las deseadas, en el orden del archivo deseado. Solo se reescribe un archivo que ya tiene cambios.
    /// </summary>
    private static void CanonicalizeOrder(JsonObject root, IReadOnlyList<(string Path, JsonNode Value)> desired)
    {
        var order = new List<string>();
        foreach (var (path, _) in desired)
        {
            var top = path.Split('.')[0];
            if (!order.Contains(top, StringComparer.Ordinal)) order.Add(top);
        }
        var managed = order.Where(root.ContainsKey).ToList();
        foreach (var key in managed)
        {
            var node = root[key];
            root.Remove(key);
            root.Add(key, node);
        }
    }

    /// <summary>Rutas (hoja) de miembros conocidos presentes en el JSON, en orden de aparición.</summary>
    private static List<string> KnownLeafPathsPresent(JsonObject obj, ServerConfigMeta cfg, string prefix)
    {
        var result = new List<string>();
        foreach (var (key, value) in obj.ToList())
        {
            var path = prefix + key;
            if (!cfg.Members.TryGetValue(path, out var member)) continue; // desconocida: se conserva
            if (member.IsContainer && value is JsonObject child)
                result.AddRange(KnownLeafPathsPresent(child, cfg, path + "."));
            else
                result.Add(path);
        }
        return result;
    }

    /// <summary>Si al eliminar una sub-clave su objeto padre queda vacío, se elimina también (equivale al defecto).</summary>
    private static void RemoveEmptiedParents(ModConfigDocument doc, string path)
    {
        var segments = path.Split('.');
        for (var i = segments.Length - 1; i > 0; i--)
        {
            var parent = string.Join('.', segments.Take(i));
            if (doc.Get(parent) is JsonObject { Count: 0 }) doc.Remove(parent);
            else break;
        }
    }
}
