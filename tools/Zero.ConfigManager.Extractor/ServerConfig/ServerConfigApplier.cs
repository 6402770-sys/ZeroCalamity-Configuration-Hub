using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Zero.ConfigManager.Core.AppData;
using Zero.ConfigManager.Core.Configs;
using Zero.ConfigManager.Core.Process;
using Zero.ConfigManager.Core.ServerConfig;

namespace Zero.ConfigManager.Extractor.ServerConfig;

/// <summary>Una entrada del manifiesto de copia de seguridad.</summary>
public sealed record BackupFileEntry(string FileName, bool Existed, string? Sha256, long Size);

/// <summary>Manifiesto (<c>manifest.json</c>) de una copia de seguridad de configs de servidor.</summary>
public sealed class BackupManifest
{
    public string Tool { get; init; } = "Zero.ConfigManager.Extractor server-config";
    /// <summary><c>apply</c> (antes de aplicar) o <c>pre-restore</c> (antes de restaurar).</summary>
    public string Kind { get; init; } = "apply";
    public string CreatedUtc { get; init; } = DateTime.UtcNow.ToString("o");
    public string SaveDir { get; init; } = "";
    public string ModConfigsDir { get; init; } = "";
    public string? DesiredFile { get; init; }
    public string? DesiredSha256 { get; init; }
    public string? RestoredFrom { get; init; }
    public List<BackupFileEntry> Files { get; init; } = [];
}

public sealed class ServerConfigException(string message, int exitCode = 1) : Exception(message)
{
    public int ExitCode { get; } = exitCode;
}

/// <summary>
/// Aplica un plan o restaura una copia de seguridad de forma transaccional:
/// comprobación de proceso → copia de seguridad + manifiesto → escritura temporal + reemplazo atómico →
/// relectura y verificación → reversión completa ante cualquier fallo.
/// </summary>
public sealed class ServerConfigApplier
{
    public const string ManifestName = "manifest.json";

    private static readonly JsonSerializerOptions ManifestJson = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly IProcessProbe _probe;
    private readonly string? _installDir;
    private readonly string _backupRoot;
    private readonly TextWriter _log;

    public ServerConfigApplier(IProcessProbe probe, string? installDir, string backupRoot, TextWriter log)
    {
        _probe = probe;
        _installDir = installDir;
        _backupRoot = backupRoot;
        _log = log;
    }

    /// <summary>Gancho de pruebas: se invoca tras publicar cada archivo (lanzar aquí simula un fallo a mitad).</summary>
    internal Action<string>? AfterFileWritten { get; set; }

    /// <summary>Raíz por defecto: %LOCALAPPDATA%\ZeroConfigManager\ServerConfigBackups.</summary>
    public static string DefaultBackupRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZeroConfigManager", "ServerConfigBackups");

    /// <summary>Lanza si tModLoader está en ejecución (proceso bajo la carpeta de instalación, llamado tModLoader, o dotnet con ventana de tModLoader).</summary>
    public void EnsureGameNotRunning()
    {
        var running = _probe.Snapshot().Where(p => GameProcessDetector.IsGameProcess(p, _installDir)).ToList();
        if (running.Count > 0)
            throw new ServerConfigException(
                "tModLoader está en ejecución (" + string.Join(", ", running.Select(p => p.ProcessName).Distinct()) +
                "). Ciérralo antes de aplicar o restaurar: el juego sobrescribiría los archivos.", 3);
    }

