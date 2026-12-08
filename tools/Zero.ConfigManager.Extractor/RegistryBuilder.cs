using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Zero.ConfigManager.Extractor;

/// <summary>`build-registry`: curation + extracted metadata -> Core/Data/registry.json (+ report, preset validation).</summary>
public static class RegistryBuilder
{
    static readonly string[] Categories = { "Graphics", "Audio", "Interface", "Accessibility", "Advanced" };
    static readonly JsonSerializerOptions WriteOpts = new()
    {
        WriteIndented = true, IndentSize = 2, NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
    static readonly UTF8Encoding Utf8 = new(false);

    sealed record Row(string Mod, string Config, string Member, string Detail);

    public static int Run(Dictionary<string, string> opts)
    {
        string extractedDir = opts.GetValueOrDefault("extracted") ?? Path.Combine("tools", "extracted");
        string curationPath = opts.GetValueOrDefault("curation") ?? Path.Combine("tools", "registry-curation.json");
        string outPath = opts.GetValueOrDefault("out") ?? Path.Combine("src", "Zero.ConfigManager.Core", "Data", "registry.json");
        string presetsPath = opts.GetValueOrDefault("presets") ?? Path.Combine("src", "Zero.ConfigManager.Core", "Data", "presets.json");

        var errors = new List<string>();
        var unsupported = new List<Row>();
        var excluded = new List<Row>();
        var notFound = new List<Row>();
        var unusedSets = new List<Row>();
        var included = new List<(string mod, string config, int count)>();
        var unknownDefaults = new List<Row>();
        var notes = new List<Row>();

        var curation = JsonNode.Parse(File.ReadAllText(curationPath, Encoding.UTF8))!.AsObject();
        string generatedUtc = "1970-01-01T00:00:00Z";
        try
        {
            var sumPath = Path.Combine(extractedDir, "_summary.json");
            if (File.Exists(sumPath))
                generatedUtc = (JsonNode.Parse(File.ReadAllText(sumPath, Encoding.UTF8))?["generatedUtc"]?.GetValue<string>() is { } g
                    && DateTime.TryParse(g, null, System.Globalization.DateTimeStyles.RoundtripKind, out var dt))
                    ? dt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'") : generatedUtc;
        }
        catch { }

        var mods = new JsonArray();
        foreach (var (modName, modNode) in curation["mods"]!.AsObject())
        {
            var modFile = Path.Combine(extractedDir, modName + ".json");
            if (!File.Exists(modFile)) { errors.Add($"{modName}: extracted file not found ({modFile})"); continue; }
            var ex = JsonNode.Parse(File.ReadAllText(modFile, Encoding.UTF8))!;
            var exConfigs = ex["configs"]!.AsArray();
            var configsOut = new JsonArray();
            foreach (var (cfgName, cfgNode) in modNode!["configs"]!.AsObject())
            {
                var exCfg = exConfigs.FirstOrDefault(c => c!["type"]!.GetValue<string>() == cfgName);
                if (exCfg == null) { errors.Add($"{modName}.{cfgName}: config type not found in extracted data"); continue; }
                var scope = exCfg["scope"]!.GetValue<string>();
                if (scope != "ClientSide") { errors.Add($"{modName}.{cfgName}: scope is {scope}, only ClientSide allowed"); continue; }
                var cfgCategory = cfgNode!["category"]?.GetValue<string>() ?? "";
                if (!Categories.Contains(cfgCategory)) { errors.Add($"{modName}.{cfgName}: invalid or missing category '{cfgCategory}'"); continue; }

                var include = (cfgNode["include"] as JsonArray)?.Select(x => x!.GetValue<string>()).ToList() ?? new() { "*" };
                var exclude = new HashSet<string>((cfgNode["exclude"] as JsonArray)?.Select(x => x!.GetValue<string>()) ?? Array.Empty<string>());
                var sets = cfgNode["set"] as JsonObject ?? new JsonObject();
                bool all = include.Contains("*");
                var explicitInc = new HashSet<string>(include.Where(i => i != "*"));
                var seenExplicit = new HashSet<string>();
                var usedSets = new HashSet<string>();

                var settings = new JsonArray();
                void Walk(JsonArray members, string prefix, bool top)
                {
                    foreach (var m in members)
                    {
                        var name = m!["name"]!.GetValue<string>();
                        var path = prefix + name;
                        var children = m["children"] as JsonArray;
                        bool isInc = explicitInc.Contains(path) || (all && top);
                        if (explicitInc.Contains(path)) seenExplicit.Add(path);
                        if (isInc)
                        {
                            if (exclude.Contains(path)) { excluded.Add(new(modName, cfgName, path, "excluded by curation")); }
                            else
                            {
                                var s = BuildSetting(m, path, cfgCategory, sets[path] as JsonObject, errors, unsupported, unknownDefaults, notes, modName, cfgName, cfgNode, errPrefix: $"{modName}.{cfgName}.{path}");
                                if (sets[path] != null) usedSets.Add(path);
                                if (s != null) settings.Add(s);
                            }
                        }
                        if (children != null) Walk(children, path + ".", false);
                    }
                }
                Walk(exCfg["members"]!.AsArray(), "", true);

                foreach (var e in explicitInc.Where(e => !seenExplicit.Contains(e))) notFound.Add(new(modName, cfgName, e, "not found in extracted data"));
                foreach (var e in exclude.Where(e => !FindPath(exCfg["members"]!.AsArray(), e))) notFound.Add(new(modName, cfgName, e, "exclude path not found"));
                foreach (var (sk, _) in sets) if (!usedSets.Contains(sk)) unusedSets.Add(new(modName, cfgName, sk, "set entry matches no included member"));

                included.Add((modName, cfgName, settings.Count));
                configsOut.Add(new JsonObject
                {
                    ["className"] = cfgName,
                    ["fileName"] = exCfg["fileName"]!.GetValue<string>(),
                    ["displayName"] = CleanLabel(exCfg["displayName"]?.GetValue<string>(), cfgName),
                    ["scope"] = "ClientSide",
                    ["settings"] = settings,
                });
            }
            mods.Add(new JsonObject
            {
                ["internalName"] = modName,
                ["displayName"] = modNode["displayName"]?.GetValue<string>() ?? Humanize(modName, false),
                ["testedVersion"] = ex["version"]!.GetValue<string>(),
                ["configs"] = configsOut,
            });
        }

        if (errors.Count > 0)
        {
            Console.Error.WriteLine("build-registry failed:");
            foreach (var e in errors) Console.Error.WriteLine("  " + e);
            return 1;
        }

        var registry = new JsonObject
        {
            ["schemaVersion"] = curation["schemaVersion"]?.GetValue<int>() ?? 1,
            ["modpackId"] = curation["modpackId"]!.GetValue<string>(),
            ["modpackName"] = curation["modpackName"]!.GetValue<string>(),
            ["generatedUtc"] = generatedUtc,
            ["mods"] = mods,
        };
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        File.WriteAllText(outPath, registry.ToJsonString(WriteOpts) + "\n", Utf8);

        int settingCount = included.Sum(i => i.count);
        WriteReport(Path.Combine(extractedDir, "_registry_report.md"), included, unsupported, excluded, notFound, unusedSets, unknownDefaults, notes, mods);
        Console.WriteLine($"registry: {mods.Count} mods, {included.Count} configs, {settingCount} settings, defaultKnown:false={unknownDefaults.Count} -> {outPath}");
        Console.WriteLine($"skipped: unsupported={unsupported.Count} excluded={excluded.Count} notFound={notFound.Count}; unused set entries={unusedSets.Count}");

        // ---- presets
        var presetErrors = ValidatePresets(presetsPath, mods, out var presetsNode);
        if (presetErrors.Count > 0)
        {
            Console.Error.WriteLine($"preset validation FAILED ({presetErrors.Count} violations):");
            foreach (var e in presetErrors) Console.Error.WriteLine("  " + e);
            return 1;
        }
        File.WriteAllText(presetsPath, presetsNode!.ToJsonString(WriteOpts) + "\n", Utf8);
        Console.WriteLine($"presets: {presetsNode.AsArray().Count} presets valid, reformatted -> {presetsPath}");
        return 0;
    }

    static bool FindPath(JsonArray members, string path)
    {
        var parts = path.Split('.');
        JsonArray? cur = members;
        JsonNode? node = null;
        foreach (var p in parts)
        {
            node = cur?.FirstOrDefault(m => m!["name"]!.GetValue<string>() == p);
            if (node == null) return false;
            cur = node["children"] as JsonArray;
        }
        return true;
    }

    // ------------------------------------------------------------------ setting
    static JsonObject? BuildSetting(JsonNode m, string path, string cfgCategory, JsonObject? set, List<string> errors,
        List<Row> unsupported, List<Row> unknownDefaults, List<Row> notes, string mod, string cfg, JsonNode cfgNode, string errPrefix)
    {
        var clr = m["clrType"]?.GetValue<string>() ?? "";
        var attrs = (m["attributes"] as JsonArray)?.Select(a => a!.AsObject()).ToList() ?? new();
        JsonObject? Attr(string n) => attrs.FirstOrDefault(a => a["type"]!.GetValue<string>() == n);
        var enumValues = m["enumValues"] as JsonArray;
        bool enumAsString = m["enumAsString"]?.GetValue<bool>() ?? false;

        string type;
        if (enumValues != null && enumValues.Count > 0 && !clr.StartsWith("System.Nullable")) type = "enum";
        else type = clr switch
        {
            "System.Boolean" => "bool",
            "System.Int32" or "System.Int64" or "System.Byte" or "System.SByte" or "System.Int16" or "System.UInt16" => "int",
            "System.Single" or "System.Double" => "float",
            "System.String" => "string",
            _ => "",
        };
        if (type == "") { unsupported.Add(new(mod, cfg, path, "unsupported type " + Regex.Replace(clr, @", [A-Za-z.]+, Version=[^]]*", ""))); return null; }

        // key (JsonPropertyName wins)
        var segs = path.Split('.');
        var jpn = Attr("JsonPropertyNameAttribute")?["ctorArgs"]?[0]?.GetValue<string>();
        if (jpn != null) segs[^1] = jpn;
        var key = string.Join('.', segs);

        // curation overrides
        string category = set?["category"]?.GetValue<string>() ?? cfgCategory;
        if (!Categories.Contains(category)) { errors.Add($"{errPrefix}: invalid category '{category}'"); return null; }
        var alsoIn = new JsonArray();
        foreach (var a in (set?["alsoIn"] as JsonArray) ?? new JsonArray())
        {
            var v = a!.GetValue<string>();
            if (!Categories.Contains(v)) errors.Add($"{errPrefix}: invalid alsoIn category '{v}'");
            else alsoIn.Add(v);
        }

        string leaf = m["name"]!.GetValue<string>();
        string label = set?["label"]?.GetValue<string>() ?? CleanLabel(m["label"]?.GetValue<string>(), leaf);
        string description = set?["description"]?.GetValue<string>() ?? CleanDescription(m["tooltip"]?.GetValue<string>());

        string? header = null;
        var ha = Attr("HeaderAttribute");
        if (ha != null)
        {
            var hk = (ha["ctorArgs"] as JsonArray)?.FirstOrDefault()?.GetValue<string>() ?? "";
            var ht = m["header"]?.GetValue<string>();
            header = !string.IsNullOrWhiteSpace(ht) ? CleanLabel(ht, hk.Split('.').Last()) : Humanize(hk.Split('.').Last(), false);
            if (string.IsNullOrWhiteSpace(header)) header = null;
        }

        // min / max / step / slider
        decimal? min = null, max = null, step = null;
        if (type == "int" && clr == "System.Byte") { min = 0; max = 255; }
        if (type is "int" or "float")
        {
            var r = Attr("RangeAttribute");
            if (r?["ctorArgs"] is JsonArray ra && ra.Count >= 2)
            {
                var lo = Num(ra[0]); var hi = Num(ra[1]);
                if (lo != null) min = lo; if (hi != null) max = hi;
            }
            if (Attr("IncrementAttribute")?["ctorArgs"] is JsonArray ia && ia.Count >= 1) step = Num(ia[0]);
            if (set?["min"] != null) min = Num(set["min"]);
            if (set?["max"] != null) max = Num(set["max"]);
        }
        bool slider = Attr("SliderAttribute") != null && type is "int" or "float";

        // options
        var options = new JsonArray();
        if (type == "enum")
        {
            foreach (var ev in enumValues!)
            {
                var n = ev!["name"]!.GetValue<string>();
                options.Add(new JsonObject
                {
                    ["value"] = enumAsString ? JsonValue.Create(n) : JsonValue.Create(ev["value"]!.GetValue<long>()),
                    ["label"] = Humanize(n, true),
                });
            }
        }
        else if (type == "string" && Attr("OptionStringsAttribute")?["ctorArgs"] is JsonArray oa)
        {
            IEnumerable<JsonNode?> items = oa.Count == 1 && oa[0] is JsonArray inner ? inner : oa;
            foreach (var s in items) if (s is JsonValue sv && sv.TryGetValue<string>(out var str)) options.Add(new JsonObject { ["value"] = str, ["label"] = str });
        }

        // default
        JsonNode? def = null; bool known = false;
        var dv = Attr("DefaultValueAttribute")?["ctorArgs"] as JsonArray;
        if (dv != null && dv.Count == 1) known = TryConvertDefault(dv[0], type, enumValues, enumAsString, clr, out def);
        string defSource = known ? "DefaultValue" : "";
        if (!known)
        {
            var ini = m["initializer"] as JsonObject;
            switch (ini?["kind"]?.GetValue<string>())
            {
                case "constant":
                    known = TryConvertDefault(ini["value"], type, enumValues, enumAsString, clr, out def, fromIl: true); defSource = "ctor IL";
                    break;
                case "none":
                    known = true; defSource = "CLR default";
                    def = type switch
                    {
                        "bool" => JsonValue.Create(false),
                        "int" => JsonValue.Create(0),
                        "float" => JsonValue.Create(0.0),
                        "string" => JsonValue.Create(""),
                        _ => EnumDefault(enumValues!, enumAsString, 0, out var d0) ? d0 : null,
                    };
                    if (def == null) { known = false; }
                    if (type == "string") notes.Add(new(mod, cfg, path, "string CLR default (null) emitted as \"\""));
                    break;
            }
        }
        if (!known) { def = null; unknownDefaults.Add(new(mod, cfg, path, $"{clr}; initializer={m["initializer"]?["kind"]?.GetValue<string>() ?? "?"}")); }

        var o = new JsonObject
        {
            ["key"] = key,
            ["label"] = label,
            ["description"] = description,
            ["header"] = header,
            ["category"] = category,
            ["alsoIn"] = alsoIn,
            ["type"] = type,
            ["clrType"] = clr,
            ["default"] = def,
            ["defaultKnown"] = known,
            ["min"] = NumNode(min, type),
            ["max"] = NumNode(max, type),
            ["step"] = NumNode(step, type),
            ["slider"] = slider,
            ["options"] = options,
            ["enumAsString"] = type == "enum" && enumAsString,
            ["reloadRequired"] = Attr("ReloadRequiredAttribute") != null,
        };
        return o;
    }

    static JsonNode? NumNode(decimal? v, string type)
    {
        if (v == null) return null;
        if (type == "int") return v == Math.Truncate(v.Value) ? JsonValue.Create((long)v.Value) : JsonValue.Create((double)v.Value);
        return JsonValue.Create(v == Math.Truncate(v.Value) ? (double)v.Value : (double)v.Value);
    }

    internal static decimal? Num(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue<JsonElement>(out var el)) return el.ValueKind == JsonValueKind.Number && el.TryGetDecimal(out var d) ? d : el.ValueKind == JsonValueKind.Number ? (decimal)el.GetDouble() : null;
        if (v.TryGetValue<decimal>(out var dd)) return dd;
        if (v.TryGetValue<double>(out var db)) return (decimal)db;
        if (v.TryGetValue<long>(out var l)) return l;
        return null;
    }

