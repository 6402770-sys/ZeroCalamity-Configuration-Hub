using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Zero.ConfigManager.Core.Discovery;
using Zero.ConfigManager.Core.ServerConfig;
using Zero.ConfigManager.Core.Process;

namespace Zero.ConfigManager.Extractor.ServerConfig;

/// <summary>
/// Subcomando <c>server-config validate|plan|apply|restore|export-registry</c>.
/// Códigos de salida: 0 correcto, 1 validación/aplicación fallida, 2 uso o entorno, 3 tModLoader en ejecución.
/// </summary>
public static class ServerConfigCli
{
    private const string Usage = """
        Uso:
          server-config validate [--preset <id> | --file <json>] [--extracted <dir>]
          server-config plan     [--preset <id> | --file <json>] [--extracted <dir>] [--save-dir <dir>]
          server-config apply    [--preset <id> | --file <json>] [--extracted <dir>] [--save-dir <dir>] [--backup-root <dir>]
          server-config restore  <carpetaCopia> [--save-dir <dir>] [--backup-root <dir>]
          server-config export-registry [--extracted <dir>] [--curation <json>] [--out <json>]
        Presets (relaxed, standard, challenge): server-config/presets/<id>.json. plan y apply usan standard si no se indica
        --preset; validate sin --preset ni --file valida todos. --file (un JSON propio) tiene prioridad sobre --preset.
        Por defecto: --extracted tools/extracted, --save-dir detectada automáticamente,
        --backup-root %LOCALAPPDATA%\ZeroConfigManager\ServerConfigBackups.
        """;

    /// <summary>Carpeta (relativa a la raíz del repo) con los presets: <c>&lt;id&gt;.json</c>.</summary>
    public static readonly string PresetsDir = Path.Combine("server-config", "presets");

    /// <summary>El preset que usan plan/apply cuando no se indica ninguno.</summary>
    public const string DefaultPreset = "standard";

