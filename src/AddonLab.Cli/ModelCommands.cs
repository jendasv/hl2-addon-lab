using System.CommandLine;
using System.Diagnostics;
using System.Globalization;
using AddonLab.Ai.Models;
using AddonLab.Host;
using AddonLab.Host.Localization;
using Microsoft.Extensions.DependencyInjection;

namespace AddonLab.Cli;

/// <summary><c>al model list</c>, <c>al model download [id] [--yes]</c>, <c>al upscale &lt;in&gt; &lt;out&gt;</c> (F5, ADR-11).</summary>
internal static class ModelCommands
{
    public static Command[] Build(IServiceProvider services, string language)
    {
        string T(string key, params object?[] a) => Text.Get(key, language, a);
        static string Mb(long b) => (b / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture);

        var list = new Command("list", T("cli.model.list.description"));
        list.SetAction(async (_, ct) =>
        {
            var ai = services.GetRequiredService<AiContext>();
            foreach (var m in ModelCatalog.All)
            {
                var state = await ai.StateAsync(m, ct);
                var current = string.Equals(m.Id, ai.Settings.UpscalerModel, StringComparison.Ordinal) ? " *" : "";
                Console.WriteLine(T(m.IsUpscayl ? "cli.model.info.upscayl" : "cli.model.info", m.Id, m.Name, m.Author, m.License, m.LicenseUrl, Mb(m.Size), m.Page) + current);
                Console.WriteLine("  " + T("cli.model.state." + state.ToString().ToLowerInvariant(), ai.LocationOf(m)));
            }

            return 0;
        });

        var id = new Argument<string?>("id") { Description = T("cli.model.download.id"), Arity = ArgumentArity.ZeroOrOne };
        var yes = new Option<bool>("--yes") { Description = T("cli.model.download.yes") };
        var download = new Command("download", T("cli.model.download.description")) { id, yes };
        download.SetAction(async (parse, ct) =>
        {
            var ai = services.GetRequiredService<AiContext>();
            var mid = parse.GetValue(id) ?? ModelCatalog.OnnxUpscaler;
            if (ModelCatalog.Find(mid) is not { } m)
            {
                await Console.Error.WriteLineAsync(T("error.model.unknown", mid));
                return 2;
            }

            if (m.IsUpscayl)
            {
                await Console.Error.WriteLineAsync(T("error.model.notDownloadable", m.Id, ai.LocationOf(m)));
                return 2;
            }

            Console.WriteLine(T("cli.model.info", m.Id, m.Name, m.Author, m.License, m.LicenseUrl, Mb(m.Size), m.Page));
            if (!parse.GetValue(yes))
            {
                Console.WriteLine(T("cli.model.confirm"));
                return 3;
            }

            var shown = -1L;
            var progress = new Progress<DownloadProgress>(p =>
            {
                var step = p.Bytes * 10 / Math.Max(1, p.Total);
                if (step != shown)
                {
                    shown = step;
                    Console.WriteLine(T("cli.model.progress", Mb(p.Bytes), Mb(p.Total), p.Url));
                }
            });
            try
            {
                var path = await ai.Models.DownloadAsync(m, progress, ct);
                Console.WriteLine(T("cli.model.downloaded", path));
                return 0;
            }
            catch (ModelDownloadException ex)
            {
                await Console.Error.WriteLineAsync(T("error.model.download", string.Join(Environment.NewLine, ex.Attempts)));
                return 1;
            }
        });

        var file = new Argument<string>("file") { Description = T("cli.model.import.file") };
        var importId = new Option<string?>("--id") { Description = T("cli.model.download.id") };
        var import = new Command("import", T("cli.model.import.description")) { file, importId };
        import.SetAction(async (parse, ct) =>
        {
            var ai = services.GetRequiredService<AiContext>();
            var mid = parse.GetValue(importId) ?? ModelCatalog.OnnxUpscaler;
            if (ModelCatalog.Find(mid) is not { } m || m.IsUpscayl)
            {
                await Console.Error.WriteLineAsync(T("error.model.unknown", mid));
                return 2;
            }

            try
            {
                Console.WriteLine(T("cli.model.downloaded", await ai.Models.ImportAsync(m, Path.GetFullPath(parse.GetValue(file)!), ct)));
                return 0;
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException)
            {
                await Console.Error.WriteLineAsync(T("error.model.import", ex.Message));
                return 1;
            }
        });

        var input = new Argument<string>("input") { Description = T("cli.upscale.input") };
        var output = new Argument<string>("output") { Description = T("cli.upscale.output") };
        var compare = new Option<string?>("--compare") { Description = T("cli.upscale.compare") };
        var upModel = new Option<string?>("--model") { Description = T("cli.upscale.model") };
        var upscale = new Command("upscale", T("cli.upscale.description")) { input, output, compare, upModel };
        upscale.SetAction(async (parse, ct) =>
        {
            var ai = services.GetRequiredService<AiContext>();
            var sw = Stopwatch.StartNew();
            try
            {
                var up = await ai.OpenUpscalerAsync(language, parse.GetValue(upModel), ct);
                var device = "Upscayl";
                if (up is AddonLab.Ai.Upscaling.OnnxUpscaler onnx)
                {
                    device = onnx.Device.ToString();
                    onnx.TileDone += (d, n) =>
                    {
                        if (d == n || d % 10 == 0)
                        {
                            Console.WriteLine(T("cli.upscale.tiles", d, n));
                        }
                    };
                }

                try
                {
                    await up.UpscaleAsync(Path.GetFullPath(parse.GetValue(input)!), Path.GetFullPath(parse.GetValue(output)!), ct);
                }
                finally
                {
                    (up as IDisposable)?.Dispose();
                }

                Console.WriteLine(T("cli.upscale.done", sw.Elapsed.TotalSeconds.ToString("0", CultureInfo.InvariantCulture), device, parse.GetValue(output)));
                if (parse.GetValue(compare) is { } reference)
                {
                    var mine = AddonLab.Imaging.Png.PngCodec.Decode(File.ReadAllBytes(Path.GetFullPath(parse.GetValue(output)!))).Rgb;
                    var other = AddonLab.Imaging.Png.PngCodec.Decode(File.ReadAllBytes(Path.GetFullPath(reference))).Rgb;
                    Console.WriteLine(T("cli.upscale.ssim", AddonLab.Imaging.Ssim.Compute(mine, other).ToString("0.0000", CultureInfo.InvariantCulture), reference));
                }
                return 0;
            }
            catch (InvalidOperationException ex)
            {
                await Console.Error.WriteLineAsync(ex.Message);
                return 1;
            }
        });

        return [new Command("model", T("cli.model.description")) { list, download, import }, upscale];
    }
}