    internal static bool EnumDefault(JsonArray values, bool asString, long val, out JsonNode? node)
    {
        node = null;
        var hit = values.FirstOrDefault(e => e!["value"]!.GetValue<long>() == val);
        if (asString) { if (hit == null) return false; node = JsonValue.Create(hit["name"]!.GetValue<string>()); return true; }
        node = JsonValue.Create(val);
        return true;
    }

    internal static bool TryConvertDefault(JsonNode? src, string type, JsonArray? enumValues, bool enumAsString, string clr, out JsonNode? def, bool fromIl = false)
    {
        def = null;
        try
        {
            switch (type)
            {
                case "bool":
                    if (src is JsonValue bv && bv.TryGetValue<JsonElement>(out var be))
                    {
                        if (be.ValueKind == JsonValueKind.True) { def = JsonValue.Create(true); return true; }
                        if (be.ValueKind == JsonValueKind.False) { def = JsonValue.Create(false); return true; }
                        if (fromIl && be.ValueKind == JsonValueKind.Number) { def = JsonValue.Create(be.GetInt64() != 0); return true; }
                    }
                    else if (src is JsonValue b2)
                    {
                        if (b2.TryGetValue<bool>(out var bb)) { def = JsonValue.Create(bb); return true; }
                        if (fromIl && b2.TryGetValue<long>(out var bl)) { def = JsonValue.Create(bl != 0); return true; }
                    }
                    return false;
                case "int":
                {
                    var n = Num(src); if (n == null || n != Math.Truncate(n.Value)) return false;
                    def = JsonValue.Create((long)n.Value); return true;
                }
                case "float":
                {
                    var n = Num(src); if (n == null) return false;
                    def = JsonValue.Create((double)n.Value); return true;
                }
                case "string":
                    if (src == null) { def = JsonValue.Create(""); return true; }
                    if (src is JsonValue sv && sv.TryGetValue<string>(out var s)) { def = JsonValue.Create(s); return true; }
                    return false;
                case "enum":
                {
                    long? val = null;
                    if (src is JsonObject eo && eo["value"] != null) val = (long?)Num(eo["value"]);
                    else val = (long?)Num(src);
                    if (val == null) return false;
                    return EnumDefault(enumValues!, enumAsString, val.Value, out def);
                }
            }
        }
        catch { }
        return false;
    }

