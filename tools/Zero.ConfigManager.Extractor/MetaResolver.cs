using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Zero.ConfigManager.Extractor;

/// <summary>Resolves IL tokens straight from assembly metadata (MetadataLoadContext cannot resolve tokens).</summary>
public sealed class MetaResolver
{
    public sealed record Member(string Name, string DeclType, bool Local, bool IsStatic);

    static readonly Dictionary<string, MetaResolver> Cache = new(StringComparer.OrdinalIgnoreCase);
    readonly byte[] bytes;
    readonly PEReader pe;
    readonly MetadataReader r;

    MetaResolver(string path)
    {
        bytes = File.ReadAllBytes(path);
        pe = new PEReader(new MemoryStream(bytes));
        r = pe.GetMetadataReader();
    }

    public static MetaResolver For(string path)
    {
        if (!Cache.TryGetValue(path, out var m)) Cache[path] = m = new MetaResolver(path);
        return m;
    }

    public string ResolveString(int token) => r.GetUserString(MetadataTokens.UserStringHandle(token & 0x00FFFFFF));

    public Member? ResolveMember(int token)
    {
        var h = MetadataTokens.EntityHandle(token);
        switch (h.Kind)
        {
            case HandleKind.FieldDefinition:
            {
                var f = r.GetFieldDefinition((FieldDefinitionHandle)h);
                return new Member(r.GetString(f.Name), TypeName(f.GetDeclaringType()), true, (f.Attributes & FieldAttributes.Static) != 0);
            }
            case HandleKind.MethodDefinition:
            {
                var m = r.GetMethodDefinition((MethodDefinitionHandle)h);
                return new Member(r.GetString(m.Name), TypeName(m.GetDeclaringType()), true, (m.Attributes & MethodAttributes.Static) != 0);
            }
            case HandleKind.MemberReference:
            {
                var mr = r.GetMemberReference((MemberReferenceHandle)h);
                var sig = r.GetBlobBytes(mr.Signature);
                bool isStatic = sig.Length > 0 && (sig[0] & 0x20) == 0;
                return new Member(r.GetString(mr.Name), TypeName(mr.Parent), mr.Parent.Kind == HandleKind.TypeDefinition, isStatic);
            }
            case HandleKind.MethodSpecification:
            {
                var ms = r.GetMethodSpecification((MethodSpecificationHandle)h);
                return ResolveMember(MetadataTokens.GetToken(ms.Method));
            }
        }
        return null;
    }

    string TypeName(EntityHandle h)
    {
        switch (h.Kind)
        {
            case HandleKind.TypeDefinition:
            {
                var td = r.GetTypeDefinition((TypeDefinitionHandle)h);
                var name = r.GetString(td.Name);
                var decl = td.GetDeclaringType();
                if (!decl.IsNil) return TypeName(decl) + "+" + name;
                var ns = r.GetString(td.Namespace);
                return ns.Length > 0 ? ns + "." + name : name;
            }
            case HandleKind.TypeReference:
            {
                var tr = r.GetTypeReference((TypeReferenceHandle)h);
                var name = r.GetString(tr.Name);
                if (tr.ResolutionScope.Kind == HandleKind.TypeReference) return TypeName((TypeReferenceHandle)tr.ResolutionScope) + "+" + name;
                var ns = r.GetString(tr.Namespace);
                return ns.Length > 0 ? ns + "." + name : name;
            }
        }
        return "";
    }
}
