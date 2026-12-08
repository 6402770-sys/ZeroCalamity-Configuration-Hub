using System.Text.Json;
using System.Text.Json.Nodes;

namespace Zero.ConfigManager.Extractor.ServerConfig;

/// <summary>Tipo de valor soportado para editar un miembro de configuración de servidor.</summary>
public enum ServerValueKind { Bool, Int, Float, String, Enum, Unsupported }

public sealed record EnumOption(string Name, long Value);

/// <summary>
/// Metadatos de un miembro (o sub-miembro, con ruta separada por puntos) de una ModConfig, tal como los
/// extrae <c>Extractor</c> en <c>tools/extracted/&lt;Mod&gt;.json</c>. La ruta usa la clave JSON real
/// (JsonPropertyName gana sobre el nombre del miembro).
/// </summary>
public sealed class ServerMemberMeta
{
    public required string Path { get; init; }
    public required string ClrType { get; init; }
    public required ServerValueKind Kind { get; init; }
    /// <summary>Valor por defecto canónico (enum como entero salvo enumAsString), o null si no se conoce.</summary>
    public JsonNode? Default { get; init; }
    public bool DefaultKnown { get; init; }
    public decimal? Min { get; init; }
    public decimal? Max { get; init; }
    public IReadOnlyList<string> Options { get; init; } = [];
    public IReadOnlyList<EnumOption> EnumValues { get; init; } = [];
    public bool EnumAsString { get; init; }
    public bool ReloadRequired { get; init; }
    /// <summary>True si el miembro es un objeto con sub-miembros conocidos (no es una hoja editable).</summary>
    public bool IsContainer { get; init; }
}

/// <summary>Una clase ModConfig de un mod: ámbito, nombre de archivo y miembros indexados por ruta.</summary>
public sealed class ServerConfigMeta
{
    public required string Mod { get; init; }
    public required string ModVersion { get; init; }
    public required string ConfigType { get; init; }
    public required string Scope { get; init; }
    public required string FileName { get; init; }
    public Dictionary<string, ServerMemberMeta> Members { get; } = new(StringComparer.Ordinal);
    /// <summary>Clave de grupo usada en el archivo deseado: <c>Mod/ClaseConfig</c>.</summary>
    public string Key => $"{Mod}/{ConfigType}";
    public bool IsServerSide => Scope == "ServerSide";
}

/// <summary>Reglas fijas del modpack para la configuración de servidor.</summary>
public static class ServerConfigRules
{
    /// <summary>Mods instalados que fallan y no se usan: nunca se analizan ni se tocan sus archivos.</summary>
    public static readonly IReadOnlySet<string> ExcludedMods =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "CalamityDecorativePotions", "NoxusBoss" };
}

