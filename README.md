# Deej Control - Contrôleur de volume Windows

Application Windows permettant de contrôler le volume par application via Arduino et contrôles physiques (potentiomètres/encodeurs).

## Fonctionnalités

- ✅ Support potentiomètres ET encodeurs rotatifs
- ✅ Click sur encodeur = mute/unmute
- ✅ OSD (popup) lors des changements
- ✅ LEDs par canal (état actif/mute/inactif)
- ✅ Interface de configuration
- ✅ Contrôle du master volume
- ✅ Contrôle par application (process)
- ✅ Filtrage anti-jitter
- ✅ Gestion des sessions audio Windows

## Prérequis

- Windows 10/11
- .NET 10 Runtime
- Arduino connecté via USB (port série)

## Installation

1. Compiler le projet :
   ```bash
   cd src/DeejControl
   dotnet build -c Release
   ```

2. Exécuter :
   ```bash
   dotnet run
   ```

## Configuration

### Interface graphique
- Bouton **Configure** dans l'application principale
- Configuration du port série (COM, baudrate)
- Ajout/suppression de canaux
- Configuration des cibles (process/master)
- Type d'entrée (encoder/potentiomètre)

### Fichier JSON
```json
{
  "comPort": "COM4",
  "baudRate": 9600,
  "osd": { "enabled": true, "timeoutMs": 1000 },
  "channels": [
    {
      "id": 0,
      "name": "Discord",
      "targetType": "process",
      "target": "discord",
      "input": "encoder",
      "step": 2,
      "ledMode": "session"
    }
  ]
}
```

## Protocole série

### Arduino → PC
- Potentiomètre : `P;<channelId>;<value>`
- Encodeur : `E;<channelId>;<delta>`
- Click : `C;<channelId>`

Exemples :
```
P;1;823
E;0;-2
C;0
```

### PC → Arduino
- LED : `L;<channelId>;<state>`
- States : 0=OFF, 1=GREEN, 2=RED

Exemples :
```
L;0;1
L;3;0
```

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