    /// <summary>Aplica los planes con cambios. Devuelve la carpeta de copia de seguridad (null si no había nada que hacer).</summary>
    public string? Apply(IReadOnlyList<FilePlan> plans, string saveDir, string modConfigsDir, string? desiredFile)
    {
        var corrupt = plans.Where(p => p.IsCorrupt).ToList();
        if (corrupt.Count > 0)
            throw new ServerConfigException("Hay archivos corruptos que no se pueden editar: " +
                string.Join(", ", corrupt.Select(p => $"{p.FileName} ({p.ParseError})")));
        var work = plans.Where(p => p.HasChanges).ToList();
        if (work.Count == 0) return null;

        EnsureGameNotRunning();
        Directory.CreateDirectory(modConfigsDir);

        // 1) Copia de seguridad de cada archivo afectado (y registro de los que no existían).
        var backupDir = CreateBackup("apply", saveDir, modConfigsDir, work.Select(p => p.FileName),
            desiredFile, desiredFile is not null && File.Exists(desiredFile) ? Sha256(File.ReadAllBytes(desiredFile)) : null, null);
        _log.WriteLine($"Copia de seguridad: {backupDir}");
        var manifest = ReadManifest(backupDir);

        // 2) Escritura atómica + 3) verificación; ante cualquier fallo, reversión completa.
        var touched = new List<string>();
        try
        {
            foreach (var plan in work)
            {
                // Comprobación de concurrencia: el archivo no debe haber cambiado desde que se planificó.
                var nowBytes = File.Exists(plan.FilePath) ? File.ReadAllBytes(plan.FilePath) : null;
                if (!BytesEqual(nowBytes, plan.CurrentContent))
                    throw new ServerConfigException($"{plan.FileName} cambió en disco después de planificar; vuelve a ejecutar.");
                touched.Add(plan.FileName);
                WriteAtomic(plan.FilePath, plan.NewContent!);
                AfterFileWritten?.Invoke(plan.FileName);
            }
            foreach (var plan in work) Verify(plan);
        }
        catch (Exception ex)
        {
            _log.WriteLine($"ERROR: {ex.Message}");
            _log.WriteLine("Revirtiendo todos los archivos tocados...");
            var rollbackErrors = RestoreFiles(backupDir, manifest, modConfigsDir, touched);
            if (rollbackErrors.Count > 0)
                throw new ServerConfigException("Fallo al aplicar y la reversión tuvo errores: " + string.Join("; ", rollbackErrors) +
                    $". Restaura manualmente con: server-config restore \"{backupDir}\"");
            throw new ServerConfigException($"Fallo al aplicar; se revirtieron {touched.Count} archivo(s). Detalle: {ex.Message}");
        }
        return backupDir;
    }

    /// <summary>
    /// Restaura exactamente una copia: reescribe los archivos que existían y elimina los que no existían.
    /// Antes hace su propia copia de seguridad (<c>pre-restore</c>). Devuelve la carpeta de esa copia previa.
    /// </summary>
    public string Restore(string backupDir, string? saveDirOverride)
    {
        var manifest = ReadManifest(backupDir);
        var modConfigsDir = manifest.ModConfigsDir;
        if (saveDirOverride is not null)
        {
            var expected = Path.GetFullPath(Path.Combine(saveDirOverride, "ModConfigs"));
            if (!string.Equals(Path.TrimEndingDirectorySeparator(expected), Path.TrimEndingDirectorySeparator(Path.GetFullPath(modConfigsDir)), StringComparison.OrdinalIgnoreCase))
                throw new ServerConfigException($"La copia pertenece a {modConfigsDir}, no a {expected}. No se restaura en otra carpeta.", 2);
        }
        // La copia debe estar completa e intacta antes de tocar nada.
        foreach (var f in manifest.Files.Where(f => f.Existed))
        {
            var copy = Path.Combine(backupDir, f.FileName);
            if (!File.Exists(copy)) throw new ServerConfigException($"Falta {f.FileName} en la copia de seguridad.");
            if (Sha256(File.ReadAllBytes(copy)) != f.Sha256) throw new ServerConfigException($"{f.FileName} de la copia no coincide con su hash.");
        }

        EnsureGameNotRunning();
        Directory.CreateDirectory(modConfigsDir);
        var names = manifest.Files.Select(f => f.FileName).ToList();
        var preDir = CreateBackup("pre-restore", manifest.SaveDir, modConfigsDir, names, null, null, backupDir);
        _log.WriteLine($"Copia previa a la restauración: {preDir}");
        var preManifest = ReadManifest(preDir);

        var errors = RestoreFiles(backupDir, manifest, modConfigsDir, names);
        if (errors.Count == 0)
        {
            foreach (var f in manifest.Files)
            {
                var target = Path.Combine(modConfigsDir, f.FileName);
                var ok = f.Existed ? File.Exists(target) && Sha256(File.ReadAllBytes(target)) == f.Sha256 : !File.Exists(target);
                if (!ok) errors.Add($"{f.FileName}: verificación fallida tras restaurar.");
            }
        }
        if (errors.Count > 0)
        {
            _log.WriteLine("ERROR al restaurar: " + string.Join("; ", errors));
            var back = RestoreFiles(preDir, preManifest, modConfigsDir, names);
            throw new ServerConfigException(back.Count == 0
                ? "Fallo al restaurar; se volvió al estado anterior."
                : $"Fallo al restaurar y también al revertir ({string.Join("; ", back)}). Copia previa: {preDir}");
        }
        return preDir;
    }

    // ------------------------------------------------------------------ internos

