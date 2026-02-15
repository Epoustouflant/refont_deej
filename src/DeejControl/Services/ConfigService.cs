using System.Text.Json;
using DeejControl.Models;

namespace DeejControl.Services;

public class ConfigService
{
    private const string ConfigFileName = "config.json";
    private DeejConfig _config;
    
    public DeejConfig Config => _config;
    
    public event Action<DeejConfig>? ConfigLoaded;

    public ConfigService()
    {
        _config = CreateDefaultConfig();
    }

    public async Task LoadConfigAsync()
    {
        try
        {
            if (System.IO.File.Exists(ConfigFileName))
            {
                var json = await System.IO.File.ReadAllTextAsync(ConfigFileName);
                _config = JsonSerializer.Deserialize<DeejConfig>(json) ?? CreateDefaultConfig();
            }
            else
            {
                await SaveConfigAsync();
            }
            
            ValidateConfig();
            ConfigLoaded?.Invoke(_config);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error loading config: {ex.Message}");
            _config = CreateDefaultConfig();
        }
    }

    public async Task SaveConfigAsync()
    {
        try
        {
            var options = new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            };
            
            var json = JsonSerializer.Serialize(_config, options);
            await System.IO.File.WriteAllTextAsync(ConfigFileName, json);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error saving config: {ex.Message}");
        }
    }

    public void UpdateConfig(DeejConfig newConfig)
    {
        _config = newConfig;
        ValidateConfig();
        ConfigLoaded?.Invoke(_config);
    }

    private void ValidateConfig()
    {
        // Validate channel IDs are unique
        var duplicateIds = _config.Channels.GroupBy(c => c.Id)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key);

        if (duplicateIds.Any())
        {
            throw new InvalidOperationException($"Duplicate channel IDs found: {string.Join(", ", duplicateIds)}");
        }

        // Validate required fields
        foreach (var channel in _config.Channels)
        {
            if (string.IsNullOrEmpty(channel.Name))
                throw new InvalidOperationException($"Channel {channel.Id} has no name");
                
            if (channel.TargetType == "process" && string.IsNullOrEmpty(channel.Target))
                throw new InvalidOperationException($"Process channel {channel.Id} has no target");
        }
    }

    private static DeejConfig CreateDefaultConfig()
    {
        return new DeejConfig
        {
            ComPort = "COM4",
            BaudRate = 9600,
            Osd = new OsdConfig { Enabled = true, TimeoutMs = 1000 },
            Channels = new List<Channel>
            {
                new Channel
                {
                    Id = 0,
                    Name = "Discord",
                    TargetType = "process",
                    Target = "discord",
                    Input = "encoder",
                    Invert = false,
                    Step = 2,
                    LedMode = "session"
                },
                new Channel
                {
                    Id = 1,
                    Name = "Chrome",
                    TargetType = "process",
                    Target = "chrome",
                    Input = "pot",
                    Invert = false,
                    LedMode = "session"
                },
                new Channel
                {
                    Id = 2,
                    Name = "Master",
                    TargetType = "master",
                    Target = "",
                    Input = "encoder",
                    Invert = false,
                    Step = 1,
                    LedMode = "session"
                }
            }
        };
    }
}
