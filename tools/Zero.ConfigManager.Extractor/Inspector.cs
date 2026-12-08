using System.Reflection;
using System.Text.Json.Nodes;

namespace Zero.ConfigManager.Extractor;

public sealed class ModResult
{
    public string Mod = "";
    public string Version = "";
    public string TmlVersion = "";
    public string TmodPath = "";
    public JsonArray Configs = new();
    public List<string> Warnings = new();
    public List<string> Errors = new();
    public int Client, Server, Unknown, Members;
}

public sealed class Inspector
{
    const string ModConfigName = "Terraria.ModLoader.Config.ModConfig";
    readonly HashSet<string> modAssemblies;
    readonly Dictionary<int, string> scopeNames;
    ModResult res = null!;
    Dictionary<string, string> loc = new();
    string modName = "";
    readonly CtorAnalyzer ctors;

    public Inspector(HashSet<string> modAssemblyNames, Dictionary<int, string> scopeNames)
    {
        modAssemblies = modAssemblyNames;
        this.scopeNames = scopeNames;
        ctors = new CtorAnalyzer(modAssemblyNames);
    }

    public static Dictionary<int, string> ReadScopeEnum(Assembly tml, List<string> warnings)
    {
        var map = new Dictionary<int, string>();
        try
        {
            var t = tml.GetType("Terraria.ModLoader.Config.ConfigScope", true)!;
            foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Static))
                map[Convert.ToInt32(f.GetRawConstantValue())] = f.Name;
        }
        catch (Exception ex) { warnings.Add("ConfigScope enum lookup failed, assuming ServerSide=0/ClientSide=1: " + ex.Message); }
        if (map.Count == 0) { map[0] = "ServerSide"; map[1] = "ClientSide"; }
        return map;
    }

    public void Inspect(Assembly asm, ModResult r, Dictionary<string, string> localization)
    {
        res = r; loc = localization; modName = r.Mod;
        Type[] types;
        try { types = asm.GetTypes(); }
        catch (ReflectionTypeLoadException ex)
        {
            r.Errors.Add("GetTypes partial failure: " + ex.Message.Split('\n')[0]);
            foreach (var le in ex.LoaderExceptions.Where(e => e != null).Select(e => e!.Message).Distinct().Take(5))
                r.Warnings.Add("  loader: " + le);
            types = ex.Types.Where(t => t != null).ToArray()!;
        }
        foreach (var t in types)
        {
            try
            {
                if (t.IsAbstract || t.IsGenericTypeDefinition || !DerivesFromModConfig(t)) continue;
                r.Configs.Add(InspectConfig(t));
            }
            catch (Exception ex) { r.Errors.Add($"Type {t.FullName}: {ex.GetType().Name}: {ex.Message}"); }
        }
    }

    static bool DerivesFromModConfig(Type t)
    {
        for (var b = t.BaseType; b != null; b = b.BaseType)
            if (b.FullName == ModConfigName) return true;
        return false;
    }

    JsonObject InspectConfig(Type t)
    {
        string scope = "Unknown";
        try { scope = ReadScope(t); }
        catch (Exception ex) { scope = "Unknown(" + ex.Message + ")"; res.Errors.Add($"Scope of {t.FullName}: {ex.Message}"); }
        if (scope == "ClientSide") res.Client++;
        else if (scope == "ServerSide") res.Server++;
        else res.Unknown++;

        var o = new JsonObject
        {
            ["type"] = t.Name,
            ["fullName"] = t.FullName,
            ["scope"] = scope,
            ["fileName"] = $"{modName}_{t.Name}.json",
            ["displayName"] = Loc($"Configs.{t.Name}.DisplayName"),
        };
        var members = new JsonArray();
        var stack = new List<Type> { t };
        foreach (var m in GetMembers(t, isConfigRoot: true))
        {
            var n = InspectMember(m, t, stack, 1);
            if (n != null) members.Add(n);
        }
        o["members"] = members;
        return o;
    }

    string ReadScope(Type t)
    {
        for (var c = t; c != null && c.FullName != ModConfigName; c = c.BaseType)
        {
            var p = c.GetProperty("Mode", BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            var g = p?.GetMethod;
            if (g == null) continue;
            var il = g.GetMethodBody()?.GetILAsByteArray() ?? throw new InvalidOperationException("no method body");
            int k = 0;
            while (k < il.Length && il[k] == 0x00) k++; // nop
            int? val = null;
            if (k < il.Length)
            {
                byte op = il[k];
                if (op >= 0x16 && op <= 0x1E) { val = op - 0x16; k++; }          // ldc.i4.0..8
                else if (op == 0x1F && k + 1 < il.Length) { val = (sbyte)il[k + 1]; k += 2; } // ldc.i4.s
                else if (op == 0x20 && k + 4 < il.Length) { val = BitConverter.ToInt32(il, k + 1); k += 5; }
            }
            if (val != null && k < il.Length && (il[k] == 0x2A || il[k] == 0x0A)) // ret or stloc.0 (debug build)
                return scopeNames.TryGetValue(val.Value, out var nm) ? nm : $"Unknown(value {val})";
            return $"Unknown(IL {Convert.ToHexString(il)})";
        }
        return "Unknown(no Mode getter found)";
    }

    static IEnumerable<MemberInfo> GetMembers(Type t, bool isConfigRoot)
    {
        bool Skip(MemberInfo m)
        {
            var d = m.DeclaringType;
            if (d == null) return true;
            if (d.FullName == "System.Object" || d.FullName == "System.ValueType") return true;
            if (isConfigRoot && (d.FullName == ModConfigName || d.Assembly.GetName().Name == "tModLoader")) return true;
            return false;
        }
        foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Instance))
            if (!Skip(f)) yield return f;
        foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (Skip(p) || p.GetIndexParameters().Length > 0) continue;
            if (p.GetMethod is not { IsPublic: true } || p.SetMethod is not { IsPublic: true }) continue;
            yield return p;
        }
    }

    JsonObject? InspectMember(MemberInfo m, Type container, List<Type> stack, int depth)
    {
        string containerType = container.Name;
        var o = new JsonObject { ["name"] = m.Name };
        try
        {
            Type mt = m is FieldInfo fi ? fi.FieldType : ((PropertyInfo)m).PropertyType;
            o["kind"] = m is FieldInfo ? "field" : "property";
            o["clrType"] = mt.FullName ?? mt.Name;

            var attrs = new JsonArray();
            IList<CustomAttributeData> data;
            try { data = m.GetCustomAttributesData(); }
            catch (Exception ex)
            {
                res.Errors.Add($"Attributes of {containerType}.{m.Name}: {ex.Message}");
                o["error"] = "attributes: " + ex.Message;
                data = new List<CustomAttributeData>();
            }
            bool ignored = false, enumString = false;
            string? labelKey = null, tipKey = null;
            foreach (var a in data)
            {
                try
                {
                    var an = a.AttributeType.Name;
                    if (an == "JsonIgnoreAttribute") ignored = true;
                    if (a.AttributeType.Namespace == "System.Runtime.CompilerServices") continue;
                    var node = RenderAttribute(a);
                    attrs.Add(node);
                    if (an == "JsonConverterAttribute" && a.ConstructorArguments.Count > 0 &&
                        (a.ConstructorArguments[0].Value as Type)?.Name == "StringEnumConverter") enumString = true;
                    if (an == "LabelKeyAttribute" && a.ConstructorArguments.Count > 0) labelKey = a.ConstructorArguments[0].Value as string;
                    if (an == "TooltipKeyAttribute" && a.ConstructorArguments.Count > 0) tipKey = a.ConstructorArguments[0].Value as string;
                }
                catch (Exception ex) { res.Errors.Add($"Attribute on {containerType}.{m.Name}: {ex.Message}"); }
            }
            if (ignored) return null;
            o["attributes"] = attrs;

            var enumT = mt.IsEnum ? mt : (Nullable.GetUnderlyingType(mt) is { IsEnum: true } u ? u : null);
            if (enumT != null)
            {
                var vals = new JsonArray();
                foreach (var f in enumT.GetFields(BindingFlags.Public | BindingFlags.Static))
                    vals.Add(new JsonObject { ["name"] = f.Name, ["value"] = JsonValue.Create(Convert.ToInt64(f.GetRawConstantValue())) });
                o["enumValues"] = vals;
                if (!enumString)
                    enumString = enumT.GetCustomAttributesData().Any(a => a.AttributeType.Name == "JsonConverterAttribute" &&
                        a.ConstructorArguments.Count > 0 && (a.ConstructorArguments[0].Value as Type)?.Name == "StringEnumConverter");
                o["enumAsString"] = enumString;
            }

            o["label"] = LocKey(labelKey) ?? Loc($"Configs.{containerType}.{m.Name}.Label");
            o["tooltip"] = LocKey(tipKey) ?? Loc($"Configs.{containerType}.{m.Name}.Tooltip");
            o["initializer"] = ctors.Lookup(container, m);
            if (data.FirstOrDefault(a => a.AttributeType.Name == "HeaderAttribute") is { } ha && ha.ConstructorArguments.Count > 0 && ha.ConstructorArguments[0].Value is string hk)
                o["header"] = LocKey(hk) ?? Loc($"Configs.{containerType}.Headers.{hk}");

            res.Members++;
            if (depth <= 3 && IsModObjectType(mt) && !stack.Contains(mt))
            {
                var children = new JsonArray();
                stack.Add(mt);
                try
                {
                    foreach (var c in GetMembers(mt, isConfigRoot: false))
                    {
                        var n = InspectMember(c, mt, stack, depth + 1);
                        if (n != null) children.Add(n);
                    }
                }
                catch (Exception ex) { res.Errors.Add($"Children of {containerType}.{m.Name}: {ex.Message}"); o["error"] = "children: " + ex.Message; }
                finally { stack.RemoveAt(stack.Count - 1); }
                o["children"] = children;
                o["objectType"] = mt.Name;
            }
        }
        catch (Exception ex)
        {
            res.Errors.Add($"Member {containerType}.{m.Name}: {ex.GetType().Name}: {ex.Message}");
            o["error"] = ex.Message;
        }
        return o;
    }

    bool IsModObjectType(Type t)
    {
        if (t.IsEnum || t.IsPrimitive || t.IsArray || t.IsGenericType || t.IsInterface) return false;
        return modAssemblies.Contains(t.Assembly.GetName().Name ?? "");
    }

    static readonly System.Text.RegularExpressions.Regex RefRx = new(@"\{\$([^}]+)\}");

    string? Loc(string key)
    {
        if (!loc.TryGetValue(key, out var v)) return null;
        for (int i = 0; i < 5 && v.Contains("{$"); i++)
        {
            var nv = RefRx.Replace(v, m =>
            {
                var k = m.Groups[1].Value;
                var pfx = $"Mods.{modName}.";
                if (k.StartsWith(pfx)) k = k[pfx.Length..];
                return loc.TryGetValue(k, out var r) ? r : m.Value;
            });
            if (nv == v) break;
            v = nv;
        }
        return v;
    }

    string? LocKey(string? key)
    {
        if (string.IsNullOrEmpty(key)) return null;
        key = key.TrimStart('$');
        var pfx = $"Mods.{modName}.";
        if (key.StartsWith(pfx)) key = key[pfx.Length..];
        return Loc(key);
    }

    static JsonObject RenderAttribute(CustomAttributeData a)
    {
        var ctor = new JsonArray();
        foreach (var c in a.ConstructorArguments) ctor.Add(Render(c));
        var named = new JsonObject();
        foreach (var n in a.NamedArguments) named[n.MemberName] = Render(n.TypedValue);
        return new JsonObject { ["type"] = a.AttributeType.Name, ["fullName"] = a.AttributeType.FullName, ["ctorArgs"] = ctor, ["namedArgs"] = named };
    }

    static JsonNode? Render(CustomAttributeTypedArgument a)
    {
        var v = a.Value;
        if (v is CustomAttributeTypedArgument inner) return Render(inner);
        if (v == null) return null;
        if (v is Type t) return JsonValue.Create(t.FullName ?? t.Name);
        if (v is IEnumerable<CustomAttributeTypedArgument> col)
        {
            var arr = new JsonArray();
            foreach (var e in col) arr.Add(Render(e));
            return arr;
        }
        if (a.ArgumentType.IsEnum)
        {
            string? name = null;
            try
            {
                foreach (var f in a.ArgumentType.GetFields(BindingFlags.Public | BindingFlags.Static))
                    if (Equals(Convert.ToInt64(f.GetRawConstantValue()), Convert.ToInt64(v))) { name = f.Name; break; }
            }
            catch { }
            return new JsonObject { ["enum"] = a.ArgumentType.FullName, ["name"] = name, ["value"] = Convert.ToInt64(v) };
        }
        return v switch
        {
            string s => JsonValue.Create(s),
            bool b => JsonValue.Create(b),
            char c => JsonValue.Create(c.ToString()),
            float f => float.IsFinite(f) ? JsonValue.Create(f) : JsonValue.Create(f.ToString()),
            double d => double.IsFinite(d) ? JsonValue.Create(d) : JsonValue.Create(d.ToString()),
            sbyte or byte or short or ushort or int or uint or long or ulong => JsonValue.Create(Convert.ToDecimal(v)),
            _ => JsonValue.Create(v.ToString()),
        };
    }
}
