using AddonLab.Imaging;
using AddonLab.Imaging.Png;

namespace AddonLab.Core.Tests.Surface;

/// <summary>Fixed-layout edges (18 Nov, plasterwall029e): same size, the middle untouched, left and right edges meet in tone.</summary>
public sealed class EdgeMatchTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "addonlab_edge_" + Guid.NewGuid().ToString("N"));

    public EdgeMatchTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Matches_left_and_right_edges_in_place_without_changing_size_or_layout()
    {
        const int w = 200, h = 64, band = 40;
        var rgb = new byte[w * h * 3];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                // a horizontal gradient: dark left edge (60), light right edge (140) – a visible seam when tiled
                var v = (byte)(60 + (80 * x / (w - 1)));
                for (var c = 0; c < 3; c++)
                {
                    rgb[(((y * w) + x) * 3) + c] = v;
                }
            }
        }

        var src = Path.Combine(_dir, "src.png");
        var dst = Path.Combine(_dir, "dst.png");
        File.WriteAllBytes(src, PngCodec.EncodeRgb(new RgbImage(w, h, rgb)));

        EdgeMatch.Match(src, dst, band, 0).Should().Be((w, h));

        var o = PngCodec.Decode(File.ReadAllBytes(dst)).Rgb;
        int At(int x, int y) => o.Rgb[((y * w) + x) * 3];
        (o.Width, o.Height).Should().Be((w, h), "no crop, no rescale");
        for (var x = band; x < w - band; x++)
        {
            At(x, 10).Should().Be(rgb[((10 * w) + x) * 3], "the layout outside the edge bands stays pixel for pixel");
        }

        Math.Abs(At(0, 10) - At(w - 1, 10)).Should().BeLessThan(6, "the wrap seam no longer jumps 80 levels");
        // y untouched when only x is asked for
        EdgeMatch.Match(src, dst, 0, 0);
        PngCodec.Decode(File.ReadAllBytes(dst)).Rgb.Rgb.Should().Equal(rgb);
    }
}
