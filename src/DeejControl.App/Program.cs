using Avalonia;
using DeejControl.Services;

namespace DeejControl;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (Services.SingleInstance.TryActivateExisting(showWindow: !args.Contains(AutostartPlanner.MinimizedArg)))
            return;

        // Open the serial port before Avalonia loads (Skia, X11, fonts, theme): the board then
        // spends its ~1.5 s post-reset boot in parallel with UI init instead of after it.
        App.StartCore();

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
