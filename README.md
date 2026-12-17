# NOTHING AUDIO HUB v1.1.3

**By MRSOLDZ.STUDIO** · [Instagram](https://instagram.com/mrsoldz.studio) · [Pinterest](https://www.pinterest.com/mrsoldzstudio/)

A minimal, native Windows 10/11 desktop companion and lab-calibrated Parametric EQ utility built exclusively for Nothing's 3 flagship audio models — featuring **SoundGuys B&K 5128** acoustic baselines, **15 community-recognized Nothing EQ profiles**, live frequency response visualization, direct Bluetooth RFCOMM / BLE hardware control, and zero-latency **Equalizer APO** system-wide DSP.

---

## Download

- **Pre-built Windows (`win-x64`) release:** [Download on Gumroad](https://mrsoldzstudio.gumroad.com/l/nothing-audio-hub) (`NOTHING-AUDIO-HUB-Windows-v1.1.3.zip` — self-contained single-file `NothingAudioHub.exe`, no separate .NET runtime required).
- **Windows SmartScreen note:** `NothingAudioHub.exe` is currently **unsigned**, so Windows SmartScreen may display a warning on first launch. Click **More info → Run anyway** to start the app, or build directly from this repository with `.NET 8 SDK`.
- **Diagnostic log:** Open **About (`i`) → Open Log** inside the app to view `%LOCALAPPDATA%\NothingAudioHub\log.txt` (records detected device names, transports tried, error codes, and raw reply frames; Bluetooth MAC addresses are never logged).

---

## Support

If this app is useful to you, you can support future updates: https://buymeacoffee.com/mrsoldzstudio

---

## What's New in v1.1.2 / v1.1.3

### v1.1.3 (UI & Copy Polish)
- **Full-Height Frequency Response Graph:** Rebalanced vertical layout spacing and axis margins (`padBottom = 22 px` + clamped axis coordinates) so the B&K 5128 graph keeps its full height and every Hz (`20–20k`) and dB (`+12` to `-12`) label stays visible even when a notice banner is shown.
- **Disabled Controls When Offline:** Noise Control (`ANC` / `TRANSPARENCY` / `OFF`), ANC levels (`HIGH` / `MID` / `LOW` / `ADAPTIVE`), `WEAR DETECT`, and `LOW LATENCY` now render visibly disabled with nothing selected whenever no hardware is connected (and the tray `Noise Control` submenu is disabled offline).
- **Single Header Battery Readout:** Removed the duplicate small battery readout in the header so only the large dot-matrix battery readout is displayed.
- **WCAG AA Paper Light Contrast:** Darkened small grey labels, `--- STOCK` legend text, signature link opacity, and inactive button labels/borders in Paper Light to meet WCAG AA contrast (`>= 4.5:1` text, `>= 3.0:1` UI boundaries).
- **Themed Tray Context Menu:** Added a custom tray context menu renderer so the Windows system tray menu and its submenus dynamically match both **Carbon Dark** and **Paper Light**.
- **Clearer Connection Notices:** Shows `"Headphone not connected"` when a paired headphone is simply powered off or disconnected (keeping `"Close Nothing X on your phone to allow PC control"` strictly for genuine busy/refused control channels on an actively Bluetooth-connected device), and simplifies the Headphone (1) Pro notice to `"Headphone (1) Pro support is in beta."`.

### v1.1.2 (Headphone (1) Pro Beta Transport, Handshake & Diagnostics)
- **Headphone (1) Pro (BETA) — RFCOMM First with BLE Fallback:** Connects Headphone (1) Pro over classic Bluetooth **RFCOMM** first (Winsock SDP lookup for UUID `aeac4a03-dff5-498f-843a-34487cf133eb` with RFCOMM channel `15` fallback) and uses **BLE GATT** only as a secondary fallback if RFCOMM fails. Marked as **BETA** in the app and README — **not yet tested on real Headphone (1) Pro hardware**.
- **Flat EQ Switch Over RFCOMM:** Queries (`0xC060`) and parses (`0x4060` / `0xE060`) the physical Headphone (1) Pro Flat EQ switch over RFCOMM as well as BLE, guarding onboard EQ and Transparency when locked.
- **Verified Connection Handshake:** Neither RFCOMM nor BLE reports connected unless the device actually answers at least one request; silent sockets close cleanly and fall back.
- **Honest Preview Mode (`—`):** Displays `—` instead of placeholder battery percentages or fake firmware values when no hardware is connected.
- **MAC-Free Diagnostic Log:** Writes detected Bluetooth device names, transports tried, error codes, and raw reply frames to `%LOCALAPPDATA%\NothingAudioHub\log.txt` (with strict MAC-address exclusion/redaction) and adds an **Open Log** button in **About (`i`)**.
- **Tray Working-Set Trimming:** Compacts the managed heap and trims the Windows working set (`SetProcessWorkingSetSizeEx`) when minimized to the system tray, and caches tray icon handles during idle polling.

---

## Supported Devices (3 Flagship Models)

> **Hardware Verification Status:** Only **Nothing Headphone (1)** has been verified on real hardware (Windows 11 live RFCOMM). **Nothing Headphone (1) Pro** support is **BETA** and has **not been tested on real Headphone (1) Pro hardware**. **Nothing Ear (3)** uses the shared RFCOMM framing path and has not been hardware-verified in-house.

| Model | Acoustics & Drivers | Radio / Control | Wired Support | Battery Rating | SoundGuys Lab |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **Nothing Headphone (1) Pro *(BETA — Untested on 1 Pro hardware)*** | Over-Ear · 3-Driver (40mm Bass `20Hz–10kHz` + PEN `5–15kHz` + xMEMS `10–40kHz`) | Bluetooth 6.1 · **RFCOMM first** (SDP UUID / ch 15) with **BLE GATT fallback** + Physical Flat EQ switch guard *(BETA — not yet tested on real 1 Pro hardware)* | USB-C (`24-bit/192kHz`) & 3.5mm Analog | 30h ANC On / 68h Off | `8.4/10` · MDAQS `3.6/5` · ANC `8.7/10` |
| **Nothing Headphone (1)** | Over-Ear · 40mm Dynamic *(Verified on real Windows 11 hardware)* | Bluetooth 5.4 · **RFCOMM** (`ear-web` framing) + Win PnP Battery | USB-C Audio-Only & 3.5mm | 42.88h ANC On / 135h Off | `8.1/10` · MDAQS `4.1/5` · ANC `8.5/10` |
| **Nothing Ear (3)** | In-Ear · 12mm Dynamic | Bluetooth 5.4 · **RFCOMM** (`ear-web` framing) | Wireless Only (BT 5.4) | 5.2h ANC On / 10h Buds / 22h Case | `8.1/10` · MDAQS `4.7/5` · ANC `8.2/10` |

---

## 15 Community EQ Presets (Calibrated on SoundGuys B&K 5128)

Every preset is also bundled as a ready-to-use standalone Equalizer APO `.txt` file inside `presets/equalizer-apo/` with mathematically verified anti-clipping `Preamp` headroom (`-(peak_boost + 0.2 dB)` across 20 Hz–20 kHz):

### Nothing Headphone (1)
| # | Preset | Acoustic Character | Preamp | Standalone APO File |
| :-: | :--- | :--- | :-: | :--- |
| `01` | **SOUNDGUYS HOUSE** | Community #1 tuning; opens dark 10–16kHz roll-off, restores 4kHz clarity & balance | `-5.0 dB` | `nothing-headphone-1_01-soundguys-house.txt` |
| `02` | **DMS / LTT LABS** | ShortCircuit / LTT Labs flat reference; tames 5kHz+ sharpness for studio & orchestral | `-3.4 dB` | `nothing-headphone-1_02-dms-ltt-labs.txt` |
| `03` | **HARMAN (1)** | Balanced Harman-target curve with clean bass-to-mid transition for all-round listening | `-4.6 dB` | `nothing-headphone-1_03-harman-1.txt` |
| `04` | **SEROTONIN (1)** | Community-favorite warm, relaxed, fatigue-free tuning for long sessions | `-2.8 dB` | `nothing-headphone-1_04-serotonin-1.txt` |
| `05` | **V14 ULTIMATE** | Musical & punchy profile with zero boxiness, tight bass, and crisp pop/electronic detail | `-5.4 dB` | `nothing-headphone-1_05-v14-ultimate.txt` |

### Nothing Headphone (1) Pro *(BETA — Untested on 1 Pro hardware)*
| # | Preset | Acoustic Character | Preamp | Standalone APO File |
| :-: | :--- | :--- | :-: | :--- |
| `01` | **SOUNDGUYS 5128** | Lab-calibrated fix; fills sharp 4kHz notch and tames harsh 5kHz & 8kHz triple-driver spikes | `-3.0 dB` | `nothing-headphone-1-pro_01-soundguys-5128.txt` |
| `02` | **DUAL-DRIVER FIX** | Community 8-band fix targeting main + precision drivers (80/250/1k, 1.6k & 4k Q4, 5.1k Q2 & 9k) | `-1.9 dB` | `nothing-headphone-1-pro_02-dual-driver-fix.txt` |
| `03` | **METROPOLIS FLAT** | Neutral mastering-studio reference inspired by Nothing × Metropolis Studios tuning | `-2.5 dB` | `nothing-headphone-1-pro_03-metropolis-flat.txt` |
| `04` | **BASSYVERB V4** | Popular `r/NothingTech` tuning; removes 5kHz treble harshness with clean 65Hz bass sweet spot | `-3.6 dB` | `nothing-headphone-1-pro_04-bassyverb-v4.txt` |
| `05` | **WARM STUDIO** | Smooth long-listening profile cutting 250Hz mud & 3kHz honk with gentle 8kHz+ air | `-2.0 dB` | `nothing-headphone-1-pro_05-warm-studio.txt` |

### Nothing Ear (3)
| # | Preset | Acoustic Character | Preamp | Standalone APO File |
| :-: | :--- | :--- | :-: | :--- |
| `01` | **HARMAN (3)** | Most-downloaded balanced Harman tuning; tames 20–80Hz bloat and restores 250–630Hz mids | `-5.6 dB` | `nothing-ear-3_01-harman-3.txt` |
| `02` | **STUDIO DELTA** | Neutral reference profile for acoustic, jazz, podcasts, and critical listening | `-6.4 dB` | `nothing-ear-3_02-studio-delta.txt` |
| `03` | **MICRO (3)** | Subtle refinement preserving Ear (3)'s energetic stock character while cleaning up mud | `-3.4 dB` | `nothing-ear-3_03-micro-3.txt` |
| `04` | **SUPERNOVA** | Wide, cinematic, energetic V-shaped tuning without hollowing out vocals | `-4.6 dB` | `nothing-ear-3_04-supernova.txt` |
| `05` | **RIOT / ROCK (3)** | Aggressive guitar crunch, snare snap, and forward vocal bite tuned for rock & metal | `-5.2 dB` | `nothing-ear-3_05-riot-rock-3.txt` |

---

## Installation & Quick Start (Windows 10/11)

1. Download **`NOTHING-AUDIO-HUB-Windows-v1.1.3.zip`** from [Gumroad](https://mrsoldzstudio.gumroad.com/l/nothing-audio-hub) and extract it to any folder (e.g., `C:\Tools\NothingAudioHub\`).
2. Launch **`NothingAudioHub.exe`** (self-contained `win-x64` single-file executable — no separate .NET runtime required). Because the `.exe` is unsigned, Windows SmartScreen may show a warning; choose **More info → Run anyway**.
3. Click the dot-matrix battery icon in the Windows system tray to toggle the `450 × 680 px` floating popover (hiding back to the tray automatically trims working-set memory).
4. Click the subtle `MRSOLDZ.STUDIO` signature or **`i`** button to view hardware specs, open the diagnostic log (**About (`i`) → Open Log**), toggle **Start with Windows (Tray)**, or manage the Equalizer APO bridge.

### Bluetooth Pairing Tip & Diagnostics (RFCOMM & BLE Fallback)

> **Important:** Nothing audio devices allow only **one active Bluetooth control-channel client** at a time.
>
> 1. Pair your headphones or earbuds in **Windows Settings → Bluetooth & devices**.
> 2. If NOTHING AUDIO HUB displays **"Close Nothing X on your phone to allow PC control"**, force-close **Nothing X** on your phone and click **`SCAN`**.
> 3. **Headphone (1) Pro (BETA):** Tries classic Bluetooth **RFCOMM** first (SDP UUID `aeac4a03-dff5-498f-843a-34487cf133eb`, then channel `15`), falling back to **BLE GATT** only if RFCOMM fails. This has **not yet been tested on real Headphone (1) Pro hardware**. When the physical earcup Flat EQ slider is engaged, hardware locks onboard EQ and Transparency; NOTHING AUDIO HUB reads and tracks this lock over RFCOMM and BLE.
> 4. **Headphone (1) via USB-C:** USB-C wired playback disables the headset's Bluetooth radio; NOTHING AUDIO HUB automatically indicates `USB-C DSP` while Equalizer APO continues applying all presets with zero latency.
> 5. **Diagnostic Log:** Open **About (`i`) → Open Log** to view `%LOCALAPPDATA%\NothingAudioHub\log.txt` (detected device names, transports tried, error codes, and raw reply frames — Bluetooth MAC addresses are never logged).

---

## System-Wide DSP Setup (Equalizer APO)

For instantaneous, zero-latency Parametric EQ over **Bluetooth, USB-C, and 3.5mm wired**:

1. Download & install [Equalizer APO](https://sourceforge.net/projects/equalizerapo/) (or click **`GET EQUALIZER APO`** inside the app) and enable it on your Nothing playback device(s) in the Configurator.
2. Run the bridge installer once in an **Administrator PowerShell** prompt:
   ```powershell
   .\scripts\install_apo_bridge.ps1
   ```
   This backs up `config.txt` to `config.txt.nothing_hub.bak`, creates user-writable `nothing_audio_hub.txt`, and safely appends `Include: nothing_audio_hub.txt`.
3. Click **`APO: READY`** in the footer to activate live **`APO: SYNCED`** preset switching.
4. To cleanly remove the bridge at any time without touching your other APO settings:
   ```powershell
   .\scripts\install_apo_bridge.ps1 -Uninstall
   ```

---

## Building From Source

Requires [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows 10/11 (or Linux cross-compilation via `<EnableWindowsTargeting>true</EnableWindowsTargeting>`):

```powershell
# Windows: runs all xUnit tests, publishes single-file win-x64 .exe, packages v1.1.3 zip
.\scripts\build.ps1
```

```bash
# Linux / CI cross-compile & verification
dotnet test src/NothingAudioHub.Tests/NothingAudioHub.Tests.csproj -c Release
dotnet publish src/NothingAudioHub.App/NothingAudioHub.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

---

## Türkçe Hızlı Başlangıç (v1.1.3)

**NOTHING AUDIO HUB v1.1.3**, yalnızca 3 amiral gemisi Nothing ses ürünü (**Headphone (1) Pro *(BETA)***, **Headphone (1)** ve **Ear (3)**) için hazırlanmış minimal bir Windows 10/11 masaüstü aracıdır. Gerçek donanım doğrulaması yalnızca **Nothing Headphone (1)** üzerinde yapılmıştır; **Headphone (1) Pro** desteği **BETA** aşamasındadır ve henüz gerçek 1 Pro donanımında test edilmemiştir.

1. **İndirme & Çalıştırma:** [Gumroad](https://mrsoldzstudio.gumroad.com/l/nothing-audio-hub) üzerinden **`NOTHING-AUDIO-HUB-Windows-v1.1.3.zip`** arşivini indirip bir klasöre çıkarın ve **`NothingAudioHub.exe`** dosyasını başlatın (ek .NET kurulumu gerekmez). `.exe` dosyası imzasız olduğu için Windows SmartScreen uyarısı çıkabilir; **Ek bilgi → Yine de çalıştır** (*More info → Run anyway*) seçeneğini kullanın.
2. **Bluetooth & Tanılama Günlüğü:** Kulaklığınızı Windows Bluetooth ayarlarından eşleştirin. **Headphone (1) Pro (BETA)** önce **RFCOMM** (SDP UUID + kanal 15 yedek), yalnızca başarısız olursa ikincil olarak **BLE GATT** üzerinden bağlanır ve gerçek bir yanıt almadan bağlı görünmez. Sorun giderme için **Hakkında (`i`) → Open Log** ile `%LOCALAPPDATA%\NothingAudioHub\log.txt` dosyasını açabilirsiniz (Bluetooth MAC adresleri kaydedilmez).
3. **15 Topluluk EQ Profili & Equalizer APO:**
   - [Equalizer APO](https://sourceforge.net/projects/equalizerapo/) yazılımını kurun (uygulama içindeki **`GET EQUALIZER APO`** butonundan doğrudan açabilirsiniz).
   - Yönetici PowerShell üzerinden `.\scripts\install_apo_bridge.ps1` betiğini bir kez çalıştırın (`config.txt` otomatik yedeklenir).
   - `SOUNDGUYS HOUSE`, `DMS / LTT LABS`, `HARMAN (1/3)`, `SEROTONIN (1)`, `DUAL-DRIVER FIX`, `BASSYVERB V4` gibi 15 topluluk profilini sıfır gecikmeyle anlık kullanın veya `presets/equalizer-apo/` klasöründeki hazır `.txt` dosyalarını doğrudan içe aktarın.
4. **Kaldırma:** Equalizer APO köprüsünü iz bırakmadan kaldırmak için `.\scripts\install_apo_bridge.ps1 -Uninstall` komutunu çalıştırın.

---

## Community Disclaimer

> NOTHING AUDIO HUB is an independent community project by MRSOLDZ.STUDIO. It is not affiliated with, endorsed by, or sponsored by Nothing Technology Limited. Acoustic baselines are derived from SoundGuys B&K 5128 lab measurements.
