using System.Text.Json;
using System.Text.Json.Nodes;
using Zero.ConfigManager.Core.ServerConfig;

namespace Zero.ConfigManager.Extractor.ServerConfig;

/// <summary>
/// Construye el <see cref="ServerConfigMetadata"/> de Core a partir de los metadatos extraídos
/// (<c>tools/extracted/&lt;Mod&gt;.json</c>) y lee datos de la carpeta de guardado (solo la herramienta los usa).
/// </summary>
public static class ServerMetadataLoader
{
    /// <summary>Nombres legibles de mods de servidor que no están en la curación (Humanize no acierta con las siglas).</summary>
    private static readonly Dictionary<string, string> NameOverrides = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AdvancedWorldGen"] = "Advanced World Gen", ["AutoTrash"] = "Auto Trash", ["BetterExtractinator"] = "Better Extractinator",
        ["BetterTaxes"] = "Better Taxes", ["BlueMoon"] = "Blue Moon", ["BuyableStrangeDyes"] = "Buyable Strange Dyes",
        ["CalValEX"] = "CalValEX", ["CalamityRarities"] = "Calamity Rarities", ["FancyWhips"] = "Fancy Whips",
        ["HighTrees"] = "High Trees", ["MBStats"] = "MB Stats", ["miningcracks_take_on_luiafk"] = "LuiAFK",
        ["MoreCritters"] = "More Critters", ["NoFishingQuests"] = "No Fishing Quests", ["NoMoreTombs"] = "No More Tombs",
        ["PeacefulAether"] = "Peaceful Aether", ["ShimmerQoL"] = "Shimmer QoL", ["SubworldLibrary"] = "Subworld Library",
        ["UsefulNPCs"] = "Useful NPCs", ["WingSlotExtra"] = "Wing Slot Extra",
    };

    /// <summary>Nombres legibles de mods por <c>tools/registry-curation.json</c> (opcional; vacío si no existe).</summary>
    public static Dictionary<string, string> ReadModDisplayNames(string? curationPath)
    {
        var names = new Dictionary<string, string>(NameOverrides, StringComparer.OrdinalIgnoreCase);
        if (curationPath is null || !File.Exists(curationPath)) return names;
        // La curación manda sobre las sobrescrituras.
        if (JsonNode.Parse(File.ReadAllText(curationPath))?["mods"] is not JsonObject mods) return names;
        foreach (var (mod, node) in mods)
            if (node?["displayName"]?.GetValue<string>() is { Length: > 0 } dn) names[mod] = dn;
        return names;
    }

    public static ServerConfigMetadata Load(string extractedDir, IReadOnlyDictionary<string, string>? modDisplayNames = null)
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
                    ModDisplayName = modDisplayNames?.GetValueOrDefault(mod) ?? RegistryBuilder.Humanize(mod, false),
                    DisplayName = RegistryBuilder.CleanLabel(cfg["displayName"]?.GetValue<string>(), type),
                };
                AddMembers(cm, cfg["members"] as JsonArray, "");
                meta.Configs[cm.Key] = cm;
            }
        }
        return meta;
    }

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
            Path = path, ClrType = clr, Kind = kind, Label = RegistryBuilder.CleanLabel(m["label"]?.GetValue<string>(), name), Default = known ? def : null, DefaultKnown = known,
            Min = min, Max = max, Options = options, EnumValues = enums, EnumAsString = enumAsString,
            ReloadRequired = Attr("ReloadRequiredAttribute") is not null, IsContainer = hasChildren,
        };
    }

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
