using System.Diagnostics;
using AddonLab.Core.Surface;

namespace AddonLab.Ai.Upscaling;

/// <summary>
/// 2× upscale through the installed Upscayl (<c>upscayl-bin</c>, ncnn/Vulkan) – exactly what <c>own_surface.py</c> runs
/// today: <c>upscayl-bin -i in -o out -m models -n &lt;model&gt; -s 2 -f png</c>. Nothing to download (decision 13 Nov:
/// both UltraSharp V1 via Upscayl and V2 via ONNX are offered, the user picks).
/// </summary>
public sealed class UpscaylUpscaler(string resourcesDir, string modelName) : IUpscaler
{
    public string Exe => Path.Combine(resourcesDir, "bin", "upscayl-bin.exe");

    public string ModelsDir => Path.Combine(resourcesDir, "models");

    public bool Available =>
        File.Exists(Exe) && File.Exists(Path.Combine(ModelsDir, modelName + ".bin")) && File.Exists(Path.Combine(ModelsDir, modelName + ".param"));

    public ProcessStartInfo StartInfo(string input, string output)
    {
        var psi = new ProcessStartInfo(Exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in new[] { "-i", input, "-o", output, "-m", ModelsDir, "-n", modelName, "-s", "2", "-f", "png" })
        {
            psi.ArgumentList.Add(a);
        }

        return psi;
    }

    public async Task UpscaleAsync(string input, string output, CancellationToken cancellationToken)
    {
        if (!Available)
        {
            throw new FileNotFoundException($"Upscayl or model '{modelName}' not found", Exe);
        }

        using var p = Process.Start(StartInfo(input, output)) ?? throw new InvalidOperationException("upscayl-bin did not start");
        var stdout = p.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = p.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await p.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            p.Kill(entireProcessTree: true);
            throw;
        }

        var err = await stderr.ConfigureAwait(false);
        _ = await stdout.ConfigureAwait(false);
        if (p.ExitCode != 0 || !File.Exists(output))
        {
            throw new InvalidOperationException($"upscayl-bin exit {p.ExitCode}: {(err.Length > 400 ? err[^400..] : err)}");
        }
    }
}
