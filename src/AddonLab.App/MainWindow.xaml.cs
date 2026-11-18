using System.IO;
using System.Windows;
using System.Windows.Threading;
using AddonLab.Core.Events;
using AddonLab.Host.Contract;
using AddonLab.Host.Localization;
using AddonLab.Host.Settings;
using AddonLab.Host.Ui;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Web.WebView2.Core;

namespace AddonLab.App;

/// <summary>
/// Hosts the Vue UI. Production: <c>ui\</c> next to the exe served as <c>https://app.addonlab.local/</c>.
/// Development: set <c>ADDONLAB_UI_DEV_URL=http://localhost:5173</c> to use the Vite dev server.
/// Task images are served from <see cref="TaskQueries.TasksHost"/> and <see cref="TaskQueries.SurfacesHost"/>.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "Window lifetime ends in Closed, which disposes the fields (ShutdownAsync).")]
public partial class MainWindow : Window
{
    private const string VirtualHost = "app.addonlab.local";

    private readonly IServiceProvider _services;
    private readonly SettingsStore _store;
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private UiHost? _ui;
    private UiSession? _session;
    private AgentConsole? _console;

    public MainWindow(IServiceProvider services)
    {
        _services = services;
        _store = services.GetRequiredService<SettingsStore>();
        InitializeComponent();
        DarkTitleBar.Attach(this);
        Loaded += async (_, _) => await InitializeWebAsync();
        Closed += async (_, _) => await ShutdownAsync();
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
        // "Paste from clipboard" in the layer detail reads the clipboard: allow it for our own UI only
        core.PermissionRequested += (_, e) =>
        {
            if (e.PermissionKind == CoreWebView2PermissionKind.ClipboardRead && IsOwnUi(e.Uri))
            {
                e.State = CoreWebView2PermissionState.Allow;
            }
        };
        core.ContextMenuRequested += (_, e) => AddEditRegionItem(environment, e);
        // window title next to the icon = page title ("AddonLab Surfaces – New map surfaces…", follows the language)
        core.DocumentTitleChanged += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(core.DocumentTitle) && !core.DocumentTitle.StartsWith("https://", StringComparison.Ordinal))
            {
                Title = core.DocumentTitle;
            }
        };
        _store.Saved += (_, s) => Dispatcher.Invoke(() => PostLanguage(s.Language));

        _ui = new UiHost(json => Dispatcher.InvokeAsync(() => Web.CoreWebView2?.PostWebMessageAsJson(json)),
            _services.GetRequiredService<IEventBus>(), () => _store.Load().Language);
        _session = UiMethods.Register(_ui, _services);
        _console = ConsoleMethods.Register(_ui, _services);
        // status reads the lock file and the process list -> off the UI thread
        _statusTimer.Tick += (_, _) => _ = Task.Run(() => _ui.Post(MessageTypes.Status, _session.Status()));

        if (Directory.Exists(settings.Paths.Tasks))
        {
            core.SetVirtualHostNameToFolderMapping(TaskQueries.TasksHost, settings.Paths.Tasks, CoreWebView2HostResourceAccessKind.Allow);
        }

        var surfaces = Path.Combine(settings.Paths.AddonlabRoot, "surfaces");
        if (Directory.Exists(surfaces))
        {
            core.SetVirtualHostNameToFolderMapping(TaskQueries.SurfacesHost, surfaces, CoreWebView2HostResourceAccessKind.Allow);
        }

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
                _statusTimer.Start();
                break;
            case MessageTypes.SettingsSetLanguage:
                if (message.PayloadAs<LanguagePayload>() is { } payload && !_store.SetLanguage(payload.Language))
                {
                    // Unsupported code: tell the UI the language that is really in effect.
                    PostLanguage(_store.Load().Language);
                }

                break;
            case MessageTypes.AppQuit:
                Close();
                break;
            case MessageTypes.Rpc when _ui is not null:
                // off the UI thread: handlers do file and process work
                _ = Task.Run(() => _ui.HandleAsync(message));
                break;
        }
    }

    /// <summary>
    /// Right click on a source image (<c>&lt;stem&gt;_zdroj_NN.png</c>) → "More tools" → "Select 2:1 region…": tells the UI to
    /// open the region editor. The submenu is found by its name (contains "tools"); without it the item goes to the end.
    /// </summary>
    private void AddEditRegionItem(CoreWebView2Environment environment, CoreWebView2ContextMenuRequestedEventArgs e)
    {
        var target = e.ContextMenuTarget;
        if (!target.HasSourceUri || !Uri.TryCreate(target.SourceUri, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Host, TaskQueries.SurfacesHost, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var name = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'));
        if (!SourceName().IsMatch(name))
        {
            return;
        }

        var item = environment.CreateContextMenuItem(
            Text.Get("app.menu.editRegion", _store.Load().Language), null, CoreWebView2ContextMenuItemKind.Command);
        item.CustomItemSelected += (_, _) => Web.CoreWebView2?.PostWebMessageAsJson(
            HostMessage.Create(MessageTypes.ImageEditRegion, new EditRegionPayload(name)).ToJson());
        var tools = e.MenuItems.FirstOrDefault(i => i.Kind == CoreWebView2ContextMenuItemKind.Submenu
            && i.Name.Contains("tools", StringComparison.OrdinalIgnoreCase));
        (tools?.Children ?? e.MenuItems).Insert(0, item);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"_zdroj_\d+\.png\z", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex SourceName();

    private static bool IsOwnUi(string uri) =>
        uri.StartsWith($"https://{VirtualHost}/", StringComparison.OrdinalIgnoreCase)
        || (Environment.GetEnvironmentVariable("ADDONLAB_UI_DEV_URL") is { Length: > 0 } dev && uri.StartsWith(dev, StringComparison.OrdinalIgnoreCase));

    private void PostLanguage(string language) =>
        Web.CoreWebView2?.PostWebMessageAsJson(
            HostMessage.Create(MessageTypes.SettingsLanguage, new LanguagePayload(language)).ToJson());

    private async Task ShutdownAsync()
    {
        _statusTimer.Stop();
        _console?.Dispose(); // the agent ends with its pseudo console
        if (_session is not null)
        {
            await _session.Watch.StopAsync();
            _session.Watch.Dispose();
            _session.AutoRefine.Dispose(); // a running refinement is cancelled with the window
        }

        _ui?.Dispose();
    }
}
