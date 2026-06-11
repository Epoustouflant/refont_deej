# refont_deej

Contrôleur de volume **cross-platform (Windows + Linux/Ubuntu)** en Avalonia pour piloter le son par canal via Arduino (potentiomètres / encodeurs), avec OSD et LEDs. Une seule base de code, l'UI est partagée ; seule la couche audio diffère selon l'OS et est choisie au runtime.

## Stack

- .NET 10, **Avalonia 11** (UI cross-platform)
- Windows 10/11 → backend audio **NAudio** (Core Audio / WASAPI)
- Linux (Ubuntu) → backend audio **PulseAudio / PipeWire** via `pactl`
- Arduino connecté via USB (port série)

## Installation

Compiler la solution :
```bash
dotnet build -c Release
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
Le port série est `/dev/ttyACM0` ou `/dev/ttyUSB0` sous Linux (au lieu de `COMx`).

## Configuration

Le fichier `config.json` à la racine pilote le port série, l'OSD et les canaux.

Base recommandée :

```json
{
  "comPort": "COM4",
  "baudRate": 9600,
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

## Protocole série

Arduino -> PC :

- `P;<channelId>;<0..1023>` (pot)
- `E;<channelId>;<delta>` (encodeur)
- `C;<channelId>` (click)

PC -> Arduino :

- `L;<channelId>;<state>`
- `state`: `0=Off`, `1=Green`, `2=Red`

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
├── LedController                     # MAJ LEDs (10 Hz)
├── IAudioService / IOsdService       # interfaces (injectées)
└── AudioStateHelper                  # règles volume/LED partagées

DeejControl.Audio (net10.0 ; net10.0-windows)
├── WindowsAudioService  (#if WINDOWS, NAudio)
├── PulseAudioService    (Linux, pactl)
└── AudioServiceFactory  (choix runtime)

DeejControl.App (Avalonia, net10.0 ; net10.0-windows)
├── MainWindow + Views/ (Mixer, Channels, Connection, Monitor, OSD)
├── ViewModels/ (MVVM)
└── App.axaml.cs (composition root + TrayIcon)
```

### Dépendances
- Avalonia 11 (UI cross-platform)
- NAudio (audio Windows, cible -windows uniquement)
- pactl / pulseaudio-utils (audio Linux, fourni par le système)
- System.IO.Ports (communication série)
- System.Text.Json (configuration)

## Test

1. **Sans Arduino** : L'application démarre et affiche les canaux configurés
2. **Avec Arduino** : Connecter via le bouton "Connect"
3. **Test volume master** : Fonctionne immédiatement
4. **Test applications** : Lancer Chrome, Discord, etc.

## Troubleshooting

### Erreurs communes
- **Port série introuvable** : Vérifier COM port dans Device Manager
- **Pas de sessions audio** : Lancer l'application cible et jouer du son
- **LEDs ne s'allument pas** : Vérifier le mode LED (session vs process)

### Logs
- Onglet "Serial Monitor" pour voir les événements
- Messages d'état dans la barre de statut

## Code Arduino (exemple basique)

```cpp
// Exemple minimal Arduino
void setup() {
  Serial.begin(9600);
}

void loop() {
  // Lecture encodeur, envoi E;0;1 ou E;0;-1
  // Lecture bouton, envoi C;0
  // Lecture LED : L;0;1 -> allumer LED verte
}
```

## Prochaines étapes

1. **Hardware** : Câbler Arduino avec encodeurs/potentiomètres
2. **Code Arduino** : Implémenter lecture hardware + communication
3. **Test complet** : Validation avec setup physique
4. **Optimisations** : Accélération encodeur, amélioration filtrage

---

**Note** : Ce projet remplace Deej avec des fonctionnalités avancées (encodeurs, mute click, OSD, LEDs intelligentes).