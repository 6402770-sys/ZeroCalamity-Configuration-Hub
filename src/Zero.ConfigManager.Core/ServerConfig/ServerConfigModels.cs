using System.Text.Json.Nodes;

namespace Zero.ConfigManager.Core.ServerConfig;

/// <summary>Tipo de valor soportado para editar un miembro de configuración de servidor.</summary>
public enum ServerValueKind { Bool, Int, Float, String, Enum, Unsupported }

public sealed record EnumOption(string Name, long Value);

/// <summary>
/// Metadatos de un miembro (o sub-miembro, con ruta separada por puntos) de una ModConfig de servidor.
/// La ruta usa la clave JSON real (JsonPropertyName gana sobre el nombre del miembro).
/// </summary>
public sealed class ServerMemberMeta
{
    public required string Path { get; init; }
    /// <summary>Tipo CLR; en el registro compacto solo se conserva para enteros y tipos no soportados.</summary>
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
    /// <summary>Etiqueta legible (la que muestra el juego, sin etiquetas de formato).</summary>
    public string Label { get; init; } = "";
}

/// <summary>Una clase ModConfig de un mod: ámbito, nombre de archivo y miembros indexados por ruta.</summary>
public sealed class ServerConfigMeta
{
    public required string Mod { get; init; }
    public required string ModVersion { get; init; }
    public required string ConfigType { get; init; }
    public required string Scope { get; init; }
    public required string FileName { get; init; }
    /// <summary>Nombre legible del mod (para la interfaz); vacío si no se conoce.</summary>
    public string ModDisplayName { get; init; } = "";
    /// <summary>Nombre legible de la config (para la interfaz); vacío si no se conoce.</summary>
    public string DisplayName { get; init; } = "";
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
/// Índice de las ModConfig de servidor (fuente de verdad para ámbito, claves, tipos, rangos y valores por defecto).
/// Se construye desde <c>tools/extracted</c> (Extractor) o desde el registro embebido <c>server-registry.json</c>.
/// </summary>
public sealed class ServerConfigMetadata
{
    public Dictionary<string, ServerConfigMeta> Configs { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> ModVersions { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Configs de servidor que se gestionan: ServerSide y de mods no excluidos.</summary>
    public IEnumerable<ServerConfigMeta> ManagedServerConfigs =>
        Configs.Values.Where(c => c.IsServerSide && !ServerConfigRules.ExcludedMods.Contains(c.Mod))
            .OrderBy(c => c.FileName, StringComparer.OrdinalIgnoreCase);

    /// <summary>Busca una config por su clave <c>Mod/ClaseConfig</c>.</summary>
    public ServerConfigMeta? Find(string key) => Configs.GetValueOrDefault(key);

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
}
