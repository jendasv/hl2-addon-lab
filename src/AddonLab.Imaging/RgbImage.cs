using System.Security.Cryptography;

namespace AddonLab.Imaging;

/// <summary>
/// 8-bit RGB image, rows top to bottom without padding (the oracle's "rows" as one buffer).
/// <see cref="RowsSha256"/> equals the corpus <c>rows_sha</c> (SHA-256 of all rows concatenated).
/// </summary>
public sealed class RgbImage
{
    public RgbImage(int width, int height, byte[] rgb)
    {
        ArgumentNullException.ThrowIfNull(rgb);
        if (rgb.Length != width * height * 3)
        {
            throw new ArgumentException($"Expected {width * height * 3} bytes, got {rgb.Length}.", nameof(rgb));
        }

        Width = width;
        Height = height;
        Rgb = rgb;
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>R, G, B per pixel, row-major.</summary>
    public byte[] Rgb { get; }

    public ReadOnlySpan<byte> Row(int y) => Rgb.AsSpan(y * Width * 3, Width * 3);

    public string RowsSha256() => Convert.ToHexStringLower(SHA256.HashData(Rgb));
}
