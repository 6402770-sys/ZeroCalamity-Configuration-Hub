using System.Text.Json;
using System.Text.Json.Nodes;
using Zero.ConfigManager.Core.Configs;

namespace Zero.ConfigManager.Core.ServerConfig;

/// <summary>Una entrada del archivo deseado: grupo <c>Mod/ClaseConfig</c>, ruta de propiedad y valor.</summary>
public sealed record DesiredEntry(string Group, string Path, JsonNode? Value);

/// <summary>Resultado de validar el archivo deseado contra los metadatos extraídos.</summary>
public sealed class ServerConfigValidation
{
    public List<string> Errors { get; } = [];
    public List<string> Warnings { get; } = [];
    /// <summary>Valores canónicos listos para escribir, por clave de config y ruta (en el orden del archivo).</summary>
    public Dictionary<string, List<(string Path, JsonNode Value)>> Resolved { get; } = new(StringComparer.Ordinal);
    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Archivo de preset <c>server-config/presets/&lt;id&gt;.json</c>: estado deseado DECLARATIVO de todas las configuraciones
/// de servidor del modpack. Solo contiene valores distintos del valor por defecto; cualquier miembro conocido que
/// no aparezca se considera "por defecto" (al aplicar se elimina del archivo, como hace tModLoader).
/// Formato: <c>{ "_meta": {...}, "Mod/ClaseConfig": { "clave o ruta.con.puntos": valor } }</c>.
/// </summary>
public sealed class DesiredServerConfig
{
    public JsonObject Meta { get; private init; } = new();
    public List<DesiredEntry> Entries { get; } = [];
    public List<string> Groups { get; } = [];
    public string SourcePath { get; private init; } = "";
    /// <summary>
    /// Motivos breves (en español) por clave cambiada: <c>"_reasons": { "Mod/Clase": { "clave": "motivo" } }</c>.
    /// Solo informativo (lo muestra la app); la validación lo ignora.
    /// </summary>
    public Dictionary<string, Dictionary<string, string>> Reasons { get; } = new(StringComparer.Ordinal);

    public static DesiredServerConfig Load(string path) => Parse(File.ReadAllText(path), path);

