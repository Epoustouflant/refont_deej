// DeejControl firmware — 3 encodeurs rotatifs (KY-040 ou équivalent), sans potentiomètre.
//
// Câblage :
//   Encodeur      CLK   DT   SW    canal (= "id" dans config.json)
//   1 (gauche)    D2    D3   D4    0
//   2             D5    D6   D7    1
//   3             D8    D9   D10   2
//   + et GND de chaque encodeur sur 5V / GND.
//
//   Bande WS2812B optionnelle (une LED par encodeur) : DIN sur D11.
//   (D8, utilisé par le firmware principal pour les LEDs, est pris ici par l'encodeur 3.)
//   Pas de bande / pas de lib Adafruit NeoPixel installée → mettre USE_LEDS à 0.
//
// Protocole (identique au firmware principal, voir CLAUDE.md) :
//   Arduino → PC : E;<id>;<+1|-1>   (rotation, un message par cran)
//                  C;<id>           (appui sur le bouton → mute)
//   PC → Arduino : L;<id>;<state>   (0 = Off, 1 = Vert, 2 = Rouge)
//
// Le baudRate de config.json doit valoir 115200 (même valeur que BAUD_RATE ci-dessous).

#define USE_LEDS 1

#if USE_LEDS
#include <Adafruit_NeoPixel.h>
#endif

const long BAUD_RATE = 115200;

// -------- Encodeurs --------
struct EncoderConfig {
  uint8_t pinClk;
  uint8_t pinDt;
  uint8_t pinSw;
  uint8_t channelId;
  bool reverse; // true = inverse le sens de rotation de cet encodeur
};

const EncoderConfig ENCODERS[] = {
  // {CLK, DT, SW, channelId, reverse}
  {2, 3, 4,  0, false}, // encodeur 1 (gauche)
  {5, 6, 7,  1, false}, // encodeur 2
  {8, 9, 10, 2, false}, // encodeur 3
};
const uint8_t ENCODER_COUNT = sizeof(ENCODERS) / sizeof(ENCODERS[0]);

const unsigned long BUTTON_DEBOUNCE_MS = 30;

// Type d'encodeur :
//   1 = demi-pas : un cran = un demi-cycle, l'encodeur se repose alternativement sur 11 et 00
//       (cas de la plupart des KY-040 vendus aujourd'hui).
//   0 = pas complet : un cran = un cycle complet 11 → 01 → 00 → 10 → 11.
// Symptôme d'un mauvais réglage : le volume ne bouge qu'un cran sur deux (mettre 1), ou deux
// fois par cran (mettre 0).
#define HALF_STEP 1

// Décodage quadrature par machine à états (type Ben Buxton) : un événement n'est émis qu'au
// retour sur un cran. Les rebonds des contacts font des allers-retours dans la table sans
// jamais atteindre l'état final → pas de faux ticks, et pas de dérive si une transition est
// ratée (on se resynchronise à chaque cran, contrairement à un simple compteur ±4).
const uint8_t DIR_CW      = 0x10;
const uint8_t DIR_CCW     = 0x20;

#if HALF_STEP
const uint8_t R_START       = 0x0; // au repos sur 11
const uint8_t R_CCW_BEGIN   = 0x1;
const uint8_t R_CW_BEGIN    = 0x2;
const uint8_t R_START_M     = 0x3; // au repos sur 00
const uint8_t R_CW_BEGIN_M  = 0x4;
const uint8_t R_CCW_BEGIN_M = 0x5;

// Index colonne = (CLK << 1) | DT
const uint8_t ENC_TABLE[6][4] = {
  /* R_START       */ {R_START_M,              R_CW_BEGIN,    R_CCW_BEGIN,   R_START},
  /* R_CCW_BEGIN   */ {R_START_M | DIR_CCW,    R_START,       R_CCW_BEGIN,   R_START},
  /* R_CW_BEGIN    */ {R_START_M | DIR_CW,     R_CW_BEGIN,    R_START,       R_START},
  /* R_START_M     */ {R_START_M,              R_CCW_BEGIN_M, R_CW_BEGIN_M,  R_START},
  /* R_CW_BEGIN_M  */ {R_START_M,              R_START_M,     R_CW_BEGIN_M,  R_START | DIR_CW},
  /* R_CCW_BEGIN_M */ {R_START_M,              R_CCW_BEGIN_M, R_START_M,     R_START | DIR_CCW},
};
#else
const uint8_t R_START     = 0x0;
const uint8_t R_CW_FINAL  = 0x1;
const uint8_t R_CW_BEGIN  = 0x2;
const uint8_t R_CW_NEXT   = 0x3;
const uint8_t R_CCW_BEGIN = 0x4;
const uint8_t R_CCW_FINAL = 0x5;
const uint8_t R_CCW_NEXT  = 0x6;

// Index colonne = (CLK << 1) | DT
const uint8_t ENC_TABLE[7][4] = {
  /* R_START     */ {R_START,     R_CW_BEGIN,  R_CCW_BEGIN, R_START},
  /* R_CW_FINAL  */ {R_CW_NEXT,   R_START,     R_CW_FINAL,  R_START | DIR_CW},
  /* R_CW_BEGIN  */ {R_CW_NEXT,   R_CW_BEGIN,  R_START,     R_START},
  /* R_CW_NEXT   */ {R_CW_NEXT,   R_CW_BEGIN,  R_CW_FINAL,  R_START},
  /* R_CCW_BEGIN */ {R_CCW_NEXT,  R_START,     R_CCW_BEGIN, R_START},
  /* R_CCW_FINAL */ {R_CCW_NEXT,  R_CCW_FINAL, R_START,     R_START | DIR_CCW},
  /* R_CCW_NEXT  */ {R_CCW_NEXT,  R_CCW_FINAL, R_CCW_BEGIN, R_START},
};
#endif

