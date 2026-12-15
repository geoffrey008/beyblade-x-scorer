#include <Arduino.h>
#include <avr/sleep.h>

// ========== 版本與模式切換 ==========
// 0 = Stage 1 (KHM1207A-LCM / HT1621B 3線序列)
// 1 = Stage 2 (自訂 PCB / HT16C21A I2C)
#define STAGE_2 1

// 0 = 正常計分器模式
// 1 = 收到新屏對筆劃專用
#define SEGMENT_SCAN_MODE 0

#if STAGE_2
#include <Wire.h>

// ========== ATtiny412 腳位定義 (Stage 2: HT16C21A I2C) ==========
const uint8_t PIN_BTN_L = PIN_PA3;  // Physical Pin 7 -> LSW (Synchronous: LOW level wake)
const uint8_t PIN_BTN_R = PIN_PA6;  // Physical Pin 2 -> RSW (Full Async: FALLING wake)

// ========== HT16C21A I2C 參數與指令 ==========
#define HTC_I2C_ADDR  0x38  // 7-bit slave address (8-bit write = 0x70)
#define HTC_CMD_RAM   0x80  // Display Data RAM write
#define HTC_CMD_DRIMO 0x82  // Drive Mode: 0x00 = 1/4 duty, 1/3 bias
#define HTC_CMD_SYSMO 0x84  // System Mode: 0x03 = osc ON + LCD ON, 0x00 = all OFF
#define HTC_CMD_FRAME 0x86  // Frame Frequency: 0x00 = 80Hz
#define HTC_CMD_BLINK 0x88  // Blinking Frequency: 0x00 = OFF
#define HTC_CMD_IVA   0x8A  // Bit5=DE(1=SEG19/內部VDD), Bit4=VE(0=直連VDD), Bit3..0=DA3..0

// LCD 12-pin -> HT16C21A 對應 RAM 地址 (1/4 Duty: 每個地址 8-bit 裝 2 條 SEG，低4位=偶數SEG，高4位=奇數SEG)
// ADDR = SEG編號 / 2
const uint8_t ADDR_SEG4_5   = 0x02; // 低4位=SEG4 (P1冒號), 高4位=SEG5 (2A,2F,2E,2P)
const uint8_t ADDR_SEG6_7   = 0x03; // 低4位=SEG6 (2B,2G,2C,2D), 高4位=SEG7 (3A,3F,3E,3P)
const uint8_t ADDR_SEG10_11 = 0x05; // 低4位=SEG10 (3B,3G,3C,3D), 高4位=SEG11 (空)

#else
// ========== ATtiny412 腳位定義 (Stage 1: 依實物 PCB，SW2 左掣接 PA6，SW1 右掣接 PA2) ==========
const uint8_t PIN_CS    = PIN_PA3;  // Physical Pin 7 -> LCD /CS
const uint8_t PIN_WR    = PIN_PA7;  // Physical Pin 3 -> LCD /WR
const uint8_t PIN_DATA  = PIN_PA1;  // Physical Pin 4 -> LCD DATA
const uint8_t PIN_BTN_L = PIN_PA6;  // Physical Pin 2 -> 左微動 SW2 (Full Async Wake)
const uint8_t PIN_BTN_R = PIN_PA2;  // Physical Pin 5 -> 右微動 SW1 (Full Async Wake)

// ========== HT1621B 指令 ==========
#define HT_SYS_DIS   0x00
#define HT_SYS_EN    0x01
#define HT_LCD_OFF   0x02
#define HT_LCD_ON    0x03
#define HT_RC_256K   0x18
#define HT_BIAS_1_3  0x29  // 1/3 Bias, 4 COM

// ========== KHM1207A-LCM 地址對照 ==========
const uint8_t ADDR_DIGIT_1 = 0;  // 最左位 + P1 冒號
const uint8_t ADDR_DIGIT_2 = 2;  // 左邊分數（貼近冒號）
const uint8_t ADDR_DIGIT_3 = 4;  // 右邊分數（貼近冒號）
const uint8_t ADDR_DIGIT_4 = 6;  // 最右位（留空）
#endif

// ========== 參數設定 ==========
const uint16_t DEBOUNCE_MS   = 15;
const uint16_t LONG_PRESS_MS = 800;   // 單邊長按 0.8 秒歸零 (0:0)

// Flash-patchable configuration block (in PROGMEM so the flasher can customize settings in .hex)
// [0..3] = 'B','X','C','F' (0x42,0x58,0x43,0x46), [4] = maxScore (1..9), [5] = sleepMinutes (1..20)
const uint8_t PROGMEM CFG_BLOCK[6] __attribute__((used)) = { 0x42, 0x58, 0x43, 0x46, 4, 5 };

