using DeejControl.Models;

namespace DeejControl.Services;

/// <summary>
/// On-screen-display contract. The orchestrator asks for a popup; the concrete
/// implementation lives in the UI layer (Avalonia) so the core stays UI-free.
/// </summary>
public interface IOsdService : IDisposable
{
    void UpdateConfig(OsdConfig config);
    void ShowVolumeChange(ChannelState state);
    void Hide();
}
