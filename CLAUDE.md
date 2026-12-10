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
- **Arduino C++** + Adafruit NeoPixel — firmware (dans `code_arduino/` et `code_arduino_3encodeurs/`)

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
        │  WindowsAudioService  #if WINDOWS  │          │  MainWindow + 3 Views       │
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
| `src/DeejControl.Core/Services/DeejOrchestrator.cs` | Logique centrale : dispatch série, applique les changements de volume, câble LED/OSD/config. Délègue le jitter pot et le cache encodeur (voir ci-dessous) plutôt que de les implémenter inline. Reçoit `IAudioService`/`IOsdService` par injection |
| `src/DeejControl.Core/Services/PotSmoother.cs` | Jitter/rate-limit potentiomètre — classe pure (aucun timer, aucun accès audio), testée unitairement dans `DeejControl.Core.Tests` |
| `src/DeejControl.Core/Services/EncoderVolumeTracker.cs` | Cache volume encodeur (fenêtre 250 ms) — classe pure, testée unitairement |
| `src/DeejControl.Core/Services/IAudioService.cs` | Contrat audio (les 2 backends l'implémentent) |
| `src/DeejControl.Core/Services/AudioStateHelper.cs` | Règles partagées (arrondi du volume affiché à l'entier comme le mélangeur Windows — jamais de snap 0/100, couleur LED) → comportement identique Win/Linux |
| `src/DeejControl.Core/Services/SerialService.cs` | Boucle série avec reconnexion automatique (retry toutes les 3 s si le port est absent/perdu) ; parsing messages |
| `src/DeejControl.Core/Services/LedController.cs` | Polling LEDs 10 Hz (timer cross-platform) |
| `src/DeejControl.Core/Services/ConfigService.cs` | Charge/sauve `config.json` (JSON camelCase, case-insensitive) dans un dossier par utilisateur, avec migration depuis l'ancien emplacement (voir section Configuration) |
| `src/DeejControl.Core/Models/Configuration.cs` | `DeejConfig`, `Channel` (+ `Clone()` pour copie profonde), et les constantes `ChannelInput`/`ChannelTargetType`/`ChannelLedMode` (valeurs valides, utilisées par la validation) |
| `src/DeejControl.Core/Models/` | `ChannelState`, events, `LogEntry` |
| `src/DeejControl.Core.Tests/` | Tests unitaires xUnit : `PotSmoother`, `EncoderVolumeTracker`, `AudioStateHelper`, `ConfigService` (validation + round-trip + migration) |
| `src/DeejControl.Audio/WindowsAudioService.cs` | Backend Windows NAudio (`#if WINDOWS`). Verrouille tout le corps de chaque méthode publique (pas juste la recherche de session) et met en cache l'instantané des sessions ~300 ms pour éviter de ré-énumérer tout le `AudioSessionManager` à 10 Hz |
| `src/DeejControl.Audio/PulseAudioService.cs` | Backend Linux via `pactl` (sink + sink-inputs). Le parsing de `list sink-inputs` est mis en cache ~300 ms et partagé entre canaux/lectures ; les écritures (`Set*`) recontactent toujours `pactl` en direct puis invalident le cache |
| `src/DeejControl.Audio/AudioServiceFactory.cs` | Sélection runtime du backend |
| `src/DeejControl.App/App.axaml(.cs)` | Design system + composition root + TrayIcon + close-to-tray |
| `src/DeejControl.App/MainWindow.axaml` | Chrome custom (sans bordure OS), en-tête + nav segmentée à 3 onglets (Mixer / Assignations / Appareil) |
| `src/DeejControl.App/Views/*.axaml` | MixerPage (faders par canal ; déplaçables à la souris **pour les encodeurs seulement**, via `DeejOrchestrator.SetChannelVolume` qui met aussi à jour le cache encodeur ; verrouillé tant que `ChannelState.HasSession` est faux, c.-à-d. aucune session audio de la cible, indépendamment du `ledMode` — un pot n'a pas de fader interactif car sa position physique écraserait la valeur au prochain mouvement), AssignPage (éditeur de canaux + applis audio), DevicePage (connexion + moniteur série), OsdWindow. Thème sombre uniquement |
| `src/DeejControl.App/Controls/DitherBackground.cs` | Illustration animée « 3D tramé » placée dans l'en-tête du Mixer, à droite du grand titre, le bas passant sous les cartes : une forme qui passe toutes les 8 s d'un haut-parleur qui pulse à un encodeur rotatif tournant par crans dans son anneau de 20 LEDs (allumées dans le sens du bouton, jusqu'à son repère), puis à un mini deej dont les faders glissent. Shader SkSL de ray-marching + tramage Bayer 8×8, rendu au 1/3 de la résolution sur GPU (rien si Skia n'a pas de contexte GPU), 30 fps, arrêté quand la fenêtre est cachée/réduite. SkiaSharp 2.88 = Skia m88 : pas de `atan(y,x)`, `smoothstep`, `reflect`, `step`, `mod` en SkSL → helpers locaux dans le shader |
| `src/DeejControl.App/Assets/Fonts/` | Archivo, Archivo Expanded (titres), IBM Plex Mono — embarquées (OFL), référencées par `UiFont`/`HeadFont`/`MonoFont` |
| `src/DeejControl.App/ViewModels/MainViewModel.cs` | MVVM (commandes, états, timer UI 500 ms) |
| `src/DeejControl.App/Services/AvaloniaOsdService.cs` | Implémentation OSD (overlay bas-droite) ; ignore les appels avant `MarkUiReady()` |
| `src/DeejControl.App/Services/SingleInstance.cs` | Instance unique par utilisateur (named pipe) ; un 2e lancement ré-affiche la fenêtre, sauf s'il est en `--minimized` (autostart) |
| `src/DeejControl.Core/Services/AutostartPlanner.cs` / `src/DeejControl.App/Services/AutostartService.cs` | Lancement au démarrage (`DeejConfig.StartWithSystem`, défaut vrai, interrupteur de l'onglet Appareil) : contenu des entrées et décision écrire/retirer (testé) ; côté app, tâche planifiée « Deej Autostart » à l'ouverture de session (Windows ; **pas** la clé `Run`, lancée plus tard : la tâche fait répondre deej plus vite après un boot — choix de Léo ; créée par `schtasks /Create /XML`, jamais `/Change`, qui demande le mot de passe ; une tâche existante créée depuis un terminal administrateur n'est qu'en lecture pour l'utilisateur : « Accès refusé », message affiché sous l'interrupteur, à supprimer une fois en admin) ou `~/.config/autostart/deejcontrol.desktop` (Linux), resynchronisés à chaque lancement d'une build installée |
| `src/DeejControl.Core/Services/UpdatePlanner.cs` / `UpdateService.cs` | Mise à jour auto, partie testée : choix de l'archive d'une release GitHub selon la version et le RID ; requête `releases/latest` (ETag, jeton facultatif), téléchargement, contrôle SHA-256, extraction |
| `src/DeejControl.App/Services/AppUpdater.cs` | Mise à jour auto, partie app : boucle (15 s puis 10 min), installation quand la fenêtre est cachée, script détaché qui échange `<install>` et `<install>.update` puis relance (Linux : `sh` dans un scope `systemd-run --user` ; Windows : PowerShell) |
| `.github/workflows/release.yml` | Release `v1.0.<nb de commits>` à chaque push sur `main` (tests, publish Linux + Windows croisé, 10 dernières gardées) |
| `scripts/install-linux.sh` | Build + installation utilisateur Linux (menu ; l'autostart est écrit par l'app au lancement), `--uninstall` |
| `src/DeejControl.App/Converters/Converters.cs` | Converters Avalonia (bool, string-eq, direction→brush…) |
| `code_arduino/code_arduino.ino` | Firmware Arduino : 3 encodeurs, sans pot, LEDs désactivées (`USE_LEDS 0`) ; identique à la variante ci-dessous à ce réglage près |
| `code_arduino_3encodeurs/code_arduino_3encodeurs.ino` | Variante firmware : 3 encodeurs (CLK/DT/SW = D2-D4, D5-D7, D8-D10 → canaux 0/1/2), sans pot, LEDs WS2812B optionnelles sur D11 (`USE_LEDS`), décodage quadrature par machine à états, demi-pas par défaut (`HALF_STEP` : si le volume ne bouge qu'un cran sur deux, ou deux fois par cran, c'est ce réglage) |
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
Baudrate **115200 par défaut** (firmware `BAUD_RATE` et `ConfigService.CreateDefaultConfig().BaudRate` — les deux côtés doivent rester alignés), séparateur `\n`. `DtrEnable`/`RtsEnable` restent à `false` (DTR = reset de l'Arduino), **sauf** l'impulsion DTR volontaire de 50 ms faite à chaque connexion sous Linux — voir « Connexion série ».

> ⚠️ Pourquoi pas 9600 : `Serial.println` bloque le firmware une fois le buffer TX (64 o) plein.
> Une trame `P;id;val` fait ~9 octets → ~9,4 ms à 9600 baud, contre ~0,8 ms à 115200. Avec
> plusieurs potentiomètres (les firmwares fournis n'en ont plus, mais l'app les gère : un firmware
> à pots est à écrire soi-même), s'ils changent tous dans le même tick de lecture (20 ms), ça peut
> dépasser l'intervalle de poll lui-même à 9600 — pendant ce blocage la lecture des encodeurs et
> la réception série ne tournent plus. Si tu changes le
> firmware pour repasser à 9600, mets aussi `baudRate` à 9600 dans `config.json` (et vice-versa) : un mismatch ne plante rien, le port s'ouvre quand même, mais les trames reçues sont incompréhensibles.

## Connexion série

Le lien série est géré par une seule boucle dans `SerialService` qui **retente toute seule**
toutes les 3 s (`SerialService.ReconnectDelayMs`) si le port est absent ou si la connexion tombe
(câble débranché, Arduino qui reboot…) — pas besoin de rappuyer sur Connect. `DeejOrchestrator`
lance cette boucle automatiquement à la fin de `InitializeAsync()` avec le port/baud de la
config : l'app se (re)connecte donc toute seule au démarrage. Les boutons Reconnecter/Déconnecter de
l'onglet Appareil ne font que (re)démarrer/arrêter cette boucle (Reconnecter enregistre d'abord le
port/débit choisis dans la config). Le statut affiché (en-tête) vient de `SerialService.StatusChanged`.
Ce statut part souvent avant que l'UI existe (le cœur démarre avant Avalonia) : l'orchestrateur
garde le dernier message (`DeejOrchestrator.LastStatusMessage`) et `MainViewModel` s'en sert à sa
création, comme pour `IsConnected` — sinon l'en-tête reste sur « Démarrage… » alors que la carte
est connectée.

**Reset + resynchro à la connexion (Linux).** Un firmware à potentiomètres n'envoie un pot que quand il bouge :
sans reboot de la carte, l'app ignore la position des sliders jusqu'au premier mouvement. Sous
Linux, `open()` lève DTR et `DtrEnable=false` le rabaisse aussitôt : avec un CH340 ce glitch ne
resette la carte qu'**une fois sur deux** (mesuré). `SerialService` fait donc une impulsion DTR
de 50 ms explicite → reset systématique → il renvoie tous les pots au boot (~1,5 s après
l'ouverture, temps du bootloader). Windows ne touche pas DTR à l'ouverture : pas d'impulsion là-bas.

**Pas d'attente fixe après ouverture.** La lecture démarre tout de suite (le bruit du bootloader
échoue simplement au parsing) ; le lien est déclaré prêt (`IsConnected`, `ConnectionChanged(true)`)
à la **première trame valide**, ou au bout de 2 s (`PostOpenSettleMs`) à défaut. Tant qu'il n'est
pas prêt, rien n'est écrit vers la carte (elle peut encore être dans son bootloader).
`ConnectionChanged(true)` est levé *avant* de dispatcher cette première trame ; à ce signal
`DeejOrchestrator` oublie l'état du `PotSmoother` (la rafale de boot est ré-appliquée même si
proche de l'ancienne valeur), applique cette rafale **sans OSD** (sinon popup à chaque login), et
demande à `LedController.ResendAll()` de renvoyer toutes les LEDs (la carte vient de rebooter).

## Configuration (`config.json`)

- Emplacement : dossier **par utilisateur**, pas à côté du binaire (un self-contained installé
  sous `Program Files`/`/opt` n'est souvent pas inscriptible) :
  - Windows : `%APPDATA%\DeejControl\config.json`
  - Linux : `$XDG_CONFIG_HOME/DeejControl/config.json` (repli `~/.config/...`)
  - Un ancien `config.json` trouvé à côté du binaire (`AppContext.BaseDirectory`) est migré une
    fois vers le nouvel emplacement s'il n'y a rien à la nouvelle destination.
- `comPort` : `"COM4"` (Windows) ou `"/dev/ttyACM0"` (Linux). Défaut adapté à l'OS via `ConfigService.DefaultPort()`.
- `input` : `"encoder"` ou `"pot"` · `targetType` : `"master"`, `"process"` ou `"others"` (voir `ChannelInput`/`ChannelTargetType` dans `Configuration.cs` — valeurs validées par `ConfigService`, pas juste des chaînes libres)
- `targetType: "others"` = équivalent de `deej.unmapped` : pilote toutes les sessions audio dont le process n'est la `target` d'**aucun** canal `process` (le `target` est ignoré, laissé vide). L'ensemble des process « mappés » est poussé au backend via `IAudioService.SetMappedProcesses(AudioStateHelper.MappedProcessNames(...))` à chaque chargement/changement de config (`DeejOrchestrator`). En `ledMode: "process"`, la LED s'allume s'il existe au moins une session non mappée.
- `invert` : inverse le sens du potentiomètre (n'affecte que l'input `pot`) · `step` : % par tick d'encodeur (doit être > 0, validé)
- `ledMode` : `"session"` (LED si session audio active) ou `"process"` (LED si process tourne)
- La config est **par machine** (un seul `config.json`, recréé au défaut si absent).
- `ConfigService.UpdateConfig(newConfig)` clone puis valide *avant* de remplacer la config active : un appelant peut donc muter l'objet qu'il a passé après l'appel sans corrompre l'état, et un rollback en cas d'échec de validation restaure vraiment l'ancienne config (ce n'était pas le cas avant — voir `ConfigServiceTests`).
- L'éditeur de canaux (`AssignPage`/`ChannelEditViewModel`) matche la ligne à sauvegarder/supprimer par un `EditorId` (`Guid` généré par ligne, préservé par `Clone()`), **jamais** par le `Slot` affiché : `Slot` est éditable par l'utilisateur, et surtout deux canaux fraîchement ajoutés partagent la même valeur par défaut tant qu'il n'a pas choisi — matcher dessus écrasait silencieusement la mauvaise ligne.

## Comportement des LEDs

| État | Couleur |
|------|---------|
| Cible absente (session/process selon mode) | Off |
| Actif, non muté | Vert |
| Muté | Rouge |

Règle centralisée dans `AudioStateHelper.ComputeLedState` (identique Win/Linux).

## Mapping process → audio (différence Win/Linux)

- **Windows** : match par nom de process via le PID de la session WASAPI. Les apps Store (MSIX) peuvent répartir leur son sur plusieurs process du même package (ex. Apple Music : `AppleMusic.exe` + `AMPLibraryAgent.exe`, qui joue le vrai son ; le mélangeur Windows affiche les deux comme « Apple Music ») : une `target` couvre donc aussi toutes les sessions des process du **même package family** (`GetPackageFamilyName`), et `others` les exclut de la même façon.
- **Linux** : match les *sink-inputs* PulseAudio par `application.process.binary`, `application.name`, ou le `comm` du PID (`/proc/<pid>/comm`). `pactl` est lancé avec `LC_ALL=C` pour des libellés non traduits.

Les noms de `target` peuvent différer entre OS (ex. `chrome` vs `chromium`) → c'est une donnée de config par machine.

## Build & exécution

### Windows
```powershell
dotnet build -c Release            # build solution
dotnet run --project src/DeejControl.App -f net10.0-windows   # lancer
powershell scripts/publish-windows.ps1   # → dist/win-x64/DeejControl.exe (self-contained)
```

### Linux — installation sur le poste de dev (autostart)
```bash
scripts/install-linux.sh               # publish R2R → ~/.local/opt/DeejControl + menu + autostart, puis lance
scripts/install-linux.sh --uninstall
```
- L'autostart (`~/.config/autostart/deejcontrol.desktop`, écrit par l'app elle-même — voir
  `AutostartService` — et lancé par GNOME via `app-deejcontrol@autostart.service`) passe `--minimized` : l'app démarre **dans le tray, sans
  créer la fenêtre** (elle n'est construite qu'à la première ouverture — `App.ShowWindow`).
- **Instance unique** (`Services/SingleInstance.cs`, named pipe par utilisateur) : un 2e
  lancement demande à la 1re d'afficher sa fenêtre puis quitte. C'est ce qui rend la fenêtre
  récupérable même sans icône tray.
- **Ordre de démarrage** : `Program.Main` appelle `App.StartCore()` (audio + config + boucle
  série, sur un thread de fond) **avant** d'initialiser Avalonia, pour que le boot de l'Arduino
  (~1,5 s) se fasse en parallèle du chargement de l'UI. Mesuré : port ouvert ~0,13 s après le
  lancement, volumes synchronisés ~1,6 s. Conséquence à respecter : rien de ce que l'orchestrateur
  déclenche ne doit toucher `Dispatcher.UIThread` avant l'init d'Avalonia (ça le lierait à un
  dispatcher nul pour de bon) — `AvaloniaOsdService` ignore tout appel tant que `MarkUiReady()`
  n'a pas été appelé.
- `PublishReadyToRun` est activé dans `DeejControl.App.csproj` (moins de JIT au démarrage).
- `DEEJ_DEBUG=1` : recopie le journal du moniteur série (onglet Appareil) sur stdout (diagnostic sans fenêtre).
- `dotnet build` de la solution fonctionne sous Linux grâce à `EnableWindowsTargeting`.

### Linux (Ubuntu) — distribution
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

### Releases et mise à jour automatique
- Version = `1.0.<git rev-list --count HEAD>`, calculée par la cible `DeejComputeVersion` de
  `DeejControl.App.csproj` (`-p:DeejBuildNumber=N` pour forcer) ; CI et builds locales donnent
  le même numéro pour le même commit. Ne pas réécrire l'historique de `main` : le compte baisserait
  et les apps installées ignoreraient les releases jusqu'à le dépasser.
- Seules les builds publiées avec `-p:DeejAutoUpdate=true` (CI, `install-linux.sh`,
  `publish-windows.ps1`) se mettent à jour (attribut `AssemblyMetadata("DeejAutoUpdate")`).
  `DEEJ_NO_UPDATE=1` coupe. Dépôt privé : jeton dans `update-token` à côté de `config.json`.
- Le dossier parent de l'installation doit être inscriptible (sinon mise à jour désactivée).
- Linux : le script passe par `systemd-run --user --scope` parce que l'app lancée par GNOME vit
  dans une unité systemd qui tue tout son cgroup quand le processus principal quitte.

## Points importants pour debugger

**Projet initialement généré par IA — certaines fonctionnalités peuvent être buguées.**

### Zones à risque connues
1. **Jitter potentiomètre** (`PotSmoother.cs`) — debounce + logique de flush, extraite dans une classe pure et **couverte par des tests unitaires** (`PotSmootherTests`). Si un canal pot saute, commencer par regarder si un test échoue/manque un cas.
   Règle non évidente : le bypass du filtre près des butées (`EntersEndpoint`) ne s'applique qu'à **l'arrivée** sur un rail, pas tant qu'on y reste. Un pot en butée émet quand même quelques LSB de bruit ADC ; avec un bypass inconditionnel (le comportement d'origine) chaque trame de bruit ré-appliquait 0 %, ce qui martelait le backend audio et faisait clignoter l'OSD par rafales.
2. **Cache volume encodeur** (`EncoderVolumeTracker.cs`) — fenêtre 250 ms, extraite en classe pure et testée (`EncoderVolumeTrackerTests`). Si un encodeur ignore des ticks, vérifier ici.
3. **Backend audio** — `IAudioService` a 2 implémentations, toutes deux avec un cache TTL (~300 ms) partagé entre canaux pour éviter de marteler COM/`pactl` à 10 Hz ; un `Set*` invalide le cache pour que la lecture suivante (OSD/LED) voie tout de suite le changement. Tester chaque OS séparément. Sous Linux, vérifier la sortie de `pactl list sink-inputs` si le mapping process échoue.
   Linux : le master (default sink) est caché aussi, et un `pactl subscribe` permanent invalide les caches sur événement (`sink-input`, `sink`, `server` ; les événements `client` sont ignorés exprès — chaque `pactl` lancé en génère). Tant qu'il tourne, un cache reste valide jusqu'à un événement (5 s max) ; s'il meurt, repli sur le TTL de 300 ms puis relance après 2 s. Les caches utilisent un compteur de génération : une invalidation pendant un fetch en cours empêche ce résultat d'être réutilisé. Avant ça : ~27 lancements de `pactl`/s en permanence.
4. **Threading** — `SerialService` tourne sur un thread background avec reconnexion automatique (voir « Connexion série ») ; les events traversent vers le thread UI via `Dispatcher.UIThread.Post`. `LedController` poll sur un timer threadpool (garde anti-réentrance) et protège `_lastLedStates` par le même verrou que `_channels`. Tous les `await` de la boucle série utilisent `ConfigureAwait(false)` : `Dispose()`/`StopAsync().Wait()` peuvent bloquer sans risque de deadlock même appelés depuis le thread UI.
5. **Config round-trip** — `config.json` est écrit en camelCase et relu avec `PropertyNameCaseInsensitive` (sinon la config se vide silencieusement). Voir aussi la note sur `UpdateConfig` dans la section Configuration : ne jamais muter `configService.Config` en place, toujours passer par `Config.Clone()` + `UpdateConfig(...)`.
6. **Wayland** — le chrome custom et l'OSD (positionnement absolu, click-through) sont best-effort sous Wayland ; X11 est sans souci. Le click-through de l'OSD est Windows-only (`#if WINDOWS`, P/Invoke user32).
   **OSD sous X11** : `OsdWindow` passe sa fenêtre en *override-redirect* (P/Invoke libX11, avant le premier `Show()`). Sans ça, la prévention du vol de focus de GNOME/mutter l'empile sous la fenêtre active et affiche une notification « “Window” est prêt » à chaque mouvement de slider — `ShowActivated="False"` ne l'évite pas.
7. **Tray sous GNOME** — la `TrayIcon` Avalonia nécessite l'extension AppIndicator sur GNOME (sinon pas d'icône, mais l'app tourne quand même). Fermer la fenêtre = réduire au tray (l'app reste vivante pour écouter l'Arduino). Sans AppIndicator, la fenêtre cachée se rouvre en relançant l'app (menu / `DeejControl`) grâce à l'instance unique.
   **Fin de session de l'OS** : à la déconnexion/au redémarrage, Avalonia ferme toutes les fenêtres (`WindowCloseReason.ApplicationShutdown`) ; si l'une annule, il répond « annuler » au gestionnaire de session (XSMP `InteractDone(cancel)` sous X11) et GNOME abandonne le redémarrage sans même ouvrir sa boîte de confirmation. `OnMainWindowClosing` ne réduit donc au tray que les fermetures de l'utilisateur ; le nettoyage (tray, updater, orchestrateur) se fait dans `desktop.Exit`. L'erreur « [IME] Error while destroying the context … IBus.Service Destroy » qui l'accompagne est seulement journalisée par Avalonia (attrapée), sans effet.
8. **CPU au repos** — ~3 % d'un cœur, surtout la boucle de lecture série : l'implémentation Unix de `System.IO.Ports` scrute à ~1 ms tant que des trames arrivent, et un pot bruité (±2 LSB, au-dessus d'un seuil de variation `POT_MIN_CHANGE = 2` côté firmware) en envoie ~10/s en continu. Levier le plus simple si besoin : monter ce seuil dans le firmware. (Les firmwares fournis n'ont plus de pot : ce point ne vaut que pour un firmware à potentiomètres.)

## Tests

```powershell
dotnet test src/DeejControl.Core.Tests/DeejControl.Core.Tests.csproj
```
Couvre `PotSmoother`, `EncoderVolumeTracker`, `AudioStateHelper`, `AutostartPlanner`, les mises à jour et `ConfigService` (validation,
round-trip, migration depuis l'ancien emplacement). `ConfigService` expose un constructeur
`internal` (chemins de config/legacy en paramètres) pour permettre aux tests de pointer vers un
dossier temporaire au lieu du vrai dossier utilisateur — voir `[InternalsVisibleTo]` dans
`DeejControl.Core/AssemblyInfo.cs`. Le reste (audio Windows/Linux, série, UI Avalonia) n'a pas de
tests automatisés — dépendances externes (COM, `pactl`, port série, fenêtres) non mockées.

## Contraintes à respecter
- Pas de DTR/RTS sur le port série (reboot Arduino) — sauf l'impulsion de reset volontaire faite à la connexion sous Linux (voir « Connexion série »).
- L'`id` de canal en config doit correspondre à l'`id` envoyé par l'Arduino.
- Les noms de process dans `target` sont normalisés (sans `.exe`).
- NAudio ne compile **que** pour la cible `-windows` → garder le code Windows sous `#if WINDOWS`.
- Ne jamais construire un nouveau `Channel`/`DeejConfig` avec des chaînes libres pour `Input`/`TargetType`/`LedMode` : utiliser les constantes `ChannelInput`/`ChannelTargetType`/`ChannelLedMode` (`Configuration.cs`), sinon `ConfigService.UpdateConfig` rejette la config.
