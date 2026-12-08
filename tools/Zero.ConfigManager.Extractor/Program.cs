using System.Reflection;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Zero.ConfigManager.Extractor;

if (args.Length > 0 && args[0] == "server-config") return Zero.ConfigManager.Extractor.ServerConfig.ServerConfigCli.Run(args[1..]);
var opts = ParseArgs(args);
if (args.Length > 0 && args[0] == "build-registry") return Zero.ConfigManager.Extractor.RegistryBuilder.Run(opts);
string save = opts.GetValueOrDefault("save-dir") ??
    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "My Games", "Terraria", "tModLoader");
var libs = Locator.SteamLibraries();
string? install = opts.GetValueOrDefault("install-dir") ?? Locator.FindInstall(libs);
var workshopDirs = opts.ContainsKey("workshop-dir") ? new List<string> { opts["workshop-dir"] } : Locator.FindWorkshopDirs(libs);
string outDir = opts.GetValueOrDefault("out") ?? Path.Combine("tools", "extracted");
bool all = opts.ContainsKey("all");

if (install == null || !File.Exists(Path.Combine(install, "tModLoader.dll"))) { Console.Error.WriteLine("tModLoader install dir not found; use --install-dir"); return 2; }
Console.WriteLine($"save: {save}\ninstall: {install}\nworkshop: {string.Join("; ", workshopDirs)}\nout: {outDir}");

var globalWarnings = new List<string>();
var catalog = Locator.ScanTmods(workshopDirs, Path.Combine(save, "Mods"), globalWarnings);
Console.WriteLine($"found {catalog.Count} distinct .tmod files");

List<string> targets;
var enabledPath = Path.Combine(save, "Mods", "enabled.json");
if (all || !File.Exists(enabledPath)) targets = catalog.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();
else targets = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(enabledPath)) ?? new();
Console.WriteLine($"targets: {targets.Count}{(all ? " (--all)" : "")}");

var temp = Directory.CreateTempSubdirectory("zero-extract-").FullName;
Directory.CreateDirectory(outDir);
var results = new Dictionary<string, ModResult>();
var mainDll = new Dictionary<string, string>();
var hjson = new Dictionary<string, List<(string path, string text)>>();
var resolverPaths = new Dictionary<string, (string path, Version ver)>(StringComparer.OrdinalIgnoreCase);

void AddResolver(string path, bool overrideTies = false)
{
    try
    {
        var an = AssemblyName.GetAssemblyName(path);
        var name = an.Name!;
        var ver = an.Version ?? new Version(0, 0);
        if (!resolverPaths.TryGetValue(name, out var cur) || ver > cur.ver || (overrideTies && ver == cur.ver))
            resolverPaths[name] = (path, ver);
    }
    catch { /* native or unreadable */ }
}

// runtime first (wins ties), then tML dir, Libraries
var runtimeRoot = Path.Combine(install, "dotnet", "shared", "Microsoft.NETCore.App");
string? runtimeDir = Directory.Exists(runtimeRoot)
    ? Directory.GetDirectories(runtimeRoot).OrderByDescending(d => Locator.ParseVersion(Path.GetFileName(d)) ?? new Version(0, 0)).FirstOrDefault()
    : null;
if (runtimeDir == null) { Console.Error.WriteLine("bundled runtime not found under " + runtimeRoot); return 2; }
Console.WriteLine($"runtime: {runtimeDir}");
foreach (var f in Directory.GetFiles(runtimeDir, "*.dll")) AddResolver(f);
foreach (var f in Directory.GetFiles(install, "*.dll")) AddResolver(f);
var libDir = Path.Combine(install, "Libraries");
if (Directory.Exists(libDir)) foreach (var f in Directory.EnumerateFiles(libDir, "*.dll", SearchOption.AllDirectories)) AddResolver(f);

