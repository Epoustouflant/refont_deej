# refont_deej

Contrôleur de volume **cross-platform (Windows + Linux/Ubuntu)** en Avalonia pour piloter le son par canal via Arduino (potentiomètres / encodeurs), avec OSD et LEDs. L'originalité par rapport à [deej](https://github.com/omriharel/deej) : le support des **encodeurs rotatifs** (click = mute, LED par canal) en plus des potentiomètres, le tout configurable dans l'app. Une seule base de code, l'UI est partagée ; seule la couche audio diffère selon l'OS et est choisie au runtime.

## Stack

- .NET 10, **Avalonia 11** (UI cross-platform)
- Windows 10/11 → backend audio **NAudio** (Core Audio / WASAPI)
- Linux (Ubuntu) → backend audio **PulseAudio / PipeWire** via `pactl`
- Arduino connecté via USB (port série)

## Installation

Compiler la solution :
```bash
dotnet build -c Release   # sous Linux, compile aussi la cible -windows (EnableWindowsTargeting)
```

### Lancer (dev)
```bash
# Windows
dotnet run --project src/DeejControl.App -f net10.0-windows
# Linux
dotnet run --project src/DeejControl.App -f net10.0
```

### Publier (self-contained, sans runtime à installer)
```powershell
powershell scripts/publish-windows.ps1   # → dist/win-x64/DeejControl.exe
powershell scripts/publish-linux.ps1     # → dist/linux-x64/  (copier sur Ubuntu)
```

### Prérequis Linux
```bash
sudo apt install pulseaudio-utils      # fournit pactl (OK aussi sous PipeWire)
sudo usermod -aG dialout $USER         # accès au port série, puis re-login
cd dist/linux-x64 && chmod +x run.sh && ./run.sh
```
Le port série est `/dev/ttyACM0` ou `/dev/ttyUSB0` sous Linux (au lieu de `COMx`). Mieux :
le chemin stable `/dev/serial/by-id/usb-...`, qui ne change pas si un autre adaptateur série
est branché (`ls /dev/serial/by-id/`).

### Installer sur un poste Linux (démarrage automatique au login)
```bash
scripts/install-linux.sh               # build + installation, puis lance l'app dans le tray
scripts/install-linux.sh --uninstall   # retire tout ce qui suit (garde config.json)
```
Installation pour l'utilisateur courant, **sans sudo**. Prérequis : le SDK .NET 10 (`dotnet` dans
le PATH, ou installé par utilisateur dans `~/.dotnet` — le script le trouve tout seul). Le script
avertit (sans bloquer) si `pactl` manque ou si l'utilisateur n'est pas dans le groupe `dialout`.

Ce qu'il fait :
1. `dotnet publish` self-contained + ReadyToRun (pas de runtime .NET à installer, démarrage rapide) ;
2. arrête l'instance en cours s'il y en a une (`pkill -x DeejControl`) ;
3. copie l'app dans `~/.local/opt/DeejControl/` (remplacée entièrement à chaque installation) ;
4. crée l'entrée de menu `~/.local/share/applications/deejcontrol.desktop` + l'icône ;
5. lance l'app tout de suite (pas besoin de se reconnecter), qui crée elle-même son lancement au
   démarrage (voir « Lancement au démarrage de l'ordinateur »).

**Mettre à jour** : rien à faire, l'app se met à jour toute seule à chaque fusion dans `main`
(voir « Releases et mise à jour automatique »). Relancer `scripts/install-linux.sh` sert seulement
à installer une première fois ou à tester une build locale.

Au quotidien : l'app tourne en tray ; l'entrée de menu « deej·studio » (ou relancer
`DeejControl`) ré-affiche la fenêtre de l'instance déjà lancée — une seule instance par
utilisateur. Fermer la fenêtre la renvoie dans le tray ; « Quitter » dans le menu du tray quitte.

Démarrage : le port série est ouvert ~0,1 s après le lancement, avant même l'interface ;
l'Arduino est redémarré à la connexion pour qu'il renvoie la position de tous les sliders, et les
volumes sont appliqués ~1,6 s après le lancement (dont ~1,5 s de bootloader Arduino).

Dépannage : `DEEJ_DEBUG=1 ~/.local/opt/DeejControl/DeejControl` affiche le journal de l'onglet
Moniteur série de l'onglet Appareil sur la console (arrêter d'abord l'instance du tray, sinon ce lancement ne fait que
ré-afficher sa fenêtre). Lancée par l'autostart, la sortie console de l'app va dans le journal :
`journalctl --user -u app-deejcontrol@autostart.service`.

Sous Windows, `scripts/publish-windows.ps1` publie dans `dist/win-x64/` après avoir arrêté puis relancé l'instance en cours.

## Lancement au démarrage de l'ordinateur

