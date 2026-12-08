namespace Zero.ConfigManager.Core.AppData;

/// <summary>Write-through temp file + replace/move helpers shared by every writer in the app.</summary>
internal static class AtomicFile
{
    public const string TempSuffix = ".zcm.tmp";

    public static string TempPathFor(string path) => path + TempSuffix;

    /// <summary>Writes <paramref name="data"/> to <c>path + .zcm.tmp</c>, flushed to disk. Returns the temp path.</summary>
    public static async Task<string> WriteTempAsync(string path, byte[] data, CancellationToken ct = default)
    {
        var tmp = TempPathFor(path);
        await using var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None,
            4096, FileOptions.WriteThrough | FileOptions.Asynchronous);
        await fs.WriteAsync(data, ct).ConfigureAwait(false);
        await fs.FlushAsync(ct).ConfigureAwait(false);
        fs.Flush(true);
        return tmp;
    }

    /// <summary>Moves the temp file over the target: File.Replace when it exists, File.Move otherwise.</summary>
    public static void Publish(string tmp, string path)
    {
        if (File.Exists(path))
            File.Replace(tmp, path, null);
        else
            File.Move(tmp, path);
    }

    public static async Task WriteAsync(string path, byte[] data, CancellationToken ct = default)
    {
        var tmp = await WriteTempAsync(path, data, ct).ConfigureAwait(false);
        try { Publish(tmp, path); }
        catch { TryDelete(tmp); throw; }
    }

    public static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>Reads a file allowing concurrent readers/writers (the game may have it open).</summary>
    public static async Task<byte[]> ReadAllBytesSharedAsync(string path, CancellationToken ct = default)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var buffer = new byte[fs.Length];
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await fs.ReadAsync(buffer.AsMemory(read), ct).ConfigureAwait(false);
            if (n == 0) { Array.Resize(ref buffer, read); break; }
            read += n;
        }
        return buffer;
    }
}
