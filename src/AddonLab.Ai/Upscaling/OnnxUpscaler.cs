using AddonLab.Core.Surface;
using AddonLab.Imaging;
using AddonLab.Imaging.Png;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace AddonLab.Ai.Upscaling;

/// <summary>Where inference runs.</summary>
public enum UpscaleDevice
{
    DirectMl,
    Cpu,
}

/// <summary>
/// ESRGAN-family upscaler over ONNX Runtime (ADR-5): DirectML GPU, CPU fallback. The image is processed in tiles
/// (<see cref="Tile"/> px + <see cref="Overlap"/> px context on each side, reflect padding to a multiple of
/// <see cref="Align"/>), only the tile centre is kept. A 4× model with output scale 2 is followed by a
/// 2×2 area average – like Upscayl <c>-s 2</c> with a 4× model.
/// </summary>
public sealed class OnnxUpscaler : IUpscaler, IDisposable
{
    public const int Tile = 192;
    public const int Overlap = 16;
    public const int Align = 32;

    private readonly InferenceSession _session;
    private readonly string _input;
    private readonly int _modelScale;
    private readonly int _outScale;

    public OnnxUpscaler(string modelPath, int modelScale = 4, int outScale = 2, bool allowGpu = true)
    {
        if (outScale <= 0 || modelScale % outScale != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(outScale), "Output scale must divide the model scale.");
        }

        _modelScale = modelScale;
        _outScale = outScale;
        (_session, Device) = Open(modelPath, allowGpu);
        _input = _session.InputMetadata.Keys.First();
    }

    public UpscaleDevice Device { get; }

    /// <summary>Progress of the last run: tiles done / total.</summary>
    public event Action<int, int>? TileDone;

    private static (InferenceSession, UpscaleDevice) Open(string modelPath, bool allowGpu)
    {
        if (allowGpu)
        {
            var gpu = new SessionOptions { EnableMemoryPattern = false, ExecutionMode = ExecutionMode.ORT_SEQUENTIAL, LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR };
            try
            {
                gpu.AppendExecutionProvider_DML(0);
                return (new InferenceSession(modelPath, gpu), UpscaleDevice.DirectMl);
            }
            catch (OnnxRuntimeException)
            {
                gpu.Dispose();
            }
        }

        return (new InferenceSession(modelPath, new SessionOptions { LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR }), UpscaleDevice.Cpu);
    }

    public Task UpscaleAsync(string input, string output, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            var img = PngCodec.Decode(File.ReadAllBytes(input)).Rgb;
            var up = Upscale(img, cancellationToken);
            File.WriteAllBytes(output, PngCodec.EncodeRgb(up));
        }, cancellationToken);

    public RgbImage Upscale(RgbImage img, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(img);
        int w = img.Width, h = img.Height, s = _modelScale;
        var big = new byte[w * s * h * s * 3];
        var tilesX = (w + Tile - 1) / Tile;
        var tilesY = (h + Tile - 1) / Tile;
        var done = 0;
        for (var ty = 0; ty < tilesY; ty++)
        {
            for (var tx = 0; tx < tilesX; tx++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int x0 = tx * Tile, y0 = ty * Tile;
                int cw = Math.Min(Tile, w - x0), ch = Math.Min(Tile, h - y0);
                // context window (clamped to the image), then padded by reflection to the alignment
                int cx0 = Math.Max(0, x0 - Overlap), cy0 = Math.Max(0, y0 - Overlap);
                int cx1 = Math.Min(w, x0 + cw + Overlap), cy1 = Math.Min(h, y0 + ch + Overlap);
                int iw = cx1 - cx0, ih = cy1 - cy0;
                int pw = RoundUp(iw, Align), ph = RoundUp(ih, Align);
                var tensor = new DenseTensor<float>([1, 3, ph, pw]);
                for (var y = 0; y < ph; y++)
                {
                    var sy = cy0 + Reflect(y, ih);
                    var row = img.Row(sy);
                    for (var x = 0; x < pw; x++)
                    {
                        var sx = (cx0 + Reflect(x, iw)) * 3;
                        tensor[0, 0, y, x] = row[sx] / 255f;
                        tensor[0, 1, y, x] = row[sx + 1] / 255f;
                        tensor[0, 2, y, x] = row[sx + 2] / 255f;
                    }
                }

                using var results = _session.Run([NamedOnnxValue.CreateFromTensor(_input, tensor)]);
                var o = results[0].AsTensor<float>();
                int offX = (x0 - cx0) * s, offY = (y0 - cy0) * s;
                for (var y = 0; y < ch * s; y++)
                {
                    var dst = (((y0 * s) + y) * w * s + (x0 * s)) * 3;
                    for (var x = 0; x < cw * s; x++)
                    {
                        for (var c = 0; c < 3; c++)
                        {
                            big[dst + (x * 3) + c] = ToByte(o[0, c, offY + y, offX + x]);
                        }
                    }
                }

                TileDone?.Invoke(++done, tilesX * tilesY);
            }
        }

        var result = new RgbImage(w * s, h * s, big);
        return _outScale == s ? result : AreaDown(result, s / _outScale);
    }

    /// <summary>k×k area average (integer, rounded half up).</summary>
    internal static RgbImage AreaDown(RgbImage img, int k)
    {
        ArgumentNullException.ThrowIfNull(img);
        int w = img.Width / k, h = img.Height / k, n = k * k;
        var dst = new byte[w * h * 3];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                for (var c = 0; c < 3; c++)
                {
                    var sum = 0;
                    for (var dy = 0; dy < k; dy++)
                    {
                        var row = img.Row((y * k) + dy);
                        for (var dx = 0; dx < k; dx++)
                        {
                            sum += row[(((x * k) + dx) * 3) + c];
                        }
                    }

                    dst[(((y * w) + x) * 3) + c] = (byte)((sum + (n / 2)) / n);
                }
            }
        }

        return new RgbImage(w, h, dst);
    }

    private static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);

    private static int RoundUp(int v, int a) => (v + a - 1) / a * a;

    /// <summary>Index into [0, n) with mirror reflection beyond the end (no edge repeat).</summary>
    private static int Reflect(int i, int n)
    {
        if (n == 1)
        {
            return 0;
        }

        var period = 2 * (n - 1);
        i %= period;
        return i < n ? i : period - i;
    }

    public void Dispose() => _session.Dispose();
}
