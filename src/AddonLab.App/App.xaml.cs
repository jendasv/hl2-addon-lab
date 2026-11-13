using System.Windows;
using AddonLab.Host;
using AddonLab.Host.Localization;
using AddonLab.Host.Settings;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Web.WebView2.Core;

namespace AddonLab.App;

/// <summary>GUI entry: single instance (ADR-7), DI, WebView2 runtime check, main window.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1001", Justification = "WPF Application lifetime ends in OnExit, which disposes the fields.")]
public partial class App : Application
{
    private SingleInstance? _instance;
    private ServiceProvider? _services;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _services = HostServices.BuildAddonLab();
        var store = _services.GetRequiredService<SettingsStore>();
        var language = store.Load().Language;

        _instance = new SingleInstance();
        if (!_instance.IsFirst)
        {
            MessageBox.Show(Text.Get("app.alreadyRunning", language), "AddonLab", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown(1);
            return;
        }

        try
        {
            _ = CoreWebView2Environment.GetAvailableBrowserVersionString();
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show(Text.Get("app.webView2Missing", language), "AddonLab", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(2);
            return;
        }

        MainWindow = new MainWindow(_services);
        MainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _instance?.Dispose();
        _services?.Dispose();
        base.OnExit(e);
    }
}
