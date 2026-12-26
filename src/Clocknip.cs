using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using LibreHardwareMonitor.Hardware;

namespace Clocknip
{
    public class Reading
    {
        public double CpuTemp = double.NaN;
        public double CpuUsage = 0;
        public double CpuClockGHz = double.NaN;
        public double CpuMaxGHz = double.NaN;
        public string CpuName = "";
        public double GpuTemp = double.NaN;
        public string GpuLabel = "GPU";
        public double SsdTemp = double.NaN;
        public double BatteryPct = double.NaN;
        public bool OnAc = true;
        public double MemPct = double.NaN;
    }

    public static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct FILETIME { public uint Low; public uint High; }

        [StructLayout(LayoutKind.Sequential)]
        public struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus;
            public byte BatteryFlag;
            public byte BatteryLifePercent;
            public byte SystemStatusFlag;
            public uint BatteryLifeTime;
            public uint BatteryFullLifeTime;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

        [DllImport("kernel32.dll")]
        public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

        [DllImport("kernel32.dll")]
        public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);

        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr hIcon);

        public static ulong ToLong(FILETIME ft)
        {
            return ((ulong)ft.High << 32) | ft.Low;
        }
    }

    public static class Cooling
    {
        public static bool IsOn;

        private const string SubProcessor = "54533251-82be-4824-96c1-47b60b740d00";
        private const string MaxState = "bc5038f7-23e0-4960-96da-33abaf5935ec";
        private const string BoostMode = "be337238-0d82-4146-a960-4f3749d470c7";

        private static string MarkerPath
        {
            get
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Clocknip");
                return Path.Combine(dir, "cooling.on");
            }
        }

        public static bool MarkerExists
        {
            get { return File.Exists(MarkerPath); }
        }

        public static void RestoreStale()
        {
            try
            {
                if (File.Exists(MarkerPath))
                {
                    RestoreFromMarker();
                    File.Delete(MarkerPath);
                }
            }
            catch { }
            IsOn = false;
        }

        public static void Adopt()
        {
            // A previous instance was replaced while Cooling Mode was on.
            IsOn = File.Exists(MarkerPath);
        }

        public static bool Set(bool on)
        {
            bool ok;
            if (on)
            {
                SaveOriginal();
                ok = ApplyCooling();
                if (ok)
                {
                    IsOn = true;
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(MarkerPath));
                        if (!File.Exists(MarkerPath)) File.WriteAllText(MarkerPath, "");
                    }
                    catch { }
                }
            }
            else
            {
                ok = RestoreFromMarker();
                try { if (File.Exists(MarkerPath)) File.Delete(MarkerPath); } catch { }
                if (ok) IsOn = false;
            }
            return ok;
        }

        // Turn off Turbo Boost and keep the maximum state at 100%. With boost disabled the CPU
        // stays at its base clock (1.60 GHz on the P-cores, 1.20 GHz on the E-cores on this laptop)
        // instead of boosting past it.
        // Fall back to 99% maximum state on CPUs that have no boost-mode setting.
        private static bool ApplyCooling()
        {
            bool boost = SetAcDc(BoostMode, 0, 0);
            int maxPct = boost ? 100 : 99;
            bool max = SetAcDc(MaxState, maxPct, maxPct);
            Exec("powercfg", "/setactive SCHEME_CURRENT");
            return max;
        }

        private static void SaveOriginal()
        {
            try
            {
                if (File.Exists(MarkerPath)) return;
                int boostAc, boostDc, maxAc, maxDc;
                ReadPowerValue(BoostMode, out boostAc, out boostDc);
                ReadPowerValue(MaxState, out maxAc, out maxDc);
                // If the plan already looks like Cooling Mode (boost off everywhere), the values
                // are left over from an earlier cooling tweak. Save normal values instead, so
                // that turning Cooling Mode off gives full speed back.
                if (boostAc == 0 && boostDc == 0)
                {
                    boostAc = 2; boostDc = 2; maxAc = 100; maxDc = 100;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(MarkerPath));
                File.WriteAllText(MarkerPath,
                    boostAc + "\n" + boostDc + "\n" + maxAc + "\n" + maxDc + "\n");
            }
            catch { }
        }

        private static bool RestoreFromMarker()
        {
            int boostAc = 2, boostDc = 2, maxAc = 100, maxDc = 100;
            try
            {
                if (File.Exists(MarkerPath))
                {
                    string[] parts = File.ReadAllText(MarkerPath).Split(new char[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 4)
                    {
                        int.TryParse(parts[0], out boostAc);
                        int.TryParse(parts[1], out boostDc);
                        int.TryParse(parts[2], out maxAc);
                        int.TryParse(parts[3], out maxDc);
                    }
                }
            }
            catch { }
            // A marker saved while the plan was already capped (for example by another cooling
            // app) restores the cap again. Treat that as Cooling Mode left over and turn boost
            // back on instead.
            if (boostAc == 0 && boostDc == 0)
            {
                boostAc = 2; boostDc = 2; maxAc = 100; maxDc = 100;
            }
            bool b = SetAcDc(BoostMode, boostAc, boostDc);
            bool m = SetAcDc(MaxState, maxAc, maxDc);
            Exec("powercfg", "/setactive SCHEME_CURRENT");
            return m || b;
        }

        private static bool SetAcDc(string settingGuid, int ac, int dc)
        {
            bool a = Exec("powercfg", "/setacvalueindex SCHEME_CURRENT " + SubProcessor + " " + settingGuid + " " + ac);
            bool d = Exec("powercfg", "/setdcvalueindex SCHEME_CURRENT " + SubProcessor + " " + settingGuid + " " + dc);
            return a && d;
        }

        private static void ReadPowerValue(string settingGuid, out int ac, out int dc)
        {
            ac = 100;
            dc = 100;
            try
            {
                using (Microsoft.Win32.RegistryKey schemes = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                    "SYSTEM\\CurrentControlSet\\Control\\Power\\User\\PowerSchemes"))
                {
                    if (schemes == null) return;
                    string active = schemes.GetValue("ActivePowerScheme") as string;
                    if (string.IsNullOrEmpty(active)) return;
                    using (Microsoft.Win32.RegistryKey k = schemes.OpenSubKey(active + "\\" + SubProcessor + "\\" + settingGuid))
                    {
                        if (k == null) return;
                        object a = k.GetValue("ACSettingIndex");
                        object d = k.GetValue("DCSettingIndex");
                        if (a != null) ac = Convert.ToInt32(a);
                        if (d != null) dc = Convert.ToInt32(d);
                    }
                }
            }
            catch { }
        }

        private static bool Exec(string file, string args)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(file, args);
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                using (Process p = Process.Start(psi))
                {
                    if (!p.WaitForExit(4000)) return false;
                    return p.ExitCode == 0;
                }
            }
            catch { return false; }
        }
    }

    public class Sampler : IDisposable
    {
        private Computer computer;
        private bool lhmOk;
        private Thread thread;
        private volatile bool stopping;
        public Reading Current = new Reading();
        private ulong prevIdle, prevKernel, prevUser;
        private bool hasPrev;
        private int tick;
        private double cachedMaxGHz = double.NaN;
        private double baseGHz = 1.6;
        private PerformanceCounter freqCounter;
        private bool freqOk;
        private PerformanceCounter perfCounter;
        private bool perfOk;
        private string cachedCpuName = "";
        public int Version;

        public void Start()
        {
            try
            {
                computer = new Computer();
                computer.IsCpuEnabled = true;
                computer.IsGpuEnabled = true;
                computer.IsStorageEnabled = true;
                computer.Open();
                lhmOk = true;
            }
            catch { lhmOk = false; }
            InitCpuInfo();
            InitClock();
            thread = new Thread(Loop);
            thread.IsBackground = true;
            thread.Start();
        }

        private void InitCpuInfo()
        {
            try
            {
                ManagementObjectSearcher s = new ManagementObjectSearcher("root\\CIMV2",
                    "SELECT Name, MaxClockSpeed FROM Win32_Processor");
                foreach (ManagementObject mo in s.Get())
                {
                    object n = mo["Name"];
                    if (n != null) cachedCpuName = n.ToString().Trim();
                    object mx = mo["MaxClockSpeed"];
                    if (mx != null) cachedMaxGHz = Convert.ToDouble(mx) / 1000.0;
                    break;
                }
            }
            catch { }
        }

        private void InitClock()
        {
            // The base clock is what Task Manager calls "Base speed" (Win32_Processor.MaxClockSpeed,
            // 1.60 GHz here). The registry ~MHz value on this laptop is 2496 and is not the base clock,
            // so do not use it here.
            if (!double.IsNaN(cachedMaxGHz) && cachedMaxGHz > 0.1) baseGHz = cachedMaxGHz;
            // "Actual Frequency" is the real current clock in MHz, averaged across all cores
            // (P-cores and E-cores). "Processor Frequency" is only the frequency the OS asked
            // for; on hybrid CPUs it stays pinned at the base clock (and Task Manager has the
            // same problem since Windows update KB5132057).
            try
            {
                freqCounter = new PerformanceCounter("Processor Information", "Actual Frequency", "_Total");
                freqCounter.NextValue();
                freqOk = true;
            }
            catch { freqOk = false; }
            try
            {
                perfCounter = new PerformanceCounter("Processor Information", "% Processor Performance", "_Total");
                perfCounter.NextValue();
                perfOk = true;
            }
            catch { perfOk = false; }
        }

        private double ReadClockGHz()
        {
            if (freqOk)
            {
                try
                {
                    float mhz = freqCounter.NextValue();
                    if (mhz > 0) return mhz / 1000.0;
                }
                catch { freqOk = false; }
            }
            if (!perfOk) return double.NaN;
            try
            {
                float p = perfCounter.NextValue();
                if (p <= 0) return double.NaN;
                return baseGHz * p / 100.0;
            }
            catch
            {
                perfOk = false;
                return double.NaN;
            }
        }

        private void Loop()
        {
            while (!stopping)
            {
                try { Sample(); }
                catch { }
                for (int i = 0; i < 10 && !stopping; i++) Thread.Sleep(100);
            }
        }

        private static void MaxTemp(ref double target, double val)
        {
            if (double.IsNaN(val) || val <= 0 || val > 130) return;
            if (double.IsNaN(target) || val > target) target = val;
        }

        private void Sample()
        {
            Reading r = new Reading();
            r.CpuName = cachedCpuName;
            r.CpuMaxGHz = cachedMaxGHz;

            Native.FILETIME fIdle, fKernel, fUser;
            if (Native.GetSystemTimes(out fIdle, out fKernel, out fUser))
            {
                ulong idle = Native.ToLong(fIdle), kernel = Native.ToLong(fKernel), user = Native.ToLong(fUser);
                if (hasPrev)
                {
                    ulong dIdle = idle - prevIdle, dKernel = kernel - prevKernel, dUser = user - prevUser;
                    ulong total = dKernel + dUser;
                    if (total > 0)
                    {
                        double busy = (double)(total - dIdle);
                        r.CpuUsage = Math.Max(0, Math.Min(100, 100.0 * busy / (double)total));
                    }
                }
                prevIdle = idle; prevKernel = kernel; prevUser = user; hasPrev = true;
            }

            double gpuIntelTemp = double.NaN, gpuDiscreteTemp = double.NaN;
            string gpuDiscreteLabel = null;
            bool hasIntelGpu = false, hasDiscreteGpu = false;

            if (lhmOk)
            {
                foreach (IHardware hw in computer.Hardware)
                {
                    try { hw.Update(); } catch { }
                    try
                    {
                        foreach (IHardware sub in hw.SubHardware) { try { sub.Update(); } catch { } }
                    }
                    catch { }

                    if (hw.HardwareType == HardwareType.Cpu)
                    {
                        if (!string.IsNullOrEmpty(hw.Name)) r.CpuName = hw.Name;
                        double cores = double.NaN, pkg = double.NaN, avg = double.NaN, cmax = double.NaN, tdie = double.NaN, any = double.NaN;
                        foreach (ISensor s in hw.Sensors)
                        {
                            if (s.SensorType != SensorType.Temperature || !s.Value.HasValue) continue;
                            string n = s.Name ?? "";
                            // Skip the "Distance to TjMax" sensors. They are temperatures too,
                            // but they count down instead of up.
                            if (n.IndexOf("Distance", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            double v = s.Value.Value;
                            MaxTemp(ref any, v);
                            if (n == "CPU Package") MaxTemp(ref pkg, v);
                            else if (n == "Core Average") MaxTemp(ref avg, v);
                            else if (n == "Core Max") MaxTemp(ref cmax, v);
                            else if (n.IndexOf("Tctl/Tdie", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Tdie", StringComparison.OrdinalIgnoreCase) >= 0) MaxTemp(ref tdie, v);
                            else if (n.StartsWith("CPU Core #")) MaxTemp(ref cores, v);
                        }
                        // Package first (Intel desktop/laptop), then hottest core, then AMD Tdie/Tctl,
                        // then any other CPU temperature sensor, then the core average.
                        if (!double.IsNaN(pkg)) r.CpuTemp = pkg;
                        else if (!double.IsNaN(cmax)) r.CpuTemp = cmax;
                        else if (!double.IsNaN(tdie)) r.CpuTemp = tdie;
                        else if (!double.IsNaN(cores)) r.CpuTemp = cores;
                        else if (!double.IsNaN(any)) r.CpuTemp = any;
                        else r.CpuTemp = avg;
                    }
                    else if (hw.HardwareType == HardwareType.GpuIntel || hw.HardwareType == HardwareType.GpuNvidia || hw.HardwareType == HardwareType.GpuAmd)
                    {
                        double t = double.NaN;
                        foreach (ISensor s in hw.Sensors)
                        {
                            if (s.SensorType == SensorType.Temperature && s.Value.HasValue)
                                MaxTemp(ref t, s.Value.Value);
                        }
                        if (hw.HardwareType == HardwareType.GpuIntel)
                        {
                            hasIntelGpu = true;
                            MaxTemp(ref gpuIntelTemp, t);
                        }
                        else if (double.IsNaN(t))
                        {
                            // Discrete GPU without a temperature reading right now (e.g. powered down).
                            hasDiscreteGpu = true;
                        }
                        else
                        {
                            hasDiscreteGpu = true;
                            if (double.IsNaN(gpuDiscreteTemp) || t > gpuDiscreteTemp)
                            {
                                gpuDiscreteTemp = t;
                                gpuDiscreteLabel = hw.HardwareType == HardwareType.GpuNvidia ? "GPU (NVIDIA)" : "GPU (AMD)";
                            }
                        }
                    }
                    else if (hw.HardwareType == HardwareType.Storage)
                    {
                        double main = double.NaN, other = double.NaN;
                        foreach (ISensor s in hw.Sensors)
                        {
                            if (s.SensorType != SensorType.Temperature || !s.Value.HasValue) continue;
                            string n = s.Name ?? "";
                            // Newer LibreHardwareMonitor versions also report the drive's
                            // warning/critical temperature limits as Temperature sensors.
                            if (n.IndexOf("Warning", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                n.IndexOf("Critical", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                n.IndexOf("Threshold", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            double v = s.Value.Value;
                            if (n == "Composite Temperature" || n == "Temperature") MaxTemp(ref main, v);
                            else MaxTemp(ref other, v);
                        }
                        double chosen = !double.IsNaN(main) ? main : other;
                        if (!double.IsNaN(chosen) && (double.IsNaN(r.SsdTemp) || chosen > r.SsdTemp)) r.SsdTemp = chosen;
                    }
                }
            }

            // Prefer a discrete NVIDIA/AMD GPU when it reports a temperature, otherwise the Intel GPU.
            if (!double.IsNaN(gpuDiscreteTemp))
            {
                r.GpuTemp = gpuDiscreteTemp;
                r.GpuLabel = gpuDiscreteLabel;
            }
            else if (!double.IsNaN(gpuIntelTemp))
            {
                r.GpuTemp = gpuIntelTemp;
                r.GpuLabel = "GPU (Intel)";
            }
            else if (hasDiscreteGpu)
            {
                r.GpuLabel = gpuDiscreteLabel ?? "GPU";
            }
            else if (hasIntelGpu)
            {
                r.GpuLabel = "GPU (Intel)";
                double intelTemp;
                // Intel driver telemetry is already tried by LibreHardwareMonitor.
                // Fall back to the CPU GT thermal sensor via PawnIO.
                if (IntelGt.TryGetTemperature(out intelTemp))
                    r.GpuTemp = intelTemp;
            }

            if (string.IsNullOrEmpty(r.CpuName)) r.CpuName = "CPU";
            if (double.IsNaN(r.CpuMaxGHz) && !double.IsNaN(Current.CpuMaxGHz)) r.CpuMaxGHz = Current.CpuMaxGHz;

            double clock = ReadClockGHz();
            if (double.IsNaN(clock))
            {
                if (tick % 3 == 0)
                {
                    try
                    {
                        ManagementObjectSearcher s = new ManagementObjectSearcher("root\\CIMV2",
                            "SELECT CurrentClockSpeed FROM Win32_Processor");
                        foreach (ManagementObject mo in s.Get())
                        {
                            object cur = mo["CurrentClockSpeed"];
                            if (cur != null) clock = Convert.ToDouble(cur) / 1000.0;
                            break;
                        }
                    }
                    catch { }
                }
                else clock = Current.CpuClockGHz;
            }
            r.CpuClockGHz = clock;
            r.CpuMaxGHz = cachedMaxGHz;

            Native.SYSTEM_POWER_STATUS sps;
            if (Native.GetSystemPowerStatus(out sps))
            {
                r.OnAc = sps.ACLineStatus == 1;
                if (sps.BatteryLifePercent != 255) r.BatteryPct = sps.BatteryLifePercent;
            }

            Native.MEMORYSTATUSEX ms = new Native.MEMORYSTATUSEX();
            ms.dwLength = (uint)Marshal.SizeOf(typeof(Native.MEMORYSTATUSEX));
            if (Native.GlobalMemoryStatusEx(ref ms))
            {
                r.MemPct = ms.dwMemoryLoad;
            }

            tick++;
            Current = r;
            Interlocked.Increment(ref Version);
        }

        public void Dispose()
        {
            stopping = true;
            try
            {
                if (thread != null && thread.IsAlive) thread.Join(3000);
            }
            catch { }
            try
            {
                if (computer != null) computer.Close();
            }
            catch { }
        }
    }

    public class Flyout : Form
    {
        private const int W = 372;
        private Sampler sampler;
        private bool admin;
        private List<double> history = new List<double>();
        private int lastVersion;
        private System.Windows.Forms.Timer uiTimer;
        private Reading data = new Reading();

        private Rectangle rToggle, rAdmin, rExit;
        private int rowsY;
        private int clientH;
        private int shownAtTick;

        private Font fTitle, fSmall, fRowLabel, fRowValue, fBig, fUnit, fCardLabel, fCardName, fPill, fToggle;

        private static readonly Color Ink = Color.FromArgb(28, 28, 30);
        private static readonly Color Muted = Color.FromArgb(110, 115, 125);
        private static readonly Color LineColor = Color.FromArgb(232, 235, 238);
        private static readonly Color ChipBg = Color.FromArgb(243, 244, 246);
        private static readonly Color Accent = Color.FromArgb(245, 130, 60);

        private static readonly StringFormat SfNear = new StringFormat(StringFormatFlags.NoWrap);
        private static readonly StringFormat SfFar = new StringFormat(StringFormatFlags.NoWrap);

        public Flyout(Sampler sampler, bool admin)
        {
            this.sampler = sampler;
            this.admin = admin;
            this.Text = "Clocknip";
            try { this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            this.FormBorderStyle = FormBorderStyle.None;
            this.ShowInTaskbar = false;
            this.TopMost = true;
            this.StartPosition = FormStartPosition.Manual;
            this.AutoScaleMode = AutoScaleMode.None;
            this.BackColor = Color.FromArgb(250, 250, 251);
            this.DoubleBuffered = true;
            this.KeyPreview = true;
            this.SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            this.Font = new Font("Segoe UI", 9f);

            int h = 0;
            rowsY = admin ? 346 : 388;
            clientH = rowsY + 6 * 40 + 40;
            h = clientH;
            this.ClientSize = new Size(W, h);

            using (GraphicsPath gp = RoundRect(new Rectangle(0, 0, W - 1, h - 1), 14))
            {
                this.Region = new Region(gp);
            }

            fTitle = new Font("Segoe UI", 12f, FontStyle.Bold);
            fSmall = new Font("Segoe UI", 8.5f);
            fRowLabel = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            fRowValue = new Font("Segoe UI", 10.5f, FontStyle.Bold);
            fBig = new Font("Segoe UI", 38f, FontStyle.Bold);
            fUnit = new Font("Segoe UI", 12f, FontStyle.Bold);
            fCardLabel = new Font("Segoe UI", 10f, FontStyle.Bold);
            fCardName = new Font("Segoe UI", 8.5f);
            fPill = new Font("Segoe UI", 7.5f, FontStyle.Bold);
            fToggle = new Font("Segoe UI", 8f, FontStyle.Bold);

            SfNear.Alignment = StringAlignment.Near;
            SfNear.LineAlignment = StringAlignment.Center;
            SfFar.Alignment = StringAlignment.Far;
            SfFar.LineAlignment = StringAlignment.Center;

            uiTimer = new System.Windows.Forms.Timer();
            uiTimer.Interval = 250;
            uiTimer.Tick += OnTick;
            uiTimer.Start();

            UpdateData();
        }

        private void OnTick(object sender, EventArgs e)
        {
            UpdateData();
        }

        private void UpdateData()
        {
            int ver = Thread.VolatileRead(ref sampler.Version);
            if (ver == lastVersion) return;
            lastVersion = ver;
            data = sampler.Current;
            history.Add(double.IsNaN(data.CpuTemp) ? double.NaN : data.CpuTemp);
            if (history.Count > 60) history.RemoveAt(0);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            // Header
            using (SolidBrush ink = new SolidBrush(Ink))
            using (SolidBrush muted = new SolidBrush(Muted))
            {
                g.DrawString("Clocknip", fTitle, ink, 16, 9);
                string sub = Environment.MachineName;
                SizeF subSz = g.MeasureString(sub, fSmall);
                g.DrawString(sub, fSmall, muted, 16 + g.MeasureString("Clocknip", fTitle).Width + 10, 16);

                // FREE pill
                string pill = "FREE FOREVER";
                SizeF psz = g.MeasureString(pill, fPill);
                RectangleF pr = new RectangleF(W - 16 - psz.Width - 18, 12, psz.Width + 18, 22);
                using (GraphicsPath pp = RoundRect(pr, 11))
                using (SolidBrush pb = new SolidBrush(Color.FromArgb(226, 246, 233)))
                {
                    g.FillPath(pb, pp);
                }
                using (SolidBrush pg = new SolidBrush(Color.FromArgb(24, 140, 70)))
                {
                    g.DrawString(pill, fPill, pg, pr, SfNear);
                }
            }

            PaintTempCard(g, new Rectangle(12, 44, W - 24, 130));
            PaintGraph(g, new Rectangle(12, 182, W - 24, 78));
            PaintCooling(g, new Rectangle(12, 268, W - 24, 66));
            if (!admin) PaintBanner(g, new Rectangle(12, 342, W - 24, 38));
            PaintRows(g);
            PaintFooter(g);
        }

        public static Color TempColor(double t)
        {
            if (double.IsNaN(t)) return Color.FromArgb(140, 146, 158);
            if (t < 60) return Color.FromArgb(70, 150, 235);
            if (t < 78) return Color.FromArgb(245, 128, 60);
            return Color.FromArgb(230, 72, 60);
        }

        private static Color Blend(Color a, Color b, float amountB)
        {
            int r = (int)(a.R + (b.R - a.R) * amountB);
            int gg = (int)(a.G + (b.G - a.G) * amountB);
            int bl = (int)(a.B + (b.B - a.B) * amountB);
            return Color.FromArgb(r, gg, bl);
        }

        private static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            float d = radius * 2f;
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        private void PaintTempCard(Graphics g, Rectangle r)
        {
            double t = data.CpuTemp;
            Color baseC = TempColor(t);
            Color left = Blend(baseC, Color.White, 0.62f);
            Color right = Blend(baseC, Color.White, 0.28f);

            using (GraphicsPath p = RoundRect(r, 14))
            {
                using (LinearGradientBrush b = new LinearGradientBrush(new Rectangle(r.X, r.Y, r.Width + 1, r.Height + 1), left, right, 0f))
                {
                    g.FillPath(b, p);
                }
                // soft highlight circle
                g.SetClip(p);
                using (SolidBrush hb = new SolidBrush(Color.FromArgb(28, 255, 255, 255)))
                {
                    g.FillEllipse(hb, r.Right - 130, r.Y - 60, 220, 220);
                }
                g.ResetClip();
            }

            Color textC = Blend(baseC, Color.Black, 0.75f);
            using (SolidBrush tb = new SolidBrush(textC))
            {
                g.DrawString("CPU", fCardLabel, tb, r.X + 16, r.Y + 12);
                RectangleF nameR = new RectangleF(r.X + 16, r.Y + 36, r.Width - 165, 44);
                g.DrawString(data.CpuName, fCardName, tb, nameR);

                string num = double.IsNaN(t) ? "--" : Math.Round(t).ToString("0", CultureInfo.CurrentCulture);
                SizeF szNum = g.MeasureString(num, fBig);
                SizeF szDeg = g.MeasureString("°C", fUnit);
                float rightX = r.Right - 16;
                float by = r.Y + (r.Height - szNum.Height) / 2f - 4;
                g.DrawString("°C", fUnit, tb, rightX - szDeg.Width, by + szNum.Height - szDeg.Height - 8);
                g.DrawString(num, fBig, tb, rightX - szDeg.Width - szNum.Width + 5, by);

                if (double.IsNaN(t))
                {
                    string hint = admin ? "No CPU temperature sensor found (is PawnIO installed?)" : "Restart as administrator to read CPU temp";
                    g.DrawString(hint, fSmall, tb, r.X + 16, r.Bottom - 26);
                }
                else
                {
                    string status = t >= 78 ? "HOT" : (t >= 60 ? "WARM" : "COOL");
                    g.DrawString(status, fPill, tb, r.X + 16, r.Bottom - 26);
                }
            }
        }

        private void PaintGraph(Graphics g, Rectangle r)
        {
            using (GraphicsPath p = RoundRect(r, 12))
            using (SolidBrush bg = new SolidBrush(Color.White))
            using (Pen border = new Pen(LineColor))
            {
                g.FillPath(bg, p);
                g.DrawPath(border, p);
            }

            Rectangle inner = new Rectangle(r.X + 10, r.Y + 8, r.Width - 20, r.Height - 16);
            using (Pen grid = new Pen(Color.FromArgb(240, 242, 244)))
            {
                for (int i = 1; i < 4; i++)
                {
                    float gy = inner.Y + inner.Height * i / 4f;
                    g.DrawLine(grid, inner.Left, gy, inner.Right, gy);
                }
            }

            List<PointF> pts = new List<PointF>();
            int n = history.Count;
            for (int i = 0; i < n; i++)
            {
                double v = history[i];
                if (double.IsNaN(v)) continue;
                double cl = Math.Max(30, Math.Min(100, v));
                float x = inner.Left + (n <= 1 ? 0 : (float)i / 59f * inner.Width);
                float y = inner.Bottom - (float)((cl - 30) / 70.0) * inner.Height;
                pts.Add(new PointF(x, y));
            }

            if (pts.Count >= 2)
            {
                Color c = TempColor(double.IsNaN(data.CpuTemp) ? 70 : data.CpuTemp);
                using (GraphicsPath area = new GraphicsPath())
                {
                    area.AddLines(pts.ToArray());
                    area.AddLine(pts[pts.Count - 1].X, inner.Bottom, pts[0].X, inner.Bottom);
                    area.CloseFigure();
                    using (LinearGradientBrush ab = new LinearGradientBrush(new Rectangle(inner.X, inner.Y - 1, inner.Width + 1, inner.Height + 2),
                        Color.FromArgb(70, c), Color.FromArgb(6, c), 90f))
                    {
                        g.FillPath(ab, area);
                    }
                }
                using (Pen line = new Pen(c, 2f))
                {
                    line.LineJoin = LineJoin.Round;
                    g.DrawLines(line, pts.ToArray());
                }
            }
            else
            {
                using (SolidBrush muted = new SolidBrush(Muted))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString("Collecting CPU temperature history...", fSmall, muted, inner, sf);
                }
            }

            using (SolidBrush muted = new SolidBrush(Color.FromArgb(160, 165, 175)))
            {
                g.DrawString("last 60 s", fPill, muted, new RectangleF(r.X, r.Y + 4, r.Width - 8, 14), SfFar);
            }
        }

        private void PaintCooling(Graphics g, Rectangle r)
        {
            using (GraphicsPath p = RoundRect(r, 12))
            using (SolidBrush bg = new SolidBrush(Color.White))
            using (Pen border = new Pen(LineColor))
            {
                g.FillPath(bg, p);
                g.DrawPath(border, p);
            }

            using (SolidBrush ink = new SolidBrush(Ink))
            using (SolidBrush muted = new SolidBrush(Muted))
            {
                g.DrawString("Cooling Mode", fRowValue, ink, r.X + 16, r.Y + 10);
                g.DrawString("Limits CPU to base clock to cut heat", fSmall, muted, r.X + 16, r.Y + 36);
            }

            int tw = 56, th = 28;
            rToggle = new Rectangle(r.Right - 16 - tw, r.Y + (r.Height - th) / 2, tw, th);
            Color track = Cooling.IsOn ? Accent : Color.FromArgb(196, 200, 207);
            using (GraphicsPath tp = RoundRect(rToggle, th / 2f))
            using (SolidBrush tb = new SolidBrush(track))
            {
                g.FillPath(tb, tp);
            }
            int knob = th - 6;
            int kx = Cooling.IsOn ? rToggle.Right - knob - 3 : rToggle.X + 3;
            using (SolidBrush kb = new SolidBrush(Color.White))
            {
                g.FillEllipse(kb, kx, rToggle.Y + 3, knob, knob);
            }

            Color stateC = Cooling.IsOn ? Accent : Muted;
            using (SolidBrush sb = new SolidBrush(stateC))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Far;
                sf.LineAlignment = StringAlignment.Center;
                g.DrawString(Cooling.IsOn ? "ON" : "OFF", fToggle, sb, new RectangleF(r.X, rToggle.Y, rToggle.X - r.X - 10, rToggle.Height), sf);
            }
        }

        private void PaintBanner(Graphics g, Rectangle r)
        {
            rAdmin = r;
            using (GraphicsPath p = RoundRect(r, 10))
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(255, 246, 228)))
            using (Pen border = new Pen(Color.FromArgb(246, 206, 135)))
            {
                g.FillPath(bg, p);
                g.DrawPath(border, p);
            }
            using (SolidBrush tb = new SolidBrush(Color.FromArgb(120, 80, 20)))
            {
                using (StringFormat wf = new StringFormat())
                {
                    wf.Alignment = StringAlignment.Near;
                    wf.LineAlignment = StringAlignment.Center;
                    wf.Trimming = StringTrimming.Word;
                    g.DrawString("Limited mode. Click here to restart as administrator and unlock CPU, GPU and SSD temperatures.",
                        fSmall, tb, new RectangleF(r.X + 12, r.Y + 2, r.Width - 24, r.Height - 4), wf);
                }
            }
        }

        private string Fmt(double v, string fmt)
        {
            if (double.IsNaN(v)) return "--";
            return v.ToString(fmt, CultureInfo.CurrentCulture);
        }

        private void DrawRow(Graphics g, int index, string label, string value, string unit)
        {
            int y = rowsY + index * 40;
            int h = 40;
            using (SolidBrush muted = new SolidBrush(Muted))
            {
                g.DrawString(label, fRowLabel, muted, new RectangleF(16, y, 160, h), SfNear);
            }

            // unit at right
            float unitW = 0;
            using (SolidBrush muted = new SolidBrush(Muted))
            using (Font uf = new Font("Segoe UI", 8.5f, FontStyle.Bold))
            {
                if (!string.IsNullOrEmpty(unit))
                {
                    unitW = g.MeasureString(unit, uf).Width;
                    g.DrawString(unit, uf, muted, new RectangleF(W - 16 - unitW - 2, y, unitW + 4, h), SfFar);
                }
            }

            // value chip
            SizeF vsz = g.MeasureString(value, fRowValue);
            float chipW = vsz.Width + 20;
            RectangleF chip = new RectangleF(W - 16 - unitW - 12 - chipW, y + (h - 27) / 2f, chipW, 27);
            using (GraphicsPath cp = RoundRect(chip, 7))
            using (SolidBrush cb = new SolidBrush(ChipBg))
            {
                g.FillPath(cb, cp);
            }
            using (SolidBrush ink = new SolidBrush(Ink))
            {
                g.DrawString(value, fRowValue, ink, chip, new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
            }

            // separator
            if (index < 5)
            {
                using (Pen sep = new Pen(LineColor))
                {
                    g.DrawLine(sep, 16, y + h, W - 16, y + h);
                }
            }
        }

        private void PaintRows(Graphics g)
        {
            string speed = Fmt(data.CpuClockGHz, "0.00");
            if (!double.IsNaN(data.CpuMaxGHz)) speed += " / " + data.CpuMaxGHz.ToString("0.00", CultureInfo.CurrentCulture);
            DrawRow(g, 0, "CPU SPEED", speed, "GHZ");
            DrawRow(g, 1, "CPU USAGE", Fmt(data.CpuUsage, "0"), "%");
            DrawRow(g, 2, data.GpuLabel.ToUpperInvariant(), Fmt(data.GpuTemp, "0"), "°C");
            DrawRow(g, 3, "SSD", Fmt(data.SsdTemp, "0"), "°C");
            string bat = Fmt(data.BatteryPct, "0");
            DrawRow(g, 4, data.OnAc ? "BATTERY (AC)" : "BATTERY", bat, "%");
            DrawRow(g, 5, "MEMORY", Fmt(data.MemPct, "0"), "%");
        }

        private void PaintFooter(Graphics g)
        {
            int y = rowsY + 6 * 40;
            using (SolidBrush muted = new SolidBrush(Muted))
            {
                g.DrawString("Free and open source. No PRO, no subscription.", fSmall, muted, new RectangleF(16, y, W - 80, 36), SfNear);
            }
            SizeF s = g.MeasureString("Exit", fRowLabel);
            rExit = new Rectangle(W - 16 - (int)s.Width - 10, y + 7, (int)s.Width + 10, 22);
            using (SolidBrush accent = new SolidBrush(Accent))
            {
                g.DrawString("Exit", fRowLabel, accent, new RectangleF(rExit.X, rExit.Y, rExit.Width, rExit.Height), SfFar);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool hand = rToggle.Contains(e.Location) || rExit.Contains(e.Location) || (!admin && rAdmin.Contains(e.Location));
            Cursor = hand ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (!rToggle.Contains(e.Location) && !rExit.Contains(e.Location) && (admin || !rAdmin.Contains(e.Location)))
            {
                Native.ReleaseCapture();
                Native.SendMessage(Handle, 0xA1, (IntPtr)0x2, IntPtr.Zero);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            if (rToggle.Contains(e.Location))
            {
                bool ok = Cooling.Set(!Cooling.IsOn);
                if (!ok)
                {
                    MessageBox.Show(this, "Could not change the power plan. Try running as administrator.", "Clocknip");
                }
                Invalidate();
            }
            else if (rExit.Contains(e.Location))
            {
                Application.Exit();
            }
            else if (!admin && rAdmin.Contains(e.Location))
            {
                if (!Program.Elevate()) return;
                Application.Exit();
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) Hide();
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (Environment.TickCount - shownAtTick < 400) return;
            Hide();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
                return;
            }
            uiTimer.Stop();
            base.OnFormClosing(e);
        }

        public void ShowNearTray()
        {
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int x = wa.Right - Width - 8;
            int y = wa.Bottom - Height - 8;
            if (y < wa.Top + 4) y = wa.Top + 4;
            Location = new Point(x, y);
            shownAtTick = Environment.TickCount;
            Show();
            Activate();
            Invalidate();
        }
    }

    public class TrayContext : ApplicationContext
    {
        private NotifyIcon ni;
        private Flyout flyout;
        private Sampler sampler;
        private System.Windows.Forms.Timer trayTimer;
        private Icon trayIcon;
        private string lastTrayKey = "";
        private bool admin;
        private ContextMenuStrip menu;
        private ToolStripMenuItem miCool;

                public TrayContext(bool admin, bool showPopup)
        {
            this.admin = admin;
            sampler = new Sampler();
            sampler.Start();

            flyout = new Flyout(sampler, admin);

            menu = new ContextMenuStrip();
            ToolStripMenuItem miOpen = new ToolStripMenuItem("Open Clocknip");
            miOpen.Font = new Font(miOpen.Font, FontStyle.Bold);
            miOpen.Click += delegate { ToggleFlyout(); };
            miCool = new ToolStripMenuItem("Cooling Mode");
            miCool.Click += delegate
            {
                bool ok = Cooling.Set(!Cooling.IsOn);
                if (!ok) MessageBox.Show("Could not change the power plan. Try running as administrator.", "Clocknip");
                flyout.Invalidate();
            };
            ToolStripMenuItem miAdmin = null;
            if (!admin)
            {
                miAdmin = new ToolStripMenuItem("Restart as administrator");
                miAdmin.Click += delegate
                {
                    if (Program.Elevate()) ExitThread();
                };
            }
            ToolStripMenuItem miExit = new ToolStripMenuItem("Exit");
            miExit.Click += delegate { ExitThread(); };
            menu.Items.Add(miOpen);
            menu.Items.Add(miCool);
            if (miAdmin != null) menu.Items.Add(miAdmin);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miExit);
            menu.Opening += delegate
            {
                miCool.Text = "Cooling Mode: " + (Cooling.IsOn ? "ON" : "OFF");
            };

            ni = new NotifyIcon();
            ni.ContextMenuStrip = menu;
            ni.Text = "Clocknip";
            ni.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ToggleFlyout();
            };
            UpdateTrayIcon(true);
            ni.Visible = true;

            trayTimer = new System.Windows.Forms.Timer();
            trayTimer.Interval = 500;
            trayTimer.Tick += delegate { UpdateTrayIcon(false); };
                        trayTimer.Start();
            if (showPopup) flyout.ShowNearTray();
        }

        private void ToggleFlyout()
        {
            if (flyout.Visible) flyout.Hide();
            else flyout.ShowNearTray();
        }

        private void UpdateTrayIcon(bool force)
        {
            Reading r = sampler.Current;
            double t = r.CpuTemp;
            string num = double.IsNaN(t) ? "--" : Math.Round(t).ToString("0", CultureInfo.CurrentCulture);
            string tip = double.IsNaN(t)
                ? "Clocknip - CPU temp needs admin"
                : "Clocknip - CPU " + num + "°C";
            string key = num + "|" + (double.IsNaN(t) ? "n" : TempKey(t));
            if (!force && key == lastTrayKey) return;
            lastTrayKey = key;
            Color c = Flyout.TempColor(t);
            Icon old = trayIcon;
            trayIcon = BuildIcon(double.IsNaN(t) ? "CN" : num, c);
            ni.Icon = trayIcon;
            if (old != null) { try { old.Dispose(); } catch { } }
            ni.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
        }

        private static string TempKey(double t)
        {
            Color c = Flyout.TempColor(t);
            return c.R + "," + c.G + "," + c.B;
        }

        private static Icon BuildIcon(string text, Color c)
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);
                using (GraphicsPath p = new GraphicsPath())
                {
                    p.AddArc(2, 2, 28, 28, 0, 360);
                    using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
                }
                bool two = text.Length <= 2;
                using (Font f = new Font("Segoe UI", two ? 13f : 11f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (SolidBrush tb = new SolidBrush(Color.White))
                using (StringFormat sf = new StringFormat())
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString(text, f, tb, new RectangleF(0, text.Length > 2 ? 1 : 0, 32, 32), sf);
                }
                IntPtr h = bmp.GetHicon();
                try
                {
                    using (Icon tmp = Icon.FromHandle(h))
                    {
                        Icon copy = (Icon)tmp.Clone();
                        return copy;
                    }
                }
                finally
                {
                    Native.DestroyIcon(h);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try
                {
                    trayTimer.Stop();
                    ni.Visible = false;
                    ni.Dispose();
                    flyout.Dispose();
                    sampler.Dispose();
                    if (Cooling.IsOn) Cooling.Set(false);
                }
                catch { }
            }
            base.Dispose(disposing);
        }
    }

    public static class Program
    {
        public static bool IsAdmin()
        {
            try
            {
                WindowsIdentity id = WindowsIdentity.GetCurrent();
                WindowsPrincipal pr = new WindowsPrincipal(id);
                return pr.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        public static bool Elevate()
        {
            try
            {
                string[] raw = Environment.GetCommandLineArgs();
                StringBuilder sb = new StringBuilder("--noelevate");
                for (int i = 1; i < raw.Length; i++)
                {
                    if (string.Equals(raw[i], "--noelevate", StringComparison.OrdinalIgnoreCase)) continue;
                    sb.Append(" \"").Append(raw[i].Replace("\"", "")).Append("\"");
                }
                ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath, sb.ToString());
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                Process.Start(psi);
                return true;
            }
            catch { return false; }
        }

        private static bool HasArg(string[] args, string arg)
        {
            for (int i = 0; i < args.Length; i++)
                if (string.Equals(args[i], arg, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static Mutex instanceMutex;

        private static bool KillOtherInstances()
        {
            bool killed = false;
            try
            {
                Process cur = Process.GetCurrentProcess();
                foreach (Process p in Process.GetProcessesByName(cur.ProcessName))
                {
                    if (p.Id == cur.Id) continue;
                    try
                    {
                        p.Kill();
                        if (p.WaitForExit(1500)) killed = true;
                    }
                    catch { }
                    finally { try { p.Dispose(); } catch { } }
                }
            }
            catch { }
            return killed;
        }

        private static bool PawnIoInstalled()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                    "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\PawnIO"))
                {
                    if (k != null && k.GetValue("DisplayVersion") != null) return true;
                }
            }
            catch { }
            try
            {
                using (Microsoft.Win32.RegistryKey baseKey = Microsoft.Win32.RegistryKey.OpenBaseKey(
                    Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64))
                using (Microsoft.Win32.RegistryKey k = baseKey.OpenSubKey(
                    "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\PawnIO"))
                {
                    return k != null && k.GetValue("DisplayVersion") != null;
                }
            }
            catch { return false; }
        }

        private static void EnsurePawnIo(bool admin, bool automatic)
        {
            if (!admin || PawnIoInstalled()) return;
            string setup = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PawnIO_setup.exe");
            if (!File.Exists(setup)) return;
            if (!automatic)
            {
                DialogResult res = MessageBox.Show(
                    "Clocknip needs the PawnIO driver to read CPU and GPU temperatures.\n\nInstall PawnIO now?",
                    "Clocknip", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (res != DialogResult.Yes) return;
            }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(setup, "-install -silent");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                using (Process p = Process.Start(psi))
                {
                    p.WaitForExit(120000);
                }
            }
            catch { }
        }

        private static void RunSelfTest(string path)
        {
            Sampler s = new Sampler();
            s.Start();
            Thread.Sleep(3500);
            Reading r = s.Current;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("cpu=" + r.CpuTemp);
            sb.AppendLine("gpu=" + r.GpuTemp);
            sb.AppendLine("gpulabel=" + r.GpuLabel);
            sb.AppendLine("ssd=" + r.SsdTemp);
            sb.AppendLine("clock=" + r.CpuClockGHz);
            sb.AppendLine("cpuName=" + r.CpuName);
            sb.AppendLine("pawnio=" + PawnIoInstalled());
            File.WriteAllText(path, sb.ToString());
            try { s.Dispose(); sb.AppendLine("disposed=ok"); }
            catch (Exception ex) { sb.AppendLine("disposed=err " + ex.Message); }
            File.WriteAllText(path, sb.ToString());
            Environment.Exit(0);
        }

        [STAThread]
        public static void Main(string[] args)
        {
            bool noElevate = HasArg(args, "--noelevate");
            bool allowMulti = HasArg(args, "--allowmulti");

            bool admin = IsAdmin();
            if (!admin && !noElevate)
            {
                if (Elevate()) return;
                admin = false;
            }

            bool preserveCooling = false;
            if (!allowMulti)
            {
                bool hadMarker = Cooling.MarkerExists;
                bool killed = admin && KillOtherInstances();
                preserveCooling = killed && hadMarker;

                bool createdNew = false;
                for (int i = 0; i < 10 && !createdNew; i++)
                {
                    try
                    {
                        instanceMutex = new Mutex(true, "Global\\Clocknip_SingleInstance", out createdNew);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        break;
                    }
                    if (!createdNew) Thread.Sleep(200);
                }
                if (!createdNew) return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string selfTestPath = null;
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], "--selftest", StringComparison.OrdinalIgnoreCase))
                    selfTestPath = args[i + 1];
            }

            if (admin) EnsurePawnIo(admin, selfTestPath != null);

            if (selfTestPath != null)
            {
                RunSelfTest(selfTestPath);
                return;
            }

            if (preserveCooling) Cooling.Adopt();
            else Cooling.RestoreStale();
            Application.Run(new TrayContext(admin, HasArg(args, "--show")));
        }
    }
}
