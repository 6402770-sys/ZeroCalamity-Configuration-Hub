using System.IO.Compression;
using System.Text;

namespace Zero.ConfigManager.Extractor;

public sealed record TmodEntry(string Path, int Length, int CompressedLength, long Offset);

/// <summary>Parsed .tmod header + file table. Blobs are read lazily from disk.</summary>
public sealed class TmodFile
{
    public string FilePath { get; init; } = "";
    public string TmlVersion { get; init; } = "";
    public string ModName { get; init; } = "";
    public string ModVersion { get; init; } = "";
    public List<TmodEntry> Entries { get; init; } = new();
    /// <summary>Name of the tML-version folder this file was found in (workshop), or null.</summary>
    public string? SourceFolder { get; set; }
    public string Source { get; set; } = "";

    public static TmodFile Read(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var br = new BinaryReader(fs, Encoding.UTF8);
        var magic = Encoding.ASCII.GetString(br.ReadBytes(4));
        if (magic != "TMOD") throw new InvalidDataException($"Bad magic '{magic}'");
        var tml = br.ReadString();
        br.ReadBytes(20);   // hash
        br.ReadBytes(256);  // signature
        br.ReadUInt32();    // data length
        var name = br.ReadString();
        var ver = br.ReadString();
        int count = br.ReadInt32();
        if (count < 0 || count > 1_000_000) throw new InvalidDataException($"Implausible file count {count}");
        var raw = new List<(string, int, int)>(count);
        for (int i = 0; i < count; i++)
            raw.Add((br.ReadString().Replace('\\', '/'), br.ReadInt32(), br.ReadInt32()));
        long off = fs.Position;
        var entries = new List<TmodEntry>(count);
        foreach (var (p, len, clen) in raw)
        {
            entries.Add(new TmodEntry(p, len, clen, off));
            off += clen;
        }
        return new TmodFile { FilePath = path, TmlVersion = tml, ModName = name, ModVersion = ver, Entries = entries };
    }

    public byte[] ReadEntry(TmodEntry e)
    {
        using var fs = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        fs.Position = e.Offset;
        var buf = new byte[e.CompressedLength];
        fs.ReadExactly(buf);
        if (e.CompressedLength == e.Length) return buf;
        using var ds = new DeflateStream(new MemoryStream(buf), CompressionMode.Decompress);
        var outp = new byte[e.Length];
        ds.ReadExactly(outp);
        return outp;
    }
}
