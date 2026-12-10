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
    private AppUpdater? _updater;
    private bool _exiting;
    // Read by the updater's worker thread: install right away only while nobody looks at the window.
    private volatile bool _windowVisible;

    // Built by StartCore() (from Program.Main, before Avalonia exists), then adopted by the UI.
    private static DeejOrchestrator? s_orchestrator;
    private static AvaloniaOsdService? s_osd;
    private static Task s_coreInit = Task.CompletedTask;

    /// <summary>
    /// Composition root for the non-UI part: picks the audio backend for this OS, wires the
    /// orchestrator and starts it (audio, config, serial loop) on a worker thread. Must not
    /// touch Avalonia — it runs before the framework is initialized.
    /// </summary>
    public static void StartCore()
    {
        try
        {
            var audio = AudioServiceFactory.Create();
            s_osd = new AvaloniaOsdService();
            s_orchestrator = new DeejOrchestrator(audio, s_osd);
            // DEEJ_DEBUG=1 mirrors the Monitor tab's log to stdout, for diagnosing a
            // headless/autostarted instance (no window to open the Monitor tab in).
            if (Environment.GetEnvironmentVariable("DEEJ_DEBUG") == "1")
            {
                s_orchestrator.DebugLog += line => Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {line}");
                s_orchestrator.StatusMessageChanged += msg => Console.WriteLine($"{DateTime.Now:HH:mm:ss.fff} STATUS {msg}");
            }
            s_coreInit = Task.Run(s_orchestrator.InitializeAsync);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Startup error: {ex}");
        }
    }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // The app keeps running in the tray when the window is closed
            // (it must stay alive to keep listening to the device).
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            // Every way out (tray « Quitter », updater restart, end of the OS session) ends here.
            desktop.Exit += (_, _) => ReleaseResources();

            // --minimized (used by the login autostart entry): start straight in the tray.
            var startHidden = desktop.Args?.Contains(AutostartPlanner.MinimizedArg) == true;

            try
            {
                if (s_orchestrator == null) StartCore(); // e.g. launched via the XAML previewer
                s_osd!.MarkUiReady();
                _vm = new MainViewModel(s_orchestrator!);
                _ = _vm.InitializeAsync(s_coreInit);

                // Start with the system: (re)register this binary per config.json once it's
                // loaded — creates the entry on first run, follows the app if it moved.
                var orchestrator = s_orchestrator!;
                var vm = _vm;
                _ = s_coreInit.ContinueWith(_ =>
                    {
                        var error = AutostartService.Apply(orchestrator.GetConfigService().Config.StartWithSystem);
                        Dispatcher.UIThread.Post(() => vm.ShowStartWithSystemResult(error));
                    },
                    TaskScheduler.Default);

                // Auto-update from the GitHub releases (null for dev builds / DEEJ_NO_UPDATE=1).
                _updater = AppUpdater.TryCreate();
                _vm.Updates = new UpdateViewModel(_updater);
                _updater?.Start(() => _windowVisible, _ => Dispatcher.UIThread.Post(ExitApp));

                // The main window is only built the first time it's shown (tray, relaunch, or
                // no --minimized flag): at login nobody is looking at it.
                SetupTray();
                SingleInstance.Listen(ShowWindow);

                if (!startHidden)
                    ShowWindow();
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
        var open = new NativeMenuItem("Ouvrir deej");
        open.Click += (_, _) => ShowWindow();
        var exit = new NativeMenuItem("Quitter");
        exit.Click += (_, _) => ExitApp();
        menu.Add(open);
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(exit);

        _tray = new TrayIcon
        {
            Icon = icon,
            ToolTipText = "deej",
            IsVisible = true,
            Menu = menu,
        };
        _tray.Clicked += (_, _) => ShowWindow();
    }

    private void OnMainWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        // End of the OS session (logout, reboot, shutdown): Avalonia closes every window and,
        // if one refuses, tells the session manager to cancel (XSMP InteractDone(cancel) on
        // X11 — GNOME then aborts the logout/reboot without even showing its dialog). Let it go.
        if (_exiting || e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown)
        {
            _exiting = true;
            return;
        }
        // User closed the window: cancel the real close — hide to tray instead.
        e.Cancel = true;
        _mainWindow?.Hide();
        _windowVisible = false;
        if (_vm != null) _vm.UiVisible = false;
        _updater?.OnWindowHidden();
    }

    private void ShowWindow()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_exiting || _vm == null) return;
            if (_mainWindow == null)
            {
                _mainWindow = new MainWindow { DataContext = _vm };
                _mainWindow.Closing += OnMainWindowClosing;
            }
            _mainWindow.Show();
            if (_mainWindow.WindowState == WindowState.Minimized)
                _mainWindow.WindowState = WindowState.Normal;
            _mainWindow.Activate();
            _windowVisible = true;
            _vm.UiVisible = true;
        });
    }

    private void ExitApp()
    {
        _exiting = true;
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown(); // raises Exit → ReleaseResources
        else
            ReleaseResources();
    }

    private void ReleaseResources()
    {
        _exiting = true;
        if (_tray != null)
        {
            _tray.IsVisible = false;
            _tray.Dispose();
            _tray = null;
        }
        _updater?.Dispose();
        _updater = null;
        _vm?.Dispose();
        _vm = null;
    }
}
