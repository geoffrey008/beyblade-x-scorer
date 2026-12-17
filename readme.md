# Beyblade X Scorer (Ultra-Compact Electronic Scoreboard)

A pocket-sized, calculator-style 2-player electronic scoreboard (`0–9` configurable score cap, default `0–4`) powered directly by a single `CR2032` coin cell (`< 2µA` sleep current).

> **Sponsored by [JLCPCB](https://jlcpcb.com/hk?from=lctak):** Special thanks to **JLCPCB** for sponsoring the custom PCB manufacturing for this project!

![Beyblade X Scorer](assets/xscorer_preview.jpg)

![Mounted on Beyblade X Stadium](assets/stadium_mount.jpg)

## Features
* **Centered Symmetrical Display:** `0:0` layout on a 4-digit `8.8:8.8` reflective LCD (`P1` colon ON, unused digits blank).
* **Simple 2-Button Control:**
  * **Short Press (`LSW` or `RSW`, `< 800ms`):** Increment left or right score (`0 → ... → maxScore → 0` wrap-around).
  * **Long Press (`>= 800ms`):** Reset both scores to `0:0`.
  * **Simultaneous Press (`LSW + RSW`):** Immediately reset both scores to `0:0`.
* **Ultra-Low Power (`< 2µA` Sleep):** `ATtiny412` enters `SLEEP_MODE_PWR_DOWN` after every display update; `RTC PIT` (16s tick) turns off `HT16C21A` oscillator & LCD after the configured idle timeout (`1–20` min, default `5` min). Pressing any button wakes the display without adding a point.
* **Standalone Windows One-Click Uploader:** Double-click [`BeybladeX_Flasher.exe`](BeybladeX_Flasher.exe) to customize **Max Score (`1–9`)** and **Auto Screen-Off (`1–20 min`)** and flash `ATtiny412` via SerialUPDI without installing PlatformIO or Python.

---

## Bill of Materials (Phase 2 Custom PCB)

| Ref | Component | Spec / Part Number | Qty | Notes |
| :--- | :--- | :--- | :---: | :--- |
| `U1` | MCU | **`ATTINY412-SSNR`** (SOIC-8) | 1 | 4KB Flash, 256B SRAM, 4MHz internal RC |
| `U2` | LCD Driver IC | **`HT16C21A`** (24-pin) | 1 | 20×4 RAM-mapping I2C LCD driver (`0x38`) |
| `LCD` | Reflective STN Glass | 12-pin `8.8:8.8` STN reflective LCD (`2.0mm` pitch) | 1 | 1/4 Duty, 1/3 Bias (`VLCD = 3.3V`) |
| `BAT` | Coin Cell Holder + Battery | **`MY-2032-12`** + `CR2032` (3.0V) | 1 | Direct to `VCC` & `GND` |
| `LSW`, `RSW` | Tactile Switches | **`TS-1101-C-W`** | 2 | Active LOW (internal pull-up enabled on MCU) |
| `R1`, `R2` | I2C Pull-up Resistors | `4.7kΩ` | 2 | Pull-up `SDA` & `SCL` to `VCC` |
| `C1` | Bulk Capacitor | `22µF` | 1 | Across `CR2032` (`VCC` to `GND`) |
| `C2`, `C3` | Decoupling Capacitors | `100nF` | 2 | Close to `U1` Pin 1 (`VDD`) and `HT16C21A` Pin 1 (`VDD`) |
| `UPDI` | Programming Header | 3-pin 2.54mm header | 1 | `1: UPDI`, `2: GND`, `3: VCC` |

---

## Wiring & Pinout

> **WARNING:** Always remove the `CR2032` battery **BEFORE** connecting a 3.3V SerialUPDI programmer to the `UPDI` header.

### `ATtiny412` (SOIC-8)
| Pin | Port | Net | Connects To |
| :---: | :--- | :--- | :--- |
| 1 | `VDD` | `VCC` | Battery `+`, `C2 (100nF)` to `GND` |
| 2 | `PA6` | `RSW` | Right Tactile Switch → `GND` (Full async `FALLING` wake) |
| 3 | `PA7` | Unused | Leave floating |
| 4 | `PA1` | `SDA` | `HT16C21A` Pin 2 (`SDA`) + `R1 (4.7kΩ)` to `VCC` |
| 5 | `PA2` | `SCL` | `HT16C21A` Pin 3 (`SCL`) + `R2 (4.7kΩ)` to `VCC` |
| 6 | `PA0 / UPDI` | `UPDI` | 3-pin UPDI Header Pin 1 (`1: UPDI, 2: GND, 3: VCC`) |
| 7 | `PA3` | `LSW` | Left Tactile Switch → `GND` (`LOW` level wake) |
| 8 | `GND` | `GND` | Ground plane |

### `HT16C21A` (24-pin) & 12-Pin LCD Glass
* `Pin 1 (VDD)` → `VCC` (`+ C3 100nF` to `GND`)
* `Pin 2 (SDA)` → `PA1` (`SDA`)
* `Pin 3 (SCL)` → `PA2` (`SCL`)
* `Pin 4 (VSS)` → `GND`
* `Pin 24 (SEG19/VLCD)` → Unconnected (`IVA = 0x20` routes internal `VDD` directly to `VLCD`)

| LCD Pin | LCD Function | `HT16C21A` Pin | `HT16C21A` Signal | RAM Addr (1/4 Duty) |
| :---: | :--- | :---: | :--- | :--- |
| 1–4 | `COM0`–`COM3` | 5–8 | `COM0`–`COM3` | Bits `0..3` / `4..7` |
| 5 | `1A, 1F, 1E, P1` (Colon `:`) | 13 | `SEG4` | `0x02` low nibble (`0x0F`) |
| 6 | `1B, 1G, 1C, 1D` | — | Unconnected | — |
| 7 | `2A, 2F, 2E, 2P` (Left Score) | 14 | `SEG5` | `0x02` high nibble (`0xF0`) |
| 8 | `2B, 2G, 2C, 2D` (Left Score) | 15 | `SEG6` | `0x03` low nibble (`0x0F`) |
| 9 | `3A, 3F, 3E, 3P` (Right Score) | 16 | `SEG7` | `0x03` high nibble (`0xF0`) |
| 10 | `3B, 3G, 3C, 3D` (Right Score) | 17 | `SEG10` | `0x05` low nibble (`0x0F`) |
| 11–12 | Digit 4 | — | Unconnected | — |

---

## Flashing & Building

### Option A: One-Click Windows Uploader (No Install Needed)
1. Remove the `CR2032` battery and plug in your 3.3V SerialUPDI adapter.
2. Run [`BeybladeX_Flasher.exe`](BeybladeX_Flasher.exe).
3. Select the COM port, set **Max Score (1-9)** and **Auto Screen-Off (1-20 min)**, and click **Upload Firmware**.

### Option B: Build from Source (PlatformIO)
```powershell
pio run
pio run -t upload --upload-port COM3
```
To repackage `BeybladeX_Flasher.exe` after modifying `src/srcmain.cpp`:
```powershell
pio run
powershell -ExecutionPolicy Bypass -File .\flasher\build_flasher.ps1
```

## 3D-Printable Enclosure & PCB Files
* **3D Print STLs:** [`cad/beyblade_scorer.stl`](cad/beyblade_scorer.stl) (main enclosure) & [`cad/clip.stl`](cad/clip.stl) (clip)
* **Enclosure Hardware:**
  * `1 × M3 × 10 mm` screw (connects the main enclosure to the mount/clip)
  * `1 × 19.5 × 9.5 × 2.6 mm` magnet (for magnetic mounting)
* **PCB Fabrication:** [`hardware/Gerber_PCB1_2026-12-16.zip`](hardware/Gerber_PCB1_2026-12-16.zip) & [`hardware/Schematic_HT16C21A.pdf`](hardware/Schematic_HT16C21A.pdf)

## Project Files
* [`src/srcmain.cpp`](src/srcmain.cpp) — `ATtiny412` firmware (supports Stage 2 `HT16C21A` I2C and Stage 1 `HT1621B` via `#define STAGE_2`)
* [`platformio.ini`](platformio.ini) — PlatformIO configuration (`ATtiny412`, 4MHz, `serialupdi`)
* [`flasher/Flasher.cs`](flasher/Flasher.cs) & [`flasher/build_flasher.ps1`](flasher/build_flasher.ps1) — Standalone Windows `.exe` uploader source and build script
* [`BeybladeX_Flasher.exe`](BeybladeX_Flasher.exe) — Standalone one-click uploader binary
* [`cad/beyblade_scorer.stl`](cad/beyblade_scorer.stl) & [`cad/clip.stl`](cad/clip.stl) — 3D-printable enclosure STL files
* [`cad/fusion360_enclosure.py`](cad/fusion360_enclosure.py) — Fusion 360 enclosure script
* [`hardware/Gerber_PCB1_2026-12-16.zip`](hardware/Gerber_PCB1_2026-12-16.zip) & [`hardware/Schematic_HT16C21A.pdf`](hardware/Schematic_HT16C21A.pdf) — Stage 2 PCB Gerber and schematic PDF
* [`GEMINI.md`](GEMINI.md) — Detailed technical spec & project reference
