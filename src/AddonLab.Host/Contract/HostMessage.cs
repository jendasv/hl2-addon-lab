using System.Text.Json;
using System.Text.Json.Serialization;

namespace AddonLab.Host.Contract;

/// <summary>
/// Message exchanged with the Vue UI over WebView2 <c>postMessage</c>: <c>{ "type": "...", "payload": {...} }</c>.
/// Mirrors <c>ui/src/host/bridge.ts</c>.
/// </summary>
public sealed record HostMessage(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("payload")] JsonElement? Payload = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static HostMessage Create<T>(string type, T payload) =>
        new(type, JsonSerializer.SerializeToElement(payload, Json));

    public static HostMessage? Parse(string json)
    {
        try
        {
            var message = JsonSerializer.Deserialize<HostMessage>(json, Json);
            return message is { Type.Length: > 0 } ? message : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public T? PayloadAs<T>() => Payload is { } p ? p.Deserialize<T>(Json) : default;

    public string ToJson() => JsonSerializer.Serialize(this, Json);
}

/// <summary>Message types; keep in sync with <c>ui/src/stores/*.ts</c>.</summary>
public static class MessageTypes
{
    /// <summary>Host → UI: current language <c>{ language }</c> (on start and after any change).</summary>
    public const string SettingsLanguage = "settings.language";

    /// <summary>UI → host: user picked a language <c>{ language }</c>.</summary>
    public const string SettingsSetLanguage = "settings.setLanguage";

    /// <summary>UI → host: UI is loaded and listening.</summary>
    public const string UiReady = "ui.ready";

    /// <summary>UI → host: request <see cref="RpcRequest"/>.</summary>
    public const string Rpc = "rpc";

    /// <summary>Host → UI: answer <see cref="RpcResult"/>.</summary>
    public const string RpcResult = "rpc.result";

    /// <summary>Host → UI: core event <see cref="EventMessage"/>.</summary>
    public const string Event = "event";

    /// <summary>Host → UI: game / deploy lock / watcher state (<c>Ui.StatusInfo</c>), every 2 s and after changes.</summary>
    public const string Status = "status";

    /// <summary>
    /// Host → UI: open the region editor for the source image <c>{ name }</c> (<c>&lt;stem&gt;_zdroj_NN.png</c>), picked via
    /// right click → More tools → "Select 2:1 region…".
    /// </summary>
    public const string ImageEditRegion = "image.editRegion";

    /// <summary>UI → host: menu "Quit" – the window closes (the UI offers it only while no operation runs).</summary>
    public const string AppQuit = "app.quit";
}

/// <summary>Payload of <see cref="MessageTypes.ImageEditRegion"/>.</summary>
public sealed record EditRegionPayload([property: JsonPropertyName("name")] string Name);

/// <summary>Payload of the language messages.</summary>
public sealed record LanguagePayload([property: JsonPropertyName("language")] string Language);
