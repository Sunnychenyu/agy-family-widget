using System.Threading;
using System.Windows;
using FamilyUsageWidget.Services;
using WidgetShared;

namespace FamilyUsageWidget;

public partial class App : System.Windows.Application
{
    private const string MutexName = @"Local\FamilyUsageWidget_SingleInstance";
    private Mutex? _singleInstanceMutex;
    private MainWindow? _mainWindow;
    private TrayIconService? _trayIcon;
    private SettingsService? _settingsService;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstanceMutex = new Mutex(true, MutexName, out bool isNewInstance);
        if (!isNewInstance)
        {
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
        };

        _settingsService = new SettingsService();
        var settings = _settingsService.Load();
        var initialTheme = ThemeManager.Parse(settings.Theme);
        ThemeManager.ApplyTheme(Resources, initialTheme);

        _mainWindow = new MainWindow(_settingsService, settings);
        _trayIcon = new TrayIconService(
            settings.IsPinnedTop,
            initialTheme,
            _settingsService.IsAutoStartEnabled());

        _trayIcon.ToggleVisibilityRequested += () => Dispatcher.Invoke(() => _mainWindow.ToggleVisibility());
        _trayIcon.TogglePinTopRequested += pin => Dispatcher.Invoke(() =>
        {
            _mainWindow.SetPinTop(pin);
            _trayIcon.UpdatePinState(pin);
        });
        _trayIcon.RefreshRequested += () => Dispatcher.Invoke(() => _ = _mainWindow.RefreshDataAsync());
        _trayIcon.SyncRequested += () => Dispatcher.Invoke(() => _ = _mainWindow.TriggerSyncAsync());
        _trayIcon.OpenWebRequested += () => Dispatcher.Invoke(() => _ = _mainWindow.OpenWebBoardAsync());
        _trayIcon.ThemeChangedRequested += theme => Dispatcher.Invoke(() =>
        {
            _mainWindow.SetTheme(theme);
            _trayIcon.UpdateThemeChecks(theme);
        });
        _trayIcon.ToggleAutoStartRequested += enabled => Dispatcher.Invoke(() =>
        {
            _settingsService.SetAutoStart(enabled);
            _trayIcon.UpdateAutoStartState(_settingsService.IsAutoStartEnabled());
        });
        _trayIcon.ExitRequested += () => Dispatcher.Invoke(ShutdownGracefully);

        _mainWindow.PinStateChanged += pin => _trayIcon.UpdatePinState(pin);
        _mainWindow.ThemeChanged += theme => _trayIcon.UpdateThemeChecks(theme);
        _mainWindow.AutoStartChanged += enabled => _trayIcon.UpdateAutoStartState(enabled);
        _mainWindow.ExitRequested += ShutdownGracefully;

        _mainWindow.Show();
    }

    private void ShutdownGracefully()
    {
        _mainWindow?.PrepareForExit();
        _trayIcon?.Dispose();
        _trayIcon = null;
        _mainWindow?.Close();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _trayIcon?.Dispose();
        _trayIcon = null;
        if (_singleInstanceMutex is not null)
        {
            try
            {
                _singleInstanceMutex.ReleaseMutex();
            }
            catch
            {
                // 忽略非持有线程释放。
            }
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
        }
        base.OnExit(e);
    }
}
