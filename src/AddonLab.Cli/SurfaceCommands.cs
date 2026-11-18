using System.CommandLine;
using AddonLab.Core.Preservation;
using AddonLab.Core.Surface;
using AddonLab.Host;
using AddonLab.Host.Localization;
using Microsoft.Extensions.DependencyInjection;

namespace AddonLab.Cli;

/// <summary><c>al surface build &lt;image&gt; &lt;material&gt; [--opt k=v]… [--up2 png]</c> (F4/F5, without deploy; ONNX upscaler unless --up2).</summary>
internal static class SurfaceCommands
{
    public static Command Build(IServiceProvider services, string language)
    {
        string T(string key, params object?[] a) => Text.Get(key, language, a);

        var image = new Argument<string>("image") { Description = T("cli.surface.build.image") };
        var material = new Argument<string>("material") { Description = T("cli.surface.build.material") };
        var opt = new Option<string[]>("--opt") { Description = T("cli.surface.build.option"), AllowMultipleArgumentsPerToken = false };
        var up2 = new Option<string?>("--up2") { Description = T("cli.surface.build.up2") };
        var upModel = new Option<string?>("--upscaler") { Description = T("cli.surface.build.upscaler") };
        var keepLayout = new Option<bool>("--keep-layout") { Description = T("cli.surface.build.keepLayout") };
        var build = new Command("build", T("cli.surface.build.description")) { image, material, opt, up2, upModel, keepLayout };
        build.SetAction(async (parse, ct) =>
        {
            var args = new List<string>();
            foreach (var o in parse.GetValue(opt) ?? [])
            {
                if (!o.Contains('=', StringComparison.Ordinal))
                {
                    await Console.Error.WriteLineAsync(T("error.surface.option", o));
                    return 2;
                }

                args.Add("--" + o);
            }

            var up2Path = parse.GetValue(up2);
            var own = services.GetRequiredService<GameContext>().CreateOwnSurface(
                services.GetRequiredService<Preserve>(), services.GetRequiredService<TimeProvider>(),
                up2Path is null ? services.GetRequiredService<AiContext>().CreateUpscaler(language, parse.GetValue(upModel)) : new FileUpscaler(Path.GetFullPath(up2Path)));
            try
            {
                var r = await own.RunAsync(parse.GetValue(image)!, parse.GetValue(material)!, args, ct, parse.GetValue(keepLayout));
                Console.Write(r.Log);
                Console.WriteLine(T("cli.surface.build.done", r.Color, r.FullScale ? "scale_fix_update" : "make_fixes"));
                return 0;
            }
            catch (OwnSurfaceException ex)
            {
                Console.Write(ex.Log);
                await Console.Error.WriteLineAsync(T("error.surface.failed", ex.Message));
                return 1;
            }
        });

        return new Command("surface", T("cli.surface.description")) { build };
    }

    /// <summary>Stand-in upscaler: copies an image that is already upscaled 2×.</summary>
    private sealed class FileUpscaler(string path) : IUpscaler
    {
        public Task UpscaleAsync(string input, string output, CancellationToken cancellationToken)
        {
            File.Copy(path, output, overwrite: true);
            return Task.CompletedTask;
        }
    }
}