    /// <summary>Punto de entrada; <paramref name="args"/> empieza tras "server-config".</summary>
    public static int Run(string[] args, TextWriter? output = null, IProcessProbe? probe = null)
    {
        var o = output ?? Console.Out;
        if (args.Length == 0) { o.WriteLine(Usage); return 2; }
        var (positional, opts) = Parse(args.Skip(1).ToArray());
        try
        {
            return args[0] switch
            {
                "validate" => Validate(opts, o),
                "plan" => Plan(opts, o),
                "apply" => Apply(opts, o, probe ?? new SystemProcessProbe()),
                "export-registry" => ExportRegistry(opts, o),
                "restore" => Restore(positional, opts, o, probe ?? new SystemProcessProbe()),
                _ => Fail(o, $"Subcomando desconocido '{args[0]}'.\n{Usage}", 2),
            };
        }
        catch (ServerConfigException ex) { return Fail(o, ex.Message, ex.ExitCode); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        {
            return Fail(o, $"{ex.GetType().Name}: {ex.Message}", 2);
        }
    }

    // ------------------------------------------------------------------ subcomandos

    private static int Validate(Dictionary<string, string> opts, TextWriter o)
    {
        if (!opts.ContainsKey("file") && !opts.ContainsKey("preset"))
            return ValidateAll(opts, o);
        var (metadata, desired, validation) = LoadAndValidate(opts, o);
        o.WriteLine($"Metadatos: {metadata.ManagedServerConfigs.Count()} configs de servidor gestionadas " +
                    $"(excluidos: {string.Join(", ", ServerConfigRules.ExcludedMods)}).");
        o.WriteLine($"Archivo deseado: {desired.Groups.Count} configs, {desired.Entries.Count} valores.");
        return validation.IsValid ? 0 : 1;
    }

    /// <summary>Valida cada <c>server-config/presets/*.json</c> contra los metadatos y que su id coincida con el nombre del archivo.</summary>
    private static int ValidateAll(Dictionary<string, string> opts, TextWriter o)
    {
        if (!Directory.Exists(PresetsDir)) throw new ServerConfigException($"No existe la carpeta de presets: {PresetsDir}", 2);
        var files = Directory.GetFiles(PresetsDir, "*.json").Order(StringComparer.Ordinal).ToList();
        if (files.Count == 0) throw new ServerConfigException($"No hay presets en {PresetsDir}", 2);
        var metadata = ServerMetadataLoader.Load(opts.GetValueOrDefault("extracted") ?? Path.Combine("tools", "extracted"));
        var failed = 0;
        foreach (var file in files)
        {
            o.WriteLine($"== {Path.GetFileName(file)}");
            var desired = DesiredServerConfig.Load(Path.GetFullPath(file));
            var validation = desired.Validate(metadata);
            foreach (var w in validation.Warnings) o.WriteLine($"AVISO: {w}");
            foreach (var e in validation.Errors) o.WriteLine($"ERROR: {e}");
            var id = (desired.Meta["id"] as System.Text.Json.Nodes.JsonValue)?.GetValue<string>() ?? "";
            var idOk = string.Equals(id, Path.GetFileNameWithoutExtension(file), StringComparison.OrdinalIgnoreCase);
            if (!idOk) o.WriteLine($"ERROR: _meta.id '{id}' no coincide con el nombre del archivo.");
            var ok = validation.IsValid && idOk;
            if (!ok) failed++;
            o.WriteLine(ok
                ? $"Validación correcta ({validation.Resolved.Values.Sum(r => r.Count)} valores en {validation.Resolved.Count} configs)."
                : $"Validación fallida: {validation.Errors.Count + (idOk ? 0 : 1)} error(es).");
        }
        o.WriteLine($"Presets validados: {files.Count - failed} de {files.Count}.");
        return failed == 0 ? 0 : 1;
    }

    private static int Plan(Dictionary<string, string> opts, TextWriter o)
    {
        var (metadata, desired, validation) = LoadAndValidate(opts, o);
        if (!validation.IsValid) return 1;
        var saveDir = ResolveSaveDir(opts);
        var modConfigs = Path.Combine(saveDir, "ModConfigs");
        o.WriteLine($"Plan (solo lectura) del preset {PresetLabel(desired)} para: {modConfigs}");
        ReportSaveDirChecks(saveDir, metadata, validation, o);
        var plans = ServerConfigPlanner.Build(metadata, validation, modConfigs);
        PrintPlans(plans, o);
        return plans.Any(p => p.IsCorrupt) ? 1 : 0;
    }

    private static int Apply(Dictionary<string, string> opts, TextWriter o, IProcessProbe probe)
    {
        var (metadata, desired, validation) = LoadAndValidate(opts, o);
        if (!validation.IsValid) return 1;
        var saveDir = ResolveSaveDir(opts);
        var modConfigs = Path.Combine(saveDir, "ModConfigs");
        o.WriteLine($"Aplicando el preset {PresetLabel(desired)} en: {modConfigs}");
        ReportSaveDirChecks(saveDir, metadata, validation, o);
        var plans = ServerConfigPlanner.Build(metadata, validation, modConfigs);
        PrintPlans(plans, o);
        var applier = new ServerConfigApplier(probe, FindInstallDir(), BackupRoot(opts), o);
        var backup = applier.Apply(plans, saveDir, modConfigs, desired.SourcePath);
        if (backup is null) { o.WriteLine("Nada que aplicar: los archivos ya coinciden con el estado deseado."); return 0; }
        o.WriteLine($"Aplicado y verificado. Para deshacer: server-config restore \"{backup}\"");
        if (plans.Any(p => p.HasChanges && p.Changes.Any(c => p.Config.Members.GetValueOrDefault(c.Path)?.ReloadRequired == true)))
            o.WriteLine("Aviso: algunos cambios requieren recargar los mods (ReloadRequired) al abrir el mundo.");
        return 0;
    }

    private static int Restore(List<string> positional, Dictionary<string, string> opts, TextWriter o, IProcessProbe probe)
    {
        if (positional.Count != 1) return Fail(o, "Indica la carpeta de la copia de seguridad.\n" + Usage, 2);
        var backupDir = Path.GetFullPath(positional[0]);
        var applier = new ServerConfigApplier(probe, FindInstallDir(), BackupRoot(opts), o);
        var manifest = ServerConfigApplier.ReadManifest(backupDir);
        o.WriteLine($"Restaurando {manifest.Files.Count} archivo(s) en {manifest.ModConfigsDir} desde {backupDir}");
        foreach (var f in manifest.Files)
            o.WriteLine($"  {(f.Existed ? "[REESCRIBIR]" : "[ELIMINAR si existe]")} {f.FileName}");
        var pre = applier.Restore(backupDir, opts.TryGetValue("save-dir", out var sd) ? Path.GetFullPath(sd) : null);
        o.WriteLine($"Restaurado y verificado. Estado anterior guardado en: {pre}");
        return 0;
    }

    private static int ExportRegistry(Dictionary<string, string> opts, TextWriter o)
    {
        var extracted = opts.GetValueOrDefault("extracted") ?? Path.Combine("tools", "extracted");
        var curation = opts.GetValueOrDefault("curation") ?? Path.Combine("tools", "registry-curation.json");
        var outPath = opts.GetValueOrDefault("out") ?? Path.Combine("src", "Zero.ConfigManager.Core", "Data", "server-registry.json");
        var metadata = ServerMetadataLoader.Load(extracted, ServerMetadataLoader.ReadModDisplayNames(curation));
        var json = ServerRegistryFormat.Serialize(metadata);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        File.WriteAllText(outPath, json, new System.Text.UTF8Encoding(false));
        var configs = metadata.ManagedServerConfigs.ToList();
        o.WriteLine($"Registro exportado: {outPath} ({configs.Count} configs de servidor, {configs.Sum(c => c.Members.Count)} miembros).");
        return 0;
    }

    // ------------------------------------------------------------------ utilidades

    private static (ServerConfigMetadata, DesiredServerConfig, ServerConfigValidation) LoadAndValidate(Dictionary<string, string> opts, TextWriter o)
    {
        var extracted = opts.GetValueOrDefault("extracted") ?? Path.Combine("tools", "extracted");
        var file = ResolveDesiredFile(opts);
        if (!File.Exists(file)) throw new ServerConfigException($"No existe el archivo deseado: {file}", 2);
        var metadata = ServerMetadataLoader.Load(extracted);
        var desired = DesiredServerConfig.Load(Path.GetFullPath(file));
        var validation = desired.Validate(metadata);
        foreach (var w in validation.Warnings) o.WriteLine($"AVISO: {w}");
        foreach (var e in validation.Errors) o.WriteLine($"ERROR: {e}");
        o.WriteLine(validation.IsValid
            ? $"Validación correcta ({validation.Resolved.Values.Sum(r => r.Count)} valores en {validation.Resolved.Count} configs)."
            : $"Validación fallida: {validation.Errors.Count} error(es).");
        return (metadata, desired, validation);
    }

    private static string PresetLabel(DesiredServerConfig desired)
        => (desired.Meta["name"] as System.Text.Json.Nodes.JsonValue)?.GetValue<string>() is { Length: > 0 } name ? name : "(sin nombre)";

    /// <summary><c>--file</c> (JSON propio) manda; si no, <c>--preset &lt;id&gt;</c> (por defecto standard) = <c>server-config/presets/&lt;id&gt;.json</c>.</summary>
    private static string ResolveDesiredFile(Dictionary<string, string> opts)
    {
        if (opts.GetValueOrDefault("file") is { Length: > 0 } file) return file;
        var preset = opts.GetValueOrDefault("preset");
        if (string.IsNullOrWhiteSpace(preset)) preset = DefaultPreset;
        if (preset.Any(c => !(char.IsAsciiLetterOrDigit(c) || c == '-')))
            throw new ServerConfigException($"Id de preset no válido: '{preset}'.", 2);
        return Path.Combine(PresetsDir, preset.ToLowerInvariant() + ".json");
    }

    private static string ResolveSaveDir(Dictionary<string, string> opts)
    {
        if (opts.TryGetValue("save-dir", out var manual))
        {
            var full = Path.GetFullPath(manual);
            if (!Directory.Exists(full)) throw new ServerConfigException($"No existe la carpeta indicada en --save-dir: {full}", 2);
            return full;
        }
        var resolved = new TmlSaveDirResolver(new EnvironmentUserFolders(), NullLogger<TmlSaveDirResolver>.Instance).Resolve();
        return resolved?.SaveDir ?? throw new ServerConfigException("No se encontró la carpeta de guardado de tModLoader; usa --save-dir.", 2);
    }

    private static string BackupRoot(Dictionary<string, string> opts)
        => opts.TryGetValue("backup-root", out var b) && b.Length > 0 ? Path.GetFullPath(b) : ServerConfigApplier.DefaultBackupRoot;

    private static string? FindInstallDir()
    {
        try { return Locator.FindInstall(Locator.SteamLibraries()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Avisa si la carpeta de guardado no coincide con las versiones/mods contra los que se decidió.</summary>
    private static void ReportSaveDirChecks(string saveDir, ServerConfigMetadata metadata, ServerConfigValidation validation, TextWriter o)
    {
        var launched = ServerMetadataLoader.ReadLastLaunchedMods(saveDir);
        var enabled = ServerMetadataLoader.ReadEnabledMods(saveDir);
        foreach (var key in validation.Resolved.Keys)
        {
            var mod = key.Split('/')[0];
            if (enabled is not null && !enabled.Contains(mod)) o.WriteLine($"AVISO: {mod} no está habilitado en esta carpeta (Mods/enabled.json).");
            if (launched.TryGetValue(mod, out var v) && metadata.ModVersions.TryGetValue(mod, out var ex) && v != ex)
                o.WriteLine($"AVISO: {mod} se lanzó por última vez en {v}; los metadatos son de {ex}.");
        }
    }

    private static void PrintPlans(List<FilePlan> plans, TextWriter o)
    {
        int files = 0, props = 0;
        foreach (var p in plans)
        {
            if (p.IsCorrupt) { o.WriteLine($"[CORRUPTO] {p.FileName}: {p.ParseError} (no se tocará)"); continue; }
            if (!p.HasChanges) continue;
            files++;
            o.WriteLine($"{(p.Exists ? "[MODIFICAR]" : "[CREAR]")} {p.FileName}  ({p.Config.Key})");
            foreach (var c in p.Changes)
            {
                props++;
                var cur = c.Current is null ? $"(por defecto: {Fmt(c.Default)})" : Fmt(c.Current);
                var neu = c.Kind == PropertyChangeKind.Reset ? $"(por defecto: {Fmt(c.Default)}) [restablecer]" : Fmt(c.New);
                var reload = p.Config.Members.GetValueOrDefault(c.Path)?.ReloadRequired == true ? "  [recarga]" : "";
                o.WriteLine($"    {c.Path}: {cur} -> {neu}{reload}");
            }
        }
        var unchanged = plans.Count(p => !p.HasChanges && !p.IsCorrupt);
        o.WriteLine($"Resumen: {files} archivo(s) con cambios, {props} propiedad(es); {unchanged} config(s) de servidor ya en el estado deseado.");
    }

    private static readonly System.Text.Json.JsonSerializerOptions RelaxedJson =
        new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static string Fmt(JsonNode? n) => n is null ? "?" : n.ToJsonString(RelaxedJson);

    private static int Fail(TextWriter o, string message, int code)
    {
        o.WriteLine($"ERROR: {message}");
        return code;
    }

    private static (List<string> Positional, Dictionary<string, string> Options) Parse(string[] a)
    {
        var positional = new List<string>();
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < a.Length; i++)
        {
            if (!a[i].StartsWith("--", StringComparison.Ordinal)) { positional.Add(a[i]); continue; }
            var k = a[i][2..];
            d[k] = i + 1 < a.Length && !a[i + 1].StartsWith("--", StringComparison.Ordinal) ? a[++i] : "";
        }
        return (positional, d);
    }
}