uint8_t maxScore   = 4;
uint8_t sleepTicks = 19; // 預設 5 分鐘 (19 * 16 秒 = 304 秒)

uint8_t readCfgByte(uint8_t idx) {
  const uint8_t *p = CFG_BLOCK;
  asm volatile("" : "+r"(p));
  return pgm_read_byte(p + idx);
}

// bit0=A, bit1=F, bit2=E, bit3=DP/P1, bit4=B, bit5=G, bit6=C, bit7=D
const uint8_t SEG_DIGITS[10] = {
  0xD7, // 0: A,B,C,D,E,F
  0x50, // 1: B,C
  0xB5, // 2: A,B,G,E,D
  0xF1, // 3: A,B,G,C,D
  0x72, // 4: F,G,B,C
  0xE3, // 5: A,F,G,C,D
  0xE7, // 6: A,F,E,G,C,D
  0x51, // 7: A,B,C
  0xF7, // 8: A,B,C,D,E,F,G
  0xF3  // 9: A,F,G,B,C,D
};
const uint8_t SEG_BLANK  = 0x00;
const uint8_t COLON_MASK = 0x08; // P1 冒號 ':' (COM3)

// ========== 狀態變數 ==========
uint8_t scoreL    = 0;
uint8_t scoreR    = 0;
bool    lcdOn     = true;
uint8_t idleTicks = 0;

uint8_t scanAddr = 0; // Stage 2 作為 scanSegs 索引 (0..4)
uint8_t scanBit  = 0;

volatile bool wokenByBtn = false;
volatile bool wokenByPit = false;

// ========== 中斷服務程式 ==========
void btnISR() {
  wokenByBtn = true;
#if STAGE_2
  // PA3 使用 LOW level 中斷喚醒，必須於 ISR 內即時關閉中斷避免按住時重複觸發
  PORTA.PIN3CTRL &= ~PORT_ISC_gm;
#endif
}

ISR(RTC_PIT_vect) {
  RTC.PITINTFLAGS = RTC_PI_bm;
  wokenByPit = true;
}

// ========== RTC PIT 超低功耗定時器 (16 秒喚醒一次) ==========
void pitEnable() {
  while (RTC.PITSTATUS > 0);
  RTC.CLKSEL     = RTC_CLKSEL_INT1K_gc;
  RTC.PITINTCTRL = RTC_PI_bm;
  RTC.PITCTRLA   = RTC_PERIOD_CYC16384_gc | RTC_PITEN_bm;
}

void pitDisable() {
  while (RTC.PITSTATUS > 0);
  RTC.PITINTCTRL = 0;
  RTC.PITCTRLA   = 0;
}

#if STAGE_2
// ========== HT16C21A I2C 底層通訊 ==========
void htcCommand(uint8_t cmdType, uint8_t cmdData) {
  Wire.beginTransmission(HTC_I2C_ADDR);
  Wire.write(cmdType);
  Wire.write(cmdData);
  Wire.endTransmission();
}

void htcWriteRam(uint8_t addr, uint8_t val) {
  Wire.beginTransmission(HTC_I2C_ADDR);
  Wire.write(HTC_CMD_RAM);
  Wire.write(addr);
  Wire.write(val);
  Wire.endTransmission();
}

void htInit() {
  htcCommand(HTC_CMD_DRIMO, 0x00); // 1/4 Duty, 1/3 Bias
  htcCommand(HTC_CMD_FRAME, 0x00); // 80Hz
  htcCommand(HTC_CMD_BLINK, 0x00); // Blink OFF
  htcCommand(HTC_CMD_IVA,   0x20); // DE=1, VE=0: Pin24作SEG19，內部直接用VDD作VLCD（最清晰）
  htcCommand(HTC_CMD_SYSMO, 0x03); // 內部振盪器 ON + LCD ON
}

void htSleep() {
  htcCommand(HTC_CMD_SYSMO, 0x00); // 關閉 LCD 及內部振盪器 (< 2uA)
}

void htFillAll(uint8_t val) {
  for (uint8_t base = 0; base < 20; base += 10) {
    Wire.beginTransmission(HTC_I2C_ADDR);
    Wire.write(HTC_CMD_RAM);
    Wire.write(base);
    for (uint8_t i = 0; i < 10; i++) {
      Wire.write(val);
    }
    Wire.endTransmission();
  }
}