// extract all targets
foreach (var name in targets)
{
    var r = new ModResult { Mod = name };
    results[name] = r;
    if (!catalog.TryGetValue(name, out var tmod)) { r.Errors.Add("No .tmod file found for enabled mod"); continue; }
    try
    {
        r.Version = tmod.ModVersion; r.TmlVersion = tmod.TmlVersion; r.TmodPath = tmod.FilePath;
        var dir = Path.Combine(temp, name);
        Directory.CreateDirectory(dir);
        string[] preferred = { $"{tmod.ModName}.dll", $"{tmod.ModName}.FNA.dll", $"{tmod.ModName}.XNA.dll" };
        var rootDlls = tmod.Entries.Where(e => !e.Path.Contains('/') && e.Path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var p in preferred)
        {
            var e = rootDlls.FirstOrDefault(x => x.Path.Equals(p, StringComparison.OrdinalIgnoreCase));
            if (e == null) continue;
            var path = Path.Combine(dir, e.Path);
            File.WriteAllBytes(path, tmod.ReadEntry(e));
            mainDll[name] = path;
            break;
        }
        if (!mainDll.ContainsKey(name))
            r.Errors.Add("No main dll found; root dlls: " + string.Join(",", rootDlls.Select(x => x.Path)));
        foreach (var e in tmod.Entries.Where(e => e.Path.StartsWith("lib/", StringComparison.OrdinalIgnoreCase) && e.Path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
        {
            var path = Path.Combine(dir, "lib", Path.GetFileName(e.Path));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, tmod.ReadEntry(e));
            AddResolver(path);
        }
        var hj = new List<(string, string)>();
        foreach (var e in tmod.Entries.Where(e => e.Path.EndsWith(".hjson", StringComparison.OrdinalIgnoreCase) && e.Path.Contains("en-US", StringComparison.OrdinalIgnoreCase)))
            hj.Add((e.Path, System.Text.Encoding.UTF8.GetString(tmod.ReadEntry(e)).TrimStart('\uFEFF')));
        hjson[name] = hj;
    }
    catch (Exception ex) { r.Errors.Add($"Extraction failed: {ex.GetType().Name}: {ex.Message}"); }
}
foreach (var p in mainDll.Values) AddResolver(p, overrideTies: true);

var jsonOpts = new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
var summary = new JsonArray();
try
{
    using var mlc = new MetadataLoadContext(new PathAssemblyResolver(resolverPaths.Values.Select(v => v.path)), "System.Private.CoreLib");
    var tml = mlc.LoadFromAssemblyPath(Path.Combine(install, "tModLoader.dll"));
    var modAsmNames = new HashSet<string>(mainDll.Values.Select(p => AssemblyName.GetAssemblyName(p).Name!));
    var inspector = new Inspector(modAsmNames, Inspector.ReadScopeEnum(tml, globalWarnings));
    foreach (var name in targets)
    {
        var r = results[name];
        if (mainDll.TryGetValue(name, out var dll))
        {
            try
            {
                var loc = new Dictionary<string, string>();
                foreach (var (path, text) in hjson.GetValueOrDefault(name) ?? new())
                {
                    try
                    {
                        var bn = Path.GetFileNameWithoutExtension(path);
                        var filePrefix = bn.StartsWith("en-US_", StringComparison.OrdinalIgnoreCase) ? bn[6..] : bn.StartsWith("Mods.", StringComparison.Ordinal) ? bn : "";
                        foreach (var kv in HjsonReader.Flatten(text))
                        {
                            var k = filePrefix.Length == 0 ? kv.Key : filePrefix + "." + kv.Key;
                            var pfx = $"Mods.{name}.";
                            if (k.StartsWith(pfx)) k = k[pfx.Length..];
                            loc[k] = kv.Value;
                        }
                    }
                    catch (Exception ex) { r.Warnings.Add($"hjson parse failed ({path}): {ex.Message}"); }
                }
                var asm = mlc.LoadFromAssemblyPath(dll);
                inspector.Inspect(asm, r, loc);
            }
            catch (Exception ex) { r.Errors.Add($"Mod inspection failed: {ex.GetType().Name}: {ex.Message}"); }
        }
        var o = new JsonObject
        {
            ["mod"] = r.Mod, ["version"] = r.Version, ["tmlVersion"] = r.TmlVersion, ["tmodPath"] = r.TmodPath,
            ["configs"] = r.Configs, ["warnings"] = new JsonArray(r.Warnings.Select(w => (JsonNode?)JsonValue.Create(w)).ToArray()),
            ["errors"] = new JsonArray(r.Errors.Select(w => (JsonNode?)JsonValue.Create(w)).ToArray()),
        };
        File.WriteAllText(Path.Combine(outDir, name + ".json"), o.ToJsonString(jsonOpts));
        summary.Add(new JsonObject
        {
            ["mod"] = r.Mod, ["version"] = r.Version, ["configCount"] = r.Configs.Count,
            ["clientSide"] = r.Client, ["serverSide"] = r.Server, ["unknownScope"] = r.Unknown,
            ["memberCount"] = r.Members, ["warningCount"] = r.Warnings.Count, ["errorCount"] = r.Errors.Count,
        });
        if (r.Configs.Count > 0 || r.Errors.Count > 0)
            Console.WriteLine($"{r.Mod,-32} v{r.Version,-10} configs={r.Configs.Count} (client={r.Client} server={r.Server} unk={r.Unknown}) members={r.Members} warn={r.Warnings.Count} err={r.Errors.Count}");
    }
}
finally
{
    try { Directory.Delete(temp, true); } catch { }
}
File.WriteAllText(Path.Combine(outDir, "_summary.json"), new JsonObject
{
    ["generatedUtc"] = DateTime.UtcNow.ToString("o"), ["globalWarnings"] = new JsonArray(globalWarnings.Select(w => (JsonNode?)JsonValue.Create(w)).ToArray()), ["mods"] = summary,
}.ToJsonString(jsonOpts));
Console.WriteLine($"done: {results.Count} mods, {results.Values.Count(r => r.Configs.Count > 0)} with configs, {results.Values.Sum(r => r.Errors.Count)} errors, {globalWarnings.Count} global warnings");
return 0;

static Dictionary<string, string> ParseArgs(string[] a)
{
    var d = new Dictionary<string, string>();
    for (int i = 0; i < a.Length; i++)
    {
        if (!a[i].StartsWith("--")) continue;
        var k = a[i][2..];
        d[k] = (i + 1 < a.Length && !a[i + 1].StartsWith("--")) ? a[++i] : "";
    }
    return d;
}
