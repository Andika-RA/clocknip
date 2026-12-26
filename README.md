# Clocknip

Monitor suhu dan kecepatan CPU yang ringan di system tray Windows. Gratis, open source, tanpa PRO, tanpa langganan, tanpa batas waktu.

Nama "Clocknip" datang dari fitur utamanya: Cooling Mode yang "menjepit" jam CPU ke kecepatan dasar supaya laptop lebih dingin dan tenang.

## Cara jalan

1. Jalankan `run.cmd`, atau langsung `app\Clocknip.exe`. Kalau `app\Clocknip.exe` belum ada, jalankan `build.cmd` dulu.
2. Aplikasi minta izin administrator (UAC). Setujui supaya suhu CPU, GPU, dan SSD terbaca.
3. Saat pertama jalan, Clocknip minta izin memasang driver PawnIO (dari `PawnIO_setup.exe` yang ikut di folder app).
   Klik Yes. PawnIO dipakai untuk membaca sensor CPU dan GPU, menggantikan driver lama WinRing0.
   Kalau kamu klik No, aplikasi tetap jalan dalam mode terbatas (kecepatan CPU, pemakaian CPU, baterai, memori).
4. Ikon muncul di system tray. Klik kiri ikon untuk buka panel. Klik kanan untuk menu (termasuk Exit).

Tidak perlu install. Hanya butuh .NET Framework 4.8 yang sudah ada di Windows 10/11.

## Fitur

- Suhu CPU besar + grafik 60 detik terakhir. Pemilihan sensor dibuat untuk banyak CPU:
  `CPU Package` (Intel) → `Core Max` → `Tctl/Tdie` (AMD) → core terpanas → sensor suhu CPU lain → rata-rata core.
  Sensor `Distance to TjMax` diabaikan.
- Suhu GPU: NVIDIA, AMD, dan Intel (diskrit maupun iGPU) lewat LibreHardwareMonitor.
  Khusus Intel iGPU yang tidak punya sensor di driver (mis. Iris Xe), suhu dibaca dari sensor GT di CPU
  (register MCHBAR `0x59C0`, TjMax dari `0x599C`) lewat driver PawnIO dan modul `IntelMCHBAR`.
  Kalau ada dGPU NVIDIA/AMD yang terbaca, baris GPU menampilkan dGPU; kalau tidak, iGPU Intel.
- Suhu SSD (sensor utama drive, batas warning/critical diabaikan), baterai, memori, pemakaian CPU.
- Kecepatan CPU: counter Windows `Processor Information\Actual Frequency` (MHz asli, rata-rata semua core).
  Cadangannya `% Processor Performance` x base clock. Base clock dari WMI `Win32_Processor.MaxClockSpeed`
  (1.60 GHz di i5-1245U), bukan registry `~MHz` yang sering salah di CPU hybrid Intel.
- Cooling Mode: mematikan Turbo Boost lewat power plan (`PERFBOOSTMODE = 0`) dan menjaga batas
  `PROCTHROTTLEMAX = 100%`, jadi CPU tidak naik di atas kecepatan dasar. Nilai awal power plan disimpan
  dan dikembalikan persis saat Cooling Mode dimatikan atau aplikasi keluar. Kalau nilai awal ternyata
  sisa cooling (`boost 0/0`, `max 99/99`), Clocknip mengembalikan boost ke 2/2 dan max ke 100/100.
  Cadangan untuk CPU tanpa setelan boost: `PROCTHROTTLEMAX = 99%`.
- Ikon tray menampilkan suhu CPU, berubah warna sesuai suhu.
- Ikon aplikasi (termometer putih di kotak oranye, file `assets/clocknip.ico`) ikut tertanam di `Clocknip.exe`,
  jadi tampil di shortcut, Explorer, taskbar, dan panel Clocknip.
- Satu instance saja: menjalankan aplikasi lagi mengganti instance lama, bukan menambah ikon tray.

## Kenapa gratis

Banyak monitor suhu sekarang membatasi versi gratis dan mendorong versi berbayar.
Clocknip memakai library sensor open source (LibreHardwareMonitor 0.9.6, lisensi MPL-2.0) dan API Windows biasa,
jadi tidak ada server, akun, atau lisensi yang perlu dibayar.

## Struktur

- `src/` kode C# (C# 5, WinForms)
- `assets/` ikon aplikasi `clocknip.ico` (16 sampai 256 px)
- `lib/` LibreHardwareMonitorLib 0.9.6 + dependency + `PawnIO_setup.exe` + `IntelMCHBAR.bin`
- `app/` hasil build siap pakai (tidak masuk git; jalankan `build.cmd`)
- `build.cmd` kompilasi dengan `csc.exe` bawaan .NET Framework
- `run.cmd` jalankan aplikasi

## Build

Butuh Windows dengan .NET Framework 4.x (compiler `csc.exe` sudah termasuk).

```
build.cmd
```

Hasil ada di `app\`.

## Status

Lihat [PROGRESS.md](PROGRESS.md) untuk status pengerjaan, hasil tes, dan checklist tes di laptop AMD.

## Catatan

- Sensor CPU dan sebagian sensor motherboard butuh driver PawnIO (driver bertanda tangan, tidak diblokir antivirus
  seperti WinRing0). Tanpa izin administrator, suhu CPU/GPU/SSD tidak bisa dibaca.
- Suhu GT iGPU baru diuji di laptop Intel Alder Lake (i5-1245U, Iris Xe). Di CPU/GPU lain, Clocknip otomatis
  memakai sensor yang tersedia; kalau tidak ada, baris suhu menampilkan `--`.
- Cooling Mode hanya mengubah setelan power plan aktif. Tidak mengubah fan atau suhu EC.
- LibreHardwareMonitor 0.9.6 belum mendeteksi sebagian NVMe tertentu (issue #2657); kalau SSD `--`, itu sebabnya.

## Kredit

- [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL-2.0)
- [PawnIO](https://pawnio.eu/) (driver dan modul, dari namazso/PawnIO dan PawnIO.Modules)
- [HidSharp](https://github.com/zerbea/hidsharp) (Apache-2.0)
