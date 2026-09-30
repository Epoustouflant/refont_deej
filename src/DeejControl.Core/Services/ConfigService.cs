using System.Text.Json;
using DeejControl.Models;

namespace DeejControl.Services;

public class ConfigService
{
    // Per-user config directory, not next to the binary:
    //  - Windows: %APPDATA%\DeejControl\config.json
    //  - Linux:   $XDG_CONFIG_HOME/DeejControl/config.json (falls back to ~/.config)
    // A self-contained build installed under Program Files / /opt is often not writable
    // by a normal user, so writing next to the exe would silently fail to persist.
    private static readonly string ConfigDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create),
        "DeejControl");

    private static readonly string ConfigFileName = Path.Combine(ConfigDir, "config.json");

    // Legacy location used before the app moved the config out of the install directory.
    // If found (and the new location is empty), it's migrated once so existing users don't
    // lose their settings on upgrade.
    private static readonly string LegacyConfigFileName =
        Path.Combine(AppContext.BaseDirectory, "config.json");

    // Shared options: config.json is written in camelCase, so reads must use the same
    // policy (and be case-insensitive) — otherwise nothing binds and the config looks empty.
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _configFileName;
    private readonly string _legacyConfigFileName;
    private DeejConfig _config;

    public DeejConfig Config => _config;

    public event Action<DeejConfig>? ConfigLoaded;

    public ConfigService() : this(ConfigFileName, LegacyConfigFileName) { }

    /// <summary>Test-only seam: lets unit tests point at a temp directory instead of the real
    /// per-user config location. The parameterless constructor above is what the app uses.</summary>
    internal ConfigService(string configFileName, string legacyConfigFileName)
    {
        _configFileName = configFileName;
        _legacyConfigFileName = legacyConfigFileName;
        _config = CreateDefaultConfig();
    }

    public async Task LoadConfigAsync()
    {
        try
        {
            MigrateLegacyConfigIfNeeded();

            if (File.Exists(_configFileName))
            {
                var json = await File.ReadAllTextAsync(_configFileName);
                _config = JsonSerializer.Deserialize<DeejConfig>(json, JsonOptions) ?? CreateDefaultConfig();
            }
            else
            {
                await SaveConfigAsync();
            }

            ValidateConfig(_config);
            ConfigLoaded?.Invoke(_config);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error loading config: {ex.Message}");
            _config = CreateDefaultConfig();
        }
    }

    private void MigrateLegacyConfigIfNeeded()
    {
        try
        {
            if (!File.Exists(_legacyConfigFileName) || File.Exists(_configFileName))
                return;

            var dir = Path.GetDirectoryName(_configFileName);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.Copy(_legacyConfigFileName, _configFileName);
            Console.WriteLine($"[ConfigService] Migrated config from '{_legacyConfigFileName}' to '{_configFileName}'.");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[ConfigService] Legacy config migration failed: {ex.Message}");
        }
    }

    public async Task SaveConfigAsync()
    {
        try
        {
            var dir = Path.GetDirectoryName(_configFileName);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(_config, JsonOptions);
            await File.WriteAllTextAsync(_configFileName, json);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error saving config: {ex.Message}");
        }
    }

    /// <summary>
    /// Replaces the active config. <paramref name="newConfig"/> is deep-cloned and validated
    /// *before* it becomes <see cref="Config"/>: the caller can keep mutating the object it
    /// passed in afterwards without corrupting internal state, and a validation failure never
    /// touches the config that was active before the call (the old rollback here used to
    /// restore the same, already-mutated, object when callers mutated Config in place).
    /// </summary>
    public void UpdateConfig(DeejConfig newConfig)
    {
        var candidate = newConfig.Clone();
        ValidateConfig(candidate);
        _config = candidate;
        ConfigLoaded?.Invoke(_config);
    }

    private static void ValidateConfig(DeejConfig config)
    {
        var duplicateIds = config.Channels.GroupBy(c => c.Id)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();

        if (duplicateIds.Count > 0)
            throw new InvalidOperationException($"Duplicate channel IDs found: {string.Join(", ", duplicateIds)}");

        foreach (var channel in config.Channels)
        {
            if (string.IsNullOrEmpty(channel.Name))
                throw new InvalidOperationException($"Channel {channel.Id} has no name");

            if (!ChannelTargetType.IsValid(channel.TargetType))
                throw new InvalidOperationException(
                    $"Channel {channel.Id} has invalid targetType '{channel.TargetType}' (expected {string.Join("/", ChannelTargetType.All)})");

            if (channel.TargetType == ChannelTargetType.Process && string.IsNullOrEmpty(channel.Target))
                throw new InvalidOperationException($"Process channel {channel.Id} has no target");

            if (!ChannelInput.IsValid(channel.Input))
                throw new InvalidOperationException(
                    $"Channel {channel.Id} has invalid input '{channel.Input}' (expected {string.Join("/", ChannelInput.All)})");

            if (!ChannelLedMode.IsValid(channel.LedMode))
                throw new InvalidOperationException(
                    $"Channel {channel.Id} has invalid ledMode '{channel.LedMode}' (expected {string.Join("/", ChannelLedMode.All)})");

            if (string.Equals(channel.Input, ChannelInput.Encoder, StringComparison.OrdinalIgnoreCase) && channel.Step <= 0)
                throw new InvalidOperationException($"Encoder channel {channel.Id} must have step > 0 (got {channel.Step})");
        }
    }

    /// <summary>Default serial port differs per OS: COM4 on Windows, /dev/ttyACM0 on Linux.</summary>
    public static string DefaultPort()
        => OperatingSystem.IsWindows() ? "COM4" : "/dev/ttyACM0";

    private static DeejConfig CreateDefaultConfig()
    {
        return new DeejConfig
        {
            ComPort = DefaultPort(),
            BaudRate = 115200, // must match BAUD_RATE in code_arduino.ino
            Osd = new OsdConfig { Enabled = true, TimeoutMs = 1000 },
            Channels = new List<Channel>
            {
                new Channel
                {
                    Id = 0,
                    Name = "Discord",
                    TargetType = ChannelTargetType.Process,
                    Target = "discord",
                    Input = ChannelInput.Encoder,
                    Invert = false,
                    Step = 2,
                    LedMode = ChannelLedMode.Session
                },
                new Channel
                {
                    Id = 1,
                    Name = "Chrome",
                    TargetType = ChannelTargetType.Process,
                    Target = "chrome",
                    Input = ChannelInput.Pot,
                    Invert = false,
                    Step = 2,
                    LedMode = ChannelLedMode.Session
                },
                new Channel
                {
                    Id = 2,
                    Name = "Master",
                    TargetType = ChannelTargetType.Master,
                    Target = "",
                    Input = ChannelInput.Encoder,
                    Invert = false,
                    Step = 1,
                    LedMode = ChannelLedMode.Session
                }
            }
        };
    }
}