L'app installée (release, `scripts/install-linux.sh` ou `scripts/publish-windows.ps1`) se lance
toute seule à l'ouverture de session, **en arrière-plan** : directement dans le tray, sans fenêtre
(`--minimized`). C'est le réglage « Lancer au démarrage de l'ordinateur » de l'onglet Appareil,
activé par défaut (`startWithSystem` dans `config.json`). À chaque lancement, l'app remet l'entrée
du système en accord avec ce réglage (et la corrige si l'app a été déplacée) :
- **Windows** : tâche planifiée « Deej Autostart » déclenchée à l'ouverture de session (sans
  droits d'administrateur). Une tâche plutôt qu'une entrée « Démarrage » (clé `Run`) : Windows la
  lance tout de suite, avant les autres applications, et deej répond bien plus tôt. L'app reprend
  la tâche existante (créée à la main, sans `--minimized`, elle ouvrait la fenêtre) ;
- **Linux** : `~/.config/autostart/deejcontrol.desktop` (autostart XDG : GNOME, KDE…).

Les builds de développement (`dotnet run`) ne s'inscrivent jamais. Un lancement `--minimized`
alors que l'app tourne déjà se ferme sans rien afficher.

## Releases et mise à jour automatique

À chaque push sur `main` (chaque fil fusionné), `.github/workflows/release.yml` lance les tests,
publie les deux builds (Linux et Windows, self-contained, ReadyToRun) et crée la release
`v1.0.<n>` sur GitHub, où `n` est le nombre de commits de `main`. Les dix dernières releases sont
gardées.

L'app installée (par `scripts/install-linux.sh` ou `scripts/publish-windows.ps1`, ou extraite
d'une release) regarde la dernière release 15 s après son lancement puis toutes les 10 min.
Une version plus récente est téléchargée, vérifiée (SHA-256 fourni par GitHub) et extraite à côté
du dossier d'installation (`<dossier>.update`), puis installée :
- tout de suite si la fenêtre est fermée (app dans le tray) : l'app quitte, un petit script
  échange les dossiers et la relance en `--minimized` (quelques secondes, l'Arduino est resynchronisé
  à la reconnexion) ;
- sinon au prochain passage dans le tray, ou par le bouton de l'onglet Appareil, qui affiche aussi
  la version en cours et l'état de la mise à jour.

L'emplacement d'installation ne change pas (raccourcis et lancement au démarrage restent
valables). Une build locale a pour version le nombre de commits de sa branche : une build d'un fil
en avance sur `main` n'est pas remplacée tant que `main` ne l'a pas rattrapée.

- Dépôt privé : l'app a besoin d'un jeton GitHub en lecture (fine-grained, « Contents: Read-only »
  sur ce dépôt), dans le fichier `update-token` à côté de `config.json`
  (`%APPDATA%\DeejControl\update-token`, `~/.config/DeejControl/update-token`) ou dans
  `DEEJ_UPDATE_TOKEN`. Dépôt public : rien à faire.
- `DEEJ_NO_UPDATE=1` coupe la mise à jour. `dotnet run` et les builds sans `-p:DeejAutoUpdate=true`
  ne se mettent jamais à jour.

## Configuration

Le fichier `config.json` pilote le port série, l'OSD et les canaux. Il est dans un dossier par
utilisateur (créé avec des valeurs par défaut au premier lancement) :
Windows `%APPDATA%\DeejControl\config.json`, Linux `~/.config/DeejControl/config.json`.

L'application a trois onglets : **Mixer** (un fader par canal, déplaçable à la souris pour les
encodeurs), **Assignations** (éditeur des canaux et des applis audio détectées) et **Appareil**
(port série, débit, Reconnecter/Déconnecter, moniteur série, version et mise à jour). Les canaux
se règlent dans Assignations ; le fichier n'a pas besoin d'être édité à la main.

Champs d'un canal :

| Champ | Valeurs |
|-------|---------|
| `id` | doit correspondre à l'`id` envoyé par l'Arduino |
| `targetType` | `master` (volume général), `process` (une appli, nom du process sans `.exe` dans `target`) ou `others` (toutes les sessions non pilotées par un autre canal, `target` vide, comme `deej.unmapped`) |
| `input` | `encoder` ou `pot` |
| `step` | pourcentage par cran d'encodeur (> 0) |
| `invert` | `true` pour inverser le sens d'un potentiomètre |
| `ledMode` | `session` ou `process` (voir « Modes LED ») |

Les noms de `target` peuvent différer entre OS (`chrome` / `chromium`) : la config est par machine.

Base recommandée :

```json
{
  "comPort": "COM4",
  "baudRate": 115200,
  "osd": {
    "enabled": true,
    "timeoutMs": 1000
  },
  "channels": [
    {
      "id": 0,
      "name": "Discord",
      "targetType": "process",
      "target": "discord",
      "input": "encoder",
      "step": 2,
      "ledMode": "session"
    },
    {
      "id": 1,
      "name": "Master",
      "targetType": "master",
      "target": "",
      "input": "pot",
      "ledMode": "session"
    }
  ]
}
```