void htClearAll() {
  htFillAll(0x00);
}

// 居中對稱排版： [空 + :] [scoreL] [scoreR] [空]
void updateDisplay() {
  uint8_t segL = SEG_DIGITS[scoreL];
  uint8_t segR = SEG_DIGITS[scoreR];
  htcWriteRam(ADDR_SEG4_5,   COLON_MASK | ((segL & 0x0F) << 4));
  htcWriteRam(ADDR_SEG6_7,   (segL >> 4) | ((segR & 0x0F) << 4));
  htcWriteRam(ADDR_SEG10_11, (segR >> 4));
}
#else
// ========== HT1621 底層通訊 ==========
void htSendMSB(uint16_t data, uint8_t bits) {
  for (uint8_t i = 0; i < bits; i++) {
    digitalWrite(PIN_WR, LOW);
    digitalWrite(PIN_DATA, (data & (1 << (bits - 1 - i))) ? HIGH : LOW);
    delayMicroseconds(2);
    digitalWrite(PIN_WR, HIGH);
    delayMicroseconds(2);
  }
}

void htCommand(uint8_t cmd) {
  digitalWrite(PIN_CS, LOW);
  delayMicroseconds(2);
  htSendMSB(0b100, 3);
  htSendMSB(cmd, 8);
  htSendMSB(0, 1);
  digitalWrite(PIN_CS, HIGH);
  digitalWrite(PIN_DATA, LOW);
  delayMicroseconds(2);
}

void htWriteByte(uint8_t addr, uint8_t val) {
  digitalWrite(PIN_CS, LOW);
  delayMicroseconds(2);
  htSendMSB(0b101, 3);
  htSendMSB(addr, 6);
  for (uint8_t i = 0; i < 8; i++) {
    digitalWrite(PIN_WR, LOW);
    digitalWrite(PIN_DATA, (val & (1 << i)) ? HIGH : LOW);
    delayMicroseconds(2);
    digitalWrite(PIN_WR, HIGH);
    delayMicroseconds(2);
  }
  digitalWrite(PIN_CS, HIGH);
  digitalWrite(PIN_DATA, LOW);
  delayMicroseconds(2);
}

void htInit() {
  htCommand(HT_SYS_EN);
  htCommand(HT_RC_256K);
  htCommand(HT_BIAS_1_3);
  htCommand(HT_LCD_ON);
}

void htSleep() {
  htCommand(HT_LCD_OFF);
  htCommand(HT_SYS_DIS);
}

void htClearAll() {
  for (uint8_t addr = 0; addr < 32; addr += 2) {
    htWriteByte(addr, 0x00);
  }
}

// 居中對稱排版： [空 + :] [scoreL] [scoreR] [空]
void updateDisplay() {
  htWriteByte(ADDR_DIGIT_1, COLON_MASK);
  htWriteByte(ADDR_DIGIT_2, SEG_DIGITS[scoreL]);
  htWriteByte(ADDR_DIGIT_3, SEG_DIGITS[scoreR]);
  htWriteByte(ADDR_DIGIT_4, SEG_BLANK);
}
#endif

// ========== 處理按鍵手勢 ==========
void handleButtons() {
  delay(DEBOUNCE_MS);
  bool lPressed = (digitalRead(PIN_BTN_L) == LOW);
  bool rPressed = (digitalRead(PIN_BTN_R) == LOW);
  if (!lPressed && !rPressed) return;

#if SEGMENT_SCAN_MODE
  while (digitalRead(PIN_BTN_L) == LOW || digitalRead(PIN_BTN_R) == LOW) delay(10);
  if (lPressed) {
#if STAGE_2
    // LSW 掃高 4 位 (0xF0)，由 0x04 掃到 0x0A
    static uint8_t hiIdx = 0;
    uint8_t addr = 0x04 + hiIdx;
    hiIdx = (hiIdx + 1) % 7;
    htClearAll();
    htcWriteRam(addr, 0xF0);
#else
    scanAddr = (scanAddr + 2) % 32;
    scanBit  = 0;
    htClearAll();
    htWriteByte(scanAddr, (1 << scanBit));
#endif
  } else if (rPressed) {
#if STAGE_2
    // RSW 掃低 4 位 (0x0F)，由 0x04 掃到 0x0A
    static uint8_t loIdx = 0;
    uint8_t addr = 0x04 + loIdx;
    loIdx = (loIdx + 1) % 7;
    htClearAll();
    htcWriteRam(addr, 0x0F);
#else
    scanBit = (scanBit + 1) % 8;
    htClearAll();
    htWriteByte(scanAddr, (1 << scanBit));
#endif
  }
  delay(DEBOUNCE_MS);
  idleTicks = 0;
  return;
#endif

  uint32_t pressStart  = millis();
  bool     bothPressed = (lPressed && rPressed);
  bool     actionDone  = false;

  while (digitalRead(PIN_BTN_L) == LOW || digitalRead(PIN_BTN_R) == LOW) {
    bool curL = (digitalRead(PIN_BTN_L) == LOW);
    bool curR = (digitalRead(PIN_BTN_R) == LOW);
    if (curL && curR) bothPressed = true;

    uint32_t held = millis() - pressStart;

    if ((bothPressed || held >= LONG_PRESS_MS) && !actionDone) {
      scoreL = 0;
      scoreR = 0;
      updateDisplay();
      actionDone = true;
    }
    delay(10);
  }

  if (!actionDone && !bothPressed) {
    if (lPressed) scoreL = (scoreL >= maxScore) ? 0 : (scoreL + 1);
    if (rPressed) scoreR = (scoreR >= maxScore) ? 0 : (scoreR + 1);
    updateDisplay();
  }

  delay(DEBOUNCE_MS);
  idleTicks = 0;
}

