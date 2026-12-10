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

    // The task Léo made by hand (2026-12): fast at login, but opens the window (no --minimized).
    private const string HandMadeTaskXml = """
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.3" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <Principals><Principal id="Author"><UserId>S-1-5-21-1-2-3-1001</UserId><LogonType>InteractiveToken</LogonType></Principal></Principals>
          <Settings><Priority>4</Priority></Settings>
          <Triggers><LogonTrigger><UserId>PC\leo</UserId></LogonTrigger></Triggers>
          <Actions Context="Author">
            <Exec>
              <Command>C:\deej\DeejControl.exe</Command>
              <WorkingDirectory>C:\deej</WorkingDirectory>
            </Exec>
          </Actions>
        </Task>
        """;

    [Fact]
    public void WindowsTaskCommand_HandMadeTaskWithoutMinimized_DiffersFromTheExpectedCommand()
    {
        var current = AutostartPlanner.WindowsTaskCommand(HandMadeTaskXml);

        Assert.Equal("\"C:\\deej\\DeejControl.exe\"", current);
        Assert.Equal(AutostartAction.Write,
            AutostartPlanner.Decide(true, current, AutostartPlanner.WindowsCommand(@"C:\deej\DeejControl.exe")));
    }

    [Fact]
    public void WindowsTaskXml_RunsTheExeInTheTrayAtTheUsersLogon()
    {
        var exe = @"C:\Users\Léo\R&D\DeejControl.exe";

        var xml = AutostartPlanner.WindowsTaskXml(exe, "S-1-5-21-1-2-3-1001");

        Assert.Equal("\"C:\\Users\\Léo\\R&D\\DeejControl.exe\" --minimized", AutostartPlanner.WindowsTaskCommand(xml));
        Assert.Equal(AutostartPlanner.WindowsCommand(exe), AutostartPlanner.WindowsTaskCommand(xml));
        Assert.Contains("<LogonTrigger>", xml);
        Assert.Contains("<UserId>S-1-5-21-1-2-3-1001</UserId>", xml);
        Assert.Contains("<LogonType>InteractiveToken</LogonType>", xml);
        Assert.Contains("<WorkingDirectory>C:\\Users\\Léo\\R&amp;D</WorkingDirectory>", xml);
        Assert.Contains("<Priority>4</Priority>", xml);
    }

    [Fact]
    public void WindowsTaskCommand_NotATaskXml_IsNull()
    {
        Assert.Null(AutostartPlanner.WindowsTaskCommand(""));
        Assert.Null(AutostartPlanner.WindowsTaskCommand("ERREUR : le fichier spécifié est introuvable."));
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
