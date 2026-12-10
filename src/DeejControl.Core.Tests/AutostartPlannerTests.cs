using DeejControl.Services;

namespace DeejControl.Core.Tests;

public class AutostartPlannerTests
{
    [Fact]
    public void LinuxDesktopEntry_StartsTheInstalledBinaryInTheTray()
    {
        var entry = AutostartPlanner.LinuxDesktopEntry("/home/leo/.local/opt/DeejControl/DeejControl");

        Assert.Contains("[Desktop Entry]\n", entry);
        Assert.Contains("\nType=Application\n", entry);
        Assert.Contains("\nExec=/home/leo/.local/opt/DeejControl/DeejControl --minimized\n", entry);
        Assert.Contains("\nX-GNOME-Autostart-enabled=true\n", entry);
    }

    [Fact]
    public void LinuxDesktopEntry_PathWithSpaces_IsQuoted()
    {
        var entry = AutostartPlanner.LinuxDesktopEntry("/home/leo/Mes apps/DeejControl");

        Assert.Contains("\nExec=\"/home/leo/Mes apps/DeejControl\" --minimized\n", entry);
    }

    [Fact]
    public void WindowsRunCommand_QuotesTheExeAndStartsInTheTray()
    {
        var command = AutostartPlanner.WindowsRunCommand(@"C:\Users\Léo\Deej Control\DeejControl.exe");

        Assert.Equal("\"C:\\Users\\Léo\\Deej Control\\DeejControl.exe\" --minimized", command);
    }

    [Theory]
    [InlineData(true, null, AutostartAction.Write)]          // wanted, nothing yet
    [InlineData(true, "old path", AutostartAction.Write)]    // app moved: rewrite
    [InlineData(true, "expected", AutostartAction.None)]     // already right: don't touch
    [InlineData(false, "expected", AutostartAction.Remove)]  // turned off
    [InlineData(false, "old path", AutostartAction.Remove)]
    [InlineData(false, null, AutostartAction.None)]          // off and nothing there
    public void Decide_CompareWhatIsRegisteredWithWhatIsWanted(bool wanted, string? current, AutostartAction action)
    {
        Assert.Equal(action, AutostartPlanner.Decide(wanted, current, "expected"));
    }
}