    public static DesiredServerConfig Parse(string text, string sourcePath = "")
    {
        var node = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip })
            as JsonObject ?? throw new InvalidDataException("El archivo deseado no contiene un objeto JSON.");
        return FromJson(node, sourcePath);
    }

    public static DesiredServerConfig FromJson(JsonObject root, string sourcePath = "")
    {
        var result = new DesiredServerConfig
        {
            Meta = root["_meta"] as JsonObject ?? new JsonObject(),
            SourcePath = sourcePath,
        };
        if (root["_reasons"] is JsonObject reasons)
            foreach (var (group, map) in reasons)
                if (map is JsonObject keys)
                    result.Reasons[group] = keys.Where(k => k.Value is JsonValue)
                        .ToDictionary(k => k.Key, k => k.Value!.GetValue<string>(), StringComparer.Ordinal);
        foreach (var (group, value) in root)
        {
            if (group.StartsWith('_')) continue; // _meta, _reasons: metadatos, no son grupos
            result.Groups.Add(group);
            if (value is not JsonObject props)
            {
                // Se registra como entrada inválida para que la validación lo informe.
                result.Entries.Add(new DesiredEntry(group, "", value?.DeepClone()));
                continue;
            }
            foreach (var (path, v) in props)
                result.Entries.Add(new DesiredEntry(group, path, v?.DeepClone()));
        }
        return result;
    }

    /// <summary>
    /// Valida cada entrada: la config existe y es ServerSide en los metadatos, el mod no está excluido, la clave
    /// existe, el tipo coincide, el valor está en [Range] / es una opción válida / es un valor del enum, y no es
    /// igual al valor por defecto (el archivo solo debe tener valores no por defecto).
    /// </summary>
    public ServerConfigValidation Validate(ServerConfigMetadata metadata)
    {
        var v = new ServerConfigValidation();
        ValidateMeta(metadata, v);
        foreach (var group in Groups)
        {
            var parts = group.Split('/');
            if (parts.Length != 2 || parts.Any(string.IsNullOrWhiteSpace))
            { v.Errors.Add($"'{group}': el grupo debe tener la forma Mod/ClaseConfig."); continue; }
            if (ServerConfigRules.ExcludedMods.Contains(parts[0]))
            { v.Errors.Add($"'{group}': el mod {parts[0]} está excluido (falla y no se usa); no se permite configurarlo."); continue; }
            var cfg = metadata.Find(group);
            if (cfg is null) { v.Errors.Add($"'{group}': no existe esa config en los metadatos extraídos."); continue; }
            if (!cfg.IsServerSide) { v.Errors.Add($"'{group}': la config tiene ámbito {cfg.Scope}, no ServerSide; no se toca."); continue; }
            v.Resolved.TryAdd(cfg.Key, []);
        }

        foreach (var e in Entries)
        {
            var cfg = metadata.Find(e.Group);
            if (cfg is null || !v.Resolved.TryGetValue(cfg.Key, out var resolved)) continue; // ya informado arriba
            var where = $"{e.Group} :: {e.Path}";
            if (e.Path.Length == 0) { v.Errors.Add($"'{e.Group}': el valor del grupo debe ser un objeto {{ clave: valor }}."); continue; }
            if (!cfg.Members.TryGetValue(e.Path, out var member)) { v.Errors.Add($"{where}: la clave no existe en {cfg.FileName}."); continue; }
            if (member.IsContainer) { v.Errors.Add($"{where}: es un objeto; indica sus sub-claves con ruta (p. ej. {e.Path}.Hijo)."); continue; }
            if (member.Kind == ServerValueKind.Unsupported)
            { v.Errors.Add($"{where}: tipo no soportado ({ShortType(member.ClrType)})."); continue; }

            if (!TryCanonicalize(member, e.Value, out var canonical, out var error))
            { v.Errors.Add($"{where}: {error}"); continue; }
            if (member.DefaultKnown && SettingValueConverter.JsonEquals(canonical, member.Default))
            { v.Errors.Add($"{where}: el valor {canonical!.ToJsonString()} es el valor por defecto; omítelo (el archivo solo lleva valores no por defecto)."); continue; }
            if (!member.DefaultKnown)
                v.Warnings.Add($"{where}: el valor por defecto no se conoce; se escribirá igualmente.");
            if (resolved.Any(r => r.Path == e.Path)) { v.Errors.Add($"{where}: clave duplicada."); continue; }
            resolved.Add((e.Path, canonical!));
        }
        return v;
    }

    private void ValidateMeta(ServerConfigMetadata metadata, ServerConfigValidation v)
    {
        if (Meta.Count == 0) { v.Errors.Add("Falta '_meta' (modpack, fecha y versiones de los mods)."); return; }
        foreach (var required in new[] { "modpack", "date", "modVersions" })
            if (Meta[required] is null) v.Errors.Add($"'_meta.{required}' es obligatorio.");
        if (Meta["modVersions"] is JsonObject versions)
        {
            foreach (var (mod, ver) in versions)
            {
                var decided = ver?.GetValue<string>() ?? "";
                if (!metadata.ModVersions.TryGetValue(mod, out var extracted))
                    v.Warnings.Add($"_meta.modVersions: {mod} no está en los metadatos extraídos.");
                else if (!string.Equals(extracted, decided, StringComparison.Ordinal))
                    v.Warnings.Add($"_meta.modVersions: {mod} decidido contra {decided}, pero los metadatos son de {extracted}; revisa las decisiones.");
            }
            foreach (var group in Groups)
            {
                var mod = group.Split('/')[0];
                if (versions[mod] is null) v.Warnings.Add($"_meta.modVersions no incluye {mod}.");
            }
        }
    }

    /// <summary>Convierte el valor del archivo deseado a su forma canónica (enum como entero salvo enumAsString).</summary>
    public static bool TryCanonicalize(ServerMemberMeta m, JsonNode? value, out JsonNode? canonical, out string error)
    {
        canonical = null;
        error = "";
        if (value is not JsonValue jv) { error = "se esperaba un valor simple (no objeto/lista/null)."; return false; }
        var kind = jv.GetValueKind();
        switch (m.Kind)
        {
            case ServerValueKind.Bool:
                if (kind is not (JsonValueKind.True or JsonValueKind.False)) { error = "se esperaba true/false."; return false; }
                canonical = JsonValue.Create(kind == JsonValueKind.True);
                return true;

            case ServerValueKind.Int:
            {
                if (kind != JsonValueKind.Number || !SettingValueConverter.TryGetInt64(jv, out var l))
                { error = "se esperaba un número entero."; return false; }
                var (tmin, tmax) = ServerConfigMetadata.IntegerLimits(m.ClrType);
                if (l < tmin || l > tmax) { error = $"{l} fuera de los límites del tipo {ShortType(m.ClrType)}."; return false; }
                if (!InRange(m, l, out error)) return false;
                canonical = JsonValue.Create(l);
                return true;
            }

            case ServerValueKind.Float:
            {
                if (kind != JsonValueKind.Number || !SettingValueConverter.TryGetDouble(jv, out var d) || !double.IsFinite(d))
                { error = "se esperaba un número."; return false; }
                if (!InRange(m, (decimal)d, out error)) return false;
                canonical = JsonValue.Create(d);
                return true;
            }

            case ServerValueKind.String:
            {
                if (kind != JsonValueKind.String) { error = "se esperaba una cadena."; return false; }
                var s = jv.GetValue<string>();
                if (m.Options.Count > 0 && !m.Options.Contains(s, StringComparer.Ordinal))
                { error = $"'{s}' no es una opción válida ({string.Join(" | ", m.Options)})."; return false; }
                canonical = JsonValue.Create(s);
                return true;
            }

            case ServerValueKind.Enum:
            {
                EnumOption? hit = null;
                if (kind == JsonValueKind.String)
                {
                    var name = jv.GetValue<string>();
                    hit = m.EnumValues.FirstOrDefault(o => o.Name == name);
                }
                else if (kind == JsonValueKind.Number && SettingValueConverter.TryGetInt64(jv, out var n))
                    hit = m.EnumValues.FirstOrDefault(o => o.Value == n);
                if (hit is null)
                {
                    error = $"valor de enum no válido ({string.Join(", ", m.EnumValues.Select(o => $"{o.Name}={o.Value}"))}).";
                    return false;
                }
                canonical = m.EnumAsString ? JsonValue.Create(hit.Name) : JsonValue.Create(hit.Value);
                return true;
            }

            default:
                error = $"tipo no soportado ({ShortType(m.ClrType)}).";
                return false;
        }
    }

    private static bool InRange(ServerMemberMeta m, decimal value, out string error)
    {
        error = "";
        if (m.Min is { } min && value < min) { error = $"{value} es menor que el mínimo {min}."; return false; }
        if (m.Max is { } max && value > max) { error = $"{value} es mayor que el máximo {max}."; return false; }
        return true;
    }

    internal static string ShortType(string clr)
    {
        var i = clr.IndexOf("[[", StringComparison.Ordinal);
        var s = i >= 0 ? clr[..i] : clr;
        return s.StartsWith("System.", StringComparison.Ordinal) ? s[7..] : s;
    }
}
