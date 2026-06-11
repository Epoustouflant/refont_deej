using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using DeejControl.Services;
using DeejControl.ViewModels;

namespace DeejControl;

public partial class App : Application
{
    private MainViewModel? _vm;
    private MainWindow? _mainWindow;
    private TrayIcon? _tray;
    private bool _exiting;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // The app keeps running in the tray when the window is closed
            // (it must stay alive to keep listening to the device).
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            try
            {
                // Composition root: pick the audio backend for this OS, wire the orchestrator.
                var audio = AudioServiceFactory.Create();
                var osd = new AvaloniaOsdService();
                var orchestrator = new DeejOrchestrator(audio, osd);
                _vm = new MainViewModel(orchestrator);

                _mainWindow = new MainWindow { DataContext = _vm };
                _mainWindow.Closing += OnMainWindowClosing;

                SetupTray();

                _mainWindow.Show();
                _ = _vm.InitializeAsync();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Startup error: {ex}");
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    // ── Tray icon (Windows + Linux via StatusNotifierItem/AppIndicator) ──
    private void SetupTray()
    {
        WindowIcon? icon = null;
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://DeejControl/Assets/icon.png"));
            icon = new WindowIcon(stream);
        }
        catch { /* no icon is fine */ }

        var menu = new NativeMenu();
        var open = new NativeMenuItem("Open deej·studio");
        open.Click += (_, _) => ShowWindow();
        var exit = new NativeMenuItem("Exit");
        exit.Click += (_, _) => ExitApp();
        menu.Add(open);
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(exit);

        _tray = new TrayIcon
        {
            Icon = icon,
            ToolTipText = "deej·studio",
            IsVisible = true,
            Menu = menu,
        };
        _tray.Clicked += (_, _) => ShowWindow();
    }

    private void OnMainWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_exiting) return;
        // Cancel the real close — hide to tray instead.
        e.Cancel = true;
        _mainWindow?.Hide();
    }

    private void ShowWindow()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_mainWindow == null) return;
            _mainWindow.Show();
            if (_mainWindow.WindowState == WindowState.Minimized)
                _mainWindow.WindowState = WindowState.Normal;
            _mainWindow.Activate();
        });
    }

    private void ExitApp()
    {
        _exiting = true;
        if (_tray != null)
        {
            _tray.IsVisible = false;
            _tray.Dispose();
            _tray = null;
        }
        _vm?.Dispose();
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown();
    }
}
