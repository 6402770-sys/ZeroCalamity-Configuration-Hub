using System.Text;

namespace Zero.ConfigManager.Core.Discovery;

/// <summary>A node of a Valve KeyValues (VDF) file: either a string value or a list of key/child pairs.</summary>
public sealed class VdfNode
{
    public string? Value { get; init; }
    public List<KeyValuePair<string, VdfNode>> Children { get; } = [];
    public bool IsObject => Value is null;

    /// <summary>First child with that key (case-insensitive), or null.</summary>
    public VdfNode? this[string key]
        => Children.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase)).Value;
}

/// <summary>Small tolerant VDF parser: quoted/unquoted tokens, escapes, // comments, unbalanced input never throws.</summary>
public static class VdfParser
{
    public static VdfNode Parse(string text)
    {
        var tokens = Tokenize(text ?? "");
        var pos = 0;
        var root = new VdfNode();
        ParseBody(tokens, ref pos, root, 0);
        return root;
    }

    private enum T { Str, Open, Close }

    private static void ParseBody(List<(T Kind, string Text)> tokens, ref int pos, VdfNode into, int depth)
    {
        while (pos < tokens.Count)
        {
            var (kind, text) = tokens[pos];
            if (kind == T.Close) { pos++; if (depth > 0) return; continue; }
            if (kind == T.Open) { pos++; continue; } // stray brace
            pos++;
            if (pos >= tokens.Count) return;
            var (nextKind, nextText) = tokens[pos];
            if (nextKind == T.Open)
            {
                pos++;
                var child = new VdfNode();
                into.Children.Add(new(text, child));
                ParseBody(tokens, ref pos, child, depth + 1);
            }
            else if (nextKind == T.Str)
            {
                pos++;
                into.Children.Add(new(text, new VdfNode { Value = nextText }));
            }
            // a key followed by '}' is dropped; the loop handles the brace next
        }
    }

    private static List<(T, string)> Tokenize(string s)
    {
        var tokens = new List<(T, string)>();
        var i = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (char.IsWhiteSpace(c) || c == '\uFEFF') { i++; continue; }
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '/')
            {
                while (i < s.Length && s[i] != '\n') i++;
                continue;
            }
            if (c == '{') { tokens.Add((T.Open, "{")); i++; continue; }
            if (c == '}') { tokens.Add((T.Close, "}")); i++; continue; }
            var sb = new StringBuilder();
            if (c == '"')
            {
                i++;
                while (i < s.Length && s[i] != '"')
                {
                    if (s[i] == '\\' && i + 1 < s.Length)
                    {
                        i++;
                        sb.Append(s[i] switch { 'n' => '\n', 't' => '\t', _ => s[i] });
                    }
                    else sb.Append(s[i]);
                    i++;
                }
                i++; // closing quote (or EOF)
            }
            else
            {
                while (i < s.Length && !char.IsWhiteSpace(s[i]) && s[i] is not ('{' or '}' or '"')) sb.Append(s[i++]);
            }
            tokens.Add((T.Str, sb.ToString()));
        }
        return tokens;
    }
}
