using System.Text.Json.Serialization;
using AddonLab.Core.Deploy;
using AddonLab.Core.Install;
using AddonLab.Host.Contract;
using AddonLab.Host.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace AddonLab.Host.Ui;

/// <summary>Holder of the deploy lock as the UI shows it.</summary>
public sealed record LockInfo(
    [property: JsonPropertyName("holder")] string? Holder,
    [property: JsonPropertyName("since")] string? Since,
    [property: JsonPropertyName("material")] string? Material,
    [property: JsonPropertyName("alive")] bool Alive);

/// <summary>
/// Status line of the window: game running, deploy lock, watcher (<c>WatchBlock</c> name of the claim state, plus whether
/// this app runs it), whether an install / deploy is running in this app.
/// </summary>
public sealed record StatusInfo(
    [property: JsonPropertyName("gameRunning")] bool GameRunning,
    [property: JsonPropertyName("lock")] LockInfo? Lock,
    [property: JsonPropertyName("watcher")] string Watcher,
    [property: JsonPropertyName("watcherHere")] bool WatcherHere,
    [property: JsonPropertyName("busy")] string? Busy);

/// <summary>Images ready to install and tasks waiting for a deploy.</summary>
public sealed record InstallOverview(
    [property: JsonPropertyName("ready")] IReadOnlyList<ReadyImage> Ready,
    [property: JsonPropertyName("pending")] IReadOnlyList<string> Pending);

public sealed record ReadyImage(
    [property: JsonPropertyName("material")] string Material,
    [property: JsonPropertyName("image")] string Image,
    [property: JsonPropertyName("folder")] string Folder);

/// <summary>Proposal of the prompt refinement (<c>navrh_&lt;stem&gt;.json</c>): the proposed layer block and the agent's note.</summary>
public sealed record PromptProposal(
    [property: JsonPropertyName("block")] string? Block,
    [property: JsonPropertyName("note")] string? Note,
    [property: JsonPropertyName("applied")] string? Applied);

/// <summary>Result of <c>install.run</c> / <c>deploy.pending</c>.</summary>
public sealed record OperationResult(
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("summary")] string Summary,
    [property: JsonPropertyName("preview")] string? Preview);

/// <summary>The F7 watcher started from the GUI (same claim and log as <c>al watch</c>).</summary>
public sealed class WatchRunner(WatchContext context) : IDisposable
{
    private IDisposable? _claim;
    private IDisposable? _log;
    private CancellationTokenSource? _cts;
    private Task? _run;

    public bool Running => _run is { IsCompleted: false };

    /// <summary>Starts the watcher; null when it runs, otherwise why not (<see cref="WatchBlock"/>).</summary>
    public WatchBlock? Start()
    {
        if (Running)
        {
            return null;
        }

        var claim = context.TryClaim(out var block);
        if (claim is null)
        {
            return block;
        }

        _claim = claim;
        _log = context.WriteLegacyLog();
        _cts = new CancellationTokenSource();
        var watcher = context.Create();
        var token = _cts.Token;
        _run = Task.Run(() => watcher.RunAsync(token), token);
        return null;
    }

