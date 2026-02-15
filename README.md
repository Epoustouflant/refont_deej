# refont_deej

Petit contrôleur de volume Windows en WPF pour piloter le son par canal via Arduino (potentiomètres / encodeurs), avec OSD et LEDs.

## Stack

- Windows 10/11
- .NET 8 Runtime
- Arduino connecté via USB (port série)

## Installation

1. Compiler le projet :
   ```bash
   cd src/DeejControl
   dotnet build -c Release
   ```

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

```
DeejOrchestrator
├── ConfigService (JSON)
├── SerialService (Arduino communication)
├── AudioService (NAudio/Windows Core Audio)
├── OsdService (Popup overlay)
└── LedController (LED status updates)
```

## Développement

### Structure du projet
```
src/DeejControl/
├── Models/           # Configuration, Events
├── Services/         # Logic métier
├── Views/           # UI Windows
├── ViewModels/      # MVVM ViewModels
├── App.xaml        # Application WPF
└── MainWindow.xaml # Interface principale
```

### Dépendances
- NAudio (Core Audio API)
- System.IO.Ports (Communication série)
- System.Text.Json (Configuration)
- WPF (.NET 8)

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