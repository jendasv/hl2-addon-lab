using System.Text.Json;
using System.Text.Json.Serialization;

namespace AddonLab.Host.Contract;

/// <summary>
/// UI → host request (<c>{ type: "rpc", payload: { id, method, params } }</c>). The host answers with
/// <see cref="RpcResult"/> under the same <c>id</c>; long operations publish <c>event</c> messages meanwhile.
/// Mirrors <c>ui/src/host/rpc.ts</c>.
/// </summary>
public sealed record RpcRequest(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("method")] string Method,
    [property: JsonPropertyName("params")] JsonElement? Params = null);

/// <summary>Error of a request: stable <c>code</c> (UI translates it) and a technical detail.</summary>
public sealed record RpcError(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("message")] string Message);

/// <summary>Host → UI answer (<c>{ type: "rpc.result", payload }</c>).</summary>
public sealed record RpcResult(
    [property: JsonPropertyName("id")] long Id,
    [property: JsonPropertyName("ok")] bool Ok,
    [property: JsonPropertyName("result")] object? Result,
    [property: JsonPropertyName("error")] RpcError? Error);

/// <summary>
/// Host → UI event of the core (<c>{ type: "event", payload }</c>): code, localized text, local time and the event's
/// parameters (<c>data</c>, camelCase properties of the event record) for UI listeners (<c>ui/src/host/events.ts</c>).
/// </summary>
public sealed record EventMessage(
    [property: JsonPropertyName("code")] string Code,
    [property: JsonPropertyName("text")] string Text,
    [property: JsonPropertyName("time")] string Time,
    [property: JsonPropertyName("data")] JsonElement? Data = null);

/// <summary>Error codes of <see cref="RpcError"/> (keys <c>rpc.error.&lt;code&gt;</c> in the UI locales).</summary>
public static class RpcErrors
{
    public const string BadRequest = "badRequest";
    public const string UnknownMethod = "unknownMethod";
    public const string NotFound = "notFound";
    public const string Failed = "failed";
}
