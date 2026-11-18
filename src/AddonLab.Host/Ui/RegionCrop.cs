using System.Text.Json.Serialization;
using AddonLab.Host.Contract;
using AddonLab.Imaging;
using AddonLab.Imaging.Png;

namespace AddonLab.Host.Ui;

/// <summary>Result of <c>image.rows</c>: source size and mean brightness of each row (0–255).</summary>
public sealed record SourceRows(
    [property: JsonPropertyName("width")] int Width,
    [property: JsonPropertyName("height")] int Height,
    [property: JsonPropertyName("rows")] IReadOnlyList<int> Rows);

/// <summary>
/// Region editor on the host: the UI shows the source <c>&lt;stem&gt;_zdroj_NN.png</c> and sends the chosen 2:1 frame; the
/// crop is cut here (exact pixels, no canvas / cross-origin issues) and saved as the next ordinary <c>&lt;stem&gt;_NN.png</c>.
/// </summary>
public static class RegionCrop
{
    /// <summary>Row profile for the half presets (the UI finds the dividing line between the two variants).</summary>
    public static SourceRows Rows(string path)
    {
        var img = Load(path).Rgb;
        var rows = new int[img.Height];
        for (var y = 0; y < img.Height; y++)
        {
            var row = img.Row(y);
            long sum = 0;
            for (var i = 0; i < row.Length; i++)
            {
                sum += row[i];
            }

            rows[y] = (int)(sum / Math.Max(1, row.Length));
        }

        return new SourceRows(img.Width, img.Height, rows);
    }

    /// <summary>
    /// Cuts <paramref name="x"/>,<paramref name="y"/>,<paramref name="w"/>×<paramref name="h"/> out of the source and saves it
    /// as the next <c>&lt;stem&gt;_NN.png</c>. The frame must lie inside the image and be 2:1 (±1 px for rounding).
    /// </summary>
    public static SavedImage Crop(TaskQueries queries, string stem, string sourcePath, int x, int y, int w, int h)
    {
        ArgumentNullException.ThrowIfNull(queries);
        var src = Load(sourcePath);
        var img = src.Rgb;
        if (w < 2 || h < 1 || x < 0 || y < 0 || x + w > img.Width || y + h > img.Height || Math.Abs(w - (2 * h)) > 1)
        {
            throw new RpcException(RpcErrors.BadRequest, $"{x},{y} {w}x{h} / {img.Width}x{img.Height}");
        }

        var rgb = new byte[w * h * 3];
        byte[]? alpha = src.Alpha is null ? null : new byte[w * h];
        for (var r = 0; r < h; r++)
        {
            img.Rgb.AsSpan((((y + r) * img.Width) + x) * 3, w * 3).CopyTo(rgb.AsSpan(r * w * 3));
            src.Alpha?.AsSpan(((y + r) * img.Width) + x, w).CopyTo(alpha.AsSpan(r * w));
        }

        var crop = new RgbImage(w, h, rgb);
        var png = alpha is null ? PngCodec.EncodeRgb(crop) : PngCodec.EncodeRgba(crop, alpha);
        return ImageSaver.Save(queries, stem, png);
    }

    private static PngImage Load(string path)
    {
        try
        {
            return PngCodec.Decode(File.ReadAllBytes(path));
        }
        catch (InvalidDataException e)
        {
            throw new RpcException("notImage", e.Message);
        }
    }
}