    // ------------------------------------------------------------------ text
    static readonly Regex ColorTag = new(@"\[c/[0-9A-Fa-f]{3,8}:([^\[\]]*)\]", RegexOptions.Compiled);
    static readonly Regex AnyTag = new(@"\[[A-Za-z]+(?:/[^:\]\s]*)?:[^\[\]]*\]", RegexOptions.Compiled);
    static readonly Regex Unresolved = new(@"\{\$[^}]*\}", RegexOptions.Compiled);

    static string StripTags(string s)
    {
        for (int i = 0; i < 4; i++) { var n = ColorTag.Replace(s, "$1"); if (n == s) break; s = n; }
        s = AnyTag.Replace(s, "");
        return s;
    }

    public static string CleanLabel(string? s, string fallbackName)
    {
        if (string.IsNullOrWhiteSpace(s)) return Humanize(fallbackName, false);
        if (Unresolved.IsMatch(s)) return Humanize(fallbackName, false);
        s = Regex.Replace(StripTags(s), @"\s+", " ").Trim();
        return s.Length == 0 ? Humanize(fallbackName, false) : s;
    }

    public static string CleanDescription(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        s = Unresolved.Replace(s, mt =>
        {
            var last = mt.Value[2..^1].Split('.').Last();
            return int.TryParse(last, out _) ? "" : Humanize(last, true);
        });
        s = StripTags(s).Replace("\r\n", "\n").Replace('\r', '\n');
        var lines = s.Split('\n').Select(l => Regex.Replace(l, @"[ \t\f\v]+", " ").Trim()).ToList();
        var sb = new StringBuilder();
        int blank = 0;
        foreach (var l in lines)
        {
            if (l.Length == 0) { blank++; continue; }
            if (sb.Length > 0) sb.Append(blank > 0 ? "\n\n" : "\n");
            blank = 0;
            sb.Append(l);
        }
        return sb.ToString();
    }

