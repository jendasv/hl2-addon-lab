using System.Security.Cryptography;
using AddonLab.Core.Preservation;

namespace AddonLab.Ai.Models;

public enum ModelState
{
    Missing,
    Ready,

    /// <summary>File present but size or SHA-256 differ from the catalog.</summary>
    Corrupt,
}

/// <summary>Download progress: bytes so far, total, URL in use.</summary>
public sealed record DownloadProgress(long Bytes, long Total, string Url);

/// <summary>A download that failed on every URL; <see cref="Attempts"/> = "url: reason" per mirror.</summary>
public sealed class ModelDownloadException(string modelId, IReadOnlyList<string> attempts)
    : Exception($"Download of {modelId} failed: {string.Join("; ", attempts)}")
{
    public IReadOnlyList<string> Attempts { get; } = attempts;
}

/// <summary>
/// Models in <c>C:\addonlab\out\app_models\</c> (PLAN §14). Download only on an explicit request (UI confirmation /
/// <c>al model download</c>): to <c>.part</c>, size + SHA-256 checked, then moved in place. A corrupt existing file is
/// moved away through <see cref="Preserve"/> (nothing is deleted).
/// </summary>
public sealed class ModelStore(string directory, Preserve preserve, HttpClient http)
{
    public string Directory { get; } = directory;

    public string PathOf(ModelInfo model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return Path.Combine(Directory, model.File);
    }

    public async Task<ModelState> StateAsync(ModelInfo model, CancellationToken cancellationToken)
    {
        var p = PathOf(model);
        if (!File.Exists(p))
        {
            return ModelState.Missing;
        }

        if (new FileInfo(p).Length != model.Size)
        {
            return ModelState.Corrupt;
        }

        await using var f = File.OpenRead(p);
        var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(f, cancellationToken).ConfigureAwait(false));
        return hash == model.Sha256 ? ModelState.Ready : ModelState.Corrupt;
    }

    /// <summary>Downloads (trying the URLs in order) and verifies; returns the model path.</summary>
    public async Task<string> DownloadAsync(ModelInfo model, IProgress<DownloadProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        var target = PathOf(model);
        switch (await StateAsync(model, cancellationToken).ConfigureAwait(false))
        {
            case ModelState.Ready:
                return target;
            case ModelState.Corrupt:
                preserve.MoveAway(target);
                break;
        }

        System.IO.Directory.CreateDirectory(Directory);
        var part = target + ".part";
        var attempts = new List<string>();
        foreach (var url in model.Urls)
        {
            try
            {
                await FetchAsync(url, part, model, progress, cancellationToken).ConfigureAwait(false);
                File.Move(part, target, overwrite: false);
                return target;
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or TaskCanceledException
                                       && !cancellationToken.IsCancellationRequested)
            {
                attempts.Add($"{url}: {ex.Message}");
            }
        }

        throw new ModelDownloadException(model.Id, attempts);
    }

    /// <summary>
    /// Imports a file downloaded by hand (blocked host, browser download): size + SHA-256 must match the catalog,
    /// the source is copied (left in place).
    /// </summary>
    public async Task<string> ImportAsync(ModelInfo model, string source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (new FileInfo(source).Length != model.Size)
        {
            throw new InvalidDataException($"size {new FileInfo(source).Length}/{model.Size}");
        }

        string hash;
        await using (var f = File.OpenRead(source))
        {
            hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(f, cancellationToken).ConfigureAwait(false));
        }

        if (hash != model.Sha256)
        {
            throw new InvalidDataException($"sha256 {hash}");
        }

        var target = PathOf(model);
        if (await StateAsync(model, cancellationToken).ConfigureAwait(false) == ModelState.Ready)
        {
            return target;
        }

        preserve.MoveAway(target);
        System.IO.Directory.CreateDirectory(Directory);
        File.Copy(source, target + ".part", overwrite: true);
        File.Move(target + ".part", target);
        return target;
    }

    private async Task FetchAsync(string url, string part, ModelInfo model, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long total = 0;
        await using (var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var buffer = new byte[1 << 16];
            int n;
            var last = 0L;
            while ((n = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                sha.AppendData(buffer, 0, n);
                total += n;
                if (total > model.Size)
                {
                    break;
                }

                if (total - last >= 1 << 20)
                {
                    last = total;
                    progress?.Report(new DownloadProgress(total, model.Size, url));
                }
            }
        }

        progress?.Report(new DownloadProgress(total, model.Size, url));
        var hash = Convert.ToHexStringLower(sha.GetHashAndReset());
        if (total != model.Size || hash != model.Sha256)
        {
            // the bad .part is our own temporary file – overwritten by the next attempt, never moved into place
            throw new InvalidDataException($"size {total}/{model.Size}, sha256 {hash}");
        }
    }
}
