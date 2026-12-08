using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json.Nodes;

namespace Zero.ConfigManager.Extractor;

/// <summary>
/// Reads the IL of a type's parameterless instance constructor and recognises the simple assignment
/// pattern <c>ldarg.0; &lt;constant&gt; [conv]; stfld/call set_X</c>. Everything else that assigns a member is "complex".
/// </summary>
public sealed class CtorAnalyzer
{
    sealed record Init(bool Complex, object? Value);
    sealed class TypeResult
    {
        public Dictionary<string, Init> Assigned = new();
        public bool AllComplex;
    }
    readonly record struct Ins(OpCode Op, long I, double D, int Token);

    static readonly Dictionary<ushort, OpCode> Ops = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.FieldType == typeof(OpCode))
        .Select(f => (OpCode)f.GetValue(null)!)
        .ToDictionary(o => (ushort)o.Value);

    readonly HashSet<string> modAssemblies;
    readonly Dictionary<Type, TypeResult> cache = new();
    // members of nested config types that some enclosing constructor assigns (e.g. this.x.Available = true)
    readonly HashSet<string> tainted = new();

    public CtorAnalyzer(HashSet<string> modAssemblyNames) { modAssemblies = modAssemblyNames; }

    public JsonObject Lookup(Type container, MemberInfo m)
    {
        var chain = new List<Type>();
        for (var c = container; c != null; c = c.BaseType)
        {
            chain.Add(c);
            if (c == m.DeclaringType || c.FullName == m.DeclaringType?.FullName) break;
        }
        foreach (var c in chain)
        {
            var r = Analyze(c);
            if (r.Assigned.TryGetValue(m.Name, out var init)) return Render(init);
            if (r.AllComplex) return Complex();
        }
        if (m.DeclaringType != null && tainted.Contains(m.DeclaringType.FullName + "::" + m.Name)) return Complex();
        return new JsonObject { ["kind"] = "none" };
    }

    static JsonObject Complex() => new() { ["kind"] = "complex" };
    static JsonObject Render(Init i)
    {
        if (i.Complex) return Complex();
        JsonNode? v = i.Value switch
        {
            null => null,
            string s => JsonValue.Create(s),
            long l => JsonValue.Create(l),
            float f => float.IsFinite(f) ? JsonValue.Create(f) : JsonValue.Create(f.ToString()),
            double d => double.IsFinite(d) ? JsonValue.Create(d) : JsonValue.Create(d.ToString()),
            _ => JsonValue.Create(i.Value.ToString()),
        };
        return new JsonObject { ["kind"] = "constant", ["value"] = v };
    }

    TypeResult Analyze(Type type)
    {
        if (cache.TryGetValue(type, out var cached)) return cached;
        var res = new TypeResult();
        cache[type] = res;
        try
        {
            var ctor = type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .FirstOrDefault(c => c.GetParameters().Length == 0);
            if (ctor == null) return res;
            var body = ctor.GetMethodBody();
            if (body == null) return res;
            var il = body.GetILAsByteArray() ?? Array.Empty<byte>();
            var ins = Parse(il, out bool ok);
            if (!ok || body.ExceptionHandlingClauses.Count > 0) { res.AllComplex = true; }
            bool branches = ins.Any(i => i.Op.OperandType is OperandType.InlineBrTarget or OperandType.ShortInlineBrTarget or OperandType.InlineSwitch);
            if (branches) res.AllComplex = true;

            var chain = new HashSet<string>();
            for (var c = type; c != null; c = c.BaseType) chain.Add(c.FullName ?? c.Name);
            var meta = MetaResolver.For(type.Assembly.Location);
            for (int i = 0; i < ins.Count; i++)
            {
                var op = ins[i].Op;
                string? target = null; string? declType = null; bool local = false;
                if (op == OpCodes.Stfld)
                {
                    var f = meta.ResolveMember(ins[i].Token);
                    if (f == null) { res.AllComplex = true; continue; }
                    target = f.Name; declType = f.DeclType; local = f.Local;
                }
                else if (op == OpCodes.Call || op == OpCodes.Callvirt)
                {
                    var mb = meta.ResolveMember(ins[i].Token);
                    if (mb == null) { res.AllComplex = true; continue; }
                    if (mb.Name == ".ctor" || mb.Name == ".cctor") continue;
                    if (mb.Name.StartsWith("set_", StringComparison.Ordinal) && !mb.IsStatic) { target = mb.Name[4..]; declType = mb.DeclType; local = mb.Local; }
                    else if (!mb.IsStatic && !mb.Name.StartsWith("get_", StringComparison.Ordinal) && chain.Contains(mb.DeclType))
                        res.AllComplex = true; // unknown instance method on this: may assign anything
                }
                if (target == null || declType == null) continue;

                var name = Normalize(target);
                if (!chain.Contains(declType))
                {
                    if (local) tainted.Add(declType + "::" + name);
                    continue;
                }
                res.Assigned[name] = branches ? new Init(true, null) : MatchConstant(ins, i, meta);
            }
        }
        catch (Exception ex) { res.AllComplex = true; if (Environment.GetEnvironmentVariable("ZDBG") != null) Console.Error.WriteLine($"ctor {type.FullName}: {ex.GetType().Name} {ex.Message}"); }
        return res;
    }

    static string Normalize(string n) => n.StartsWith('<') && n.EndsWith(">k__BackingField") ? n[1..^">k__BackingField".Length] : n;

    static Init MatchConstant(List<Ins> ins, int store, MetaResolver module)
    {
        int k = store - 1;
        if (k < 1) return new Init(true, null);
        // optional conversion
        OpCode? conv = null;
        if (IsConv(ins[k].Op)) { conv = ins[k].Op; k--; }
        if (k < 1 || !TryConstant(ins[k], module, out var val)) return new Init(true, null);
        if (ins[k - 1].Op != OpCodes.Ldarg_0) return new Init(true, null);
        if (conv != null)
        {
            try
            {
                if (conv == OpCodes.Conv_I8 || conv == OpCodes.Conv_U8) val = Convert.ToInt64(val);
                else if (conv == OpCodes.Conv_R8) val = Convert.ToDouble(val);
                else if (conv == OpCodes.Conv_R4) val = Convert.ToSingle(val);
                else return new Init(true, null);
            }
            catch { return new Init(true, null); }
        }
        return new Init(false, val);
    }

    static bool IsConv(OpCode o) => o == OpCodes.Conv_I8 || o == OpCodes.Conv_U8 || o == OpCodes.Conv_R8 || o == OpCodes.Conv_R4
        || o == OpCodes.Conv_I4 || o == OpCodes.Conv_U1 || o == OpCodes.Conv_U2 || o == OpCodes.Conv_I1 || o == OpCodes.Conv_I2;

    static bool TryConstant(Ins i, MetaResolver module, out object? val)
    {
        val = null;
        var o = i.Op;
        if (o == OpCodes.Ldnull) return true;
        if (o == OpCodes.Ldstr) { try { val = module.ResolveString(i.Token); return true; } catch { return false; } }
        if (o == OpCodes.Ldc_I4 || o == OpCodes.Ldc_I4_S || o == OpCodes.Ldc_I8 || o == OpCodes.Ldc_I4_M1
            || (o.Value >= OpCodes.Ldc_I4_0.Value && o.Value <= OpCodes.Ldc_I4_8.Value)) { val = i.I; return true; }
        if (o == OpCodes.Ldc_R4) { val = (float)i.D; return true; }
        if (o == OpCodes.Ldc_R8) { val = i.D; return true; }
        return false;
    }

    static List<Ins> Parse(byte[] il, out bool ok)
    {
        var list = new List<Ins>();
        ok = true;
        int p = 0;
        while (p < il.Length)
        {
            ushort code = il[p++];
            if (code == 0xFE)
            {
                if (p >= il.Length) { ok = false; break; }
                code = (ushort)(0xFE00 | il[p++]);
            }
            if (!Ops.TryGetValue(code, out var op)) { ok = false; break; }
            long iv = 0; double dv = 0; int tok = 0;
            try
            {
                switch (op.OperandType)
                {
                    case OperandType.InlineNone: break;
                    case OperandType.ShortInlineBrTarget: case OperandType.ShortInlineVar: p += 1; break;
                    case OperandType.ShortInlineI:
                        iv = op == OpCodes.Ldc_I4_S ? (sbyte)il[p] : il[p]; p += 1; break;
                    case OperandType.InlineVar: p += 2; break;
                    case OperandType.InlineI: iv = BitConverter.ToInt32(il, p); p += 4; break;
                    case OperandType.InlineBrTarget: p += 4; break;
                    case OperandType.InlineField: case OperandType.InlineMethod: case OperandType.InlineSig:
                    case OperandType.InlineString: case OperandType.InlineTok: case OperandType.InlineType:
                        tok = BitConverter.ToInt32(il, p); p += 4; break;
                    case OperandType.ShortInlineR: dv = BitConverter.ToSingle(il, p); p += 4; break;
                    case OperandType.InlineI8: iv = BitConverter.ToInt64(il, p); p += 8; break;
                    case OperandType.InlineR: dv = BitConverter.ToDouble(il, p); p += 8; break;
                    case OperandType.InlineSwitch: { int n = BitConverter.ToInt32(il, p); p += 4 + 4 * n; break; }
                    default: ok = false; break;
                }
            }
            catch { ok = false; }
            if (!ok) break;
            if (op == OpCodes.Ldc_I4_M1) iv = -1;
            else if (op.Value >= OpCodes.Ldc_I4_0.Value && op.Value <= OpCodes.Ldc_I4_8.Value) iv = op.Value - OpCodes.Ldc_I4_0.Value;
            list.Add(new Ins(op, iv, dv, tok));
        }
        if (p > il.Length) ok = false;
        return list;
    }
}