    private string CreateBackup(string kind, string saveDir, string modConfigsDir, IEnumerable<string> fileNames,
        string? desiredFile, string? desiredSha, string? restoredFrom)
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var dir = Path.Combine(_backupRoot, stamp);
        for (var i = 2; Directory.Exists(dir); i++) dir = Path.Combine(_backupRoot, $"{stamp}-{i}");
        Directory.CreateDirectory(dir);

        var entries = new List<BackupFileEntry>();
        foreach (var name in fileNames)
        {
            var src = Path.Combine(modConfigsDir, name);
            if (File.Exists(src))
            {
                var bytes = File.ReadAllBytes(src);
                var dst = Path.Combine(dir, name);
                File.WriteAllBytes(dst, bytes);
                // La copia se comprueba antes de continuar: sin copia válida no se escribe nada.
                if (!BytesEqual(File.ReadAllBytes(dst), bytes))
                    throw new ServerConfigException($"No se pudo verificar la copia de {name}.");
                entries.Add(new BackupFileEntry(name, true, Sha256(bytes), bytes.Length));
            }
            else entries.Add(new BackupFileEntry(name, false, null, 0));
        }
        var manifest = new BackupManifest
        {
            Kind = kind, SaveDir = saveDir, ModConfigsDir = Path.GetFullPath(modConfigsDir),
            DesiredFile = desiredFile is null ? null : Path.GetFullPath(desiredFile), DesiredSha256 = desiredSha,
            RestoredFrom = restoredFrom is null ? null : Path.GetFullPath(restoredFrom), Files = entries,
        };
        WriteAtomic(Path.Combine(dir, ManifestName), JsonSerializer.SerializeToUtf8Bytes(manifest, ManifestJson));
        return dir;
    }

    public static BackupManifest ReadManifest(string backupDir)
    {
        var path = Path.Combine(backupDir, ManifestName);
        if (!File.Exists(path)) throw new ServerConfigException($"No hay {ManifestName} en {backupDir}.", 2);
        return JsonSerializer.Deserialize<BackupManifest>(File.ReadAllBytes(path), ManifestJson)
            ?? throw new ServerConfigException($"{ManifestName} no es válido.", 2);
    }

    /// <summary>Devuelve los archivos indicados al estado de la copia (o los elimina si no existían). Devuelve errores.</summary>
    private static List<string> RestoreFiles(string backupDir, BackupManifest manifest, string modConfigsDir, IEnumerable<string> names)
    {
        var errors = new List<string>();
        foreach (var name in names)
        {
            var entry = manifest.Files.FirstOrDefault(f => string.Equals(f.FileName, name, StringComparison.OrdinalIgnoreCase));
            var target = Path.Combine(modConfigsDir, name);
            try
            {
                AtomicFile.TryDelete(AtomicFile.TempPathFor(target));
                if (entry is null) { errors.Add($"{name}: no está en el manifiesto."); continue; }
                if (entry.Existed) WriteAtomic(target, File.ReadAllBytes(Path.Combine(backupDir, name)));
                else if (File.Exists(target)) File.Delete(target);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add($"{name}: {ex.Message}");
            }
        }
        return errors;
    }

    /// <summary>Relee el archivo y comprueba bytes, valores esperados y claves restablecidas.</summary>
    private static void Verify(FilePlan plan)
    {
        var bytes = File.ReadAllBytes(plan.FilePath);
        if (!BytesEqual(bytes, plan.NewContent)) throw new ServerConfigException($"{plan.FileName}: el contenido releído no coincide.");
        var doc = ModConfigDocument.FromBytes(plan.FileName, bytes);
        if (doc.IsCorrupt) throw new ServerConfigException($"{plan.FileName}: el archivo escrito no es JSON válido.");
        foreach (var (path, value) in plan.Expected)
            if (!doc.TryGet(path, out var v) || !SettingValueConverter.JsonEquals(v, value))
                throw new ServerConfigException($"{plan.FileName}: '{path}' no tiene el valor esperado tras escribir.");
        foreach (var path in plan.ExpectedAbsent)
            if (doc.Contains(path)) throw new ServerConfigException($"{plan.FileName}: '{path}' debía quedar restablecido.");
    }

    /// <summary>Archivo temporal con escritura directa a disco y reemplazo atómico (helper compartido del Core).</summary>
    private static void WriteAtomic(string path, byte[] data) => AtomicFile.WriteAsync(path, data).GetAwaiter().GetResult();

    public static string Sha256(byte[] data) => Convert.ToHexString(SHA256.HashData(data));

    private static bool BytesEqual(byte[]? a, byte[]? b)
        => (a is null && b is null) || (a is not null && b is not null && a.AsSpan().SequenceEqual(b));
}
