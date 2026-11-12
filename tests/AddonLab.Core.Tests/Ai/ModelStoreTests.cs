using System.Net;
using System.Security.Cryptography;
using AddonLab.Ai.Models;
using AddonLab.Ai.Upscaling;
using AddonLab.Core.Preservation;
using AddonLab.Imaging;

namespace AddonLab.Core.Tests.Ai;

public sealed class ModelStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "addonlab_models_" + Guid.NewGuid().ToString("N"));
    private static readonly byte[] Content = [.. Enumerable.Range(0, 300_000).Select(i => (byte)(i * 7))];

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static ModelInfo Model(byte[] content) => new("test", "Test", "me", "m.onnx", content.Length,
        Convert.ToHexStringLower(SHA256.HashData(content)), "MIT", "https://l", "https://p",
        ["https://blocked.example/m.onnx", "https://mirror.example/m.onnx"], 4);

    private sealed class FakeHandler(Func<Uri, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Uri> Calls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls.Add(request.RequestUri!);
            return Task.FromResult(respond(request.RequestUri!));
        }
    }

    private ModelStore Store(FakeHandler handler) =>
        new(Path.Combine(_root, "out", "app_models"), new Preserve(new PreserveOptions(_root, Path.Combine(_root, "custom_src")), TimeProvider.System),
            new HttpClient(handler));

    [Fact]
    public async Task Download_falls_back_to_mirror_and_verifies_hash()
    {
        var handler = new FakeHandler(u => u.Host == "blocked.example"
            ? throw new HttpRequestException("reset")
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Content) });
        var store = Store(handler);
        var m = Model(Content);
        (await store.StateAsync(m, CancellationToken.None)).Should().Be(ModelState.Missing);

        var path = await store.DownloadAsync(m, null, CancellationToken.None);

        File.ReadAllBytes(path).Should().Equal(Content);
        (await store.StateAsync(m, CancellationToken.None)).Should().Be(ModelState.Ready);
        handler.Calls.Should().HaveCount(2);
        // already ready → no further request
        await store.DownloadAsync(m, null, CancellationToken.None);
        handler.Calls.Should().HaveCount(2);
    }

    [Fact]
    public async Task Wrong_content_is_rejected_and_never_moved_in_place()
    {
        var bad = (byte[])Content.Clone();
        bad[100] ^= 1;
        var store = Store(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bad) }));
        var m = Model(Content);

        var act = () => store.DownloadAsync(m, null, CancellationToken.None);

        (await act.Should().ThrowAsync<ModelDownloadException>()).Which.Attempts.Should().HaveCount(2);
        File.Exists(store.PathOf(m)).Should().BeFalse();
    }

    [Fact]
    public async Task Import_checks_hash_and_corrupt_file_is_preserved()
    {
        var store = Store(new FakeHandler(_ => throw new HttpRequestException("offline")));
        var m = Model(Content);
        Directory.CreateDirectory(store.Directory);
        File.WriteAllBytes(store.PathOf(m), new byte[Content.Length]);  // corrupt (same size)
        (await store.StateAsync(m, CancellationToken.None)).Should().Be(ModelState.Corrupt);

        var wrong = Path.Combine(_root, "wrong.onnx");
        File.WriteAllBytes(wrong, new byte[10]);
        await ((Func<Task>)(() => store.ImportAsync(m, wrong, CancellationToken.None))).Should().ThrowAsync<InvalidDataException>();

        var good = Path.Combine(_root, "good.onnx");
        File.WriteAllBytes(good, Content);
        await store.ImportAsync(m, good, CancellationToken.None);

        (await store.StateAsync(m, CancellationToken.None)).Should().Be(ModelState.Ready);
        File.Exists(good).Should().BeTrue("the source stays");
        Directory.EnumerateFiles(Path.Combine(_root, "removed"), "m.onnx", SearchOption.AllDirectories).Should().ContainSingle("corrupt file preserved");
    }

    [Fact]
    public void Catalog_has_the_default_upscaler()
    {
        var m = ModelCatalog.Find(ModelCatalog.DefaultUpscaler)!;
        m.Sha256.Should().HaveLength(64);
        m.Urls.Should().NotBeEmpty();
        m.Scale.Should().Be(4);
    }

    [Fact]
    public void Ssim_and_area_down()
    {
        var rgb = new byte[32 * 32 * 3];
        for (var i = 0; i < rgb.Length; i++)
        {
            rgb[i] = (byte)(i * 13);
        }

        var img = new RgbImage(32, 32, rgb);
        Ssim.Compute(img, img).Should().BeApproximately(1.0, 1e-12);
        var other = new RgbImage(32, 32, [.. rgb.Select(b => (byte)(255 - b))]);
        Ssim.Compute(img, other).Should().BeLessThan(0.5);

        var half = OnnxUpscaler.AreaDown(new RgbImage(2, 2, [0, 0, 0, 1, 1, 1, 2, 2, 2, 3, 3, 3]), 2);
        half.Rgb.Should().Equal(2, 2, 2);   // (0+1+2+3+2)/4 = 2 (half up)
    }
}
