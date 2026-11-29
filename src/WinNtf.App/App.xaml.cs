using System.IO;
using System.Windows;
using WinNtf.Core;
using WinNtf.Server;

namespace WinNtf.App;

public partial class App : System.Windows.Application
{
    private SingleInstanceGuard? _singleInstance;
    private LocalHttpServer? _server;
    private DockPresenter? _presenter;
    private TrayController? _tray;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var envConfigPath = Environment.GetEnvironmentVariable("WIN_NTF_CONFIG_PATH");
        var isolated = !string.IsNullOrWhiteSpace(envConfigPath);
        _singleInstance = new SingleInstanceGuard(isolated ? envConfigPath!.Trim() : null);
        if (!_singleInstance.IsPrimaryInstance)
        {
            Shutdown();
            return;
        }

        try
        {
            Directory.SetCurrentDirectory(Path.GetDirectoryName(CurrentExecutablePath())!);

            var configPath = AppConfigStore.DefaultPath();
            var configStore = new AppConfigStore(configPath);
            var config = configStore.LoadOrCreate();
            if (!isolated)
            {
                new RegistryStartupManager().SetEnabled(config.StartOnLogin, CurrentExecutablePath());
            }

            _presenter = new DockPresenter(config, configStore);
            _server = new LocalHttpServer(
                new LocalHttpServerOptions(config.Port),
                new NotificationNormalizer(),
                _presenter);
            _ = _server.StartAsync();

            _tray = new TrayController(
                config,
                configPath,
                () => _ = _presenter.ShowAsync(new NormalizedNotification(
                    "win-ntf",
                    "Local notifier is alive",
                    NotificationVariant.Success,
                    NotificationNormalizer.DefaultColorFor(NotificationVariant.Success),
                    NotificationNormalizer.DefaultDurationMs,
                    config.DefaultPosition,
                    Persistent: false,
                    Repo: "win-ntf"), CancellationToken.None),
                () => _presenter?.DismissAll(),
                Shutdown);
        }
        catch (Exception ex)
        {
            new StartupFailureWindow(ex.Message).Show();
        }
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _presenter?.Dispose();
        _singleInstance?.Dispose();

        if (_server is not null)
        {
            await _server.DisposeAsync();
        }

        base.OnExit(e);
    }

    private static string CurrentExecutablePath() =>
        Environment.ProcessPath
        ?? throw new InvalidOperationException("Cannot resolve current executable path");
}
