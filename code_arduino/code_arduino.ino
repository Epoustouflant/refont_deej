// Deej firmware for refont_deej desktop app
// Protocol:
//  - TX to PC: P;<channelId>;<0..1023>, E;<channelId>;<delta>, C;<channelId>
//  - RX from PC: L;<channelId>;<state> where state: 0=Off, 1=Green, 2=Red

#include <Adafruit_NeoPixel.h>

struct EncoderConfig {
  uint8_t pinA;     // clk
  uint8_t pinB;     // dt
  uint8_t pinBtn;   // sw
  uint8_t channelId;
};

struct PotConfig {
  uint8_t pin;
  uint8_t channelId;
};

struct EncoderState {
  uint8_t prevAB;
  int8_t accum;
  bool btnStable;
  bool btnLastRead;
  unsigned long btnLastChangeMs;
};

struct ChannelLedMap {
  uint8_t channelId;
  uint16_t ledIndex;
};

// 115200 (not 9600): at 9600 baud, Serial.println blocks for ~9ms per "P;id;val" message once
// the TX buffer fills, and with 4 pots changing in the same 20ms poll tick that can add up to
// more time than the poll interval itself — starving pollEncoders()/handleSerialRx() for the
// duration. 115200 shrinks that same burst to ~1ms. Must match DeejControl's config.json baudRate.
const long BAUD_RATE = 115200;

// -------- Inputs mapping --------
const PotConfig POTS[] = {
  // {pin, channelId}
  {A0, 1},
  {A1, 2},
  {A2, 3},
  {A3, 4}
};

const EncoderConfig ENCODERS[] = {
  // {clk, dt, sw, channelId}
  {2, 3, 4, 0}
  // ,{5, 6, 7, 2}
};

const uint8_t ENCODER_COUNT = sizeof(ENCODERS) / sizeof(ENCODERS[0]);
const uint8_t POT_COUNT = sizeof(POTS) / sizeof(POTS[0]);
EncoderState encoderStates[ENCODER_COUNT];

// -------- WS2812B mapping --------
const uint8_t LED_DATA_PIN = 8;
const uint16_t LED_COUNT = 8; // total number of pixels in your strip/ring
const uint8_t LED_BRIGHTNESS = 80; // 0..255

Adafruit_NeoPixel strip(LED_COUNT, LED_DATA_PIN, NEO_GRB + NEO_KHZ800);

const ChannelLedMap CHANNEL_LED_MAP[] = {
  // {channelId, pixelIndex} — only channels 0/1 have an LED wired up so far.
  // Pots 2-4 (added above) work fine without an entry here; add one per pot
  // if you wire more pixels (LED_COUNT=8 leaves room for it).
  {0, 0},
  {1, 1}
  // ,{2, 2}
  // ,{3, 3}
  // ,{4, 4}
};
const uint8_t CHANNEL_LED_MAP_COUNT = sizeof(CHANNEL_LED_MAP) / sizeof(CHANNEL_LED_MAP[0]);

const unsigned long POT_INTERVAL_MS = 20;
const int POT_MIN_CHANGE = 2;
const unsigned long BUTTON_DEBOUNCE_MS = 30;

unsigned long lastPotReadMs = 0;
int lastPotValues[POT_COUNT];

char serialLine[64];
uint8_t serialPos = 0;

void setup() {
  Serial.begin(BAUD_RATE);

  for (uint8_t i = 0; i < POT_COUNT; i++) {
    pinMode(POTS[i].pin, INPUT);
    lastPotValues[i] = -1;
  }

  for (uint8_t i = 0; i < ENCODER_COUNT; i++) {
    pinMode(ENCODERS[i].pinA, INPUT_PULLUP);
    pinMode(ENCODERS[i].pinB, INPUT_PULLUP);
    pinMode(ENCODERS[i].pinBtn, INPUT_PULLUP);

    const uint8_t a = digitalRead(ENCODERS[i].pinA) ? 1 : 0;
    const uint8_t b = digitalRead(ENCODERS[i].pinB) ? 1 : 0;
    encoderStates[i].prevAB = (a << 1) | b;
    encoderStates[i].accum = 0;

    const bool btn = digitalRead(ENCODERS[i].pinBtn) == LOW;
    encoderStates[i].btnStable = btn;
    encoderStates[i].btnLastRead = btn;
    encoderStates[i].btnLastChangeMs = 0;
  }

  strip.begin();
  strip.setBrightness(LED_BRIGHTNESS);
  strip.clear();
  strip.show();
}

void loop() {
  handleSerialRx();
  pollPot();
  pollEncoders();
}

void pollPot() {
  const unsigned long now = millis();
  if (now - lastPotReadMs < POT_INTERVAL_MS) {
    return;
  }
  lastPotReadMs = now;

  for (uint8_t i = 0; i < POT_COUNT; i++) {
    int value = analogRead(POTS[i].pin);
    if (lastPotValues[i] < 0 || abs(value - lastPotValues[i]) >= POT_MIN_CHANGE) {
      lastPotValues[i] = value;
      Serial.print("P;");
      Serial.print(POTS[i].channelId);
      Serial.print(';');
      Serial.println(value);
    }
  }
}

void pollEncoders() {
  static const int8_t QDEC[16] = {
    0, -1, +1, 0,
    +1, 0, 0, -1,
    -1, 0, 0, +1,
    0, +1, -1, 0
  };

  const unsigned long now = millis();

  for (uint8_t i = 0; i < ENCODER_COUNT; i++) {
    const uint8_t a = digitalRead(ENCODERS[i].pinA) ? 1 : 0;
    const uint8_t b = digitalRead(ENCODERS[i].pinB) ? 1 : 0;
    const uint8_t currAB = (a << 1) | b;

    const uint8_t idx = (encoderStates[i].prevAB << 2) | currAB;
    const int8_t step = QDEC[idx];
    if (step != 0) {
      encoderStates[i].accum += step;

      if (encoderStates[i].accum >= 4) {
        encoderStates[i].accum = 0;
        sendEncoderDelta(ENCODERS[i].channelId, +1);
      } else if (encoderStates[i].accum <= -4) {
        encoderStates[i].accum = 0;
        sendEncoderDelta(ENCODERS[i].channelId, -1);
      }
    }

    encoderStates[i].prevAB = currAB;

    const bool pressed = digitalRead(ENCODERS[i].pinBtn) == LOW;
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
      serialPos = 0;
    }
  }
}

void processLine(char *line) {
  // Expected: L;<channelId>;<state>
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
  for (uint8_t i = 0; i < CHANNEL_LED_MAP_COUNT; i++) {
    if (CHANNEL_LED_MAP[i].channelId != channelId) {
      continue;
    }

    uint32_t color;
    switch (state) {
      case 1: // Green
        color = strip.Color(0, 80, 0);
        break;
      case 2: // Red
        color = strip.Color(80, 0, 0);
        break;
      default: // Off
        color = strip.Color(0, 0, 0);
        break;
    }

    if (CHANNEL_LED_MAP[i].ledIndex < LED_COUNT) {
      strip.setPixelColor(CHANNEL_LED_MAP[i].ledIndex, color);
      strip.show();
    }

    return;
  }
}