/// <summary>
/// Índice de todas las ModConfig extraídas (fuente de verdad para ámbito, claves, tipos, rangos y valores por defecto).
/// </summary>
public sealed class ServerConfigMetadata
{
    public Dictionary<string, ServerConfigMeta> Configs { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> ModVersions { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Configs de servidor que la herramienta gestiona: ServerSide y de mods no excluidos.</summary>
    public IEnumerable<ServerConfigMeta> ManagedServerConfigs =>
        Configs.Values.Where(c => c.IsServerSide && !ServerConfigRules.ExcludedMods.Contains(c.Mod))
            .OrderBy(c => c.FileName, StringComparer.OrdinalIgnoreCase);

    public static ServerConfigMetadata Load(string extractedDir)
    {
        if (!Directory.Exists(extractedDir))
            throw new DirectoryNotFoundException($"No existe la carpeta de metadatos extraídos: {extractedDir}");
        var meta = new ServerConfigMetadata();
        foreach (var file in Directory.GetFiles(extractedDir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            if (Path.GetFileName(file).StartsWith('_')) continue; // _summary.json, informes
            var root = JsonNode.Parse(File.ReadAllText(file)) as JsonObject;
            if (root?["mod"]?.GetValue<string>() is not { } mod) continue;
            var version = root["version"]?.GetValue<string>() ?? "";
            meta.ModVersions[mod] = version;
            foreach (var cfgNode in (root["configs"] as JsonArray) ?? [])
            {
                if (cfgNode is not JsonObject cfg) continue;
                var type = cfg["type"]?.GetValue<string>();
                var fileName = cfg["fileName"]?.GetValue<string>();
                if (type is null || fileName is null) continue;
                var cm = new ServerConfigMeta
                {
                    Mod = mod, ModVersion = version, ConfigType = type,
                    Scope = cfg["scope"]?.GetValue<string>() ?? "Unknown", FileName = fileName,
                };
                AddMembers(cm, cfg["members"] as JsonArray, "");
                meta.Configs[cm.Key] = cm;
            }
        }
        return meta;
    }

    /// <summary>Busca una config por su clave <c>Mod/ClaseConfig</c>.</summary>
    public ServerConfigMeta? Find(string key) => Configs.GetValueOrDefault(key);

    private static void AddMembers(ServerConfigMeta cm, JsonArray? members, string prefix)
    {
        foreach (var node in members ?? [])
        {
            if (node is not JsonObject m) continue;
            var member = BuildMember(m, prefix);
            if (member is null) continue;
            // Si dos miembros compartieran clave JSON, se queda el primero (orden de declaración).
            cm.Members.TryAdd(member.Path, member);
            if (m["children"] is JsonArray children && children.Count > 0)
                AddMembers(cm, children, member.Path + ".");
        }
    }

    private static ServerMemberMeta? BuildMember(JsonObject m, string prefix)
    {
        var name = m["name"]?.GetValue<string>();
        if (string.IsNullOrEmpty(name)) return null;
        var clr = m["clrType"]?.GetValue<string>() ?? "";
        var attrs = (m["attributes"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        JsonObject? Attr(string n) => attrs.FirstOrDefault(a => a["type"]?.GetValue<string>() == n);

        // Los miembros [JsonIgnore] nunca aparecen en el archivo: no son editables.
        if (Attr("JsonIgnoreAttribute") is not null) return null;

        var key = Attr("JsonPropertyNameAttribute")?["ctorArgs"]?[0]?.GetValue<string>() ?? name;
        var path = prefix + key;
        var enumValues = m["enumValues"] as JsonArray;
        var enumAsString = m["enumAsString"]?.GetValue<bool>() ?? false;
        bool hasChildren = m["children"] is JsonArray ch && ch.Count > 0;

        ServerValueKind kind;
        string registryType;
        if (enumValues is { Count: > 0 } && !clr.StartsWith("System.Nullable", StringComparison.Ordinal))
        { kind = ServerValueKind.Enum; registryType = "enum"; }
        else
        {
            (kind, registryType) = clr switch
            {
                "System.Boolean" => (ServerValueKind.Bool, "bool"),
                "System.Int32" or "System.Int64" or "System.Byte" or "System.SByte" or "System.Int16"
                    or "System.UInt16" or "System.UInt32" => (ServerValueKind.Int, "int"),
                "System.Single" or "System.Double" => (ServerValueKind.Float, "float"),
                "System.String" => (ServerValueKind.String, "string"),
                _ => (ServerValueKind.Unsupported, ""),
            };
        }

        // Rango: [Range] y, para enteros, los límites del tipo CLR.
        decimal? min = null, max = null;
        if (kind is ServerValueKind.Int or ServerValueKind.Float
            && Attr("RangeAttribute")?["ctorArgs"] is JsonArray ra && ra.Count >= 2)
        {
            min = RegistryBuilder.Num(ra[0]);
            max = RegistryBuilder.Num(ra[1]);
        }

        var options = new List<string>();
        if (kind == ServerValueKind.String && Attr("OptionStringsAttribute")?["ctorArgs"] is JsonArray oa)
        {
            IEnumerable<JsonNode?> items = oa.Count == 1 && oa[0] is JsonArray inner ? inner : oa;
            foreach (var s in items)
                if (s is JsonValue sv && sv.TryGetValue<string>(out var str)) options.Add(str);
        }

        var enums = new List<EnumOption>();
        if (kind == ServerValueKind.Enum)
            foreach (var ev in enumValues!.OfType<JsonObject>())
                enums.Add(new EnumOption(ev["name"]!.GetValue<string>(), ev["value"]!.GetValue<long>()));

        // Valor por defecto con las mismas reglas que build-registry:
        // [DefaultValue] > constante del constructor (IL) > valor CLR por defecto.
        JsonNode? def = null;
        bool known = false;
        if (kind != ServerValueKind.Unsupported)
        {
            if (Attr("DefaultValueAttribute")?["ctorArgs"] is JsonArray dv && dv.Count == 1)
                known = RegistryBuilder.TryConvertDefault(dv[0], registryType, enumValues, enumAsString, clr, out def);
            if (!known && m["initializer"] is JsonObject ini)
            {
                switch (ini["kind"]?.GetValue<string>())
                {
                    case "constant":
                        known = RegistryBuilder.TryConvertDefault(ini["value"], registryType, enumValues, enumAsString, clr, out def, fromIl: true);
                        break;
                    case "none":
                        def = kind switch
                        {
                            ServerValueKind.Bool => JsonValue.Create(false),
                            ServerValueKind.Int => JsonValue.Create(0L),
                            ServerValueKind.Float => JsonValue.Create(0.0),
                            // Una cadena sin inicializar es null en C#: no hay valor canónico seguro.
                            ServerValueKind.String => null,
                            _ => RegistryBuilder.EnumDefault(enumValues!, enumAsString, 0, out var d0) ? d0 : null,
                        };
                        known = def is not null;
                        break;
                }
            }
        }

        return new ServerMemberMeta
        {
            Path = path, ClrType = clr, Kind = kind, Default = known ? def : null, DefaultKnown = known,
            Min = min, Max = max, Options = options, EnumValues = enums, EnumAsString = enumAsString,
            ReloadRequired = Attr("ReloadRequiredAttribute") is not null, IsContainer = hasChildren,
        };
    }

    /// <summary>Límites del tipo CLR entero (para validar aunque no haya [Range]).</summary>
    public static (decimal Min, decimal Max) IntegerLimits(string clr) => clr switch
    {
        "System.Byte" => (byte.MinValue, byte.MaxValue),
        "System.SByte" => (sbyte.MinValue, sbyte.MaxValue),
        "System.Int16" => (short.MinValue, short.MaxValue),
        "System.UInt16" => (ushort.MinValue, ushort.MaxValue),
        "System.UInt32" => (uint.MinValue, uint.MaxValue),
        "System.Int64" => (long.MinValue, long.MaxValue),
        _ => (int.MinValue, int.MaxValue),
    };

    /// <summary>Lee <c>Mod Version</c> por línea de LastLaunchedMods.txt (vacío si no existe).</summary>
    public static Dictionary<string, string> ReadLastLaunchedMods(string saveDir)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var path = System.IO.Path.Combine(saveDir, "LastLaunchedMods.txt");
        if (!File.Exists(path)) return result;
        foreach (var line in File.ReadAllLines(path))
        {
            var parts = line.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2) result[parts[0]] = parts[1].Trim();
        }
        return result;
    }

    /// <summary>Lee la lista de mods habilitados (Mods/enabled.json); null si no existe o no se puede leer.</summary>
    public static HashSet<string>? ReadEnabledMods(string saveDir)
    {
        var path = System.IO.Path.Combine(saveDir, "Mods", "enabled.json");
        if (!File.Exists(path)) return null;
        try
        {
            var list = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(path));
            return list is null ? null : new HashSet<string>(list, StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException) { return null; }
    }
}
