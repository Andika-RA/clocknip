<div align="center">

<img src="docs/icon.png" alt="Clocknip icon" width="96" height="96" />

# Clocknip

**Lightweight, free, and open-source system tray monitor for Windows.**  
Track CPU, GPU, and SSD temperatures, battery health, real CPU clock speed, and cap boost clocks with one click.

[![Release](https://img.shields.io/github/v/release/Andika-RA/clocknip?style=flat-square&color=f97316)](https://github.com/Andika-RA/clocknip/releases/latest)
[![Build](https://img.shields.io/github/actions/workflow/status/Andika-RA/clocknip/build.yml?branch=main&style=flat-square&label=build)](https://github.com/Andika-RA/clocknip/actions/workflows/build.yml)
[![Downloads](https://img.shields.io/github/downloads/Andika-RA/clocknip/total?style=flat-square&color=2563eb)](https://github.com/Andika-RA/clocknip/releases)
[![License](https://img.shields.io/badge/license-MIT-16a34a?style=flat-square)](LICENSE)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%2F%2011%20x64-0ea5e9?style=flat-square)](#requirements)
[![.NET](https://img.shields.io/badge/.NET%20Framework-4.8-512bd4?style=flat-square)](#requirements)

[Demo](#demo) · [Benchmarks](#benchmarks) · [Features](#features) · [Screenshots](#screenshots) · [Download](#download--quick-start) · [Compatibility](#compatibility) · [Build](#building-from-source) · [License](#license)

</div>

---

Clocknip is a compact alternative to paid cooling and monitoring utilities, with no subscriptions, no PRO locks, and no heavy background services. It runs as a portable WinForms app using [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor), the signed [PawnIO](https://pawnio.eu/) kernel driver, and native Windows APIs (`D3DKMT`, PDH, and `powrprof.dll`).

## Demo

Recorded on **AMD Ryzen 5 6600H + Radeon 660M** under continuous 12-thread 100% CPU load (AC power).

### Cooling Mode: rapid temperature drop (83 °C → 68 °C)
Clicking Cooling Mode switches to the dedicated `Clocknip` plan (boost disabled), dropping CPU temperature by **15 °C** (peak **85 °C → 68 °C**, **−17 °C**) and GPU by **6 °C** within ~12 seconds while keeping all 12 threads at 100% load.

<p align="center">
  <img src="docs/demos/cooling-mode-demo.gif" alt="Cooling Mode dropping CPU temperature from 83 C to 68 C under 12-thread load" width="760" />
</p>

### Auto-Cooling: hands-free trigger (76 °C → 65 °C)
Opening **Gear → Auto-Cooling** shows `On >= 75°C (auto off <= 65°C)` enabled. With the cursor off the toggle, Auto-Cooling activates automatically as temperature crosses the threshold, capping clock speed to `2.47 GHz` and cooling the CPU down by **11 °C**.

<p align="center">
  <img src="docs/demos/auto-cooling-demo.gif" alt="Auto-Cooling triggering automatically under load and cooling CPU from 76 C to 65 C" width="760" />
</p>

## Benchmarks

Real measurements recorded on test hardware (12-thread 100% CPU load on AC for AMD; battery idle/toggle for Intel).

### Cooling Mode Before / After (AMD Ryzen 5 6600H, 12 threads @ 100%, AC)

| Metric | Cooling OFF (`Ultimate Performance`) | Cooling ON (`Clocknip`, ~12 s later) | Delta |
| --- | :---: | :---: | :---: |
| CPU temperature | 83 – 85 °C (`HOT`) | 68 °C (`WARM`) | **−15 to −17 °C** |
| GPU temperature | 69 – 70 °C | 63 °C | **−6 to −7 °C** |
| CPU clock speed | 3.74 – 3.75 / 3.30 GHz | 2.47 / 3.30 GHz | **−1.28 GHz** (boost off) |
| Load throughput | 126.2 – 128.6M ops/s | 80.3 – 81.1M ops/s | Capped intentionally |

### Auto-Cooling Trigger (AMD Ryzen 5 6600H, 12 threads @ 100%, AC)

| Metric | Before trigger (`OFF`) | After trigger (`ON`, ~7 s later) | Delta |
| --- | :---: | :---: | :---: |
| CPU temperature | 76 – 77 °C | 65 °C | **−11 to −12 °C** |
| GPU temperature | 61 – 63 °C | 58 °C | **−3 to −5 °C** |
| CPU clock speed | 3.80 – 3.81 / 3.30 GHz | 2.47 / 3.30 GHz | **−1.34 GHz** (boost off) |
| Load throughput | 118.5 – 126.5M ops/s | ~80.1M ops/s | Capped intentionally |

### Intel Core i5-1245U (v1.2, battery, from #1)

| Metric | Cooling OFF (`Balanced`) | Cooling ON (`Clocknip`) |
| --- | :---: | :---: |
| CPU clock speed | 1.73 – 2.03 GHz | 1.13 – 1.53 GHz |
| Idle temp (CPU / GPU / SSD) | 47 – 53 °C / 47 – 50 °C / 40 °C (91% health) | N/A |

### App Footprint (v1.2, idle in tray)

| Device | Working Set | Private Memory | Handles | Idle CPU |
| --- | :---: | :---: | :---: | :---: |
| AMD Ryzen 5 6600H | ~75 MB *(down from 81.3 MB pre-opt)* | 52 MB | 598 | ~0% *(down from 0.3%)* |
| Intel Core i5-1245U | 82.6 MB | 52.4 MB | 583 | 0.00% |

## Screenshots

| Dark Mode (Cooling ON) | Light Mode (Cooling OFF) |
| :---: | :---: |
| <img src="docs/preview-dark.png" alt="Clocknip Dark Mode" width="320" /> | <img src="docs/preview-light.png" alt="Clocknip Light Mode" width="320" /> |

<p align="center">
  <img src="docs/tray-icons.png" alt="Dynamic CPU and GPU system tray icons" width="460" /><br />
  <sub>Dynamic system tray tiles for CPU (blue / orange / red) and GPU (green / gold / red)</sub>
</p>

## Features

### Monitoring
- **CPU temperature & timeline graph:** selects `CPU Package` (Intel), `Core (Tctl/Tdie)` (AMD), `Core Max`, or hottest core sensor. Includes a proportional `20°–100°C` graph (with `60°C` centered) and clickable **`1 / 5 / 10 / 30 / 60 min`** windows backed by a continuous 65-minute buffer.
- **Universal GPU temperature:** reads discrete GPUs via LibreHardwareMonitor, falls back to Windows WDDM `D3DKMTQueryAdapterInfo` (`src/D3dGpu.cs`) without extra drivers, and uses PawnIO `IntelMCHBAR` (`src/IntelGt.cs`) for Intel iGPUs.
- **Real CPU clock speed:** reads Windows PDH `Processor Information\Actual Frequency\_Total`, with `% Processor Performance × Win32_Processor.MaxClockSpeed` as fallback.
- **SSD & battery health:** displays NVMe temperature, health percentage (fallback `MSFT_PhysicalDisk`), battery charge/discharge rate (`mWh`), wear level, full/design capacity, and time remaining.
- **Live hover popovers:** custom GDI+ detail popovers update in real time without freezing stale tooltip text.

### Cooling & Power Control
- **Dedicated `Clocknip` power plan:** Cooling Mode creates and switches to its own power plan (`PERFBOOSTMODE = 0/0`, `PROCTHROTTLEMAX = 99/99`, `PROCTHROTTLEMIN = 5/5`) so your original plans (`Balanced`, `Performance`, `Ultimate Performance`, etc.) are never modified.
- **Instant async switching:** switches plans through native `powrprof.dll` (`PowerGetActiveScheme`, `PowerSetActiveScheme`, `PowerEnumerate`) on a background thread so the UI responds immediately.
- **Auto-Cooling:** automatic hysteresis switching (`Off`, `≥ 55°C / ≤ 45°C`, `≥ 75°C / ≤ 65°C`, `≥ 80°C / ≤ 70°C`, `≥ 85°C / ≤ 75°C`, or `On Battery`).
- **Built-in Power Plan switcher:** switch any Windows power plan directly from the gear menu or tray context menu.

### Interface & Footprint
- **Dark & Light Mode:** toggle directly from the header button, including native Windows 11 DWM rounded corners and themed menus.
- **Dual system tray icons:** compact CPU and GPU temperature tiles with optional GPU icon toggle.
- **System options:** heat alert notifications (`≥ 85°C`), Start with Windows, and persistent settings in `%APPDATA%\Clocknip\settings.ini`.
- **Lightweight:** adaptive polling (`1s` when open, `2s` in tray), throttled SSD/battery polls (`3s` / `10s`), cached `D3DKMT` adapter handles, and roughly ~75 MB working set with near-zero idle CPU usage on test hardware.

## Download & Quick Start

1. Download **`Clocknip-v1.2-win-x64.zip`** from the [latest release](https://github.com/Andika-RA/clocknip/releases/latest).
2. Extract the archive to any folder.
3. Run `Clocknip.exe` and approve the administrator (UAC) prompt so CPU and SSD sensors can be accessed.
4. On first launch, approve the **PawnIO** driver setup (`PawnIO_setup.exe`) when prompted. PawnIO replaces the legacy WinRing0 driver.
5. Left-click either tray icon to open the flyout panel. Use the gear icon or right-click a tray icon for settings.

## Requirements

- Windows 10 or Windows 11 (x64)
- .NET Framework 4.8 (included with modern Windows 10/11)
- Administrator privileges for hardware sensor access via PawnIO

## Compatibility

| Hardware | Status | Notes |
| --- | --- | --- |
| AMD Ryzen 5 6600H + Radeon 660M iGPU | Verified (v1.2) | `Core (Tctl/Tdie)` via LHM/PawnIO; GPU temp via WDDM `D3DKMT` matches Task Manager |
| Intel Core i5-1245U + Iris Xe iGPU | Verified (v1.2) | `CPU Package` + `IntelMCHBAR`; Cooling Mode uses dedicated `Clocknip` plan; verified on 2026-12-26 |
| AMD Radeon RX (dGPU) | Untested | Supported via LHM + `D3DKMT` fallback |
| NVIDIA GeForce GTX / RTX | Untested | Supported via LHM + `D3DKMT` fallback |
| Dual-GPU laptops (sleep/wake) | Untested | Pending hardware verification |

## Architecture

| File | Responsibility |
| --- | --- |
| `src/Clocknip.cs` | Main WinForms application: tray icons, flyout UI, Dark/Light themes, graph renderer, hover popovers, `Sampler`, `Cooling`, and native `powrprof.dll` wrapper |
| `src/D3dGpu.cs` | Cached WDDM `D3DKMTQueryAdapterInfo` (`KMTQAITYPE_ADAPTERPERFDATA`) GPU temperature reader |
| `src/IntelGt.cs` | Intel iGPU temperature reader via PawnIO `IntelMCHBAR` |
| `assets/` | App icon (`clocknip.ico`, `16–256 px`) and embedded header logo (`clocknip-logo.png`) |
| `lib/` | LibreHardwareMonitorLib 0.9.6 dependencies, `PawnIO_setup.exe`, and `IntelMCHBAR.bin` |
| `build.cmd` | Single-step build script using .NET Framework `csc.exe` (C# 5) |

## Building from Source

No Visual Studio required. Only Windows with .NET Framework 4.x (`csc.exe`).

```bat
git clone https://github.com/Andika-RA/clocknip.git
cd clocknip
build.cmd
```

Output is written to `app\Clocknip.exe`. Launch it with `run.cmd` or directly from `app\Clocknip.exe`.

> **Note:** On this repo, `build.cmd` compiles with `csc.exe` targeting C# 5. Keep changes compatible with C# 5 syntax.

## Troubleshooting

- **CPU temperature shows `-- °C` on AMD:** Running another monitor that locks the `Global\Access_PCI` mutex (such as Camomile) at startup can cause LibreHardwareMonitor's Ryzen SMU initialization to time out. Clocknip retries automatically up to 3 times (every 15s) when running elevated; if it persists, close the other monitor and restart Clocknip.
- **SSD shows `--`:** LibreHardwareMonitor 0.9.6 does not yet detect certain NVMe controllers (upstream issue #2657).
- **Windows 11 `Balanced` plan caps clock speed:** Some systems apply the `Best power efficiency` overlay to the default `Balanced` plan. Create or select a plan based on `Ultimate Performance` if you need full boost frequencies while Cooling Mode is off.

## Credits

- [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL-2.0)
- [PawnIO](https://pawnio.eu/) by namazso (driver and `PawnIO.Modules`)
- [HidSharp](https://github.com/zerbea/hidsharp) (Apache-2.0)

## Contributing

Pull requests, bug reports, and hardware verification results (especially NVIDIA, AMD RX, and dual-GPU laptops) are welcome. See [CONTRIBUTING.md](CONTRIBUTING.md) for the PR workflow, C# 5 guidelines, and self-test instructions.

## License

Clocknip is licensed under the [MIT License](LICENSE). Bundled third-party libraries under `lib/` retain their respective licenses; see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
