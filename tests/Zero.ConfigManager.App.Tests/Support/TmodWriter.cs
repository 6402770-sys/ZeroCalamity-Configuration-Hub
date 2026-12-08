using System.Text;

namespace Zero.ConfigManager.App.Tests.Support;

/// <summary>Writes a minimal .tmod file (only the header matters to the app).</summary>
public static class TmodWriter
{
    public static string Write(string path, string name, string version, string tmlVersion = "2025.08.3.1")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var fs = File.Create(path);
        using var w = new BinaryWriter(fs, Encoding.UTF8);
        w.Write(Encoding.ASCII.GetBytes("TMOD"));
        w.Write(tmlVersion);
        w.Write(new byte[20]);
        w.Write(new byte[256]);
        w.Write(0u);
        w.Write(name);
        w.Write(version);
        w.Write(new byte[16]);
        return path;
    }
}
