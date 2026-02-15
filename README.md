# refont_deej

Petit contrôleur de volume Windows en WPF pour piloter le son par canal via Arduino (potentiomètres / encodeurs), avec OSD et LEDs.

## Stack

- Windows 10/11
- .NET 10 (`net10.0-windows`)
- Arduino en USB série

## Lancer le projet

```powershell
cd src/DeejControl
dotnet run
```

Ou build release :

```powershell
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

## Firmware Arduino

Le sketch de base est dans `code_arduino/code_arduino.ino`.

Adapte simplement :

- le mapping des entrées (pots / encodeurs)
- le mapping des LEDs WS2812B

---