    static readonly Regex CamelSplit = new(@"(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", RegexOptions.Compiled);

    /// <summary>"showCursorTooltips" -> "Show cursor tooltips"; title=true: "MediumPreset" -> "Medium Preset".</summary>
    public static string Humanize(string name, bool title)
    {
        var words = name.Replace('_', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(w => CamelSplit.Split(w)).Where(w => w.Length > 0).ToList();
        if (words.Count == 0) return name;
        for (int i = 0; i < words.Count; i++)
        {
            var w = words[i];
            bool acronym = w.Length > 1 && w.All(c => char.IsUpper(c) || char.IsDigit(c));
            if (acronym) continue;
            if (title || i == 0) words[i] = char.ToUpperInvariant(w[0]) + w[1..];
            else words[i] = char.ToLowerInvariant(w[0]) + w[1..];
        }
        return string.Join(' ', words);
    }

    // ------------------------------------------------------------------ presets
    static List<string> ValidatePresets(string path, JsonArray mods, out JsonNode? node)
    {
        var errs = new List<string>();
        node = JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8).TrimStart('\uFEFF'));
        if (node is not JsonArray presets) { errs.Add("presets.json must be an array"); return errs; }
        foreach (var p in presets)
        {
            var id = p?["id"]?.GetValue<string>() ?? "?";
            foreach (var f in new[] { "id", "name", "description", "hardware", "visualSummary", "tradeoffs" })
                if (p?[f] == null) errs.Add($"preset {id}: missing '{f}'");
            var ovs = p?["overrides"] as JsonArray;
            if (ovs == null) { errs.Add($"preset {id}: missing overrides"); continue; }
            foreach (var ov in ovs)
            {
                string mod = ov?["mod"]?.GetValue<string>() ?? "", cfg = ov?["config"]?.GetValue<string>() ?? "", key = ov?["key"]?.GetValue<string>() ?? "";
                var where = $"preset {id}: {mod}/{cfg}/{key}";
                var setting = mods.FirstOrDefault(x => x!["internalName"]!.GetValue<string>() == mod)?["configs"]!.AsArray()
                    .FirstOrDefault(c => c!["className"]!.GetValue<string>() == cfg)?["settings"]!.AsArray()
                    .FirstOrDefault(s => s!["key"]!.GetValue<string>() == key);
                if (setting == null) { errs.Add($"{where}: no such setting in generated registry"); continue; }
                var val = ov!["value"];
                var type = setting["type"]!.GetValue<string>();
                if (val is not JsonValue jv || !jv.TryGetValue<JsonElement>(out var el)) { errs.Add($"{where}: value missing or not a scalar"); continue; }
                var defNode = setting["default"];
                switch (type)
                {
                    case "bool":
                        if (el.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) errs.Add($"{where}: expected bool, got {el.ValueKind}");
                        break;
                    case "int":
                    case "float":
                    {
                        if (el.ValueKind != JsonValueKind.Number) { errs.Add($"{where}: expected number, got {el.ValueKind}"); break; }
                        var d = el.GetDouble();
                        if (type == "int" && d != Math.Floor(d)) { errs.Add($"{where}: expected integer, got {el.GetRawText()}"); break; }
                        var mn = Num(setting["min"]); var mx = Num(setting["max"]);
                        bool eqDef = Num(defNode) is { } dd && (double)dd == d;
                        if (!eqDef && ((mn != null && d < (double)mn) || (mx != null && d > (double)mx)))
                            errs.Add($"{where}: value {el.GetRawText()} outside {mn?.ToString() ?? "-inf"}..{mx?.ToString() ?? "inf"}");
                        break;
                    }
                    case "enum":
                    {
                        var opts = setting["options"]!.AsArray();
                        bool asStr = setting["enumAsString"]!.GetValue<bool>();
                        if (asStr ? el.ValueKind != JsonValueKind.String : el.ValueKind != JsonValueKind.Number) { errs.Add($"{where}: wrong value kind {el.ValueKind} for enum"); break; }
                        if (!opts.Any(o => o!["value"]!.ToJsonString() == el.GetRawText() || (asStr && o["value"]!.GetValue<string>() == el.GetString())))
                            errs.Add($"{where}: {el.GetRawText()} is not a valid option");
                        break;
                    }
                    case "string":
                    {
                        if (el.ValueKind != JsonValueKind.String) { errs.Add($"{where}: expected string, got {el.ValueKind}"); break; }
                        var opts = setting["options"]!.AsArray();
                        if (opts.Count > 0 && !opts.Any(o => o!["value"]!.GetValue<string>() == el.GetString()))
                            errs.Add($"{where}: '{el.GetString()}' is not a valid option");
                        break;
                    }
                }
            }
        }
        return errs;
    }

    // ------------------------------------------------------------------ report
    static void WriteReport(string path, List<(string mod, string config, int count)> included, List<Row> unsupported, List<Row> excluded,
        List<Row> notFound, List<Row> unusedSets, List<Row> unknownDefaults, List<Row> notes, JsonArray mods)
    {
        var sb = new StringBuilder();
        string Esc(string s) => s.Replace("|", "\\|").Replace("\n", " ");
        void Table(string title, IEnumerable<Row> rows, string detailHeader)
        {
            var list = rows.ToList();
            sb.Append($"\n## {title} ({list.Count})\n\n");
            if (list.Count == 0) { sb.Append("None.\n"); return; }
            sb.Append($"| Mod | Config | Member | {detailHeader} |\n|---|---|---|---|\n");
            foreach (var r in list) sb.Append($"| {Esc(r.Mod)} | {Esc(r.Config)} | {Esc(r.Member)} | {Esc(r.Detail)} |\n");
        }
        sb.Append("# Registry generation report\n\nGenerated by `Extractor build-registry`. Do not edit.\n\n");
        sb.Append($"Totals: {mods.Count} mods, {included.Count} configs, {included.Sum(i => i.count)} settings, {unknownDefaults.Count} with `defaultKnown: false`.\n");
        sb.Append("\n## Included\n\n| Mod | Config | Settings |\n|---|---|---|\n");
        foreach (var i in included) sb.Append($"| {i.mod} | {i.config} | {i.count} |\n");
        Table("Skipped: unsupported type", unsupported, "Reason");
        Table("Skipped: excluded by curation", excluded, "Reason");
        Table("Skipped: not found", notFound, "Reason");
        Table("Curation `set` entries that matched nothing", unusedSets, "Reason");
        Table("Settings with defaultKnown: false", unknownDefaults, "Details");
        Table("Notes", notes, "Note");
        File.WriteAllText(path, sb.ToString(), Utf8);
    }
}
