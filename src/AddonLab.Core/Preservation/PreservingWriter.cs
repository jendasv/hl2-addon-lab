namespace AddonLab.Core.Preservation;

/// <summary>
/// Writes a whole file without losing the previous version (project rule 1): an unchanged content is not written at
/// all; otherwise the new content goes to a temporary file next to the target, the old file is moved away by
/// <see cref="Preserve"/> and the temporary file takes its place.
/// </summary>
public sealed class PreservingWriter(Preserve preserve)
{
    /// <summary>Result of <see cref="Write"/>.</summary>
    public sealed record Result(bool Written, string? PreservedTo);

    public Result Write(string path, ReadOnlySpan<byte> content)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var full = Path.GetFullPath(path);
        if (File.Exists(full) && File.ReadAllBytes(full).AsSpan().SequenceEqual(content))
        {
            return new Result(false, null);
        }

        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var temp = full + ".tmp-" + Guid.NewGuid().ToString("N");
        using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
        {
            f.Write(content);
            f.Flush(flushToDisk: true);
        }

        string? preserved;
        try
        {
            preserved = preserve.MoveAway(full);
        }
        catch
        {
            File.Delete(temp); // our own temporary file, never user data
            throw;
        }

        File.Move(temp, full);
        return new Result(true, preserved);
    }
}
