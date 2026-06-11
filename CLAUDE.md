# DeejControl — Guide pour Claude

## Concept

Refonte de [deej](https://github.com/omriharel/deej) : contrôleur de volume piloté par un Arduino via USB. L'originalité est le support des **encodeurs rotatifs** en plus des potentiomètres, avec click pour mute et LEDs par canal. Tout est configurable dans l'app (quel input contrôle quel canal audio, type d'input, step, etc.).

**Cross-platform : Windows ET Linux (Ubuntu)** depuis une seule base de code. L'UI (Avalonia) est partagée ; seule la couche audio diffère par OS et est choisie au runtime.

## Stack

- **C# .NET 10** — cible `net10.0` (Linux) et `net10.0-windows` (Windows) en multi-targeting
- **Avalonia 11.3** — UI desktop cross-platform (remplace WPF). Même XAML/MVVM sur les 2 OS
- **NAudio 2.2.1** — backend audio Windows (Core Audio / WASAPI), compilé uniquement pour la cible `-windows`
- **PulseAudio / PipeWire via `pactl`** — backend audio Linux (aucune dépendance native, shell-out vers `pactl`)
- **System.IO.Ports** — communication série (cross-platform : `COMx` sous Windows, `/dev/ttyACM*` / `/dev/ttyUSB*` sous Linux)
- **Arduino C++** + Adafruit NeoPixel — firmware (inchangé, dans `code_arduino/`)

## Architecture (3 projets)

```
                Arduino (USB/Série)
                     │  P;id;val  E;id;delta  C;id
                     ▼
┌─────────────────── DeejControl.Core (net10.0, sans UI ni audio natif) ──────────────────┐
│  SerialService ─► DeejOrchestrator (logique centrale) ◄─ ConfigService                   │
│                        │     │                                                            │
│                        │     └─► IOsdService     (interface)                              │
│                        └─► IAudioService (interface)   LedController (polling 10 Hz)      │
└──────────────────────────────┼──────────────────────────────────┬───────────────────────┘
                                │ implémenté par                    │ implémenté par
        ┌───────────────────────┴───────────┐          ┌────────────┴───────────────┐
        │ DeejControl.Audio                  │          │ DeejControl.App (Avalonia)  │
        │  (net10.0 ; net10.0-windows)       │          │  AvaloniaOsdService         │
        │  WindowsAudioService  #if WINDOWS  │          │  MainWindow + 4 Views       │
        │  PulseAudioService    (pactl)      │          │  MainViewModel, TrayIcon    │
        │  AudioServiceFactory.Create()      │          │  composition root (App.cs)  │
        └────────────────────────────────────┘          └─────────────────────────────┘
```

- **`Core`** ne dépend ni de l'UI ni de NAudio : tout le « cerveau » est portable. Il expose `IAudioService` et `IOsdService`.
- **`Audio`** multi-cible : le build Windows embarque NAudio + `WindowsAudioService` (gardé par `#if WINDOWS`, symbole défini automatiquement pour la cible `-windows`) ; le build `net10.0` (Linux) n'a que `PulseAudioService`.
- **`App`** (Avalonia, multi-cible) : UI unique pour les 2 OS. Le `composition root` (`App.axaml.cs`) appelle `AudioServiceFactory.Create()` qui choisit le backend selon l'OS au runtime, crée l'OSD Avalonia, et branche l'orchestrateur.

## Fichiers clés

| Fichier | Rôle |
|---------|------|
| `src/DeejControl.Core/Services/DeejOrchestrator.cs` | Logique centrale, jitter pot, cache encodeur. Reçoit `IAudioService`/`IOsdService` par injection |
| `src/DeejControl.Core/Services/IAudioService.cs` | Contrat audio (les 2 backends l'implémentent) |
| `src/DeejControl.Core/Services/AudioStateHelper.cs` | Règles partagées (snap volume, couleur LED) → comportement identique Win/Linux |
| `src/DeejControl.Core/Services/SerialService.cs` | Lecture port série, parsing messages |
| `src/DeejControl.Core/Services/LedController.cs` | Polling LEDs 10 Hz (timer cross-platform) |
| `src/DeejControl.Core/Services/ConfigService.cs` | Charge/sauve `config.json` (JSON camelCase, case-insensitive) |
| `src/DeejControl.Core/Models/` | `DeejConfig`, `Channel`, `ChannelState`, events, `LogEntry` |
| `src/DeejControl.Audio/WindowsAudioService.cs` | Backend Windows NAudio (`#if WINDOWS`) |
| `src/DeejControl.Audio/PulseAudioService.cs` | Backend Linux via `pactl` (sink + sink-inputs) |
| `src/DeejControl.Audio/AudioServiceFactory.cs` | Sélection runtime du backend |
| `src/DeejControl.App/App.axaml(.cs)` | Design system + composition root + TrayIcon + close-to-tray |
| `src/DeejControl.App/MainWindow.axaml` | Chrome custom (sans bordure OS), 4 onglets |
| `src/DeejControl.App/Views/*.axaml` | MixerPage, ChannelsPage, ConnectionPage, MonitorPage, OsdWindow |
| `src/DeejControl.App/ViewModels/MainViewModel.cs` | MVVM (commandes, états, timer UI 500 ms) |
| `src/DeejControl.App/Services/AvaloniaOsdService.cs` | Implémentation OSD (overlay bas-droite) |
| `src/DeejControl.App/Converters/Converters.cs` | Converters Avalonia (bool, string-eq, direction→brush…) |
| `code_arduino/code_arduino.ino` | Firmware Arduino |
| `scripts/publish-windows.ps1` / `publish-linux.ps1` | Publication self-contained par OS |
| `scripts/run-linux.sh` | Lanceur Linux (vérifs `pactl` + groupe `dialout`) |

## Protocole série

### Arduino → PC
```
P;<channelId>;<0-1023>    # potentiomètre
E;<channelId>;<delta>      # encodeur (typiquement -1 ou +1)
C;<channelId>              # click bouton
```
### PC → Arduino
```
L;<channelId>;<state>      # state: 0=Off, 1=Green, 2=Red
```
Baudrate 9600 par défaut, séparateur `\n`. **Pas de DTR/RTS** (sinon l'Arduino reboot).

## Configuration (`config.json`, à côté du binaire)

- `comPort` : `"COM4"` (Windows) ou `"/dev/ttyACM0"` (Linux). Défaut adapté à l'OS via `ConfigService.DefaultPort()`.
- `input` : `"encoder"` ou `"pot"` · `targetType` : `"master"` ou `"process"`
- `invert` : inverse le sens du potentiomètre · `step` : % par tick d'encodeur
- `ledMode` : `"session"` (LED si session audio active) ou `"process"` (LED si process tourne)
- La config est **par machine** (un seul `config.json`, recréé au défaut si absent).

## Comportement des LEDs

| État | Couleur |
|------|---------|
| Cible absente (session/process selon mode) | Off |
| Actif, non muté | Vert |
| Muté | Rouge |

Règle centralisée dans `AudioStateHelper.ComputeLedState` (identique Win/Linux).

## Mapping process → audio (différence Win/Linux)

- **Windows** : match par nom de process via le PID de la session WASAPI.
- **Linux** : match les *sink-inputs* PulseAudio par `application.process.binary`, `application.name`, ou le `comm` du PID (`/proc/<pid>/comm`). `pactl` est lancé avec `LC_ALL=C` pour des libellés non traduits.

Les noms de `target` peuvent différer entre OS (ex. `chrome` vs `chromium`) → c'est une donnée de config par machine.

## Build & exécution

### Windows
```powershell
dotnet build -c Release            # build solution
dotnet run --project src/DeejControl.App -f net10.0-windows   # lancer
powershell scripts/publish-windows.ps1   # → dist/win-x64/DeejControl.exe (self-contained)
```

### Linux (Ubuntu)
Publié depuis Windows (cross-compile) ou Linux :
```powershell
powershell scripts/publish-linux.ps1     # → dist/linux-x64/ (self-contained, ~99 Mo)
```
Sur la machine Ubuntu :
```bash
sudo apt install pulseaudio-utils         # fournit pactl (OK aussi sous PipeWire)
sudo usermod -aG dialout $USER            # accès au port série, puis re-login
cd dist/linux-x64 && chmod +x run.sh && ./run.sh
```
`run.sh` vérifie `pactl` + `dialout` et lance `./DeejControl`.

## Points importants pour debugger

**Projet initialement généré par IA — certaines fonctionnalités peuvent être buguées.**

### Zones à risque connues
1. **Jitter potentiomètre** (`DeejOrchestrator.cs`) — debounce + timer de flush. Si un canal pot saute, c'est ici.
2. **Cache volume encodeur** — fenêtre 250 ms (`_lastEncoderAppliedVolume`). Si un encodeur ignore des ticks, vérifier ici.
3. **Backend audio** — `IAudioService` a 2 implémentations. Tester chaque OS séparément. Sous Linux, vérifier la sortie de `pactl list sink-inputs` si le mapping process échoue.
4. **Threading** — `SerialService` tourne sur un thread background ; les events traversent vers le thread UI via `Dispatcher.UIThread.Post`. `LedController` poll sur un timer threadpool (garde anti-réentrance).
5. **Config round-trip** — `config.json` est écrit en camelCase et relu avec `PropertyNameCaseInsensitive` (sinon la config se vide silencieusement).
6. **Wayland** — le chrome custom et l'OSD (positionnement absolu, click-through) sont best-effort sous Wayland ; X11 est sans souci. Le click-through de l'OSD est Windows-only (`#if WINDOWS`, P/Invoke user32).
7. **Tray sous GNOME** — la `TrayIcon` Avalonia nécessite l'extension AppIndicator sur GNOME (sinon pas d'icône, mais l'app tourne quand même). Fermer la fenêtre = réduire au tray (l'app reste vivante pour écouter l'Arduino).

## Contraintes à respecter
- Pas de DTR/RTS sur le port série (reboot Arduino).
- L'`id` de canal en config doit correspondre à l'`id` envoyé par l'Arduino.
- Les noms de process dans `target` sont normalisés (sans `.exe`).
- NAudio ne compile **que** pour la cible `-windows` → garder le code Windows sous `#if WINDOWS`.
