using System.IO;
using System.Windows;
using AddonLab.Host.Contract;
using AddonLab.Host.Localization;
using AddonLab.Host.Settings;
using Microsoft.Web.WebView2.Core;

namespace AddonLab.App;

/// <summary>
/// Hosts the Vue UI. Production: <c>ui\</c> next to the exe served as <c>https://app.addonlab.local/</c>.
/// Development: set <c>ADDONLAB_UI_DEV_URL=http://localhost:5173</c> to use the Vite dev server.
/// </summary>
public partial class MainWindow : Window
{
    private const string VirtualHost = "app.addonlab.local";

    private readonly SettingsStore _store;

    public MainWindow(SettingsStore store)
    {
        _store = store;
        InitializeComponent();
        Loaded += async (_, _) => await InitializeWebAsync();
    }

    private async Task InitializeWebAsync()
    {
        var settings = _store.Load();
        var dataFolder = Path.Combine(settings.Paths.AddonlabRoot, "out", "app_cache", "webview2");
        var environment = await CoreWebView2Environment.CreateAsync(userDataFolder: dataFolder);
        await Web.EnsureCoreWebView2Async(environment);

        var core = Web.CoreWebView2;
        core.Settings.AreDevToolsEnabled = true;
        core.Settings.IsStatusBarEnabled = false;
        core.WebMessageReceived += OnWebMessage;
        _store.Saved += (_, s) => Dispatcher.Invoke(() => PostLanguage(s.Language));

        var devUrl = Environment.GetEnvironmentVariable("ADDONLAB_UI_DEV_URL");
        if (!string.IsNullOrEmpty(devUrl))
        {
            core.Navigate(devUrl);
            return;
        }

        var uiFolder = Path.Combine(AppContext.BaseDirectory, "ui");
        if (!File.Exists(Path.Combine(uiFolder, "index.html")))
        {
            MessageBox.Show(Text.Get("app.uiMissing", settings.Language, uiFolder), "AddonLab", MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        core.SetVirtualHostNameToFolderMapping(VirtualHost, uiFolder, CoreWebView2HostResourceAccessKind.DenyCors);
        core.Navigate($"https://{VirtualHost}/index.html");
    }

    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        var message = HostMessage.Parse(e.WebMessageAsJson);
        switch (message?.Type)
        {
            case MessageTypes.UiReady:
                PostLanguage(_store.Load().Language);
                break;
            case MessageTypes.SettingsSetLanguage:
                if (message.PayloadAs<LanguagePayload>() is { } payload && !_store.SetLanguage(payload.Language))
                {
                    // Unsupported code: tell the UI the language that is really in effect.
                    PostLanguage(_store.Load().Language);
                }

                break;
        }
    }

    private void PostLanguage(string language) =>
        Web.CoreWebView2?.PostWebMessageAsJson(
            HostMessage.Create(MessageTypes.SettingsLanguage, new LanguagePayload(language)).ToJson());
}