struct EncoderState {
  uint8_t rotState;
  bool btnStable;
  bool btnLastRead;
  unsigned long btnLastChangeMs;
};
EncoderState encoderStates[ENCODER_COUNT];

// -------- LEDs WS2812B (pixel i = encodeur i de ENCODERS[]) --------
#if USE_LEDS
const uint8_t LED_DATA_PIN = 11;
const uint16_t LED_COUNT = ENCODER_COUNT;
const uint8_t LED_BRIGHTNESS = 80; // 0..255

Adafruit_NeoPixel strip(LED_COUNT, LED_DATA_PIN, NEO_GRB + NEO_KHZ800);
#endif

// -------- Réception série --------
char serialLine[64];
uint8_t serialPos = 0;

void setup() {
  Serial.begin(BAUD_RATE);

  for (uint8_t i = 0; i < ENCODER_COUNT; i++) {
    pinMode(ENCODERS[i].pinClk, INPUT_PULLUP);
    pinMode(ENCODERS[i].pinDt, INPUT_PULLUP);
    pinMode(ENCODERS[i].pinSw, INPUT_PULLUP);

    encoderStates[i].rotState = R_START;
#if HALF_STEP
    // L'encodeur peut être au repos sur 00 au démarrage : partir du bon état, sinon le
    // premier cran est perdu.
    if (digitalRead(ENCODERS[i].pinClk) == LOW && digitalRead(ENCODERS[i].pinDt) == LOW) {
      encoderStates[i].rotState = R_START_M;
    }
#endif

    const bool pressed = digitalRead(ENCODERS[i].pinSw) == LOW;
    encoderStates[i].btnStable = pressed;
    encoderStates[i].btnLastRead = pressed;
    encoderStates[i].btnLastChangeMs = 0;
  }

#if USE_LEDS
  strip.begin();
  strip.setBrightness(LED_BRIGHTNESS);
  strip.clear();
  strip.show();
#endif
}

void loop() {
  handleSerialRx();
  pollEncoders();
}

void pollEncoders() {
  const unsigned long now = millis();

  for (uint8_t i = 0; i < ENCODER_COUNT; i++) {
    // --- Rotation ---
    const uint8_t clk = digitalRead(ENCODERS[i].pinClk) ? 1 : 0;
    const uint8_t dt = digitalRead(ENCODERS[i].pinDt) ? 1 : 0;
    const uint8_t pins = (clk << 1) | dt;

    encoderStates[i].rotState = ENC_TABLE[encoderStates[i].rotState & 0x0F][pins];
    const uint8_t dir = encoderStates[i].rotState & 0x30;

    if (dir != 0) {
      int8_t delta = (dir == DIR_CW) ? +1 : -1;
      if (ENCODERS[i].reverse) {
        delta = -delta;
      }
      sendEncoderDelta(ENCODERS[i].channelId, delta);
    }

    // --- Bouton (anti-rebond, envoi uniquement à l'appui) ---
    const bool pressed = digitalRead(ENCODERS[i].pinSw) == LOW;
    if (pressed != encoderStates[i].btnLastRead) {
      encoderStates[i].btnLastRead = pressed;
      encoderStates[i].btnLastChangeMs = now;
    }

    if ((now - encoderStates[i].btnLastChangeMs) >= BUTTON_DEBOUNCE_MS &&
        pressed != encoderStates[i].btnStable) {
      encoderStates[i].btnStable = pressed;
      if (pressed) {
        Serial.print("C;");
        Serial.println(ENCODERS[i].channelId);
      }
    }
  }
}

void sendEncoderDelta(uint8_t channelId, int8_t delta) {
  Serial.print("E;");
  Serial.print(channelId);
  Serial.print(';');
  Serial.println(delta);
}

void handleSerialRx() {
  while (Serial.available() > 0) {
    const char c = (char)Serial.read();

    if (c == '\r') {
      continue;
    }

    if (c == '\n') {
      serialLine[serialPos] = '\0';
      if (serialPos > 0) {
        processLine(serialLine);
      }
      serialPos = 0;
      continue;
    }

    if (serialPos < sizeof(serialLine) - 1) {
      serialLine[serialPos++] = c;
    } else {
      serialPos = 0; // ligne trop longue : on la jette
    }
  }
}

void processLine(char *line) {
  // Attendu : L;<channelId>;<state>
  if (line[0] != 'L' || line[1] != ';') {
    return;
  }

  char *p1 = strchr(line, ';');
  if (!p1) return;
  char *p2 = strchr(p1 + 1, ';');
  if (!p2) return;

  *p2 = '\0';
  const int channelId = atoi(p1 + 1);
  const int state = atoi(p2 + 1);

  setLedState((uint8_t)channelId, (uint8_t)state);
}

void setLedState(uint8_t channelId, uint8_t state) {
#if USE_LEDS
  for (uint8_t i = 0; i < ENCODER_COUNT; i++) {
    if (ENCODERS[i].channelId != channelId) {
      continue;
    }

    uint32_t color;
    switch (state) {
      case 1: // Vert
        color = strip.Color(0, 80, 0);
        break;
      case 2: // Rouge
        color = strip.Color(80, 0, 0);
        break;
      default: // Off
        color = strip.Color(0, 0, 0);
        break;
    }

    if (i < LED_COUNT) {
      strip.setPixelColor(i, color);
      strip.show();
    }
    return;
  }
#else
  (void)channelId;
  (void)state;
#endif
}
