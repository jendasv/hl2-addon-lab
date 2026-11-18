using System.Globalization;
using System.Text.Json;
using AddonLab.Core.Events;
using AddonLab.Host.Contract;
using AddonLab.Host.Localization;

namespace AddonLab.Host.Ui;

/// <summary>Handler of one RPC method: parameters (may be null) → JSON-serializable result.</summary>
public delegate Task<object?> RpcHandler(JsonElement? parameters, CancellationToken cancellationToken);

/// <summary>A request failed with a known reason (<see cref="RpcErrors"/> code); anything else becomes <c>failed</c>.</summary>
public sealed class RpcException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>
/// UI side of the host without WPF (testable): dispatches <c>rpc</c> messages to registered handlers, answers with
/// <c>rpc.result</c> and forwards core events as <c>event</c> messages. The <c>post</c> callback sends JSON to the UI
/// (the window marshals it to the UI thread).
/// </summary>
public sealed class UiHost : IDisposable
{
    private readonly Dictionary<string, RpcHandler> _handlers = new(StringComparer.Ordinal);
    private readonly Action<string> _post;
    private readonly IDisposable? _events;
    private readonly CancellationTokenSource _closing = new();

    public UiHost(Action<string> post, IEventBus? events = null, Func<string>? language = null, TimeProvider? time = null)
    {
        _post = post ?? throw new ArgumentNullException(nameof(post));
        var clock = time ?? TimeProvider.System;
        var lang = language ?? (() => Languages.Default);
        _events = events?.Subscribe<AppEvent>(e => Post(MessageTypes.Event,
            new EventMessage(e.Code, EventText.Format(e, lang()), clock.GetLocalNow().ToString("HH:mm:ss", CultureInfo.InvariantCulture), Data(e))));
    }

    private static readonly JsonSerializerOptions EventJson = new(JsonSerializerDefaults.Web);

    /// <summary>Parameters of an event for UI listeners; an event that does not serialize sends none (the log text stays).</summary>
    private static JsonElement? Data(AppEvent e)
    {
        try
        {
            return JsonSerializer.SerializeToElement(e, e.GetType(), EventJson);
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Cancelled when the window closes (long operations stop).</summary>
    public CancellationToken Closing => _closing.Token;

    public IReadOnlyCollection<string> Methods => _handlers.Keys;

    public UiHost Register(string method, RpcHandler handler)
    {
        _handlers[method] = handler ?? throw new ArgumentNullException(nameof(handler));
        return this;
    }

    public void Post<T>(string type, T payload) => _post(HostMessage.Create(type, payload).ToJson());

    /// <summary>Handles one <c>rpc</c> message; always answers (unless the window is closing).</summary>
    public async Task HandleAsync(HostMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        RpcRequest? request;
        try
        {
            request = message.PayloadAs<RpcRequest>();
        }
        catch (JsonException)
        {
            request = null;
        }

        if (request is null || string.IsNullOrEmpty(request.Method))
        {
            Post(MessageTypes.RpcResult, new RpcResult(request?.Id ?? 0, false, null, new RpcError(RpcErrors.BadRequest, "rpc payload")));
            return;
        }

        RpcResult result;
        if (!_handlers.TryGetValue(request.Method, out var handler))
        {
            result = new RpcResult(request.Id, false, null, new RpcError(RpcErrors.UnknownMethod, request.Method));
        }
        else
        {
            try
            {
                var value = await handler(request.Params, _closing.Token).ConfigureAwait(false);
                result = new RpcResult(request.Id, true, value, null);
            }
            catch (RpcException ex)
            {
                result = new RpcResult(request.Id, false, null, new RpcError(ex.Code, ex.Message));
            }
            catch (OperationCanceledException) when (_closing.IsCancellationRequested)
            {
                return;
            }
#pragma warning disable CA1031 // any failure of a handler is reported to the UI, the host keeps running
            catch (Exception ex)
#pragma warning restore CA1031
            {
                result = new RpcResult(request.Id, false, null, new RpcError(RpcErrors.Failed, ex.Message));
            }
        }

        Post(MessageTypes.RpcResult, result);
    }

    /// <summary>Required string parameter.</summary>
    public static string Str(JsonElement? p, string name) =>
        OptStr(p, name) ?? throw new RpcException(RpcErrors.BadRequest, name);

    public static string? OptStr(JsonElement? p, string name) =>
        p is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static double? OptNum(JsonElement? p, string name) =>
        p is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    public static bool Flag(JsonElement? p, string name) =>
        p is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    public void Dispose()
    {
        _closing.Cancel();
        _events?.Dispose();
        _closing.Dispose();
    }
}
