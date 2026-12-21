namespace OriginalCircuit.Altium.Serialization;

/// <summary>
/// Writes a file so that a save that fails part way leaves any file already at the path as it was: the content goes to
/// a temporary file in the same folder, which replaces the target only once it has been written in full.
/// </summary>
internal static class SafeFileWriter
{
    /// <summary>
    /// Writes <paramref name="path"/> with <paramref name="write"/>. When <paramref name="overwrite"/> is false and a
    /// file already exists at the path, throws <see cref="IOException"/> without writing anything.
    /// </summary>
    public static async ValueTask WriteAsync(string path, Func<Stream, CancellationToken, ValueTask> write,
        bool overwrite = true, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(write);

        var target = Path.GetFullPath(path);
        if (!overwrite && File.Exists(target))
            throw new IOException($"The file '{target}' already exists.");

        var folder = Path.GetDirectoryName(target) ?? ".";
        var temp = Path.Combine(folder, $".{Path.GetFileName(target)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, useAsync: true))
            {
                await write(stream, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(temp, target, overwrite);
        }
        catch
        {
            try { File.Delete(temp); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>Writes <paramref name="bytes"/> to <paramref name="path"/>, replacing any file there only once written.</summary>
    public static ValueTask WriteAllBytesAsync(string path, byte[] bytes, CancellationToken cancellationToken = default) =>
        WriteAsync(path, (stream, ct) => stream.WriteAsync(bytes, ct), overwrite: true, cancellationToken);
}
