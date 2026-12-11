# NOTHING AUDIO HUB v1.1.1

**By MRSOLDZ.STUDIO** · [Instagram](https://instagram.com/mrsoldz.studio) · [Pinterest](https://www.pinterest.com/mrsoldzstudio/)

A flagship, minimal, native Windows 10/11 desktop companion and lab-calibrated Parametric EQ utility built exclusively for Nothing's 3 flagship audio models — featuring **SoundGuys B&K 5128** acoustic baselines, the **15 most recognized Nothing community EQ profiles**, live frequency response visualization, direct Bluetooth RFCOMM / BLE hardware control, and zero-latency **Equalizer APO** system-wide DSP.

---

## What's New in v1.1 / v1.1.1 (Public Community Release)

- **15 Community-Favorite EQ Presets:** Replaced generic presets with the top 5 community-recognized Nothing X profiles per model (`SOUNDGUYS HOUSE`, `DMS / LTT LABS`, `HARMAN (1)`, `SEROTONIN (1)`, `V14 ULTIMATE`, `SOUNDGUYS 5128`, `DUAL-DRIVER FIX`, `METROPOLIS FLAT`, `BASSYVERB V4`, `WARM STUDIO`, `HARMAN (3)`, `STUDIO DELTA`, `MICRO (3)`, `SUPERNOVA`, `RIOT / ROCK (3)`), all calibrated against SoundGuys B&K 5128 baselines with clip-free RBJ `Preamp` headroom.
- **Live Headphone (1) Battery Fix:** Upgraded single-battery RFCOMM decoding (`0x01`/`0x04`/`0x05`, compact payloads, immediate `0xC007` connect poll) plus a native **Windows Bluetooth PnP Battery fallback** (`DEVPKEY_Bluetooth_Battery`) so live battery telemetry displays reliably across all firmware versions.
- **Windows 11 UI Polish:**
  - Widened shell (`450 × 680 px`, `836 × 680 px` with PEQ drawer) so the dot-matrix `NOTHING AUDIO HUB` title and 5-digit `FREQ Hz` / 2-decimal `Q` inputs never clip.
  - Replaced elliptical pills with crisp Nothing OS rounded-rectangle stadium pills everywhere.
  - Locked uniform `42 px` preset heights and fixed active-only Nothing Red (`#D71921`) preset code indicator.
  - Added dark/light themed `USER PRESETS` dropdown, live `PREAMP & HEADROOM GUARD` (`F1` InvariantCulture peak/preamp telemetry), clear `APO OFF` preset hint when Equalizer APO isn't installed, and a direct **`GET EQUALIZER APO`** download action.
  - Enforced `InvariantCulture` decimal formatting (`8.1/10 · 4.1/5 · 8.5/10`) across Turkish/European Windows locales.
- **Quiet Luxury `MRSOLDZ.STUDIO` Monogram:** Crisp 4K HiDPI vector emblem with subtle integrated Headphone (1) and Ear (3) silhouettes in the About modal plus 2 equal-width monochrome pills for Instagram and Pinterest.

---

## Supported Devices (3 Flagship Models)

| Model | Acoustics & Drivers | Radio / Control | Wired Support | Battery Rating | SoundGuys Lab |
| :--- | :--- | :--- | :--- | :--- | :--- |
| **Nothing Headphone (1) Pro** | Over-Ear · 3-Driver (40mm Bass `20Hz–10kHz` + PEN `5–15kHz` + xMEMS `10–40kHz`) | Bluetooth 6.1 · **BLE GATT** + Physical Flat EQ switch guard | USB-C (`24-bit/192kHz`) & 3.5mm Analog | 30h ANC On / 68h Off | `8.4/10` · MDAQS `3.6/5` · ANC `8.7/10` |
| **Nothing Headphone (1)** | Over-Ear · 40mm Dynamic *(Live Win11 RFCOMM verified)* | Bluetooth 5.4 · **RFCOMM** (`ear-web` framing) + Win PnP Battery | USB-C Audio-Only & 3.5mm | 42.88h ANC On / 135h Off | `8.1/10` · MDAQS `4.1/5` · ANC `8.5/10` |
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

### Nothing Headphone (1) Pro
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

1. Extract **`NOTHING-AUDIO-HUB-Windows-v1.1.zip`** to any folder (e.g., `C:\Tools\NothingAudioHub\`).
2. Launch **`NothingAudioHub.exe`** (self-contained `win-x64` single-file executable — no separate .NET runtime required).
3. Click the dot-matrix battery icon in the Windows system tray to toggle the `450 × 680 px` floating popover.
4. Click the subtle `MRSOLDZ.STUDIO` signature or **`i`** button to view hardware specs, toggle **Start with Windows (Tray)**, or manage the Equalizer APO bridge.

### Bluetooth Pairing Tip (RFCOMM & BLE Control)

> **Important:** Nothing audio devices allow only **one active Bluetooth control-channel client** at a time.
>
> 1. Pair your headphones or earbuds in **Windows Settings → Bluetooth & devices**.
> 2. If NOTHING AUDIO HUB displays **"Close Nothing X on your phone to allow PC control"**, force-close **Nothing X** on your phone and click **`SCAN`**.
> 3. **Headphone (1) via USB-C:** USB-C wired playback disables the headset's Bluetooth radio; NOTHING AUDIO HUB automatically indicates `USB-C DSP` while Equalizer APO continues applying all presets with zero latency.
> 4. **Headphone (1) Pro Physical Flat EQ Switch:** When the earcup Flat EQ slider is engaged, hardware locks onboard EQ and Transparency; NOTHING AUDIO HUB flags this lock automatically.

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
# Windows: runs all xUnit tests, publishes single-file win-x64 .exe, packages v1.1 zip
.\scripts\build.ps1
```

```bash
# Linux / CI cross-compile & verification
dotnet test src/NothingAudioHub.Tests/NothingAudioHub.Tests.csproj -c Release
dotnet publish src/NothingAudioHub.App/NothingAudioHub.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```

---

## Türkçe Hızlı Başlangıç (v1.1)

**NOTHING AUDIO HUB v1.1**, yalnızca 3 amiral gemisi Nothing ses ürünü (**Headphone (1) Pro**, **Headphone (1)** ve **Ear (3)**) için hazırlanmış, gerçek Windows 11 + Headphone (1) donanımıyla doğrulanmış minimal bir masaüstü aracıdır.

1. **Çalıştırma:** `NOTHING-AUDIO-HUB-Windows-v1.1.zip` arşivini bir klasöre çıkarın ve **`NothingAudioHub.exe`** dosyasını başlatın (ek .NET kurulumu gerekmez).
2. **Bluetooth & Pil Kontrolü:** Kulaklığınızı Windows Bluetooth ayarlarından eşleştirin. Uygulama **"Close Nothing X on your phone to allow PC control"** uyarısı gösterirse telefonunuzdaki **Nothing X** uygulamasını tamamen kapatıp **`SCAN`** butonuna basın. Pil yüzdesi hem RFCOMM (`0xC007`) hem de Windows Bluetooth PnP yedek okuması ile güvenilir şekilde gösterilir.
3. **15 Topluluk EQ Profili & Equalizer APO:**
   - [Equalizer APO](https://sourceforge.net/projects/equalizerapo/) yazılımını kurun (uygulama içindeki **`GET EQUALIZER APO`** butonundan doğrudan açabilirsiniz).
   - Yönetici PowerShell üzerinden `.\scripts\install_apo_bridge.ps1` betiğini bir kez çalıştırın (`config.txt` otomatik yedeklenir).
   - `SOUNDGUYS HOUSE`, `DMS / LTT LABS`, `HARMAN (1/3)`, `SEROTONIN (1)`, `DUAL-DRIVER FIX`, `BASSYVERB V4` gibi en popüler 15 topluluk profilini sıfır gecikmeyle anlık kullanın veya `presets/equalizer-apo/` klasöründeki hazır `.txt` dosyalarını doğrudan içe aktarın.
4. **Kaldırma:** Equalizer APO köprüsünü iz bırakmadan kaldırmak için `.\scripts\install_apo_bridge.ps1 -Uninstall` komutunu çalıştırın.

---

## Community Disclaimer

> NOTHING AUDIO HUB is an independent community project by MRSOLDZ.STUDIO. It is not affiliated with, endorsed by, or sponsored by Nothing Technology Limited. Acoustic baselines are derived from SoundGuys B&K 5128 lab measurements.