    public async Task StopAsync()
    {
        if (_cts is null)
        {
            return;
        }

        await _cts.CancelAsync().ConfigureAwait(false);
        try
        {
            if (_run is not null)
            {
                await _run.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }

        Release();
    }

    public void Dispose()
    {
        _cts?.Cancel();
        Release();
    }

    private void Release()
    {
        _log?.Dispose();
        _claim?.Dispose();
        _cts?.Dispose();
        (_log, _claim, _cts, _run) = (null, null, null, null);
    }
}

/// <summary>What the window keeps from <see cref="UiMethods.Register"/>: the watcher (stopped on close) and the status.</summary>
public sealed record UiSession(WatchRunner Watch, Func<StatusInfo> Status, AutoRefiner AutoRefine);

/// <summary>Default RPC methods of the GUI (contract: <c>docs/spec/ui-contract.md</c>).</summary>
public static class UiMethods
{
    /// <summary>Registers the methods; returns the session (watcher runner, status).</summary>
    public static UiSession Register(UiHost host, IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(services);
        var store = services.GetRequiredService<SettingsStore>();
        var install = services.GetRequiredService<InstallService>();
        var deploy = services.GetRequiredService<DeployService>();
        var watch = services.GetRequiredService<WatchContext>();
        var runner = new WatchRunner(watch);
        // every user action publishes an event (log + UI listeners, ui/src/host/events.ts)
        var bus = services.GetRequiredService<Core.Events.IEventBus>();

        // an image saved by the app: SurfaceImageSaved now; an installable one becomes "ready to install" only after
        // InstallService.MinAge (guard against half-written files) → ImageDetected once it is old enough (user 18 Nov)
        void Saved(string material, SavedImage saved)
        {
            bus.Publish(new Core.Install.SurfaceImageSaved(material, saved.Name, saved.Source));
            if (!saved.Source)
            {
                _ = DetectLaterAsync(saved.Path);
            }
        }

        async Task DetectLaterAsync(string image)
        {
            try
            {
                await Task.Delay(InstallService.MinAge + TimeSpan.FromMilliseconds(500), host.Closing).ConfigureAwait(false);
                install.Detect(image);
            }
            catch (OperationCanceledException)
            {
                // window closed – the next start finds the image anyway
            }
#pragma warning disable CA1031 // a failed background detection must not crash the app; a refresh finds the image later
            catch (Exception)
#pragma warning restore CA1031
            {
            }
        }
        var surfaceSwitch = services.GetRequiredService<Core.Install.SurfaceSwitch>();
        var queries = new TaskQueries(install.Paths.TasksRoot, install.Paths.Surfaces, install.Scan, services.GetRequiredService<AiContext>().NearArea,
            surfaceSwitch.Sources, new Core.Preservation.PreservingWriter(services.GetRequiredService<Core.Preservation.Preserve>()),
            services.GetRequiredService<Core.Reserve.AddonCandidates>());
        string? busy = null;
        var gate = new SemaphoreSlim(1, 1);
        string Lang() => store.Load().Language;

        StatusInfo Status()
        {
            var l = deploy.Lock.Read();
            return new StatusInfo(deploy.Game.IsRunning(), l is null ? null : new LockInfo(l.Holder, l.Since, l.Material, deploy.Lock.IsAlive(l)),
                runner.Running ? "Running" : watch.Status().ToString(), runner.Running, busy);
        }

        // one install / deploy at a time from this window (the deploy lock guards against other processes)
        async Task<OperationResult> Exclusive(string what, Func<Task<OperationResult>> run)
        {
            if (!await gate.WaitAsync(0).ConfigureAwait(false))
            {
                throw new RpcException("busy", busy ?? what);
            }

            busy = what;
            host.Post(MessageTypes.Status, Status());
            try
            {
                return await run().ConfigureAwait(false);
            }
            finally
            {
                busy = null;
                gate.Release();
                host.Post(MessageTypes.Status, Status());
            }
        }

        host.Register("status.get", (_, _) => Task.FromResult<object?>(Status()));
        host.Register("tasks.list", (_, _) => Task.FromResult<object?>(queries.List(Lang())));
        host.Register("task.detail", (p, _) =>
            Task.FromResult<object?>(queries.Detail(UiHost.Str(p, "folder"), UiHost.Str(p, "material"), Lang())
                ?? throw new RpcException(RpcErrors.NotFound, UiHost.Str(p, "material"))));
        (string Folder, string Stem) Layer(System.Text.Json.JsonElement? p)
        {
            var material = UiHost.Str(p, "material");
            var task = queries.FindTask(UiHost.Str(p, "folder"), material) ?? throw new RpcException(RpcErrors.NotFound, material);
            return (Path.GetDirectoryName(task)!, Core.Tasks.TaskFile.Load(task).Stem ?? throw new RpcException("noStem", material));
        }

        Core.Prompts.PromptRefinement Refinement() => services.GetRequiredService<AiContext>().CreateRefinement(
            new Core.Preservation.PreservingWriter(services.GetRequiredService<Core.Preservation.Preserve>()), services.GetRequiredService<TimeProvider>());

        // applied = the "pouzito" stamp, or "yes" when the layer's PROMPT block already equals the proposal (same test as Apply)
        static PromptProposal? ReadProposal(string folder, string stem)
        {
            var path = Core.Prompts.PromptRefinement.ProposalPath(folder, stem);
            if (!File.Exists(path) || Core.Py.PyJson.Parse(File.ReadAllText(path)) is not System.Text.Json.Nodes.JsonObject o)
            {
                return null;
            }

            var block = (string?)o["blok"];
            var applied = (string?)o["pouzito"];
            var prompt = Path.Combine(folder, "prompt.txt");
            if (applied is null && block is not null && (string?)o["material"] is { } material && File.Exists(prompt)
                && Core.Tasks.PromptFile.Load(prompt).FindLayer(material)?.PromptText == block)
            {
                applied = "yes";
            }

            return new PromptProposal(block, (string?)o["poznamka"], applied);
        }

        host.Register("prompt.proposal", (p, _) =>
        {
            var (folder, stem) = Layer(p);
            return Task.FromResult<object?>(ReadProposal(folder, stem));
        });
        host.Register("prompt.refine", async (p, ct) =>
        {
            var (folder, stem) = Layer(p);
            var ai = services.GetRequiredService<AiContext>();
            var agent = $"{ai.Settings.Agent.Provider}/{ai.Settings.Agent.Model}";
            try
            {
                await Refinement().RefineAsync(folder, stem, ai.Guidelines, agent, ct).ConfigureAwait(false);
            }
            catch (AddonLab.Ai.Agents.AgentCliException ex)
            {
                throw new RpcException("agent", ex.Message);
            }

            return ReadProposal(folder, stem);
        });
        host.Register("prompt.apply", (p, _) =>
        {
            var (folder, stem) = Layer(p);
            return Task.FromResult<object?>(new { outcome = Refinement().Apply(folder, stem).ToString() });
        });
        host.Register("image.save", (p, _) =>
        {
            var folder = UiHost.Str(p, "folder");
            var material = UiHost.Str(p, "material");
            var task = queries.FindTask(folder, material) ?? throw new RpcException(RpcErrors.NotFound, material);
            byte[] data;
            try
            {
                data = Convert.FromBase64String(UiHost.Str(p, "data"));
            }
            catch (FormatException)
            {
                throw new RpcException(RpcErrors.BadRequest, "data");
            }

            // "region": the crop from the region editor is always an ordinary image, never a new source
            var ratio = UiHost.Flag(p, "region") ? null : TaskQueries.Ratio(task);
            var saved = ImageSaver.Save(queries, Core.Tasks.TaskFile.Load(task).Stem ?? string.Empty, data, ratio);
            Saved(material, saved);
            return Task.FromResult<object?>(saved);
        });
        // region editor (2:1 layers): row profile of a source for the half presets, crop of the chosen 2:1 frame
        string Source(System.Text.Json.JsonElement? p, out string stem)
        {
            var task = queries.FindTask(UiHost.Str(p, "folder"), UiHost.Str(p, "material"))
                ?? throw new RpcException(RpcErrors.NotFound, UiHost.Str(p, "material"));
            stem = Core.Tasks.TaskFile.Load(task).Stem ?? string.Empty;
            var image = UiHost.Str(p, "image");
            return queries.SourcePath(stem, image) ?? throw new RpcException(RpcErrors.NotFound, image);
        }

        host.Register("image.rows", (p, _) => Task.FromResult<object?>(RegionCrop.Rows(Source(p, out var unusedStem))));
        host.Register("image.crop", (p, _) =>
        {
            var path = Source(p, out var stem);
            int N(string name) => (int)(UiHost.OptNum(p, name) ?? throw new RpcException(RpcErrors.BadRequest, name));
            var saved = RegionCrop.Crop(queries, stem, path, N("x"), N("y"), N("w"), N("h"));
            Saved(UiHost.Str(p, "material"), saved);
            return Task.FromResult<object?>(saved);
        });
        // "delete" of a generated image = move to removed\ (rule: nothing is deleted); not while an operation runs
        host.Register("image.remove", async (p, _) =>
        {
            var folder = UiHost.Str(p, "folder");
            var material = UiHost.Str(p, "material");
            var image = UiHost.Str(p, "image");
            var task = queries.FindTask(folder, material) ?? throw new RpcException(RpcErrors.NotFound, material);
            var path = queries.SurfacePath(Core.Tasks.TaskFile.Load(task).Stem ?? string.Empty, image)
                ?? throw new RpcException(RpcErrors.NotFound, image);
            var r = await Exclusive(material, () => Task.FromResult(new OperationResult("Removed",
                services.GetRequiredService<Core.Preservation.Preserve>().MoveAway(path) ?? path, null))).ConfigureAwait(false);
            bus.Publish(new Core.Install.SurfaceImageRemoved(material, image, r.Summary));
            return new { removed = image, backup = r.Summary };
        });
        host.Register("watch.start", (_, _) =>
        {
            var block = runner.Start();
            host.Post(MessageTypes.Status, Status());
            return Task.FromResult<object?>(new { started = block is null, block = block?.ToString() });
        });
        host.Register("watch.stop", async (_, _) =>
        {
            await runner.StopAsync().ConfigureAwait(false);
            host.Post(MessageTypes.Status, Status());
            return null;
        });
        host.Register("install.list", (_, _) => Task.FromResult<object?>(new InstallOverview(
            install.Scan().Select(c => new ReadyImage(c.Material, Path.GetFileName(c.Image), Path.GetFileName(Path.GetDirectoryName(c.TaskPath)!))).ToList(),
            install.Pending().Select(p => Core.Tasks.TaskFile.Load(p).Material ?? p).ToList())));
        host.Register("install.run", async (p, ct) =>
        {
            var material = UiHost.Str(p, "material");
            var task = (UiHost.OptStr(p, "folder") is { } f ? queries.FindTask(f, material) : queries.FindTask(material))
                ?? throw new RpcException(RpcErrors.NotFound, material);
            var image = UiHost.OptStr(p, "image") is { } name
                ? Path.Combine(install.Paths.Surfaces, Path.GetFileName(name))
                : install.Scan().Where(c => c.TaskPath == task).Select(c => c.Image).LastOrDefault()
                  ?? throw new RpcException("noImage", material);
            if (!File.Exists(image))
            {
                throw new RpcException(RpcErrors.NotFound, image);
            }

            return await Exclusive(material, async () =>
            {
                var r = await install.InstallAsync(task, image, UiHost.Flag(p, "processOnly"), UiHost.OptStr(p, "upscaler"), ct).ConfigureAwait(false);
                return new OperationResult(r.Status.ToString(), r.Summary, r.Preview);
            }).ConfigureAwait(false);
        });
        // card "Installed surfaces": an addon's version of the layer back in the game (images: install.run, Poly Haven: polyhaven.apply)
        host.Register("installed.reinstallAddon", async (p, ct) =>
        {
            var material = UiHost.Str(p, "material");
            var task = queries.FindTask(UiHost.Str(p, "folder"), material) ?? throw new RpcException(RpcErrors.NotFound, material);
            var addon = UiHost.Str(p, "addon");
            return await Exclusive(material, async () =>
            {
                var r = await surfaceSwitch.ReinstallAddonAsync(task, addon, ct).ConfigureAwait(false);
                return new OperationResult(r.Status.ToString(), r.Summary, r.Preview);
            }).ConfigureAwait(false);
        });
        host.Register("deploy.pending", async (_, ct) => await Exclusive("deploy", async () =>
        {
            var d = await install.DeployPendingAsync(ct).ConfigureAwait(false);
            return new OperationResult(d.Status.ToString(), d.Summary, null);
        }).ConfigureAwait(false));
        SettingsMethods.Register(host, services);
        GameMethods.Register(host, services);
        PolyHavenMethods.Register(host, services, queries, Exclusive);
        ReliefMethods.Register(host, services, queries, Exclusive);
        AddonCandidateMethods.Register(host, services, queries, Lang, Exclusive);
        var auto = new AutoRefiner(services.GetRequiredService<Core.Events.IEventBus>(), () => store.Load().Ai.Agent.AutoRefine,
            async (folder, stem, ct) =>
            {
                var ai = services.GetRequiredService<AiContext>();
                var r = Refinement();
                await r.RefineAsync(folder, stem, ai.Guidelines, $"{ai.Settings.Agent.Provider}/{ai.Settings.Agent.Model}", ct).ConfigureAwait(false);
                return r.Apply(folder, stem);
            });
        return new UiSession(runner, Status, auto);
    }
}
