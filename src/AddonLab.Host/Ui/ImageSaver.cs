using System.Buffers.Binary;
using System.Text.Json.Serialization;

namespace AddonLab.Host.Ui;

/// <summary>Result of <c>image.save</c>: file name in <c>surfaces\</c>, full path, PNG size.</summary>
public sealed record SavedImage(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("path")] string Path,
    [property: JsonPropertyName("width")] int Width,
    [property: JsonPropertyName("height")] int Height);

/// <summary>
/// Saves an image pasted / dropped in the layer detail as <c>surfaces\&lt;stem&gt;_NN.png</c> under the next free number.
/// Only PNG is accepted (the UI converts other formats); nothing is ever overwritten. The file is written under a name
/// the install scan ignores and renamed when complete, so a half-written image is never picked up.
/// </summary>
public static class ImageSaver
{
    private static ReadOnlySpan<byte> Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Width and height from the IHDR chunk; null when the bytes are not a PNG.</summary>
    public static (int Width, int Height)? PngSize(ReadOnlySpan<byte> data)
    {
        if (data.Length < 24 || !data[..8].SequenceEqual(Signature) || !data.Slice(12, 4).SequenceEqual("IHDR"u8))
        {
            return null;
        }

        var w = BinaryPrimitives.ReadInt32BigEndian(data.Slice(16, 4));
        var h = BinaryPrimitives.ReadInt32BigEndian(data.Slice(20, 4));
        return w > 0 && h > 0 ? (w, h) : null;
    }

    public static SavedImage Save(TaskQueries queries, string stem, byte[] png)
    {
        ArgumentNullException.ThrowIfNull(queries);
        ArgumentNullException.ThrowIfNull(png);
        if (string.IsNullOrEmpty(stem))
        {
            throw new RpcException("noStem", stem);
        }

        var size = PngSize(png) ?? throw new RpcException("notImage", $"{png.Length} B");
        Directory.CreateDirectory(queries.SurfacesRoot);
        var tmp = Path.Combine(queries.SurfacesRoot, $".{stem}_{Guid.NewGuid():N}.part");
        File.WriteAllBytes(tmp, png);
        for (var attempt = 0; ; attempt++)
        {
            var name = queries.NextImage(stem);
            var target = Path.Combine(queries.SurfacesRoot, name);
            try
            {
                File.Move(tmp, target, overwrite: false);
                return new SavedImage(name, target, size.Width, size.Height);
            }
            catch (IOException) when (File.Exists(target) && attempt < 20)
            {
                // someone saved the same number meanwhile -> next number
            }
        }
    }
}
