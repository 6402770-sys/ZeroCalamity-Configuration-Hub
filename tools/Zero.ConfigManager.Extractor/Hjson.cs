using System.Text;

namespace Zero.ConfigManager.Extractor;

/// <summary>Tolerant best-effort Hjson reader; flattens nested objects into dotted keys -> string.</summary>
public sealed class HjsonReader
{
    readonly string s;
    int i;
    readonly Dictionary<string, string> result = new();

    HjsonReader(string text) { s = text.Replace("\r\n", "\n").TrimStart('\uFEFF'); }

    public static Dictionary<string, string> Flatten(string text)
    {
        var r = new HjsonReader(text);
        r.ParseRoot();
        return r.result;
    }

    void ParseRoot()
    {
        SkipWs();
        if (i < s.Length && s[i] == '{') { i++; ParseMembers("", true); }
        else ParseMembers("", false);
    }

    void SkipWs()
    {
        while (i < s.Length)
        {
            char c = s[i];
            if (char.IsWhiteSpace(c) || c == ',') { i++; continue; }
            if (c == '#' || (c == '/' && i + 1 < s.Length && s[i + 1] == '/')) { SkipLine(); continue; }
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '*')
            {
                int e = s.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = e < 0 ? s.Length : e + 2;
                continue;
            }
            break;
        }
    }

    void SkipLine() { while (i < s.Length && s[i] != '\n') i++; }

    void ParseMembers(string prefix, bool braced)
    {
        while (true)
        {
            SkipWs();
            if (i >= s.Length)
            {
                if (braced) throw new FormatException("Unexpected end of file inside object");
                return;
            }
            if (s[i] == '}') { i++; if (!braced) throw new FormatException($"Unexpected '}}' at {i}"); return; }
            string key = ParseKey();
            SkipWs();
            if (i >= s.Length || s[i] != ':') throw new FormatException($"Expected ':' after key '{key}' at offset {i}");
            i++;
            SkipInlineWs();
            string full = prefix.Length == 0 ? key : prefix + "." + key;
            ParseValue(full);
        }
    }

    void SkipInlineWs() { while (i < s.Length && (s[i] == ' ' || s[i] == '\t')) i++; }

    string ParseKey()
    {
        if (s[i] == '"' || s[i] == '\'') return ParseQuoted();
        int st = i;
        while (i < s.Length && s[i] != ':' && s[i] != '\n') i++;
        return s[st..i].Trim();
    }

    void ParseValue(string key)
    {
        if (i >= s.Length) { result[key] = ""; return; }
        char c = s[i];
        if (c == '{') { i++; ParseMembers(key, true); return; }
        if (c == '[') { SkipArray(); return; }
        if (c == '\'' && string.CompareOrdinal(s, i, "'''", 0, 3) == 0) { result[key] = ParseMultiline(); return; }
        if (c == '"' || c == '\'')
        {
            result[key] = ParseQuoted();
            return;
        }
        if (c == '\n')
        {
            int j = i;
            while (j < s.Length && char.IsWhiteSpace(s[j])) j++;
            if (string.CompareOrdinal(s, j, "'''", 0, 3) == 0) { i = j; result[key] = ParseMultiline(); }
            else result[key] = "";
            return;
        }
        int st = i;
        SkipLine();
        var v = s[st..i].Trim();
        if (v.EndsWith(',')) v = v[..^1].TrimEnd();
        result[key] = v;
    }

    void SkipArray()
    {
        int depth = 0;
        while (i < s.Length)
        {
            char c = s[i];
            if (c == '"' || c == '\'') { ParseQuoted(); continue; }
            if (c == '[') depth++;
            else if (c == ']') { depth--; if (depth == 0) { i++; return; } }
            i++;
        }
    }

    string ParseQuoted()
    {
        char q = s[i++];
        var sb = new StringBuilder();
        while (i < s.Length && s[i] != q)
        {
            if (s[i] == '\\' && i + 1 < s.Length)
            {
                char n = s[i + 1];
                i += 2;
                switch (n)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'u' when i + 4 <= s.Length:
                        sb.Append((char)Convert.ToInt32(s.Substring(i, 4), 16)); i += 4; break;
                    default: sb.Append(n); break;
                }
            }
            else
            {
                if (s[i] == '\n') throw new FormatException($"Unterminated string at offset {i}");
                sb.Append(s[i++]);
            }
        }
        if (i >= s.Length) throw new FormatException("Unterminated string");
        i++;
        return sb.ToString();
    }

    string ParseMultiline()
    {
        int lineStart = s.LastIndexOf('\n', Math.Max(0, i - 1)) + 1;
        int indent = 0;
        while (lineStart + indent < s.Length && (s[lineStart + indent] == ' ' || s[lineStart + indent] == '\t')) indent++;
        i += 3;
        int end = s.IndexOf("'''", i, StringComparison.Ordinal);
        if (end < 0) throw new FormatException("Unterminated ''' string");
        var body = s[i..end];
        i = end + 3;
        if (body.StartsWith('\n')) body = body[1..];
        var lines = body.Split('\n').Select(l =>
        {
            int k = 0;
            while (k < indent && k < l.Length && (l[k] == ' ' || l[k] == '\t')) k++;
            return l[k..];
        }).ToList();
        while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
        return string.Join("\n", lines);
    }
}
