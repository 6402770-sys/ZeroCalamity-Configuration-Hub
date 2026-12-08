using System.Text;

namespace Zero.ConfigManager.Core.Discovery;

public sealed record TmodHeader(string Name, string Version, string TmlVersion);

/// <summary>Reads only the header of a .tmod file: name and version (no file table, no decompression).</summary>
public static class TmodHeaderReader
{
    private const int HashSize = 20;
    private const int SignatureSize = 256;

    public static TmodHeader? TryRead(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return TryRead(fs);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>"TMOD", string tmlVersion, 20-byte hash, 256-byte signature, uint dataLength, string name, string version.</summary>
    public static TmodHeader? TryRead(Stream stream)
    {
        try
        {
            using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
            if (reader.ReadUInt32() != 0x444F4D54) return null; // "TMOD" little endian
            var tmlVersion = reader.ReadString();
            reader.ReadBytes(HashSize);
            reader.ReadBytes(SignatureSize);
            _ = reader.ReadUInt32();
            var name = reader.ReadString();
            var version = reader.ReadString();
            return string.IsNullOrWhiteSpace(name) ? null : new TmodHeader(name, version, tmlVersion);
        }
        catch (Exception ex) when (ex is EndOfStreamException or IOException or FormatException or ArgumentException)
        {
            return null;
        }
    }
}
