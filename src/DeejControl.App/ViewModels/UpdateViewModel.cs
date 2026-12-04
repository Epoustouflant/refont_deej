using System.Windows.Input;
using Avalonia.Threading;
using DeejControl.Services;

namespace DeejControl.ViewModels;

/// <summary>Version + auto-update block of the Appareil tab (see <see cref="AppUpdater"/>).</summary>
public class UpdateViewModel : ObservableObject
{
    private readonly AppUpdater? _updater;

    public UpdateViewModel(AppUpdater? updater)
    {
        _updater = updater;
        CheckCommand = new AsyncRelayCommand(() => _updater?.CheckNowAsync() ?? Task.CompletedTask, () => _updater != null);
        InstallCommand = new RelayCommand(() => _updater?.InstallAndRestart());
        if (_updater != null)
            _updater.StateChanged += () => Dispatcher.UIThread.Post(Refresh);
    }

    public string VersionText => $"Version {(_updater?.CurrentVersion ?? AppUpdater.RunningVersion()).ToString(3)}";

    public bool IsEnabled => _updater != null;

    public string Status => _updater?.Status
        ?? "Mise à jour automatique désactivée (build de développement ou DEEJ_NO_UPDATE=1)";

    public bool ReadyToInstall => _updater?.ReadyToInstall == true;

    public string InstallLabel => _updater?.StagedVersion is { } v ? $"Installer la {v.ToString(3)} et redémarrer" : "Installer";

    public ICommand CheckCommand { get; }
    public ICommand InstallCommand { get; }

    private void Refresh()
    {
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(ReadyToInstall));
        OnPropertyChanged(nameof(InstallLabel));
    }
}