Un exemple à trois canaux est dans `config.example.json`.

## Protocole série

Arduino -> PC :

- `P;<channelId>;<0..1023>` (pot)
- `E;<channelId>;<delta>` (encodeur)
- `C;<channelId>` (click)

PC -> Arduino :

- `L;<channelId>;<state>`
- `state`: `0=Off`, `1=Green`, `2=Red`

Débit : 115200 par défaut, côté firmware (`BAUD_RATE`) comme dans `config.json` (`baudRate`) :
les deux doivent rester alignés. Au démarrage de la connexion sous Linux, l'app fait une impulsion
DTR de 50 ms pour redémarrer la carte, qui renvoie alors la position de tous les pots.

## Modes LED

### Session mode (recommandé)
LED s'allume seulement si session audio active

### Process mode  
LED s'allume si processus existe (même sans son)

## États LED

- **OFF** (éteinte) = Aucune cible contrôlable
- **GREEN** (verte) = Actif et non muté
- **RED** (rouge) = Muté

## Architecture

3 projets : le cœur portable, la couche audio à deux backends, et l'UI Avalonia.

```
DeejControl.Core (net10.0)            # cerveau portable, aucune dépendance UI/audio natif
├── DeejOrchestrator                  # logique centrale
├── SerialService                     # communication Arduino
├── ConfigService                     # config.json
├── PotSmoother / EncoderVolumeTracker # filtrage pot, cache encodeur
├── UpdatePlanner / UpdateService     # choix et téléchargement des mises à jour
├── LedController                     # MAJ LEDs (10 Hz)
├── IAudioService / IOsdService       # interfaces (injectées)
└── AudioStateHelper                  # règles volume/LED partagées

DeejControl.Audio (net10.0 ; net10.0-windows)
├── WindowsAudioService  (#if WINDOWS, NAudio)
├── PulseAudioService    (Linux, pactl)
└── AudioServiceFactory  (choix runtime)

DeejControl.App (Avalonia, net10.0 ; net10.0-windows)
├── MainWindow + Views/ (MixerPage, AssignPage, DevicePage, OsdWindow)
├── ViewModels/ (MVVM)
├── Services/ (OSD, instance unique, mise à jour auto)
└── App.axaml.cs (composition root + TrayIcon)
```

### Dépendances
- Avalonia 11 (UI cross-platform)
- NAudio (audio Windows, cible -windows uniquement)
- pactl / pulseaudio-utils (audio Linux, fourni par le système)
- System.IO.Ports (communication série)
- System.Text.Json (configuration)
- xUnit (tests de `DeejControl.Core`)

## Tests

Tests unitaires du cœur (`PotSmoother`, `EncoderVolumeTracker`, `AudioStateHelper`, `ConfigService`,
mise à jour automatique) :
```bash
dotnet test src/DeejControl.Core.Tests/DeejControl.Core.Tests.csproj
```
Audio, série et UI n'ont pas de tests automatisés. À la main :

1. **Sans Arduino** : l'application démarre et affiche les canaux configurés
2. **Avec Arduino** : la connexion se fait toute seule (nouvelle tentative toutes les 3 s) ; sinon onglet Appareil → Reconnecter
3. **Volume master** : fonctionne immédiatement
4. **Applications** : lancer Chrome, Discord, etc. et jouer du son

## Troubleshooting

### Erreurs communes
- **Port série introuvable** : onglet Appareil → « Chercher les ports » (Gestionnaire de périphériques sous Windows, `ls /dev/serial/by-id/` sous Linux)
- **Pas de sessions audio** : lancer l'application cible et jouer du son
- **LEDs ne s'allument pas** : vérifier le mode LED (session vs process)
- **Volume qui ne bouge qu'un cran sur deux (encodeur)** : réglage `HALF_STEP` du firmware

### Logs
- Onglet « Appareil » : moniteur série (trames reçues et envoyées)
- Messages d'état dans l'en-tête de la fenêtre

## Firmware Arduino

Deux sketches, dans `code_arduino/` et `code_arduino_3encodeurs/`. Ils sont identiques à un
réglage près : trois encodeurs (CLK/DT/SW = D2-D4, D5-D7, D8-D10 → canaux 0/1/2), sans
potentiomètre, avec LEDs WS2812B sur D11 désactivées dans le premier (`USE_LEDS 0`) et activées
dans le second (`USE_LEDS 1`). Broches, débit (`BAUD_RATE`), sens de chaque encodeur (`reverse`)
et `HALF_STEP` se règlent en tête de fichier. Bibliothèque requise pour les LEDs : Adafruit NeoPixel.

---

**Note** : Ce projet remplace Deej avec des fonctionnalités avancées (encodeurs, mute click, OSD, LEDs intelligentes).