// ========== 進入 Power-Down 深度休眠 ==========
void goToSleep() {
  while (digitalRead(PIN_BTN_L) == LOW || digitalRead(PIN_BTN_R) == LOW) {
    delay(10);
  }

  wokenByBtn = false;
  wokenByPit = false;

  if (lcdOn) {
    pitEnable();
  } else {
    pitDisable();
  }

#if STAGE_2
  attachInterrupt(digitalPinToInterrupt(PIN_BTN_L), btnISR, LOW);
  attachInterrupt(digitalPinToInterrupt(PIN_BTN_R), btnISR, FALLING);
#else
  attachInterrupt(digitalPinToInterrupt(PIN_BTN_L), btnISR, FALLING);
  attachInterrupt(digitalPinToInterrupt(PIN_BTN_R), btnISR, FALLING);
#endif

  set_sleep_mode(SLEEP_MODE_PWR_DOWN);
  sleep_enable();
  sleep_cpu();

  // ---- 喚醒後繼續 ----
  sleep_disable();
  detachInterrupt(digitalPinToInterrupt(PIN_BTN_L));
  detachInterrupt(digitalPinToInterrupt(PIN_BTN_R));
}

void setup() {
  ADC0.CTRLA &= ~ADC_ENABLE_bm; // 關閉 ADC 慳電

  maxScore = readCfgByte(4);
  if (maxScore < 1 || maxScore > 9) maxScore = 4;
  uint8_t sleepMin = readCfgByte(5);
  if (sleepMin < 1 || sleepMin > 20) sleepMin = 5;
  sleepTicks = (uint8_t)(((uint16_t)sleepMin * 60 + 8) / 16);

  pinMode(PIN_BTN_L, INPUT_PULLUP);
  pinMode(PIN_BTN_R, INPUT_PULLUP);

#if STAGE_2
  Wire.begin();
  delay(50); // 等待 HT16C21A 上電穩定
#else
  pinMode(PIN_CS,    OUTPUT);
  pinMode(PIN_WR,    OUTPUT);
  pinMode(PIN_DATA,  OUTPUT);
  digitalWrite(PIN_CS,   HIGH);
  digitalWrite(PIN_WR,   HIGH);
  digitalWrite(PIN_DATA, LOW);
  delay(50); // 等待 HT1621B 上電穩定
#endif

  htInit();
  htClearAll();
#if SEGMENT_SCAN_MODE
#if STAGE_2
  htFillAll(0xFF); // 上電全亮測試
#else
  htWriteByte(scanAddr, (1 << scanBit));
#endif
#else
  updateDisplay();
#endif
}

void loop() {
  goToSleep();

  if (wokenByBtn) {
    if (!lcdOn) {
      // 熄屏喚醒：先恢復顯示舊分數，唔誤加分
      htInit();
      updateDisplay();
      lcdOn = true;
      idleTicks = 0;
      delay(DEBOUNCE_MS);
      while (digitalRead(PIN_BTN_L) == LOW || digitalRead(PIN_BTN_R) == LOW) {
        delay(10);
      }
      delay(DEBOUNCE_MS);
    } else {
      handleButtons();
    }
  } else if (wokenByPit && lcdOn) {
    idleTicks++;
    if (idleTicks >= sleepTicks) {
      htSleep();
      lcdOn = false;
    }
  }
}