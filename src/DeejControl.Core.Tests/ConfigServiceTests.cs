using DeejControl.Models;
using DeejControl.Services;

namespace DeejControl.Core.Tests;

/// <summary>
/// Exercises ConfigService against a temp directory (via its internal test-only constructor)
/// instead of the real per-user config location.
/// </summary>
public class ConfigServiceTests : IDisposable
{
    private readonly string _dir;
    private readonly string _configFile;
    private readonly string _legacyFile;

    public ConfigServiceTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "DeejControlTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _configFile = Path.Combine(_dir, "config", "config.json");
        _legacyFile = Path.Combine(_dir, "legacy", "config.json");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best effort cleanup */ }
    }

    private ConfigService NewService() => new(_configFile, _legacyFile);

    [Fact]
    public async Task LoadConfigAsync_WithNoFileOnDisk_CreatesAndPersistsDefaultConfig()
    {
        var svc = NewService();

        await svc.LoadConfigAsync();

        Assert.True(File.Exists(_configFile));
        Assert.NotEmpty(svc.Config.Channels);
    }

    [Fact]
    public async Task LoadConfigAsync_OldFileWithoutStartWithSystem_DefaultsToStartingWithTheSystem()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_configFile)!);
        await File.WriteAllTextAsync(_configFile, """
            { "comPort": "/dev/ttyACM0", "baudRate": 115200,
              "channels": [ { "id": 0, "name": "Master", "targetType": "master", "input": "encoder", "step": 2, "ledMode": "session" } ] }
            """);
        var svc = NewService();

        await svc.LoadConfigAsync();

        Assert.True(svc.Config.StartWithSystem);
    }

    [Fact]
    public async Task SaveThenLoad_KeepsStartWithSystemTurnedOff()
    {
        var svc = NewService();
        await svc.LoadConfigAsync();
        var edited = svc.Config.Clone();
        edited.StartWithSystem = false;
        svc.UpdateConfig(edited);
        await svc.SaveConfigAsync();

        var reloaded = NewService();
        await reloaded.LoadConfigAsync();

        Assert.False(reloaded.Config.StartWithSystem);
    }

    [Fact]
    public async Task SaveThenLoad_RoundTripsAllChannelFields()
    {
        var svc = NewService();
        await svc.LoadConfigAsync();

        var edited = svc.Config.Clone();
        edited.Channels =
        [
            new Channel
            {
                Id = 7,
                Name = "Spotify",
                TargetType = ChannelTargetType.Process,
                Target = "spotify",
                Input = ChannelInput.Pot,
                Invert = true,
                Step = 5,
                LedMode = ChannelLedMode.Process,
            }
        ];
        svc.UpdateConfig(edited);
        await svc.SaveConfigAsync();

        var reloaded = NewService();
        await reloaded.LoadConfigAsync();

        var ch = Assert.Single(reloaded.Config.Channels);
        Assert.Equal(7, ch.Id);
        Assert.Equal("Spotify", ch.Name);
        Assert.Equal(ChannelTargetType.Process, ch.TargetType);
        Assert.Equal("spotify", ch.Target);
        Assert.Equal(ChannelInput.Pot, ch.Input);
        Assert.True(ch.Invert);
        Assert.Equal(5, ch.Step);
        Assert.Equal(ChannelLedMode.Process, ch.LedMode);
    }

    [Fact]
    public async Task LoadConfigAsync_MigratesLegacyConfigNextToTheBinary_WhenNoNewConfigExistsYet()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_legacyFile)!);
        var legacyConfig = new DeejConfig
        {
            ComPort = "COM7",
            BaudRate = 115200,
            Channels = [new Channel { Id = 0, Name = "Legacy", TargetType = ChannelTargetType.Master }]
        };
        await File.WriteAllTextAsync(_legacyFile,
            System.Text.Json.JsonSerializer.Serialize(legacyConfig,
                new System.Text.Json.JsonSerializerOptions
                {
                    PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase
                }));

        var svc = NewService();
        await svc.LoadConfigAsync();

        Assert.Equal("COM7", svc.Config.ComPort);
        Assert.Equal(115200, svc.Config.BaudRate);
        Assert.Single(svc.Config.Channels);
    }

    [Fact]
    public void UpdateConfig_WithDuplicateChannelIds_ThrowsAndLeavesActiveConfigUntouched()
    {
        var svc = NewService();
        var before = svc.Config;

        var invalid = before.Clone();
        invalid.Channels =
        [
            new Channel { Id = 1, Name = "A", TargetType = ChannelTargetType.Master },
            new Channel { Id = 1, Name = "B", TargetType = ChannelTargetType.Master },
        ];

        Assert.Throws<InvalidOperationException>(() => svc.UpdateConfig(invalid));
        Assert.Same(before, svc.Config); // the previously-active config was never replaced
    }

    [Fact]
    public void UpdateConfig_MutatingTheConfigObjectAfterwards_DoesNotAffectTheStoredConfig()
    {
        // Regression test: UpdateConfig used to store the exact reference it was handed, so a
        // caller mutating that object after the call (a common pattern in the app's ViewModel)
        // silently corrupted the active config with no validation and no way to roll back.
        var svc = NewService();
        var next = svc.Config.Clone();
        next.Channels = [new Channel { Id = 3, Name = "Kept", TargetType = ChannelTargetType.Master }];

        svc.UpdateConfig(next);
        next.Channels.Add(new Channel { Id = 1, Name = "Should not appear", TargetType = ChannelTargetType.Master });

        var ch = Assert.Single(svc.Config.Channels);
        Assert.Equal("Kept", ch.Name);
    }

    [Theory]
    [InlineData("not-an-input")]
    public void UpdateConfig_WithInvalidInputValue_Throws(string badInput)
    {
        var svc = NewService();
        var invalid = svc.Config.Clone();
        invalid.Channels = [new Channel { Id = 0, Name = "X", TargetType = ChannelTargetType.Master, Input = badInput }];

        Assert.Throws<InvalidOperationException>(() => svc.UpdateConfig(invalid));
    }

    [Fact]
    public void UpdateConfig_EncoderChannelWithZeroStep_Throws()
    {
        var svc = NewService();
        var invalid = svc.Config.Clone();
        invalid.Channels =
        [
            new Channel { Id = 0, Name = "X", TargetType = ChannelTargetType.Master, Input = ChannelInput.Encoder, Step = 0 }
        ];

        Assert.Throws<InvalidOperationException>(() => svc.UpdateConfig(invalid));
    }

    [Fact]
    public void UpdateConfig_ProcessChannelWithNoTarget_Throws()
    {
        var svc = NewService();
        var invalid = svc.Config.Clone();
        invalid.Channels = [new Channel { Id = 0, Name = "X", TargetType = ChannelTargetType.Process, Target = "" }];

        Assert.Throws<InvalidOperationException>(() => svc.UpdateConfig(invalid));
    }

    [Fact]
    public void UpdateConfig_OthersChannelWithNoTarget_IsAccepted()
    {
        var svc = NewService();
        var next = svc.Config.Clone();
        next.Channels = [new Channel { Id = 0, Name = "Others", TargetType = ChannelTargetType.Others, Target = "" }];

        svc.UpdateConfig(next);

        Assert.Equal(ChannelTargetType.Others, svc.Config.Channels.Single().TargetType);
    }
}
