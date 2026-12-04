# Projet : Contrôleur de volume type Deej (version custom)

## Objectif
Créer une application desktop (Windows et Linux) permettant de contrôler le volume (et mute) par application ou master via un Arduino connecté en USB (port série).

Fonctionnalités principales :
- Support des potentiomètres ET des encodeurs rotatifs (configurable par canal)
- Click sur encodeur = mute
- Popup informative (OSD) lors des changements de volume
- LEDs par canal indiquant l’état :
  - Vert = actif et non mute
  - Rouge = mute
  - Éteint = aucune cible contrôlable

Cible : Windows et Linux (Ubuntu), depuis une seule base de code.

---

# Stack technique

## PC
- Langage : C# (.NET 10)
- UI : Avalonia 11 (cross-platform)
- Audio : NAudio (Core Audio / WASAPI) sous Windows ; PulseAudio / PipeWire via `pactl` sous Linux
- Communication série : System.IO.Ports.SerialPort
- Configuration : JSON (System.Text.Json)

## Arduino
- C++ Arduino
- Lecture :
  - potentiomètres analogiques
  - encodeurs rotatifs (quadrature)
  - boutons push
- LEDs :
  - sorties digitales (LED simple, bicolore ou RGB)

---

# Fonctionnement global

Arduino envoie des événements (mouvement, clic).
Le PC :
1. Applique le volume ou le mute sur la cible
2. Affiche un OSD
3. Met à jour les LEDs en renvoyant les états à l’Arduino

---

# Notion de canal (channel)

Chaque canal correspond à :
- un contrôle physique (pot ou encoder)
- une cible audio (application ou master)

Chaque canal possède :
- id
- nom
- type d’entrée (pot / encoder)
- cible (process ou master)
- step (pour encoder)
- ledMode

---

# Détection de cible

Deux modes possibles :

## Session mode (recommandé)
La LED s’allume seulement si une session audio existe réellement.

## Process mode
La LED s’allume si le process tourne même sans son.

---

# Gestion des potentiomètres

Entrée :
0 → 1023

Traitement :
- mapping vers 0–100%
- filtrage jitter :
  - appliquer uniquement si variation suffisante
  - limiter la fréquence d’updates

---

# Gestion des encodeurs

Entrée :
delta positif ou négatif

Traitement :
volume = clamp(volume + delta * step, 0..100)

Améliorations recommandées :
- accumulation sur quelques ms
- accélération si rotation rapide

---

# Click sur encodeur

Action :
Toggle mute sur la cible

---

# OSD (popup)

Doit afficher :
- nom du canal
- cible
- volume %
- état mute

Contraintes :
- petite fenêtre overlay
- bas droite
- disparaît automatiquement
- ne prend pas le focus

---

# LEDs par canal

États :

OFF   = aucune cible  
GREEN = actif non mute  
RED   = mute  

Mise à jour :
- périodique (5–10 Hz)
- uniquement si changement d’état

---

# Protocole série

Baudrate : 115200 (même valeur côté firmware et dans `config.json`)

Séparateur :
newline (\n)

---

## Arduino → PC

Potentiomètre :
P;<channelId>;<value>

Encoder :
E;<channelId>;<delta>

Click :
C;<channelId>

Exemples :
P;1;823  
E;0;-2  
C;0  

---

## PC → Arduino

LED :
L;<channelId>;<state>

States :
0 = OFF  
1 = GREEN  
2 = RED  

Exemples :
L;0;1  
L;3;0  

---

# Format de configuration (JSON)

Exemple :

{
  "comPort": "COM4",
  "baudRate": 115200,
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
    },
    {
      "id": 1,
      "name": "Chrome",
      "targetType": "process",
      "target": "chrome",
      "input": "pot",
      "ledMode": "session"
    },
    {
      "id": 2,
      "name": "Master",
      "targetType": "master",
      "input": "encoder",
      "step": 1
    }
  ]
}

---

# Architecture logicielle

## Modules recommandés

### ConfigLoader
Responsable de :
- charger le JSON
- valider la config
- exposer les channels

---

### SerialService
Responsable de :
- ouvrir le port série (COMx / /dev/ttyACM*)
- lire en continu
- parser les messages
- émettre des événements :
  - PotEvent
  - EncoderEvent
  - ClickEvent
- envoyer messages LED

---

### AudioController
Responsable de :
- récupérer sessions audio
- contrôler volume et mute
- exposer :
  SetVolume(channel, value)
  ToggleMute(channel)
  GetState(channel)

Doit gérer :
- plusieurs sessions pour un même process
- absence de session

---

### LedController
Responsable de :
- vérifier état de chaque canal
- envoyer état LED si changement

Fréquence :
5–10 Hz

---

### OsdService
Responsable de :
- afficher overlay
- timer auto-hide
- update si plusieurs events rapides

---

### Orchestrator (logique principale)
Responsable de :
- relier SerialService à AudioController
- déclencher OSD
- déclencher LED updates
- filtrer jitter et spam

---

# Gestion du jitter potentiomètre

Méthodes possibles :
- seuil minimum de variation
- limiter fréquence d’envoi
- lisser valeurs

---

# Gestion encodeur (recommandé)

- accumuler delta sur 10–20 ms
- appliquer en batch
- accélération si rotation rapide

---

# Arduino : comportement attendu

## Pots
- lire analogique
- envoyer seulement si variation significative

## Encoders
- détecter ticks
- accumuler delta
- envoyer périodiquement

## Boutons
- debounce logiciel
- envoyer C;id

## LEDs
- parser messages L
- appliquer état

---

# Critères d’acceptation

Doit fonctionner correctement si :

- pot bougé → volume suit proprement
- encoder tourné → variation fluide
- click → mute toggle immédiat
- OSD apparaît correctement
- LED reflète correctement état réel
- plusieurs sessions d’une même app gérées

---

# MVP recommandé (ordre de dev)

1. Lecture port série
2. Contrôle du master volume
3. Contrôle d’une app par process
4. Support encodeur
5. OSD
6. LEDs
7. Config JSON complète

---

# Résultat attendu

Application Windows et Linux capable de remplacer Deej avec :
- encodeurs
- mute click
- OSD propre
- LEDs intelligentes
- configuration flexible
