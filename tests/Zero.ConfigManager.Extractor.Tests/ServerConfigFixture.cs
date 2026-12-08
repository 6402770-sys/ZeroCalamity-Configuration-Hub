using System.Text;
using System.Text.Json.Nodes;
using Zero.ConfigManager.Core.Process;
using Zero.ConfigManager.Core.ServerConfig;
using Zero.ConfigManager.Extractor.ServerConfig;

namespace Zero.ConfigManager.Extractor.Tests;

/// <summary>
/// Entorno temporal para las pruebas de server-config: metadatos extraídos falsos, carpeta de guardado falsa
/// y raíz de copias de seguridad. Nunca toca Documents ni Steam reales.
/// </summary>
public sealed class ServerConfigFixture : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "zcm-srvcfg-" + Guid.NewGuid().ToString("N")[..12]);
    public string Extracted => Path.Combine(Root, "extracted");
    public string SaveDir => Path.Combine(Root, "save");
    public string ModConfigs => Path.Combine(SaveDir, "ModConfigs");
    public string BackupRoot => Path.Combine(Root, "backups");
    public string DesiredPath => Path.Combine(Root, "desired.json");

    public const string ServerFile = "ModA_ServerCfg.json";
    public const string OtherServerFile = "ModB_OtherCfg.json";

    // Metadatos con la misma forma que produce el Extractor.
    private const string ModAJson = """
    { "mod": "ModA", "version": "1.0",
      "configs": [
        { "type": "ServerCfg", "scope": "ServerSide", "fileName": "ModA_ServerCfg.json", "members": [
          { "name": "Flag", "clrType": "System.Boolean", "initializer": {"kind":"none"},
            "attributes": [ {"type":"DefaultValueAttribute","ctorArgs":[true]} ] },
          { "name": "Count", "clrType": "System.Int32", "initializer": {"kind":"none"},
            "attributes": [ {"type":"DefaultValueAttribute","ctorArgs":[5]}, {"type":"RangeAttribute","ctorArgs":[1,10]},
                            {"type":"ReloadRequiredAttribute","ctorArgs":[]} ] },
          { "name": "Speed", "clrType": "System.Single", "initializer": {"kind":"none"},
            "attributes": [ {"type":"DefaultValueAttribute","ctorArgs":[1.0]}, {"type":"RangeAttribute","ctorArgs":[0.5,3.0]} ] },
          { "name": "Mode", "clrType": "ModA.Mode", "initializer": {"kind":"none"},
            "enumValues": [ {"name":"Off","value":0}, {"name":"On","value":1}, {"name":"Max","value":2} ],
            "attributes": [ {"type":"DefaultValueAttribute","ctorArgs":[{"enum":"ModA.Mode","name":"On","value":1}]} ] },
          { "name": "Choice", "clrType": "System.String", "initializer": {"kind":"none"},
            "attributes": [ {"type":"DefaultValueAttribute","ctorArgs":["A"]}, {"type":"OptionStringsAttribute","ctorArgs":[["A","B","C"]]} ] },
          { "name": "Items", "clrType": "System.Collections.Generic.List`1[[System.String]]", "initializer": {"kind":"complex"}, "attributes": [] },
          { "name": "Nested", "clrType": "ModA.NestedObj", "initializer": {"kind":"complex"}, "attributes": [],
            "children": [ { "name": "Inner", "clrType": "System.Boolean", "initializer": {"kind":"none"},
                            "attributes": [ {"type":"DefaultValueAttribute","ctorArgs":[false]} ] } ] }
        ] },
        { "type": "ClientCfg", "scope": "ClientSide", "fileName": "ModA_ClientCfg.json", "members": [
          { "name": "Visual", "clrType": "System.Boolean", "initializer": {"kind":"none"}, "attributes": [] } ] }
      ] }
    """;

    private const string ModBJson = """
    { "mod": "ModB", "version": "2.0",
      "configs": [ { "type": "OtherCfg", "scope": "ServerSide", "fileName": "ModB_OtherCfg.json", "members": [
        { "name": "Enabled", "clrType": "System.Boolean", "initializer": {"kind":"none"},
          "attributes": [ {"type":"DefaultValueAttribute","ctorArgs":[true]} ] } ] } ] }
    """;

    private const string NoxusJson = """
    { "mod": "NoxusBoss", "version": "1.0",
      "configs": [ { "type": "Cfg", "scope": "ServerSide", "fileName": "NoxusBoss_Cfg.json", "members": [
        { "name": "X", "clrType": "System.Boolean", "initializer": {"kind":"none"}, "attributes": [] } ] } ] }
    """;

    public ServerConfigFixture()
    {
        Directory.CreateDirectory(Extracted);
        Directory.CreateDirectory(ModConfigs);
        Directory.CreateDirectory(Path.Combine(SaveDir, "Mods"));
        Write(Path.Combine(Extracted, "ModA.json"), ModAJson);
        Write(Path.Combine(Extracted, "ModB.json"), ModBJson);
        Write(Path.Combine(Extracted, "NoxusBoss.json"), NoxusJson);
        Write(Path.Combine(Extracted, "_summary.json"), "{}");
        Write(Path.Combine(SaveDir, "Mods", "enabled.json"), """["ModA","ModB"]""");
    }

    public ServerConfigMetadata Metadata() => ServerMetadataLoader.Load(Extracted);

    public static string Meta(string versions = """{"ModA":"1.0","ModB":"2.0"}""")
        => $$"""{ "modpack": "Test", "date": "2026-12-08", "modVersions": {{versions}} }""";

    /// <summary>Crea el archivo deseado con el contenido de los grupos indicado (sin llaves exteriores).</summary>
    public string WriteDesired(string groups)
    {
        Write(DesiredPath, "{ \"_meta\": " + Meta() + (groups.Length > 0 ? ", " + groups : "") + " }");
        return DesiredPath;
    }

    public ServerConfigValidation Validate(string groups)
        => DesiredServerConfig.FromJson((JsonObject)JsonNode.Parse("{ \"_meta\": " + Meta() + (groups.Length > 0 ? ", " + groups : "") + " }")!)
            .Validate(Metadata());

    public string WriteConfig(string fileName, string json) => Write(Path.Combine(ModConfigs, fileName), json);

    public byte[]? ReadConfig(string fileName)
    {
        var p = Path.Combine(ModConfigs, fileName);
        return File.Exists(p) ? File.ReadAllBytes(p) : null;
    }

    public ServerConfigApplier Applier(IProcessProbe? probe = null)
        => new(probe ?? new FakeProbe(), installDir: Path.Combine(Root, "tml"), BackupRoot, TextWriter.Null);

    private static string Write(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }

    public void Dispose()
    {
        try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Sonda de procesos falsa.</summary>
public sealed class FakeProbe(params ProcessInfo[] processes) : IProcessProbe
{
    public IReadOnlyList<ProcessInfo> Snapshot() => processes;
}
