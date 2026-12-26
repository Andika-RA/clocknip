# Progress Clocknip

Status terakhir: 26 Desember 2026. Dites di Lenovo ThinkBook 14 G4+ IAP (i5-1245U, Iris Xe, Windows 11 Pro 25H2 build 26200.10251).

## Sudah selesai

- Nama aplikasi: Clocknip. Gratis, open source, tanpa PRO/langganan.
- Tray monitor: suhu CPU besar, grafik 60 detik, suhu GPU, SSD, baterai (AC/DC), memori, pemakaian CPU, kecepatan CPU.
- Sensor via LibreHardwareMonitor 0.9.6. Driver lama WinRing0 diganti PawnIO (driver bertanda tangan).
- Suhu iGPU Intel (Iris Xe) lewat modul PawnIO `IntelMCHBAR` (`src/IntelGt.cs`, `lib/IntelMCHBAR.bin`).
- Cooling Mode: `PERFBOOSTMODE = 0` + `PROCTHROTTLEMAX = 100`, cadangan 99 kalau tidak ada setelan boost.
- Bug Cooling OFF diperbaiki: kalau nilai awal plan ternyata sisa cooling (`boost 0/0`, `max 99/99`),
  Clocknip mengembalikan boost ke 2/2 dan max ke 100/100. Sebelumnya OFF tidak menyalakan turbo lagi.
- Kecepatan CPU diperbaiki:
  - Sumber utama: counter PDH `Processor Information\Actual Frequency\_Total` (MHz asli, rata-rata semua core).
  - Cadangan: `% Processor Performance` x base clock.
  - Base clock diambil dari WMI `Win32_Processor.MaxClockSpeed` (1.60 GHz di i5-1245U).
  - Registry `HKLM\HARDWARE\DESCRIPTION\...\~MHz` (2496) tidak dipakai lagi karena salah di CPU hybrid Intel.
    Registry inilah penyebab angka `/ 2.50` di Camomile dan Clocknip lama.
- Instance tunggal, dispose sampler aman, filter sensor suhu SSD (Warning/Critical diabaikan).
- Ikon aplikasi ditambahkan: `assets/clocknip.ico` (16, 20, 24, 32, 40, 48, 64, 128, 256 px), ditanam lewat
  `/win32icon` di `build.cmd`, dan dipakai juga di jendela panel. Ikon tray tetap dinamis (angka suhu).

## Hasil ukur di i5-1245U

| Kondisi | Clocknip (`Actual Frequency`) | Catatan |
| --- | --- | --- |
| Idle / beban ringan di baterai | ~1.3 - 1.7 GHz | base 1.6 GHz |
| 1 thread sibuk | 2.38 - 2.98 GHz | boost jalan |
| Selftest | 3.57 GHz | boost puncak |
| 12 thread 100% di baterai | 1.69 GHz, 68 C | dibatasi daya (CPU 15 W) |
| 12 thread 100% di charger | 2.84 GHz, 97 C | throttling panas, naik-turun di bawah 2 GHz |

Task Manager di laptop ini macet di 1.33 GHz. Ini bug tampilan Windows (KB5132057, preview Nov 2026),
bukan clock asli. Jangan pakai Task Manager sebagai pembanding di mesin ini.

## Belum dites / batasan

- Belum dites di CPU/GPU AMD atau NVIDIA. Kode sudah memilih sensor LHM untuk Intel/AMD/NVIDIA,
  tapi belum ada bukti jalan.
- Sensor suhu iGPU hanya ada untuk Intel (`IntelMchbar`). iGPU AMD belum punya jalur cadangan.
- PawnIO wajib untuk suhu di Windows modern. Perilaku LHM 0.9.6 + PawnIO di AMD belum dites.
- Base clock dari WMI bisa berbeda di CPU lain, jadi angka `/ 1.60` bisa kurang tepat.
- SSD tanpa sensor suhu akan tampil `--`. LHM 0.9.6 belum mendeteksi sebagian NVMe (issue #2657).

## Checklist tes di laptop AMD

1. Jalankan `build.cmd` (butuh .NET Framework 4.x), lalu `run.cmd`. Setujui UAC dan pemasangan PawnIO.
2. Suhu CPU harus muncul. Di AMD sumbernya `Tctl/Tdie` atau `Core Max`.
3. Cek label GPU: `GPU (AMD)` / `GPU (Intel)` / `GPU (NVIDIA)` dan nilainya.
4. Cek baris CPU SPEED: angka harus bergerak, tidak macet. Bandingkan dengan `powercfg`/HWiNFO kalau ada.
5. Tes Cooling Mode ON: clock harus turun ke sekitar base clock. Lalu OFF: boost harus kembali.
6. Cek suhu SSD dan baterai.
7. Kalau ada yang salah, catat output `Clocknip.exe --noelevate --allowmulti --selftest C:\temp\clocknip-selftest.txt`
   (jalankan dari folder `app`) dan suhu/clock yang tampil.

## Langkah berikut

- Perbaiki temuan dari tes AMD.
- Pertimbangkan jalur cadangan suhu iGPU AMD dan validasi base clock untuk CPU non-Intel.
- Update README setelah hasil tes AMD masuk.
