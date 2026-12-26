# Progress Clocknip

Status terakhir: 26 Desember 2026 (v1.2). Repo: https://github.com/Andika-RA/clocknip

Sudah dites di:
- **Intel:** Lenovo ThinkBook 14 G4+ IAP (i5-1245U, Iris Xe, Windows 11 Pro 25H2 build 26200.10251)
- **AMD:** ADVAN 1701 (AMD Ryzen 5 6600H, Radeon 660M iGPU, NVMe 512GB, Windows 11)

## Sudah selesai

- Monitor tray ringan (C# 5, WinForms, .NET Framework 4.x) — gratis, open source, tanpa PRO/langganan.
- **Suhu CPU:** LibreHardwareMonitor 0.9.6 + PawnIO 2.2.0.0 (`CPU Package` Intel, `Core (Tctl/Tdie)` AMD).
- **Suhu GPU universal:**
  - LHM untuk dGPU NVIDIA/AMD.
  - Fallback Windows WDDM `D3DKMTQueryAdapterInfo` (`src/D3dGpu.cs`, `KMTQAITYPE_ADAPTERPERFDATA`) — tanpa admin/driver tambahan, terverifikasi identik dengan Task Manager di AMD Radeon 660M (cache handle & buffer 64 byte).
  - Fallback PawnIO `IntelMCHBAR` (`src/IntelGt.cs`) untuk Intel iGPU (Iris Xe).
  - Label vendor (`GPU (AMD)` / `GPU (NVIDIA)` / `GPU (Intel)`) tetap muncul meski suhu belum terbaca.
- **SSD & Baterai lengkap:**
  - Suhu & **health %** NVMe SSD (`84% (Good)` di mesin uji AMD, fallback `MSFT_PhysicalDisk`).
  - Persentase, `mWh`, wear level, kapasitas desain/penuh, dan estimasi menit/jam baterai via LHM `IsBatteryEnabled`.
- **Kecepatan CPU:** PDH `Processor Information\Actual Frequency\_Total` (rata-rata semua core), cadangan `% Processor Performance` × WMI `Win32_Processor.MaxClockSpeed`.
- **Cooling Mode pakai power plan khusus `Clocknip`:**
  - Tidak menyentuh/menimpa power plan asli pengguna (`Balanced`, `Performance`, `Ultimate Performance`, dll.).
  - Setelan plan `Clocknip`: `PERFBOOSTMODE = 0/0`, `PROCTHROTTLEMAX = 99/99`, `PROCTHROTTLEMIN = 5/5`.
  - Switch via API native `powrprof.dll` (`PowerGetActiveScheme`, `PowerSetActiveScheme`, `PowerEnumerate`, `PowerReadFriendlyName`) + optimistic async toggle di UI agar klik langsung responsif (< 16 ms di UI, ~390–425 ms di kernel Windows).
- **UI v1.2:**
  - **Dark Mode / Light Mode** (tombol Matahari/Bulan di kanan atas + menu `Dark Mode`, tersimpan di `%APPDATA%\Clocknip\settings.ini`).
  - Sudut bulat & border halus native Windows 11 DWM (`DWMWCP_ROUND`, tanpa `Region` bergerigi).
  - Grafik CPU lega (`136 px`, skala proporsional `100° / 80° / 60° / 40° / 20°`, `60°` di tengah), segmen warna biru (Cooling ON) / oranye (OFF) / merah (≥ 78 °C), pilihan rentang **`1 min / 5 min / 10 min / 30 min / 60 min`** (buffer kontinu 65 menit di `Sampler`).
  - Floating **hover popover GDI+** live-updating di semua baris (tidak nyangkut dan tidak terpotong tepi panel).
  - Dual system tray icon: tile **CPU** (biru/oranye/merah) + **GPU** (hijau lime/emas/merah), angka gelap kontras tinggi.
  - Tombol **Gear** di header + menu tema gelap/terang (`Power Plan ▸`, `Auto-Cooling ▸` termasuk preset `55°C / 45°C`, `Show GPU Tray Icon`, `Heat Alerts >= 85°C`, `Start with Windows`).
- **Optimasi performa:** polling adaptif (1s saat panel buka, 2s di tray), throttle poll SSD/baterai (3s saat buka, 10s di tray), throttle GPU LHM saat `D3DKMT` aktif, `uiTimer` berhenti saat panel tersembunyi, `trayTimer` 1s, cache font/pen/brush di `BuildTileIcon`, `Dispose()` & `using` WMI rapi.
- **Ikon aplikasi baru:** `assets/clocknip.ico` (9 ukuran `16–256 px`, PNG-compressed) + `assets/clocknip-logo.png` (desain **Solid CPU + Snowflake** oranye, tertanam di `Clocknip.exe`).

## Hasil ukur di AMD Ryzen 5 6600H (ADVAN 1701)

| Kondisi | Clocknip | Pembanding |
| --- | --- | --- |
| Idle / ringan | CPU `44–52 °C`, GPU (AMD) `43–51 °C`, SSD `41–46 °C` (`84% Good`) | Camomile: CPU `43–44 °C`, GPU `40–41 °C`, SSD `40–43 °C` (`84% Good`) |
| Stress 12 thread (`Performance`) | `3,85 / 3,30 GHz`, `100%`, CPU `80 °C`, GPU `63 °C` | Task Manager: `3,85 GHz`, `100%`, GPU `63 °C` |
| Cooling Mode ON (`Clocknip`) | ~`1,8–2,46 GHz` (boost mati) | Terbatas sesuai desain |
| `Balanced 3GHz` (4 thread) | `2,91–3,00 GHz` | Batas `PROCFREQMAX = 3000` |
| Pemakaian app (v1.2) | ~`75 MB` WS / `52 MB` Private, `~0%` CPU idle di tray (sampel 4s), `598` handles | Sebelum optimasi: `81,3 MB` WS, `0,3%` CPU total |

*Catatan Windows 11:* Di mesin AMD ini, `Balanced` bawaan terkena overlay `Best power efficiency` (`961cc777-...`) yang membatasi clock ~2,46 GHz. Plan terpisah berbasis `Ultimate Performance` (`Balanced 3GHz` / `Performance`) tidak terkena overlay tersebut.

## Hasil ukur sebelumnya di Intel i5-1245U (Lenovo ThinkBook 14 G4+ IAP)

| Kondisi | Clocknip (`Actual Frequency`) | Catatan |
| --- | --- | --- |
| Idle / beban ringan di baterai | ~1.3 - 1.7 GHz | base 1.6 GHz |
| 1 thread sibuk | 2.38 - 2.98 GHz | boost jalan |
| 12 thread 100% di baterai | 1.69 GHz, 68 C | batas daya (CPU 15 W) |
| 12 thread 100% di charger | 2.84 GHz, 97 C | throttling panas |

Task Manager di mesin Intel itu macet di 1.33 GHz karena bug Windows KB5132057.

## Belum dites / batasan

- Belum dites langsung di **dGPU NVIDIA (GTX/RTX)** maupun **dGPU AMD (RX)** dan laptop **dual-GPU** (saat dGPU tidur/sleep).
- Build v1.2 (`D3dGpu`, dual tray icon, DWM UI, plan khusus `Clocknip`) belum dites ulang di laptop **Intel i5-1245U**.
- Kalau aplikasi monitor lain (mis. Camomile) mengunci mutex `Global\Access_PCI` saat Clocknip mulai, LHM di AMD bisa gagal inisialisasi `Core (Tctl/Tdie)` (`Timeout waiting for PCI bus mutex`). Tutup monitor lain dulu lalu buka ulang Clocknip.
- Sebagian SSD NVMe mungkin tampil `--` karena batasan LHM 0.9.6 (issue #2657).
