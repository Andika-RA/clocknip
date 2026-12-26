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
        public string SsdName = "";
        public double SsdHealthPct = double.NaN;
        public string SsdHealthText = "";
        public double BatteryPct = double.NaN;
        public bool OnAc = true;
        public bool BatteryCharging = false;
        public double BatteryRemainingMWh = double.NaN;
        public double BatteryFullMWh = double.NaN;
        public double BatteryDesignMWh = double.NaN;
        public double BatteryWearPct = double.NaN;
        public double BatteryRateW = double.NaN;
        public int BatteryMinutes = -1;
        public double MemPct = double.NaN;
        public double MemUsedGB = double.NaN;
        public double MemTotalGB = double.NaN;
    }

    public struct TempSample
    {
        public long TimeMs;
        public float Temp;
        public bool CoolingOn;
    }

    public static class AppSettings
    {
        public static bool ShowGpuTray = true;
        public static bool HeatAlert = true;
        public static bool DarkMode = true;
        // 0 = Off, 55/75/80/85 = temp threshold (C), -1 = On Battery
        public static int AutoCoolMode = 0;
        public static int GraphMinutes = 1;

        private const string RunKey = "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Run";
        private const string RunName = "Clocknip";

        private static string SettingsPath
        {
            get
            {
                return Path.Combine(
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Clocknip"),
                    "settings.ini");
            }
        }

        public static void Load()
        {
            try
            {
                if (!File.Exists(SettingsPath)) return;
                string[] lines = File.ReadAllLines(SettingsPath);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();
                    if (string.Equals(k, "showGpuTray", StringComparison.OrdinalIgnoreCase))
                    {
                        bool b;
                        if (bool.TryParse(v, out b)) ShowGpuTray = b;
                    }
                    else if (string.Equals(k, "heatAlert", StringComparison.OrdinalIgnoreCase))
                    {
                        bool b;
                        if (bool.TryParse(v, out b)) HeatAlert = b;
                    }
                    else if (string.Equals(k, "darkMode", StringComparison.OrdinalIgnoreCase))
                    {
                        bool b;
                        if (bool.TryParse(v, out b)) DarkMode = b;
                    }
                    else if (string.Equals(k, "autoCoolMode", StringComparison.OrdinalIgnoreCase))
                    {
                        int n;
                        if (int.TryParse(v, out n) && (n == 0 || n == -1 || n == 55 || n == 75 || n == 80 || n == 85))
                            AutoCoolMode = n;
                    }
                    else if (string.Equals(k, "graphMinutes", StringComparison.OrdinalIgnoreCase))
                    {
                        int n;
                        if (int.TryParse(v, out n) && (n == 1 || n == 5 || n == 10 || n == 30 || n == 60))
                            GraphMinutes = n;
                    }
                }
            }
            catch { }
        }

        public static void Save()
        {
            try
            {
                string dir = Path.GetDirectoryName(SettingsPath);
                Directory.CreateDirectory(dir);
                File.WriteAllText(SettingsPath,
                    "showGpuTray=" + ShowGpuTray + "\r\n" +
                    "heatAlert=" + HeatAlert + "\r\n" +
                    "darkMode=" + DarkMode + "\r\n" +
                    "autoCoolMode=" + AutoCoolMode + "\r\n" +
                    "graphMinutes=" + GraphMinutes + "\r\n");
            }
            catch { }
        }

        public static bool GetStartWithWindows()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey, false))
                {
                    if (k == null) return false;
                    string val = k.GetValue(RunName) as string;
                    return !string.IsNullOrEmpty(val);
                }
            }
            catch { return false; }
        }

        public static bool SetStartWithWindows(bool enable)
        {
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k == null) return false;
                    if (enable)
                        k.SetValue(RunName, "\"" + Application.ExecutablePath + "\"");
                    else
                        k.DeleteValue(RunName, false);
                    return true;
                }
            }
            catch { return false; }
        }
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
        public static string ActivePlanName = "Balanced";
        public static string ActivePlanGuid = "";

        public class PowerPlanInfo
        {
            public string Guid;
            public string Name;
        }

        private const string PlanName = "Clocknip";
        private const string PlanDesc = "Cooling Mode: disables CPU boost and lowers minimum state to cut heat.";
        private const string BalancedGuid = "381b4222-f694-41f0-9685-ff5bb260df2e";
        private const string SubProcessor = "54533251-82be-4824-96c1-47b60b740d00";
        private const string MaxState = "bc5038f7-23e0-4960-96da-33abaf5935ec";
        private const string MinState = "893dee8e-2bef-41e0-89c6-b55d0929964c";
        private const string BoostMode = "be337238-0d82-4146-a960-4f3749d470c7";
        private const uint ACCESS_SCHEME = 16;

        [DllImport("powrprof.dll")]
        private static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

        [DllImport("powrprof.dll")]
        private static extern uint PowerSetActiveScheme(IntPtr userRootPowerKey, ref Guid schemeGuid);

        [DllImport("powrprof.dll")]
        private static extern uint PowerReadFriendlyName(
            IntPtr rootPowerKey, ref Guid schemeGuid, IntPtr subGroupOfPowerSettingsGuid,
            IntPtr powerSettingGuid, byte[] buffer, ref uint bufferSize);

        [DllImport("powrprof.dll")]
        private static extern uint PowerEnumerate(
            IntPtr rootPowerKey, IntPtr schemeGuid, IntPtr subGroupOfPowerSettingsGuid,
            uint accessFlags, uint index, byte[] buffer, ref uint bufferSize);

        [DllImport("kernel32.dll")]
        private static extern IntPtr LocalFree(IntPtr hMem);

        private static readonly object SwitchLock = new object();
        private static string cachedClocknipGuid;
        private static string cachedOrigGuid;

        private static string StateDir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Clocknip"); }
        }

        private static string MarkerPath
        {
            get { return Path.Combine(StateDir, "cooling.state"); }
        }

        private static string LegacyMarkerPath
        {
            get { return Path.Combine(StateDir, "cooling.on"); }
        }

        public static bool MarkerExists
        {
            get { return File.Exists(MarkerPath) || File.Exists(LegacyMarkerPath); }
        }

        private static bool SetActiveFast(string guidStr)
        {
            if (string.IsNullOrEmpty(guidStr)) return false;
            Guid g;
            if (!Guid.TryParse(guidStr, out g)) return false;
            return PowerSetActiveScheme(IntPtr.Zero, ref g) == 0;
        }

        private static string ReadFriendlyName(Guid g)
        {
            try
            {
                uint size = 0;
                PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, null, ref size);
                if (size == 0 || size > 4096) return null;
                byte[] buf = new byte[size];
                if (PowerReadFriendlyName(IntPtr.Zero, ref g, IntPtr.Zero, IntPtr.Zero, buf, ref size) != 0)
                    return null;
                return Encoding.Unicode.GetString(buf, 0, (int)size).TrimEnd('\0').Trim();
            }
            catch { return null; }
        }

        private static bool GetActiveScheme(out string guid, out string name)
        {
            guid = null;
            name = null;
            IntPtr ptr = IntPtr.Zero;
            try
            {
                if (PowerGetActiveScheme(IntPtr.Zero, out ptr) == 0 && ptr != IntPtr.Zero)
                {
                    Guid g = (Guid)Marshal.PtrToStructure(ptr, typeof(Guid));
                    guid = g.ToString();
                    name = ReadFriendlyName(g);
                    if (!string.IsNullOrEmpty(guid)) return true;
                }
            }
            catch { }
            finally
            {
                if (ptr != IntPtr.Zero) LocalFree(ptr);
            }
            return false;
        }

        public static void RefreshActivePlan()
        {
            string guid, name;
            if (GetActiveScheme(out guid, out name))
            {
                if (!string.IsNullOrEmpty(guid)) ActivePlanGuid = guid;
                if (!string.IsNullOrEmpty(name)) ActivePlanName = name;
                IsOn = string.Equals(name, PlanName, StringComparison.OrdinalIgnoreCase);
                if (IsOn && !string.IsNullOrEmpty(guid)) cachedClocknipGuid = guid;
            }
        }

        public static List<PowerPlanInfo> ListPlans()
        {
            List<PowerPlanInfo> list = new List<PowerPlanInfo>();
            try
            {
                byte[] buf = new byte[16];
                for (uint i = 0; i < 64; i++)
                {
                    uint sz = 16;
                    uint st = PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ACCESS_SCHEME, i, buf, ref sz);
                    if (st != 0) break;
                    Guid g = new Guid(buf);
                    string n = ReadFriendlyName(g);
                    if (string.IsNullOrEmpty(n)) continue;
                    PowerPlanInfo pi = new PowerPlanInfo();
                    pi.Guid = g.ToString();
                    pi.Name = n;
                    list.Add(pi);
                }
            }
            catch { }
            if (list.Count > 0) return list;

            string output;
            if (!ExecOut("powercfg", "/list", out output)) return list;
            string[] lines = output.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string g = ExtractGuid(lines[i]);
                string n = ExtractPlanName(lines[i]);
                if (string.IsNullOrEmpty(g) || string.IsNullOrEmpty(n)) continue;
                PowerPlanInfo pi = new PowerPlanInfo();
                pi.Guid = g;
                pi.Name = n;
                list.Add(pi);
            }
            return list;
        }

        public static bool SwitchToPlan(string guid, string name)
        {
            if (string.IsNullOrEmpty(guid)) return false;
            if (string.Equals(name, PlanName, StringComparison.OrdinalIgnoreCase))
                return Set(true);
            lock (SwitchLock)
            {
                bool ok = SetActiveFast(guid);
                if (ok)
                {
                    cachedOrigGuid = null;
                    try { if (File.Exists(MarkerPath)) File.Delete(MarkerPath); } catch { }
                    try { if (File.Exists(LegacyMarkerPath)) File.Delete(LegacyMarkerPath); } catch { }
                    ActivePlanGuid = guid;
                    if (!string.IsNullOrEmpty(name)) ActivePlanName = name;
                    IsOn = false;
                }
                return ok;
            }
        }

        public static void RestoreStale()
        {
            try
            {
                if (File.Exists(LegacyMarkerPath))
                {
                    try { File.Delete(LegacyMarkerPath); } catch { }
                }
                if (File.Exists(MarkerPath))
                {
                    RestoreOriginalPlan();
                    File.Delete(MarkerPath);
                }
            }
            catch { }
            RefreshActivePlan();
        }

        public static void Adopt()
        {
            RefreshActivePlan();
        }

        public static bool Set(bool on)
        {
            lock (SwitchLock)
            {
                if (on)
                {
                    string curGuid, curName;
                    if (!GetActiveScheme(out curGuid, out curName))
                        return false;

                    if (!string.Equals(curName, PlanName, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(curGuid))
                    {
                        SaveOriginalPlan(curGuid);
                    }

                    string clocknipGuid = cachedClocknipGuid;
                    if (string.IsNullOrEmpty(clocknipGuid) || !PlanExists(clocknipGuid))
                    {
                        clocknipGuid = FindPlanByName(PlanName);
                        if (string.IsNullOrEmpty(clocknipGuid))
                        {
                            string source = (!string.IsNullOrEmpty(curGuid) && !string.Equals(curName, PlanName, StringComparison.OrdinalIgnoreCase))
                                ? curGuid : BalancedGuid;
                            clocknipGuid = CreateClocknipPlan(source);
                            if (!string.IsNullOrEmpty(clocknipGuid))
                                ConfigureClocknipPlan(clocknipGuid);
                        }
                        cachedClocknipGuid = clocknipGuid;
                    }
                    if (string.IsNullOrEmpty(clocknipGuid))
                        return false;

                    bool ok = SetActiveFast(clocknipGuid);
                    if (ok)
                    {
                        IsOn = true;
                        ActivePlanGuid = clocknipGuid;
                        ActivePlanName = PlanName;
                    }
                    return ok;
                }
                else
                {
                    bool ok = RestoreOriginalPlan();
                    cachedOrigGuid = null;
                    try { if (File.Exists(MarkerPath)) File.Delete(MarkerPath); } catch { }
                    try { if (File.Exists(LegacyMarkerPath)) File.Delete(LegacyMarkerPath); } catch { }
                    RefreshActivePlan();
                    if (ok) IsOn = false;
                    return ok;
                }
            }
        }

        private static bool PlanExists(string guidStr)
        {
            Guid g;
            if (!Guid.TryParse(guidStr, out g)) return false;
            return !string.IsNullOrEmpty(ReadFriendlyName(g));
        }

        private static void SaveOriginalPlan(string guid)
        {
            cachedOrigGuid = guid.Trim();
            try
            {
                if (File.Exists(MarkerPath)) return;
                Directory.CreateDirectory(StateDir);
                File.WriteAllText(MarkerPath, cachedOrigGuid);
            }
            catch { }
        }

        private static bool RestoreOriginalPlan()
        {
            string target = cachedOrigGuid;
            if (string.IsNullOrEmpty(target))
            {
                try
                {
                    if (File.Exists(MarkerPath))
                        target = ExtractGuid(File.ReadAllText(MarkerPath).Trim());
                }
                catch { }
            }

            string clocknipGuid = cachedClocknipGuid ?? FindPlanByName(PlanName);
            if (string.IsNullOrEmpty(target) ||
                (!string.IsNullOrEmpty(clocknipGuid) && string.Equals(target, clocknipGuid, StringComparison.OrdinalIgnoreCase)) ||
                !PlanExists(target))
            {
                target = FindFallbackPlan(clocknipGuid);
            }
            if (string.IsNullOrEmpty(target)) return false;
            return SetActiveFast(target);
        }

        private static string CreateClocknipPlan(string sourceGuid)
        {
            string output;
            if (!ExecOut("powercfg", "/duplicatescheme " + sourceGuid, out output))
            {
                if (!string.Equals(sourceGuid, BalancedGuid, StringComparison.OrdinalIgnoreCase))
                {
                    if (!ExecOut("powercfg", "/duplicatescheme " + BalancedGuid, out output))
                        return null;
                }
                else return null;
            }
            string newGuid = ExtractGuid(output);
            if (string.IsNullOrEmpty(newGuid)) return null;
            Exec("powercfg", "/changename " + newGuid + " \"" + PlanName + "\" \"" + PlanDesc + "\"");
            return newGuid;
        }

        private static void ConfigureClocknipPlan(string planGuid)
        {
            SetPlanValue(planGuid, BoostMode, 0, 0);
            SetPlanValue(planGuid, MaxState, 99, 99);
            SetPlanValue(planGuid, MinState, 5, 5);
        }

        private static bool SetPlanValue(string planGuid, string settingGuid, int ac, int dc)
        {
            bool a = Exec("powercfg", "/setacvalueindex " + planGuid + " " + SubProcessor + " " + settingGuid + " " + ac);
            bool d = Exec("powercfg", "/setdcvalueindex " + planGuid + " " + SubProcessor + " " + settingGuid + " " + dc);
            return a && d;
        }

        private static string FindPlanByName(string wanted)
        {
            List<PowerPlanInfo> plans = ListPlans();
            for (int i = 0; i < plans.Count; i++)
            {
                if (string.Equals(plans[i].Name, wanted, StringComparison.OrdinalIgnoreCase))
                    return plans[i].Guid;
            }
            return null;
        }

        private static string FindFallbackPlan(string excludeGuid)
        {
            List<PowerPlanInfo> plans = ListPlans();
            string firstOther = null;
            for (int i = 0; i < plans.Count; i++)
            {
                string g = plans[i].Guid;
                if (string.IsNullOrEmpty(g)) continue;
                if (!string.IsNullOrEmpty(excludeGuid) && string.Equals(g, excludeGuid, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (string.Equals(g, BalancedGuid, StringComparison.OrdinalIgnoreCase))
                    return g;
                if (firstOther == null) firstOther = g;
            }
            return firstOther ?? BalancedGuid;
        }

        private static string ExtractGuid(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(
                text, "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}");
            return m.Success ? m.Value : null;
        }

        private static string ExtractPlanName(string line)
        {
            if (string.IsNullOrEmpty(line)) return null;
            int open = line.LastIndexOf('(');
            int close = line.LastIndexOf(')');
            if (open >= 0 && close > open)
                return line.Substring(open + 1, close - open - 1).Trim();
            return null;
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

        private static bool ExecOut(string file, string args, out string output)
        {
            output = "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(file, args);
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                using (Process p = Process.Start(psi))
                {
                    output = p.StandardOutput.ReadToEnd();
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
        public volatile bool FastMode;
        public Reading Current = new Reading();
        private readonly object historyLock = new object();
        private readonly List<TempSample> historySamples = new List<TempSample>(256);
        private readonly Stopwatch historyWatch = Stopwatch.StartNew();
        private const long MaxHistoryMs = 65L * 60L * 1000L;

        public long NowMs
        {
            get { return historyWatch.ElapsedMilliseconds; }
        }

        public TempSample[] GetHistorySnapshot(int windowMinutes)
        {
            long cutoff = historyWatch.ElapsedMilliseconds - (long)windowMinutes * 60L * 1000L;
            lock (historyLock)
            {
                int start = 0;
                while (start < historySamples.Count && historySamples[start].TimeMs < cutoff)
                    start++;
                // Include one sample just before cutoff so line connects smoothly to left edge.
                if (start > 0) start--;
                int count = historySamples.Count - start;
                if (count <= 0) return new TempSample[0];
                TempSample[] arr = new TempSample[count];
                historySamples.CopyTo(start, arr, 0, count);
                return arr;
            }
        }
        private ulong prevIdle, prevKernel, prevUser;
        private bool hasPrev;
        private int tick;
        private int lastSlowPollTick;
        private int lastGpuLhmPollTick;
        private int cpuRetryCount;
        private int lastCpuRetryTick;
        private bool cpuSeenOk;
        private bool slowInitialized;
        private bool d3dGpuActive;
        private double cachedMaxGHz = double.NaN;
        private double baseGHz = 1.6;
        private PerformanceCounter freqCounter;
        private bool freqOk;
        private PerformanceCounter perfCounter;
        private bool perfOk;
        private string cachedCpuName = "";
        private double cachedSsdTemp = double.NaN;
        private string cachedSsdName = "";
        private double cachedSsdHealthPct = double.NaN;
        private string cachedSsdHealthText = "";
        private double cachedBatRem = double.NaN;
        private double cachedBatFull = double.NaN;
        private double cachedBatDesign = double.NaN;
        private double cachedBatWear = double.NaN;
        private double cachedBatRate = double.NaN;
        private bool cachedDiskFallbackDone;
        private string cachedDiskFallbackName = "";
        private string cachedDiskFallbackHealth = "";
        public int Version;

        public void Start()
        {
            lastCpuRetryTick = Environment.TickCount;
            OpenComputer();
            InitCpuInfo();
            InitClock();
            thread = new Thread(Loop);
            thread.IsBackground = true;
            thread.Start();
        }

        private void OpenComputer()
        {
            try
            {
                if (computer != null)
                {
                    try { computer.Close(); } catch { }
                }
                computer = new Computer();
                computer.IsCpuEnabled = true;
                computer.IsGpuEnabled = true;
                computer.IsStorageEnabled = true;
                computer.IsBatteryEnabled = true;
                computer.Open();
                lhmOk = true;
                slowInitialized = false;
            }
            catch { lhmOk = false; }
        }

        private void InitCpuInfo()
        {
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("root\\CIMV2",
                    "SELECT Name, MaxClockSpeed FROM Win32_Processor"))
                using (ManagementObjectCollection col = s.Get())
                {
                    foreach (ManagementObject mo in col)
                    {
                        using (mo)
                        {
                            object n = mo["Name"];
                            if (n != null) cachedCpuName = n.ToString().Trim();
                            object mx = mo["MaxClockSpeed"];
                            if (mx != null) cachedMaxGHz = Convert.ToDouble(mx) / 1000.0;
                            break;
                        }
                    }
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
                // Adaptive polling: 1s while the panel is open, 2s in background tray.
                int steps = FastMode ? 10 : 20;
                for (int i = 0; i < steps && !stopping; i++) Thread.Sleep(100);
            }
        }

        private void QueryDiskFallback()
        {
            if (cachedDiskFallbackDone) return;
            cachedDiskFallbackDone = true;
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("root\\Microsoft\\Windows\\Storage",
                    "SELECT FriendlyName, HealthStatus FROM MSFT_PhysicalDisk"))
                using (ManagementObjectCollection col = s.Get())
                {
                    foreach (ManagementObject mo in col)
                    {
                        using (mo)
                        {
                            object fn = mo["FriendlyName"];
                            if (fn != null) cachedDiskFallbackName = fn.ToString().Trim();
                            object hs = mo["HealthStatus"];
                            if (hs != null)
                            {
                                int code = Convert.ToInt32(hs);
                                if (code == 0) cachedDiskFallbackHealth = "Healthy";
                                else if (code == 1) cachedDiskFallbackHealth = "Warning";
                                else if (code == 2) cachedDiskFallbackHealth = "Unhealthy";
                            }
                            break;
                        }
                    }
                }
            }
            catch { }
        }

        private static string HealthLabel(double pct)
        {
            if (pct >= 80) return "Good";
            if (pct >= 50) return "Fair";
            return "Poor";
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

            int nowTick = Environment.TickCount;
            int slowInterval = FastMode ? 3000 : 10000;
            bool pollSlow = !slowInitialized || unchecked(nowTick - lastSlowPollTick) >= slowInterval;
            bool pollGpuLhm = !d3dGpuActive || !slowInitialized || unchecked(nowTick - lastGpuLhmPollTick) >= (FastMode ? 4000 : 8000);
            if (pollSlow) { slowInitialized = true; lastSlowPollTick = nowTick; }
            if (pollGpuLhm) lastGpuLhmPollTick = nowTick;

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
            double ssdTempNow = double.NaN;
            string ssdNameNow = "";
            double ssdHealthNow = double.NaN;
            bool sawStorage = false;
            bool sawBattery = false;

            if (lhmOk)
            {
                foreach (IHardware hw in computer.Hardware)
                {
                    bool isSlowHw = hw.HardwareType == HardwareType.Storage || hw.HardwareType == HardwareType.Battery;
                    bool isGpuHw = hw.HardwareType == HardwareType.GpuIntel || hw.HardwareType == HardwareType.GpuNvidia || hw.HardwareType == HardwareType.GpuAmd;
                    if (isSlowHw && !pollSlow) continue;
                    if (isGpuHw && !pollGpuLhm)
                    {
                        if (hw.HardwareType == HardwareType.GpuIntel) hasIntelGpu = true;
                        else
                        {
                            hasDiscreteGpu = true;
                            if (gpuDiscreteLabel == null)
                                gpuDiscreteLabel = hw.HardwareType == HardwareType.GpuNvidia ? "GPU (NVIDIA)" : "GPU (AMD)";
                        }
                        continue;
                    }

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
                            if (n.IndexOf("Distance", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                            double v = s.Value.Value;
                            MaxTemp(ref any, v);
                            if (n == "CPU Package") MaxTemp(ref pkg, v);
                            else if (n == "Core Average") MaxTemp(ref avg, v);
                            else if (n == "Core Max") MaxTemp(ref cmax, v);
                            else if (n.IndexOf("Tctl/Tdie", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Tdie", StringComparison.OrdinalIgnoreCase) >= 0) MaxTemp(ref tdie, v);
                            else if (n.StartsWith("CPU Core #")) MaxTemp(ref cores, v);
                        }
                        if (!double.IsNaN(pkg)) r.CpuTemp = pkg;
                        else if (!double.IsNaN(cmax)) r.CpuTemp = cmax;
                        else if (!double.IsNaN(tdie)) r.CpuTemp = tdie;
                        else if (!double.IsNaN(cores)) r.CpuTemp = cores;
                        else if (!double.IsNaN(any)) r.CpuTemp = any;
                        else r.CpuTemp = avg;
                    }
                    else if (isGpuHw)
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
                            hasDiscreteGpu = true;
                            if (gpuDiscreteLabel == null)
                                gpuDiscreteLabel = hw.HardwareType == HardwareType.GpuNvidia ? "GPU (NVIDIA)" : "GPU (AMD)";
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
                        sawStorage = true;
                        double main = double.NaN, other = double.NaN;
                        double health = double.NaN, spare = double.NaN;
                        foreach (ISensor s in hw.Sensors)
                        {
                            if (!s.Value.HasValue) continue;
                            string n = s.Name ?? "";
                            if (s.SensorType == SensorType.Temperature)
                            {
                                if (n.IndexOf("Warning", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    n.IndexOf("Critical", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    n.IndexOf("Threshold", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                                double v = s.Value.Value;
                                if (n == "Composite Temperature" || n == "Temperature") MaxTemp(ref main, v);
                                else MaxTemp(ref other, v);
                            }
                            else if (s.SensorType == SensorType.Level)
                            {
                                double lv = s.Value.Value;
                                if (lv < 0 || lv > 100) continue;
                                if (n.IndexOf("Remaining Life", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    n.IndexOf("Life Remaining", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    n.IndexOf("SSD Life", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    string.Equals(n, "Life", StringComparison.OrdinalIgnoreCase))
                                {
                                    health = lv;
                                }
                                else if (n.IndexOf("Percentage Used", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                         n.IndexOf("Media Wear", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                         n.IndexOf("Wear", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    if (double.IsNaN(health)) health = Math.Max(0, 100.0 - lv);
                                }
                                else if (n.IndexOf("Available Spare", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    spare = lv;
                                }
                            }
                        }
                        double chosen = !double.IsNaN(main) ? main : other;
                        if (!double.IsNaN(chosen) && (double.IsNaN(ssdTempNow) || chosen > ssdTempNow))
                        {
                            ssdTempNow = chosen;
                            ssdNameNow = hw.Name ?? "";
                            if (!double.IsNaN(health)) ssdHealthNow = health;
                            else if (!double.IsNaN(spare)) ssdHealthNow = spare;
                        }
                        else if (string.IsNullOrEmpty(ssdNameNow) && !string.IsNullOrEmpty(hw.Name))
                        {
                            ssdNameNow = hw.Name;
                            if (double.IsNaN(ssdHealthNow))
                                ssdHealthNow = !double.IsNaN(health) ? health : spare;
                        }
                    }
                    else if (hw.HardwareType == HardwareType.Battery)
                    {
                        sawBattery = true;
                        double rem = double.NaN, full = double.NaN, design = double.NaN, wear = double.NaN, rate = double.NaN;
                        foreach (ISensor s in hw.Sensors)
                        {
                            if (!s.Value.HasValue) continue;
                            string n = s.Name ?? "";
                            double v = s.Value.Value;
                            if (s.SensorType == SensorType.Energy)
                            {
                                if (n.IndexOf("Remaining", StringComparison.OrdinalIgnoreCase) >= 0) rem = v;
                                else if (n.IndexOf("Fully-Charged", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Full", StringComparison.OrdinalIgnoreCase) >= 0) full = v;
                                else if (n.IndexOf("Designed", StringComparison.OrdinalIgnoreCase) >= 0) design = v;
                            }
                            else if (s.SensorType == SensorType.Level && n.IndexOf("Degradation", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                if (v >= 0 && v <= 100) wear = v;
                            }
                            else if (s.SensorType == SensorType.Power)
                            {
                                if (n.IndexOf("Charge Rate", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Discharge Rate", StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    if (v > 0 && (double.IsNaN(rate) || v > rate)) rate = v;
                                }
                            }
                        }
                        if (!double.IsNaN(rem)) cachedBatRem = rem;
                        if (!double.IsNaN(full)) cachedBatFull = full;
                        if (!double.IsNaN(design)) cachedBatDesign = design;
                        if (!double.IsNaN(wear)) cachedBatWear = wear;
                        else if (!double.IsNaN(cachedBatDesign) && cachedBatDesign > 0 && !double.IsNaN(cachedBatFull))
                            cachedBatWear = Math.Max(0, Math.Min(100, (1.0 - cachedBatFull / cachedBatDesign) * 100.0));
                        cachedBatRate = rate;
                    }
                }
            }

            if (pollSlow)
            {
                if (sawStorage)
                {
                    cachedSsdTemp = ssdTempNow;
                    if (!string.IsNullOrEmpty(ssdNameNow)) cachedSsdName = ssdNameNow;
                    cachedSsdHealthPct = ssdHealthNow;
                    if (!double.IsNaN(ssdHealthNow)) cachedSsdHealthText = HealthLabel(ssdHealthNow);
                }
                if (string.IsNullOrEmpty(cachedSsdHealthText) || string.IsNullOrEmpty(cachedSsdName))
                {
                    QueryDiskFallback();
                    if (string.IsNullOrEmpty(cachedSsdName)) cachedSsdName = cachedDiskFallbackName;
                    if (string.IsNullOrEmpty(cachedSsdHealthText)) cachedSsdHealthText = cachedDiskFallbackHealth;
                }
                if (!sawBattery && !double.IsNaN(cachedBatDesign) && cachedBatDesign > 0 && !double.IsNaN(cachedBatFull))
                {
                    cachedBatWear = Math.Max(0, Math.Min(100, (1.0 - cachedBatFull / cachedBatDesign) * 100.0));
                }
            }

            r.SsdTemp = cachedSsdTemp;
            r.SsdName = cachedSsdName;
            r.SsdHealthPct = cachedSsdHealthPct;
            r.SsdHealthText = cachedSsdHealthText;

            // Prefer a discrete NVIDIA/AMD GPU when LHM reports a temperature, otherwise D3DKMT / IntelGt.
            if (!double.IsNaN(gpuDiscreteTemp))
            {
                d3dGpuActive = false;
                r.GpuTemp = gpuDiscreteTemp;
                r.GpuLabel = gpuDiscreteLabel;
            }
            else if (!double.IsNaN(gpuIntelTemp))
            {
                d3dGpuActive = false;
                r.GpuTemp = gpuIntelTemp;
                r.GpuLabel = "GPU (Intel)";
            }
            else if (hasDiscreteGpu)
            {
                r.GpuLabel = gpuDiscreteLabel ?? "GPU";
                double d3dTemp;
                string d3dLabel;
                if (D3dGpu.TryGetTemperature(out d3dTemp, out d3dLabel))
                {
                    d3dGpuActive = true;
                    r.GpuTemp = d3dTemp;
                    if (!string.IsNullOrEmpty(d3dLabel)) r.GpuLabel = d3dLabel;
                }
                else d3dGpuActive = false;
            }
            else if (hasIntelGpu)
            {
                r.GpuLabel = "GPU (Intel)";
                double d3dTemp;
                string d3dLabel;
                double intelTemp;
                if (D3dGpu.TryGetTemperature(out d3dTemp, out d3dLabel))
                {
                    d3dGpuActive = true;
                    r.GpuTemp = d3dTemp;
                    if (!string.IsNullOrEmpty(d3dLabel)) r.GpuLabel = d3dLabel;
                }
                else
                {
                    d3dGpuActive = false;
                    if (IntelGt.TryGetTemperature(out intelTemp))
                        r.GpuTemp = intelTemp;
                }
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
                        using (ManagementObjectSearcher s = new ManagementObjectSearcher("root\\CIMV2",
                            "SELECT CurrentClockSpeed FROM Win32_Processor"))
                        using (ManagementObjectCollection col = s.Get())
                        {
                            foreach (ManagementObject mo in col)
                            {
                                using (mo)
                                {
                                    object cur = mo["CurrentClockSpeed"];
                                    if (cur != null) clock = Convert.ToDouble(cur) / 1000.0;
                                    break;
                                }
                            }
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
                r.BatteryCharging = (sps.BatteryFlag & 8) != 0;
                if (sps.BatteryLifePercent != 255) r.BatteryPct = sps.BatteryLifePercent;
                r.BatteryRemainingMWh = cachedBatRem;
                r.BatteryFullMWh = cachedBatFull;
                r.BatteryDesignMWh = cachedBatDesign;
                r.BatteryWearPct = cachedBatWear;
                r.BatteryRateW = cachedBatRate;

                int mins = -1;
                if (r.BatteryCharging && !double.IsNaN(cachedBatRate) && cachedBatRate > 0.5 &&
                    !double.IsNaN(cachedBatFull) && !double.IsNaN(cachedBatRem) && cachedBatFull > cachedBatRem)
                {
                    mins = (int)Math.Round((cachedBatFull - cachedBatRem) / (cachedBatRate * 1000.0) * 60.0);
                }
                else if (!r.OnAc && !double.IsNaN(cachedBatRate) && cachedBatRate > 0.5 && !double.IsNaN(cachedBatRem) && cachedBatRem > 0)
                {
                    mins = (int)Math.Round(cachedBatRem / (cachedBatRate * 1000.0) * 60.0);
                }
                else if (!r.OnAc && sps.BatteryLifeTime != 0xFFFFFFFFu && sps.BatteryLifeTime > 0)
                {
                    mins = (int)(sps.BatteryLifeTime / 60u);
                }
                if (mins >= 0 && mins <= 2400) r.BatteryMinutes = mins;
            }

            Native.MEMORYSTATUSEX ms = new Native.MEMORYSTATUSEX();
            ms.dwLength = (uint)Marshal.SizeOf(typeof(Native.MEMORYSTATUSEX));
            if (Native.GlobalMemoryStatusEx(ref ms))
            {
                r.MemPct = ms.dwMemoryLoad;
                double totalGB = ms.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
                double availGB = ms.ullAvailPhys / (1024.0 * 1024.0 * 1024.0);
                r.MemTotalGB = totalGB;
                r.MemUsedGB = Math.Max(0, totalGB - availGB);
            }

            tick++;
            Current = r;
            if (!double.IsNaN(r.CpuTemp))
            {
                cpuSeenOk = true;
                long tms = historyWatch.ElapsedMilliseconds;
                TempSample ts = new TempSample();
                ts.TimeMs = tms;
                ts.Temp = (float)r.CpuTemp;
                ts.CoolingOn = Cooling.IsOn;
                lock (historyLock)
                {
                    historySamples.Add(ts);
                    long prune = tms - MaxHistoryMs;
                    int drop = 0;
                    while (drop < historySamples.Count && historySamples[drop].TimeMs < prune)
                        drop++;
                    if (drop > 0) historySamples.RemoveRange(0, drop);
                }
            }
            else if (!cpuSeenOk && cpuRetryCount < 3 && Program.IsAdmin() && !stopping)
            {
                // On AMD Ryzen, another monitor (e.g. Camomile) can hold Global\Access_PCI
                // during startup, causing LHM to miss Core (Tctl/Tdie). Retry reopening LHM.
                int nowR = Environment.TickCount;
                if (unchecked(nowR - lastCpuRetryTick) >= 15000)
                {
                    lastCpuRetryTick = nowR;
                    cpuRetryCount++;
                    OpenComputer();
                }
            }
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
            try { if (freqCounter != null) freqCounter.Dispose(); } catch { }
            try { if (perfCounter != null) perfCounter.Dispose(); } catch { }
            try { D3dGpu.Cleanup(); } catch { }
            try
            {
                if (computer != null) computer.Close();
            }
            catch { }
        }
    }

    public class Flyout : Form
    {
        private const int W = 384;
        public const string AppVersion = "1.2";
        private Sampler sampler;
        private bool admin;
        private List<double> history = new List<double>();
        private int lastVersion;
        private System.Windows.Forms.Timer uiTimer;
        private Reading data = new Reading();
        private ContextMenuStrip settingsMenu;
        private ContextMenuStrip rangeMenu;
        private bool menuOpen;

        private Rectangle rToggle, rAdmin, rExit, rGear, rTheme, rRange, rAbout;
        private bool hoverToggle, hoverExit, hoverAdmin, hoverGear, hoverTheme, hoverRange, hoverAbout;
        private int hoverRow = -1;
        private int rowsY;
        private int clientH;
        private int shownAtTick;

        private Font fTitle, fSmall, fMeta, fRowLabel, fRowValue, fBig, fUnit, fCardLabel, fCardName, fPill, fToggle, fTip;
        private Image logoImg;

        // Dynamic Dark / Light palette
        private static bool IsDark { get { return AppSettings.DarkMode; } }
        private static Color Bg { get { return IsDark ? Color.FromArgb(19, 21, 25) : Color.FromArgb(247, 248, 250); } }
        private static Color CardBg { get { return IsDark ? Color.FromArgb(26, 29, 35) : Color.White; } }
        private static Color WellBg { get { return IsDark ? Color.FromArgb(15, 17, 21) : Color.FromArgb(242, 244, 247); } }
        private static Color Border { get { return IsDark ? Color.FromArgb(43, 48, 58) : Color.FromArgb(224, 228, 235); } }
        private static Color Divider { get { return IsDark ? Color.FromArgb(35, 39, 48) : Color.FromArgb(232, 235, 240); } }
        private static Color Ink { get { return IsDark ? Color.FromArgb(240, 243, 248) : Color.FromArgb(28, 30, 34); } }
        private static Color Muted { get { return IsDark ? Color.FromArgb(138, 147, 162) : Color.FromArgb(98, 106, 120); } }
        private static Color Faint { get { return IsDark ? Color.FromArgb(92, 100, 114) : Color.FromArgb(142, 150, 164); } }
        private static Color HoverRowBg { get { return IsDark ? Color.FromArgb(29, 33, 41) : Color.FromArgb(238, 241, 246); } }
        private static readonly Color BrandOrange = Color.FromArgb(245, 130, 56);
        private static readonly Color CoolBlue = Color.FromArgb(66, 168, 255);
        private static readonly Color WarmAmber = Color.FromArgb(247, 152, 62);
        private static readonly Color HotRed = Color.FromArgb(238, 82, 74);
        private static readonly Color GpuMint = Color.FromArgb(118, 218, 108);
        private static readonly Color FreeGreen = Color.FromArgb(64, 200, 120);

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public void ApplyDwmChrome()
        {
            try
            {
                if (!IsHandleCreated) return;
                int dark = IsDark ? 1 : 0;
                DwmSetWindowAttribute(Handle, 20, ref dark, 4);      // DWMWA_USE_IMMERSIVE_DARK_MODE
                int corner = 2;
                DwmSetWindowAttribute(Handle, 33, ref corner, 4);    // DWMWA_WINDOW_CORNER_PREFERENCE = DWMWCP_ROUND
                int borderCol = IsDark
                    ? ((70 << 16) | (58 << 8) | 52)                  // #343A46
                    : ((226 << 16) | (217 << 8) | 212);              // #D4D9E2
                DwmSetWindowAttribute(Handle, 34, ref borderCol, 4); // DWMWA_BORDER_COLOR
            }
            catch { }
        }

        public void ApplyTheme()
        {
            this.BackColor = Bg;
            ApplyDwmChrome();
            if (rangeMenu != null)
            {
                rangeMenu.Renderer = IsDark && settingsMenu != null ? settingsMenu.Renderer : new ToolStripProfessionalRenderer();
                rangeMenu.BackColor = IsDark ? Color.FromArgb(24, 27, 33) : Color.White;
                rangeMenu.ForeColor = Ink;
                for (int i = 0; i < rangeMenu.Items.Count; i++)
                    rangeMenu.Items[i].ForeColor = Ink;
            }
            Invalidate();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyDwmChrome();
        }

        private static readonly StringFormat SfNear = new StringFormat(StringFormatFlags.NoWrap);
        private static readonly StringFormat SfFar = new StringFormat(StringFormatFlags.NoWrap);
        private static readonly StringFormat SfCenter = new StringFormat(StringFormatFlags.NoWrap);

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
            this.BackColor = Bg;
            this.DoubleBuffered = true;
            this.KeyPreview = true;
            this.SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            this.Font = new Font("Segoe UI", 9f);

            rowsY = admin ? 416 : 460;
            clientH = rowsY + 6 * 40 + 44;
            this.ClientSize = new Size(W, clientH);

            fTitle = new Font("Segoe UI", 11.5f, FontStyle.Bold);
            fSmall = new Font("Segoe UI", 8f);
            fMeta = new Font("Segoe UI", 7.5f, FontStyle.Bold);
            fRowLabel = new Font("Segoe UI", 8.2f, FontStyle.Bold);
            fRowValue = MakeMonoFont(9.6f, FontStyle.Bold);
            fBig = new Font("Segoe UI", 40f, FontStyle.Bold);
            fUnit = new Font("Segoe UI", 12.5f, FontStyle.Bold);
            fCardLabel = new Font("Segoe UI", 8.2f, FontStyle.Bold);
            fCardName = new Font("Segoe UI", 8.6f);
            fPill = new Font("Segoe UI", 7.2f, FontStyle.Bold);
            fToggle = new Font("Segoe UI", 7.8f, FontStyle.Bold);
            fTip = new Font("Segoe UI", 8.5f);
            try
            {
                using (Stream ls = typeof(Flyout).Assembly.GetManifestResourceStream("clocknip-logo.png"))
                {
                    if (ls != null) logoImg = Image.FromStream(ls);
                }
            }
            catch { }

            SfNear.Alignment = StringAlignment.Near;
            SfNear.LineAlignment = StringAlignment.Center;
            SfFar.Alignment = StringAlignment.Far;
            SfFar.LineAlignment = StringAlignment.Center;
            SfCenter.Alignment = StringAlignment.Center;
            SfCenter.LineAlignment = StringAlignment.Center;

            uiTimer = new System.Windows.Forms.Timer();
            uiTimer.Interval = 250;
            uiTimer.Tick += OnTick;

            UpdateData();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (uiTimer != null) { uiTimer.Stop(); uiTimer.Dispose(); }
                if (rangeMenu != null) rangeMenu.Dispose();
                if (logoImg != null) logoImg.Dispose();
                Font[] fonts = new Font[] { fTitle, fSmall, fMeta, fRowLabel, fRowValue, fBig, fUnit, fCardLabel, fCardName, fPill, fToggle, fTip };
                for (int i = 0; i < fonts.Length; i++)
                {
                    if (fonts[i] != null) fonts[i].Dispose();
                }
            }
            base.Dispose(disposing);
        }

        private static Font MakeMonoFont(float size, FontStyle style)
        {
            try
            {
                Font f = new Font("Consolas", size, style);
                if (f.Name.IndexOf("Consolas", StringComparison.OrdinalIgnoreCase) >= 0) return f;
                f.Dispose();
            }
            catch { }
            return new Font("Segoe UI", size, style);
        }

        public static Color TempColor(double t)
        {
            if (double.IsNaN(t)) return Color.FromArgb(132, 140, 154);
            if (t < 60) return CoolBlue;
            if (t < 78) return WarmAmber;
            return HotRed;
        }

        public static Color GpuTempColor(double t)
        {
            if (double.IsNaN(t)) return Color.FromArgb(132, 140, 154);
            if (t < 60) return GpuMint;
            if (t < 78) return Color.FromArgb(250, 198, 66);
            return HotRed;
        }

        public static string TempStatus(double t)
        {
            if (double.IsNaN(t)) return "N/A";
            if (t >= 78) return "HOT";
            if (t >= 60) return "WARM";
            return "COOL";
        }

        private static Color Blend(Color a, Color b, float amountB)
        {
            int r = (int)(a.R + (b.R - a.R) * amountB);
            int gg = (int)(a.G + (b.G - a.G) * amountB);
            int bl = (int)(a.B + (b.B - a.B) * amountB);
            return Color.FromArgb(
                Math.Max(0, Math.Min(255, r)),
                Math.Max(0, Math.Min(255, gg)),
                Math.Max(0, Math.Min(255, bl)));
        }

        private static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            float d = radius * 2f;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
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

            // Outer rounded corners & border are composited smoothly by Windows DWM (no jagged Region mask).
            PaintHeader(g);
            PaintTempCard(g, new Rectangle(12, 48, W - 24, 134));
            PaintGraph(g, new Rectangle(12, 190, W - 24, 136));
            PaintCooling(g, new Rectangle(12, 334, W - 24, 68));
            if (!admin) PaintBanner(g, new Rectangle(12, 410, W - 24, 42));
            PaintRows(g);
            PaintFooter(g);
            if (hoverRow >= 0 && hoverRow <= 5) PaintHoverPopover(g, hoverRow);
        }

        private void PaintHoverPopover(Graphics g, int index)
        {
            string text = BuildRowTooltip(index);
            if (string.IsNullOrEmpty(text)) return;

            SizeF sz = g.MeasureString(text, fTip, W - 56);
            float padX = 12f, padY = 8f;
            float pw = Math.Min(W - 28f, (float)Math.Ceiling(sz.Width) + padX * 2f);
            float ph = (float)Math.Ceiling(sz.Height) + padY * 2f;

            int rowTop = rowsY + index * 40;
            int rowBot = rowTop + 40;
            bool above = index >= 3;
            float px = W - 14f - pw;
            if (px < 14f) px = 14f;
            float py = above ? (rowTop - ph - 6f) : (rowBot + 6f);
            RectangleF box = new RectangleF(px, py, pw, ph);

            // Soft layered shadow
            using (GraphicsPath sh1 = RoundRect(new RectangleF(px - 1, py + 2, pw + 2, ph + 3), 10))
            using (SolidBrush sb1 = new SolidBrush(Color.FromArgb(95, 0, 0, 0)))
            {
                g.FillPath(sb1, sh1);
            }
            using (GraphicsPath sh2 = RoundRect(new RectangleF(px - 2, py + 4, pw + 4, ph + 5), 11))
            using (SolidBrush sb2 = new SolidBrush(Color.FromArgb(55, 0, 0, 0)))
            {
                g.FillPath(sb2, sh2);
            }

            Color borderC = IsDark ? Color.FromArgb(74, 84, 102) : Color.FromArgb(204, 210, 222);
            if (index == 2) borderC = Color.FromArgb(145, GpuTempColor(data.GpuTemp));
            else if (index == 3 && !double.IsNaN(data.SsdHealthPct))
                borderC = Color.FromArgb(145, data.SsdHealthPct >= 80 ? FreeGreen : (data.SsdHealthPct >= 50 ? WarmAmber : HotRed));
            else if (index == 4)
                borderC = Color.FromArgb(145, data.OnAc ? FreeGreen : CoolBlue);

            Color popBg = IsDark ? Color.FromArgb(245, 16, 19, 24) : Color.FromArgb(250, 255, 255, 255);
            using (GraphicsPath bp = RoundRect(box, 9))
            using (SolidBrush bg = new SolidBrush(popBg))
            using (Pen bd = new Pen(borderC, 1f))
            {
                g.FillPath(bg, bp);
                g.DrawPath(bd, bp);
            }

            // Small pointer caret toward the hovered row's value area
            float ax = Math.Max(px + 14f, Math.Min(box.Right - 14f, W - 72f));
            PointF[] tri = above
                ? new PointF[] { new PointF(ax - 5f, box.Bottom - 0.5f), new PointF(ax + 5f, box.Bottom - 0.5f), new PointF(ax, box.Bottom + 5f) }
                : new PointF[] { new PointF(ax - 5f, box.Top + 0.5f), new PointF(ax + 5f, box.Top + 0.5f), new PointF(ax, box.Top - 5f) };
            using (SolidBrush ab = new SolidBrush(popBg))
            using (Pen ap = new Pen(borderC, 1f))
            {
                g.FillPolygon(ab, tri);
                g.DrawLine(ap, tri[0], tri[2]);
                g.DrawLine(ap, tri[1], tri[2]);
            }

            using (SolidBrush tb = new SolidBrush(IsDark ? Color.FromArgb(236, 241, 248) : Color.FromArgb(28, 32, 38)))
            {
                g.DrawString(text, fTip, tb, new RectangleF(box.X + padX, box.Y + padY, box.Width - padX * 2f, box.Height - padY * 2f));
            }
        }

        public void AttachMenu(ContextMenuStrip m)
        {
            settingsMenu = m;
            if (settingsMenu != null)
            {
                settingsMenu.Opened += delegate { menuOpen = true; };
                settingsMenu.Closed += delegate { menuOpen = false; };
                BuildRangeMenu(settingsMenu.Renderer);
            }
        }

        private void BuildRangeMenu(ToolStripRenderer renderer)
        {
            if (rangeMenu != null) rangeMenu.Dispose();
            rangeMenu = new ContextMenuStrip();
            rangeMenu.Renderer = renderer;
            rangeMenu.ShowImageMargin = true;
            rangeMenu.BackColor = Color.FromArgb(24, 27, 33);
            rangeMenu.ForeColor = Color.FromArgb(232, 237, 245);
            rangeMenu.Font = new Font("Segoe UI", 8.8f);
            rangeMenu.Opened += delegate { menuOpen = true; };
            rangeMenu.Closed += delegate { menuOpen = false; };

            int[] mins = new int[] { 1, 5, 10, 30, 60 };
            for (int i = 0; i < mins.Length; i++)
            {
                int val = mins[i];
                ToolStripMenuItem it = new ToolStripMenuItem(val + " min");
                it.Tag = val;
                it.Click += delegate
                {
                    AppSettings.GraphMinutes = val;
                    AppSettings.Save();
                    Invalidate();
                };
                rangeMenu.Items.Add(it);
            }
            rangeMenu.Opening += delegate
            {
                for (int i = 0; i < rangeMenu.Items.Count; i++)
                {
                    ToolStripMenuItem it = rangeMenu.Items[i] as ToolStripMenuItem;
                    if (it != null && it.Tag is int)
                        it.Checked = ((int)it.Tag) == AppSettings.GraphMinutes;
                }
            };
        }

        private void PaintGearIcon(Graphics g, float cx, float cy, Color c)
        {
            using (Pen p = new Pen(c, 1.6f))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                g.DrawEllipse(p, cx - 4.2f, cy - 4.2f, 8.4f, 8.4f);
                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4.0;
                    float x1 = cx + (float)Math.Cos(a) * 5.0f;
                    float y1 = cy + (float)Math.Sin(a) * 5.0f;
                    float x2 = cx + (float)Math.Cos(a) * 7.2f;
                    float y2 = cy + (float)Math.Sin(a) * 7.2f;
                    g.DrawLine(p, x1, y1, x2, y2);
                }
            }
        }

        private void PaintThemeIcon(Graphics g, float cx, float cy, Color c)
        {
            using (Pen p = new Pen(c, 1.5f))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                if (IsDark)
                {
                    // Sun icon (click to switch to Light Mode)
                    g.DrawEllipse(p, cx - 3.4f, cy - 3.4f, 6.8f, 6.8f);
                    for (int i = 0; i < 8; i++)
                    {
                        double a = i * Math.PI / 4.0;
                        g.DrawLine(p,
                            cx + (float)Math.Cos(a) * 5.2f, cy + (float)Math.Sin(a) * 5.2f,
                            cx + (float)Math.Cos(a) * 6.8f, cy + (float)Math.Sin(a) * 6.8f);
                    }
                }
                else
                {
                    // Crescent moon icon (click to switch to Dark Mode)
                    using (SolidBrush mb = new SolidBrush(c))
                    using (SolidBrush cut = new SolidBrush(hoverTheme ? HoverRowBg : CardBg))
                    {
                        g.FillEllipse(mb, cx - 5.6f, cy - 5.6f, 11.2f, 11.2f);
                        g.FillEllipse(cut, cx - 2.2f, cy - 6.8f, 10.2f, 10.2f);
                    }
                }
            }
        }

        private void PaintHeader(Graphics g)
        {
            if (logoImg != null)
            {
                InterpolationMode prev = g.InterpolationMode;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(logoImg, new Rectangle(12, 11, 26, 26));
                g.InterpolationMode = prev;
            }
            else
            {
                RectangleF logo = new RectangleF(14, 13, 22, 22);
                using (GraphicsPath lp = RoundRect(logo, 6))
                using (SolidBrush lb = new SolidBrush(BrandOrange))
                    g.FillPath(lb, lp);
            }

            using (SolidBrush ink = new SolidBrush(Ink))
            using (SolidBrush muted = new SolidBrush(Faint))
            {
                g.DrawString("Clocknip", fTitle, ink, 43, 12);
                float tw = g.MeasureString("Clocknip", fTitle).Width;
                g.DrawString(Environment.MachineName, fSmall, muted, 43 + tw + 6, 17);
            }

            // Settings button
            rGear = new Rectangle(W - 14 - 28, 10, 28, 28);
            using (GraphicsPath gp = RoundRect(rGear, 8))
            using (SolidBrush gb = new SolidBrush(hoverGear ? HoverRowBg : CardBg))
            using (Pen gpen = new Pen(hoverGear ? Muted : Border, 1f))
            {
                g.FillPath(gb, gp);
                g.DrawPath(gpen, gp);
            }
            PaintGearIcon(g, rGear.X + rGear.Width / 2f, rGear.Y + rGear.Height / 2f, hoverGear ? Ink : Muted);

            // Dark / Light mode quick toggle button next to Gear
            rTheme = new Rectangle(rGear.X - 6 - 28, 10, 28, 28);
            using (GraphicsPath tp = RoundRect(rTheme, 8))
            using (SolidBrush tb = new SolidBrush(hoverTheme ? HoverRowBg : CardBg))
            using (Pen tpen = new Pen(hoverTheme ? Muted : Border, 1f))
            {
                g.FillPath(tb, tp);
                g.DrawPath(tpen, tp);
            }
            PaintThemeIcon(g, rTheme.X + rTheme.Width / 2f, rTheme.Y + rTheme.Height / 2f, hoverTheme ? Ink : Muted);
        }

        private void PaintDieTraces(Graphics g, Rectangle r, Color accent)
        {
            using (Pen trace = new Pen(Color.FromArgb(30, accent), 1.2f))
            using (Pen trace2 = new Pen(Color.FromArgb(18, accent), 1f))
            using (SolidBrush pad = new SolidBrush(Color.FromArgb(46, accent)))
            {
                int cx = r.Right - 108;
                int cy = r.Y + r.Height / 2;
                g.DrawLine(trace, cx - 78, cy - 30, cx - 28, cy - 30);
                g.DrawLine(trace, cx - 28, cy - 30, cx - 14, cy - 16);
                g.DrawLine(trace, cx - 14, cy - 16, cx + 6, cy - 16);

                g.DrawLine(trace2, cx - 102, cy + 8, cx - 38, cy + 8);
                g.DrawLine(trace2, cx - 38, cy + 8, cx - 24, cy + 22);
                g.DrawLine(trace2, cx - 24, cy + 22, cx + 10, cy + 22);

                g.DrawLine(trace, cx - 54, cy + 40, cx - 10, cy + 40);
                g.DrawLine(trace, cx - 10, cy + 40, cx + 6, cy + 26);

                g.DrawLine(trace2, r.X + 18, r.Bottom - 26, r.X + 115, r.Bottom - 26);
                g.DrawLine(trace2, r.X + 115, r.Bottom - 26, r.X + 132, r.Bottom - 43);

                RectangleF die = new RectangleF(r.Right - 122, r.Y + 18, 108, 88);
                using (GraphicsPath dp = RoundRect(die, 10))
                using (Pen dpen = new Pen(Color.FromArgb(26, accent), 1f))
                {
                    g.DrawPath(dpen, dp);
                }

                g.FillEllipse(pad, cx - 82, cy - 33, 6, 6);
                g.FillEllipse(pad, cx - 106, cy + 5, 6, 6);
                g.FillEllipse(pad, cx - 58, cy + 37, 6, 6);
                g.FillEllipse(pad, r.X + 129, r.Bottom - 46, 6, 6);
            }
        }

        private void PaintTempCard(Graphics g, Rectangle r)
        {
            double t = data.CpuTemp;
            Color accent = TempColor(t);
            Color cLeft = IsDark ? Blend(Bg, accent, 0.14f) : Blend(accent, Color.White, 0.72f);
            Color cRight = IsDark ? Blend(Bg, accent, 0.34f) : Blend(accent, Color.White, 0.42f);

            using (GraphicsPath p = RoundRect(r, 14))
            {
                using (LinearGradientBrush b = new LinearGradientBrush(
                    new Rectangle(r.X, r.Y, r.Width + 1, r.Height + 1), cLeft, cRight, 18f))
                {
                    g.FillPath(b, p);
                }
                g.SetClip(p);
                using (SolidBrush glow = new SolidBrush(Color.FromArgb(IsDark ? 24 : 36, IsDark ? accent : Color.White)))
                {
                    g.FillEllipse(glow, r.Right - 140, r.Y - 68, 220, 220);
                }
                PaintDieTraces(g, r, IsDark ? accent : Blend(accent, Color.Black, 0.25f));

                int barH = 4;
                using (SolidBrush track = new SolidBrush(Color.FromArgb(IsDark ? 60 : 35, 0, 0, 0)))
                {
                    g.FillRectangle(track, r.X, r.Bottom - barH, r.Width, barH);
                }
                if (!double.IsNaN(t))
                {
                    float frac = (float)Math.Max(0.04, Math.Min(1.0, (t - 20.0) / 80.0));
                    using (SolidBrush fill = new SolidBrush(IsDark ? accent : Blend(accent, Color.Black, 0.15f)))
                    {
                        g.FillRectangle(fill, r.X, r.Bottom - barH, r.Width * frac, barH);
                    }
                }
                g.ResetClip();

                using (Pen bp = new Pen(Color.FromArgb(IsDark ? 72 : 90, accent), 1f))
                {
                    g.DrawPath(bp, p);
                }
            }

            Color heroInk = IsDark ? Color.FromArgb(214, 222, 234) : Blend(accent, Color.Black, 0.72f);
            Color heroLabel = IsDark ? Blend(accent, Color.White, 0.35f) : Blend(accent, Color.Black, 0.55f);
            using (SolidBrush ab = new SolidBrush(heroLabel))
            using (SolidBrush nameBrush = new SolidBrush(heroInk))
            {
                g.DrawString("CPU", fCardLabel, ab, r.X + 16, r.Y + 14);
                RectangleF nameR = new RectangleF(r.X + 16, r.Y + 34, r.Width - 150, 42);
                g.DrawString(data.CpuName, fCardName, nameBrush, nameR);
            }

            if (double.IsNaN(t))
            {
                string hint = admin ? "No CPU sensor (check PawnIO)" : "Admin needed for CPU temp";
                using (SolidBrush hb = new SolidBrush(IsDark ? Muted : heroInk))
                {
                    g.DrawString(hint, fSmall, hb, r.X + 16, r.Bottom - 29);
                }
            }
            else
            {
                string status = TempStatus(t);
                SizeF ssz = g.MeasureString(status, fPill);
                RectangleF sr = new RectangleF(r.X + 16, r.Bottom - 32, ssz.Width + 16, 18);
                using (GraphicsPath sp = RoundRect(sr, 9))
                using (SolidBrush sbg = new SolidBrush(IsDark ? Color.FromArgb(46, accent) : Color.FromArgb(145, 255, 255, 255)))
                using (Pen spen = new Pen(Color.FromArgb(IsDark ? 120 : 140, accent), 1f))
                {
                    g.FillPath(sbg, sp);
                    g.DrawPath(spen, sp);
                }
                using (SolidBrush st = new SolidBrush(IsDark ? Blend(accent, Color.White, 0.55f) : Blend(accent, Color.Black, 0.65f)))
                {
                    g.DrawString(status, fPill, st, sr, SfCenter);
                }
            }

            string num = double.IsNaN(t) ? "--" : Math.Round(t).ToString("0", CultureInfo.CurrentCulture);
            SizeF szNum = g.MeasureString(num, fBig);
            SizeF szDeg = g.MeasureString("°C", fUnit);
            float rightX = r.Right - 14;
            float by = r.Y + (r.Height - szNum.Height) / 2f - 4;
            using (SolidBrush numB = new SolidBrush(IsDark ? Color.White : Blend(accent, Color.Black, 0.78f)))
            using (SolidBrush degB = new SolidBrush(IsDark ? Blend(accent, Color.White, 0.45f) : Blend(accent, Color.Black, 0.58f)))
            {
                g.DrawString("°C", fUnit, degB, rightX - szDeg.Width, by + szNum.Height - szDeg.Height - 10);
                g.DrawString(num, fBig, numB, rightX - szDeg.Width - szNum.Width + 8, by);
            }
        }

        private void PaintGraph(Graphics g, Rectangle r)
        {
            using (GraphicsPath p = RoundRect(r, 12))
            using (SolidBrush bg = new SolidBrush(CardBg))
            using (Pen border = new Pen(Border))
            {
                g.FillPath(bg, p);
                g.DrawPath(border, p);
            }

            int windowMin = AppSettings.GraphMinutes;
            if (windowMin != 1 && windowMin != 5 && windowMin != 10 && windowMin != 30 && windowMin != 60)
                windowMin = 1;
            long windowMs = (long)windowMin * 60L * 1000L;
            long nowMs = sampler.NowMs;
            long startMs = nowMs - windowMs;

            const float minTemp = 20f;
            const float maxTemp = 100f;
            const float spanTemp = maxTemp - minTemp;

            Rectangle inner = new Rectangle(r.X + 40, r.Y + 36, r.Width - 54, r.Height - 48);

            // Grid lines + Y-axis labels (100, 80, 60 center, 40, 20)
            using (Pen grid = new Pen(IsDark ? Color.FromArgb(37, 41, 50) : Color.FromArgb(224, 228, 235)))
            using (Pen subGrid = new Pen(IsDark ? Color.FromArgb(30, 34, 42) : Color.FromArgb(234, 237, 242)))
            using (Pen midGrid = new Pen(IsDark ? Color.FromArgb(66, 74, 90) : Color.FromArgb(182, 190, 204)))
            using (SolidBrush axisBrush = new SolidBrush(Faint))
            using (SolidBrush midBrush = new SolidBrush(Muted))
            {
                grid.DashStyle = DashStyle.Dot;
                subGrid.DashStyle = DashStyle.Dot;
                midGrid.DashStyle = DashStyle.Dash;

                float y100 = inner.Top;
                float y80 = inner.Top + inner.Height * 0.25f;
                float y60 = inner.Top + inner.Height * 0.50f;
                float y40 = inner.Top + inner.Height * 0.75f;
                float y20 = inner.Bottom;

                g.DrawLine(grid, inner.Left, y100, inner.Right, y100);
                g.DrawLine(subGrid, inner.Left, y80, inner.Right, y80);
                g.DrawLine(midGrid, inner.Left, y60, inner.Right, y60);
                g.DrawLine(subGrid, inner.Left, y40, inner.Right, y40);
                g.DrawLine(grid, inner.Left, y20, inner.Right, y20);

                // Vertical time gridlines
                for (int i = 1; i < 6; i++)
                {
                    float gx = inner.Left + inner.Width * i / 6f;
                    g.DrawLine(subGrid, gx, inner.Top, gx, inner.Bottom);
                }

                g.DrawString("100°", fPill, axisBrush, new RectangleF(r.X + 4, y100 - 7, 30, 14), SfFar);
                g.DrawString("80°", fPill, axisBrush, new RectangleF(r.X + 4, y80 - 7, 30, 14), SfFar);
                g.DrawString("60°", fPill, midBrush, new RectangleF(r.X + 4, y60 - 7, 30, 14), SfFar);
                g.DrawString("40°", fPill, axisBrush, new RectangleF(r.X + 4, y40 - 7, 30, 14), SfFar);
                g.DrawString("20°", fPill, axisBrush, new RectangleF(r.X + 4, y20 - 7, 30, 14), SfFar);
            }

            TempSample[] samples = sampler.GetHistorySnapshot(windowMin);
            double minV = double.MaxValue, maxV = double.MinValue;
            int n = samples.Length;

            // Time range selector pill (generous clearance above 100° line)
            string rangeTxt = windowMin + " min  ▾";
            SizeF rsz = g.MeasureString(rangeTxt, fPill);
            int rw = (int)Math.Ceiling(rsz.Width) + 14;
            rRange = new Rectangle(r.Right - 12 - rw, r.Y + 8, rw, 19);
            using (GraphicsPath rp = RoundRect(rRange, 6))
            using (SolidBrush rb = new SolidBrush(hoverRange ? HoverRowBg : WellBg))
            using (Pen rpen = new Pen(hoverRange ? Muted : Border, 1f))
            {
                g.FillPath(rb, rp);
                g.DrawPath(rpen, rp);
            }
            using (SolidBrush rt = new SolidBrush(hoverRange ? Ink : Muted))
            {
                g.DrawString(rangeTxt, fPill, rt, rRange, SfCenter);
            }

            if (n > 0)
            {
                for (int i = 0; i < n; i++)
                {
                    float v = samples[i].Temp;
                    if (v < minV) minV = v;
                    if (v > maxV) maxV = v;
                }
                using (SolidBrush faint = new SolidBrush(Muted))
                {
                    string range = Math.Round(minV).ToString("0", CultureInfo.CurrentCulture) + "–" +
                                   Math.Round(maxV).ToString("0", CultureInfo.CurrentCulture) + " °C";
                    g.DrawString("CPU HISTORY  ·  " + range, fPill, faint, new RectangleF(r.X + 12, r.Y + 9, rRange.X - r.X - 18, 17), SfNear);
                }
            }
            else
            {
                using (SolidBrush faint = new SolidBrush(Muted))
                {
                    g.DrawString("CPU HISTORY", fPill, faint, new RectangleF(r.X + 12, r.Y + 9, 150, 17), SfNear);
                }
            }

            if (n >= 2)
            {
                g.SetClip(new RectangleF(inner.X - 1, inner.Y - 2, inner.Width + 2, inner.Height + 4));

                // Downsample to ~1 point per pixel when history is dense (e.g. 60 min).
                int maxPts = Math.Max(2, inner.Width);
                List<PointF> pts = new List<PointF>(Math.Min(n, maxPts));
                List<Color> cols = new List<Color>(Math.Min(n, maxPts));

                int step = n > maxPts ? (int)Math.Ceiling((double)n / maxPts) : 1;
                for (int i = 0; i < n; i += step)
                {
                    int end = Math.Min(n, i + step);
                    float sumT = 0f;
                    long sumMs = 0L;
                    int coolVotes = 0;
                    for (int j = i; j < end; j++)
                    {
                        sumT += samples[j].Temp;
                        sumMs += samples[j].TimeMs;
                        if (samples[j].CoolingOn) coolVotes++;
                    }
                    int cnt = end - i;
                    float avgT = sumT / cnt;
                    double avgMs = (double)sumMs / cnt;
                    bool isCool = coolVotes * 2 >= cnt;
                    if (i + step >= n)
                    {
                        avgT = samples[n - 1].Temp;
                        avgMs = samples[n - 1].TimeMs;
                        isCool = samples[n - 1].CoolingOn;
                    }
                    float fx = inner.Left + (float)((avgMs - startMs) / (double)windowMs) * inner.Width;
                    float cl = Math.Max(minTemp, Math.Min(maxTemp, avgT));
                    float fy = inner.Bottom - ((cl - minTemp) / spanTemp) * inner.Height;
                    pts.Add(new PointF(fx, fy));
                    Color segC = isCool ? CoolBlue : (avgT >= 78f ? HotRed : WarmAmber);
                    cols.Add(segC);
                }

                // Draw contiguous color runs (blue while Cooling ON, orange/red while OFF)
                int runStart = 0;
                while (runStart < pts.Count - 1)
                {
                    Color c = cols[runStart + 1];
                    int runEnd = runStart + 1;
                    while (runEnd < pts.Count - 1 && cols[runEnd + 1] == c)
                        runEnd++;

                    int count = runEnd - runStart + 1;
                    PointF[] segPts = new PointF[count];
                    for (int k = 0; k < count; k++) segPts[k] = pts[runStart + k];

                    using (GraphicsPath area = new GraphicsPath())
                    {
                        area.AddLines(segPts);
                        area.AddLine(segPts[count - 1].X, inner.Bottom, segPts[0].X, inner.Bottom);
                        area.CloseFigure();
                        using (LinearGradientBrush ab = new LinearGradientBrush(
                            new Rectangle(inner.X, inner.Y - 1, inner.Width + 1, inner.Height + 2),
                            Color.FromArgb(92, c), Color.FromArgb(8, c), 90f))
                        {
                            g.FillPath(ab, area);
                        }
                    }
                    using (Pen line = new Pen(c, 1.8f))
                    {
                        line.LineJoin = LineJoin.Round;
                        g.DrawLines(line, segPts);
                    }
                    runStart = runEnd;
                }

                g.ResetClip();

                PointF last = pts[pts.Count - 1];
                Color lastC = cols[cols.Count - 1];
                using (SolidBrush halo = new SolidBrush(Color.FromArgb(82, lastC)))
                using (SolidBrush dot = new SolidBrush(Color.White))
                {
                    g.FillEllipse(halo, last.X - 4.5f, last.Y - 4.5f, 9, 9);
                    g.FillEllipse(dot, last.X - 2f, last.Y - 2f, 4, 4);
                }
            }
            else
            {
                string msg = "Collecting temperature samples...";
                SizeF msz = g.MeasureString(msg, fSmall);
                RectangleF mr = new RectangleF(
                    inner.X + (inner.Width - msz.Width - 12f) / 2f,
                    inner.Y + (inner.Height - msz.Height - 4f) / 2f,
                    msz.Width + 12f, msz.Height + 4f);
                using (GraphicsPath mp = RoundRect(mr, 6))
                using (SolidBrush mbg = new SolidBrush(CardBg))
                {
                    g.FillPath(mbg, mp);
                }
                using (SolidBrush muted = new SolidBrush(Faint))
                {
                    g.DrawString(msg, fSmall, muted, inner, SfCenter);
                }
            }
        }

        private void PaintFanIcon(Graphics g, float cx, float cy, float radius, Color c)
        {
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(30, c)))
            using (Pen ring = new Pen(Color.FromArgb(110, c), 1.2f))
            {
                g.FillEllipse(bg, cx - radius, cy - radius, radius * 2, radius * 2);
                g.DrawEllipse(ring, cx - radius, cy - radius, radius * 2, radius * 2);
            }
            using (SolidBrush blade = new SolidBrush(c))
            {
                for (int i = 0; i < 3; i++)
                {
                    GraphicsState st = g.Save();
                    g.TranslateTransform(cx, cy);
                    g.RotateTransform(i * 120f + (Cooling.IsOn ? 18f : 0f));
                    using (GraphicsPath bp = new GraphicsPath())
                    {
                        bp.AddBezier(0, -1, 5.5f, -3.5f, 8.5f, -8.5f, 3.5f, -10f);
                        bp.AddBezier(3.5f, -10f, -0.5f, -10.5f, -3f, -5.5f, 0, -1);
                        g.FillPath(blade, bp);
                    }
                    g.Restore(st);
                }
            }
            using (SolidBrush hub = new SolidBrush(CardBg))
            {
                g.FillEllipse(hub, cx - 2.2f, cy - 2.2f, 4.4f, 4.4f);
            }
        }

        private void PaintCooling(Graphics g, Rectangle r)
        {
            Color stateAccent = Cooling.IsOn ? CoolBlue : BrandOrange;
            using (GraphicsPath p = RoundRect(r, 12))
            using (SolidBrush bg = new SolidBrush(Cooling.IsOn ? Blend(CardBg, CoolBlue, 0.12f) : CardBg))
            using (Pen border = new Pen(Cooling.IsOn ? Color.FromArgb(100, CoolBlue) : Border, 1f))
            {
                g.FillPath(bg, p);
                g.DrawPath(border, p);
            }

            PaintFanIcon(g, r.X + 28, r.Y + r.Height / 2f, 15f, stateAccent);

            using (SolidBrush ink = new SolidBrush(Ink))
            using (SolidBrush muted = new SolidBrush(Muted))
            {
                g.DrawString("Cooling Mode", fTitle, ink, r.X + 52, r.Y + 12);
                string planLine = "Plan: " + (string.IsNullOrEmpty(Cooling.ActivePlanName) ? "Balanced" : Cooling.ActivePlanName);
                g.DrawString(planLine, fSmall, muted, r.X + 53, r.Y + 37);
            }

            int tw = 58, th = 28;
            rToggle = new Rectangle(r.Right - 14 - tw, r.Y + (r.Height - th) / 2, tw, th);
            Color track = Cooling.IsOn ? CoolBlue : (IsDark ? Color.FromArgb(62, 68, 80) : Color.FromArgb(200, 206, 216));
            if (hoverToggle) track = Blend(track, Color.White, 0.12f);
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

            using (SolidBrush sb = new SolidBrush(Cooling.IsOn ? Blend(CoolBlue, Color.White, 0.25f) : Muted))
            {
                g.DrawString(Cooling.IsOn ? "ON" : "OFF", fToggle, sb,
                    new RectangleF(r.X, rToggle.Y, rToggle.X - r.X - 10, rToggle.Height), SfFar);
            }
        }

        private void PaintBanner(Graphics g, Rectangle r)
        {
            rAdmin = r;
            using (GraphicsPath p = RoundRect(r, 10))
            using (SolidBrush bg = new SolidBrush(Color.FromArgb(hoverAdmin ? 52 : 38, 247, 152, 62)))
            using (Pen border = new Pen(Color.FromArgb(110, 247, 152, 62)))
            {
                g.FillPath(bg, p);
                g.DrawPath(border, p);
            }
            using (SolidBrush tb = new SolidBrush(Color.FromArgb(255, 206, 148)))
            using (StringFormat wf = new StringFormat())
            {
                wf.Alignment = StringAlignment.Near;
                wf.LineAlignment = StringAlignment.Center;
                wf.Trimming = StringTrimming.Word;
                g.DrawString("Limited mode. Click to restart as admin for CPU & SSD temps.",
                    fSmall, tb, new RectangleF(r.X + 12, r.Y + 2, r.Width - 24, r.Height - 4), wf);
            }
        }

        private string Fmt(double v, string fmt)
        {
            if (double.IsNaN(v)) return "--";
            return v.ToString(fmt, CultureInfo.CurrentCulture);
        }

        private void DrawRowIcon(Graphics g, int index, float cx, float cy)
        {
            Color c = index == 2 ? GpuTempColor(data.GpuTemp) : Muted;
            using (Pen p = new Pen(c, 1.35f))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                p.LineJoin = LineJoin.Round;
                if (index == 0)
                {
                    // Speed gauge arc + needle
                    g.DrawArc(p, cx - 7, cy - 6, 14, 14, 150, 240);
                    g.DrawLine(p, cx, cy + 1, cx + 3.5f, cy - 2.5f);
                }
                else if (index == 1)
                {
                    // CPU activity pulse
                    g.DrawLines(p, new PointF[] {
                        new PointF(cx - 7, cy + 1), new PointF(cx - 4, cy + 1),
                        new PointF(cx - 2, cy - 4.5f), new PointF(cx + 1, cy + 5),
                        new PointF(cx + 3.5f, cy + 1), new PointF(cx + 7, cy + 1)
                    });
                }
                else if (index == 2)
                {
                    // GPU card with fan circle
                    g.DrawRectangle(p, cx - 7, cy - 4.5f, 14, 9);
                    g.DrawEllipse(p, cx - 2.5f, cy - 2.5f, 5, 5);
                    g.DrawLine(p, cx - 7, cy + 4.5f, cx - 7, cy + 6.5f);
                }
                else if (index == 3)
                {
                    // NVMe SSD block
                    g.DrawRectangle(p, cx - 7, cy - 4, 14, 8);
                    g.DrawLine(p, cx - 3.5f, cy - 1, cx + 3.5f, cy - 1);
                    g.DrawLine(p, cx - 3.5f, cy + 1.5f, cx + 1, cy + 1.5f);
                }
                else if (index == 4)
                {
                    // Battery outline + level
                    g.DrawRectangle(p, cx - 7, cy - 4, 12, 8);
                    g.DrawLine(p, cx + 6, cy - 2, cx + 6, cy + 2);
                    if (!double.IsNaN(data.BatteryPct))
                    {
                        float fw = (float)Math.Max(1.0, Math.Min(8.0, 8.0 * data.BatteryPct / 100.0));
                        Color bc = data.OnAc ? FreeGreen : (data.BatteryPct <= 20 ? HotRed : CoolBlue);
                        using (SolidBrush bb = new SolidBrush(bc))
                            g.FillRectangle(bb, cx - 5, cy - 2, fw, 4);
                    }
                }
                else if (index == 5)
                {
                    // RAM stick
                    g.DrawRectangle(p, cx - 7, cy - 3.5f, 14, 6);
                    for (int k = -4; k <= 4; k += 4)
                        g.DrawLine(p, cx + k, cy + 2.5f, cx + k, cy + 5);
                }
            }
        }

        private void DrawRow(Graphics g, int index, string label, string value, string unit, string statusTag, Color statusColor)
        {
            int y = rowsY + index * 40;
            int h = 40;

            if (hoverRow == index)
            {
                using (GraphicsPath hp = RoundRect(new RectangleF(8, y + 2, W - 16, h - 4), 8))
                using (SolidBrush hb = new SolidBrush(HoverRowBg))
                {
                    g.FillPath(hb, hp);
                }
            }

            DrawRowIcon(g, index, 26, y + h / 2f);

            using (SolidBrush muted = new SolidBrush(Muted))
            {
                g.DrawString(label, fRowLabel, muted, new RectangleF(44, y, 130, h), SfNear);
            }

            float unitW = 30f;
            using (SolidBrush faint = new SolidBrush(Faint))
            {
                if (!string.IsNullOrEmpty(unit))
                    g.DrawString(unit, fMeta, faint, new RectangleF(W - 14 - unitW, y, unitW, h), SfFar);
            }

            SizeF vsz = g.MeasureString(value, fRowValue);
            float chipW = Math.Max(46f, vsz.Width + 16f);
            RectangleF chip = new RectangleF(W - 14 - unitW - 8 - chipW, y + (h - 26) / 2f, chipW, 26);
            using (GraphicsPath cp = RoundRect(chip, 6))
            using (SolidBrush cb = new SolidBrush(WellBg))
            using (Pen cpen = new Pen(statusTag != null ? Color.FromArgb(95, statusColor) : Border, 1f))
            {
                g.FillPath(cb, cp);
                g.DrawPath(cpen, cp);
            }
            using (SolidBrush ink = new SolidBrush(statusTag != null ? (IsDark ? Blend(statusColor, Color.White, 0.35f) : Blend(statusColor, Color.Black, 0.32f)) : Ink))
            {
                g.DrawString(value, fRowValue, ink, chip, SfCenter);
            }

            if (statusTag != null)
            {
                SizeF tsz = g.MeasureString(statusTag, fPill);
                RectangleF tagR = new RectangleF(chip.X - 6 - (tsz.Width + 12), y + (h - 18) / 2f, tsz.Width + 12, 18);
                using (GraphicsPath tp = RoundRect(tagR, 9))
                using (SolidBrush tbg = new SolidBrush(Color.FromArgb(34, statusColor)))
                {
                    g.FillPath(tbg, tp);
                }
                using (SolidBrush tt = new SolidBrush(statusColor))
                {
                    g.DrawString(statusTag, fPill, tt, tagR, SfCenter);
                }
            }

            if (index < 5)
            {
                using (Pen sep = new Pen(Divider))
                {
                    g.DrawLine(sep, 16, y + h, W - 16, y + h);
                }
            }
        }

        private static string FormatDurationShort(int minutes)
        {
            if (minutes < 0) return null;
            if (minutes < 60) return minutes + "m";
            int h = minutes / 60;
            int m = minutes % 60;
            return m == 0 ? (h + "h") : (h + "h " + m + "m");
        }

        private string BuildRowTooltip(int index)
        {
            if (index == 0)
            {
                return "Current speed - " + Fmt(data.CpuClockGHz, "0.00") + " GHz\n" +
                       "Base speed - " + Fmt(data.CpuMaxGHz, "0.00") + " GHz";
            }
            if (index == 1)
            {
                return "CPU utilization - " + Fmt(data.CpuUsage, "0") + "%";
            }
            if (index == 2)
            {
                string gl = string.IsNullOrEmpty(data.GpuLabel) ? "GPU" : data.GpuLabel;
                return gl + " - " + Fmt(data.GpuTemp, "0") + " °C (" + TempStatus(data.GpuTemp) + ")";
            }
            if (index == 3)
            {
                string name = string.IsNullOrEmpty(data.SsdName) ? "SSD" : data.SsdName;
                string line1 = name + " - " + Fmt(data.SsdTemp, "0") + " °C";
                if (!double.IsNaN(data.SsdHealthPct))
                    return line1 + "\nHealth status - " + Math.Round(data.SsdHealthPct).ToString("0", CultureInfo.CurrentCulture) + "% (" + data.SsdHealthText + ")";
                if (!string.IsNullOrEmpty(data.SsdHealthText))
                    return line1 + "\nHealth status - " + data.SsdHealthText;
                return line1 + "\nHealth status - unavailable";
            }
            if (index == 4)
            {
                StringBuilder sb = new StringBuilder();
                string pct = Fmt(data.BatteryPct, "0");
                if (!double.IsNaN(data.BatteryRemainingMWh))
                    sb.Append(pct).Append("% (").Append(Math.Round(data.BatteryRemainingMWh).ToString("0", CultureInfo.CurrentCulture)).Append(" mWh) - Current battery level");
                else
                    sb.Append(pct).Append("% - Current battery level");
                if (!double.IsNaN(data.BatteryWearPct))
                    sb.Append("\n").Append(Math.Round(data.BatteryWearPct).ToString("0", CultureInfo.CurrentCulture)).Append("% - Battery wear level");
                if (!double.IsNaN(data.BatteryFullMWh) && !double.IsNaN(data.BatteryDesignMWh))
                    sb.Append("\nCapacity - ").Append(Math.Round(data.BatteryFullMWh).ToString("0", CultureInfo.CurrentCulture)).Append(" / ")
                      .Append(Math.Round(data.BatteryDesignMWh).ToString("0", CultureInfo.CurrentCulture)).Append(" mWh");
                if (data.BatteryMinutes >= 0)
                {
                    if (data.BatteryCharging)
                        sb.Append("\n").Append(FormatDurationShort(data.BatteryMinutes)).Append(" to full charge");
                    else if (!data.OnAc)
                        sb.Append("\n").Append(FormatDurationShort(data.BatteryMinutes)).Append(" remaining");
                }
                if (data.OnAc)
                    sb.Append(data.BatteryCharging ? "\nPlugged in, charging" : "\nPlugged in");
                else
                    sb.Append("\nOn battery");
                return sb.ToString();
            }
            if (index == 5)
            {
                if (!double.IsNaN(data.MemUsedGB) && !double.IsNaN(data.MemTotalGB))
                    return Fmt(data.MemUsedGB, "0.0") + " / " + Fmt(data.MemTotalGB, "0.0") + " GB (" + Fmt(data.MemPct, "0") + "%)";
                return "Memory used - " + Fmt(data.MemPct, "0") + "%";
            }
            return null;
        }

        private void PaintRows(Graphics g)
        {
            string speed = Fmt(data.CpuClockGHz, "0.00");
            if (!double.IsNaN(data.CpuMaxGHz)) speed += " / " + data.CpuMaxGHz.ToString("0.00", CultureInfo.CurrentCulture);
            DrawRow(g, 0, "CPU SPEED", speed, "GHZ", null, Color.Empty);
            DrawRow(g, 1, "CPU USAGE", Fmt(data.CpuUsage, "0"), "%", null, Color.Empty);

            string gpuTag = double.IsNaN(data.GpuTemp) ? null : TempStatus(data.GpuTemp);
            DrawRow(g, 2, data.GpuLabel.ToUpperInvariant(), Fmt(data.GpuTemp, "0"), "°C", gpuTag, GpuTempColor(data.GpuTemp));

            string ssdTag = null;
            Color ssdTagC = Muted;
            if (!double.IsNaN(data.SsdHealthPct))
            {
                ssdTag = Math.Round(data.SsdHealthPct).ToString("0", CultureInfo.CurrentCulture) + "%";
                ssdTagC = data.SsdHealthPct >= 80 ? FreeGreen : (data.SsdHealthPct >= 50 ? WarmAmber : HotRed);
            }
            DrawRow(g, 3, "SSD", Fmt(data.SsdTemp, "0"), "°C", ssdTag, ssdTagC);

            string bat = Fmt(data.BatteryPct, "0");
            string batTag = null;
            Color batTagC = data.OnAc ? FreeGreen : CoolBlue;
            if (data.BatteryMinutes >= 0) batTag = FormatDurationShort(data.BatteryMinutes);
            else if (data.OnAc && !data.BatteryCharging && !double.IsNaN(data.BatteryPct) && data.BatteryPct >= 99) batTag = "FULL";
            DrawRow(g, 4, data.OnAc ? "BATTERY (AC)" : "BATTERY", bat, "%", batTag, batTagC);

            DrawRow(g, 5, "MEMORY", Fmt(data.MemPct, "0"), "%", null, Color.Empty);
        }

        private void PaintFooter(Graphics g)
        {
            int y = rowsY + 6 * 40 + 4;
            using (Pen sep = new Pen(Divider))
            {
                g.DrawLine(sep, 14, y, W - 14, y);
            }
            string footerTxt = "Clocknip v" + AppVersion + " · Open Source";
            SizeF fs = g.MeasureString(footerTxt, fSmall);
            rAbout = new Rectangle(12, y + 9, (int)fs.Width + 10, 22);
            if (hoverAbout)
            {
                using (GraphicsPath ap = RoundRect(rAbout, 6))
                using (SolidBrush ab = new SolidBrush(IsDark ? Color.FromArgb(30, 35, 44) : Color.FromArgb(232, 236, 242)))
                {
                    g.FillPath(ab, ap);
                }
            }
            using (SolidBrush muted = new SolidBrush(hoverAbout ? Ink : Faint))
            {
                g.DrawString(footerTxt, fSmall, muted, new RectangleF(rAbout.X + 4, y + 4, rAbout.Width, 32), SfNear);
            }
            SizeF s = g.MeasureString("Exit", fRowLabel);
            rExit = new Rectangle(W - 14 - (int)s.Width - 16, y + 9, (int)s.Width + 16, 22);
            if (hoverExit)
            {
                using (GraphicsPath ep = RoundRect(rExit, 6))
                using (SolidBrush eb = new SolidBrush(Color.FromArgb(40, BrandOrange)))
                {
                    g.FillPath(eb, ep);
                }
            }
            using (SolidBrush accent = new SolidBrush(BrandOrange))
            {
                g.DrawString("Exit", fRowLabel, accent, new RectangleF(rExit.X, rExit.Y, rExit.Width, rExit.Height), SfCenter);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool ht = rToggle.Contains(e.Location);
            bool he = rExit.Contains(e.Location);
            bool hg = rGear.Contains(e.Location);
            bool hth = rTheme.Contains(e.Location);
            bool hr = rRange.Contains(e.Location);
            bool hab = rAbout.Contains(e.Location);
            bool ha = !admin && rAdmin.Contains(e.Location);
            int nr = -1;
            if (e.X >= 8 && e.X <= W - 8 && e.Y >= rowsY && e.Y < rowsY + 6 * 40)
                nr = (e.Y - rowsY) / 40;

            if (ht != hoverToggle || he != hoverExit || hg != hoverGear || hth != hoverTheme || hr != hoverRange || hab != hoverAbout || ha != hoverAdmin || nr != hoverRow)
            {
                hoverToggle = ht;
                hoverExit = he;
                hoverGear = hg;
                hoverTheme = hth;
                hoverRange = hr;
                hoverAbout = hab;
                hoverAdmin = ha;
                hoverRow = nr;
                Invalidate();
            }
            Cursor = (ht || he || hg || hth || hr || hab || ha) ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverToggle || hoverExit || hoverGear || hoverTheme || hoverRange || hoverAbout || hoverAdmin || hoverRow != -1)
            {
                hoverToggle = hoverExit = hoverGear = hoverTheme = hoverRange = hoverAbout = hoverAdmin = false;
                hoverRow = -1;
                Invalidate();
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (!rToggle.Contains(e.Location) && !rExit.Contains(e.Location) && !rGear.Contains(e.Location) && !rTheme.Contains(e.Location) && !rRange.Contains(e.Location) && !rAbout.Contains(e.Location) && (admin || !rAdmin.Contains(e.Location)))
            {
                Native.ReleaseCapture();
                Native.SendMessage(Handle, 0xA1, (IntPtr)0x2, IntPtr.Zero);
            }
        }

        private volatile bool toggleBusy;

        private void ToggleCoolingAsync()
        {
            if (toggleBusy) return;
            toggleBusy = true;
            bool target = !Cooling.IsOn;
            bool prevOn = Cooling.IsOn;
            string prevName = Cooling.ActivePlanName;
            // Optimistic instant visual flip (<16ms) while PowerSetActiveScheme runs off the UI thread.
            Cooling.IsOn = target;
            Cooling.ActivePlanName = target ? "Clocknip" : "Restoring...";
            Invalidate();

            ThreadPool.QueueUserWorkItem(delegate
            {
                bool ok = false;
                try { ok = Cooling.Set(target); }
                catch { ok = false; }
                toggleBusy = false;
                try
                {
                    if (!IsDisposed && IsHandleCreated)
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            if (!ok)
                            {
                                Cooling.IsOn = prevOn;
                                Cooling.ActivePlanName = prevName;
                                MessageBox.Show(this, "Could not change the power plan. Try running as administrator.", "Clocknip");
                            }
                            Invalidate();
                        });
                    }
                }
                catch { }
            });
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            if (rToggle.Contains(e.Location))
            {
                ToggleCoolingAsync();
            }
            else if (rTheme.Contains(e.Location))
            {
                AppSettings.DarkMode = !AppSettings.DarkMode;
                AppSettings.Save();
                ApplyTheme();
            }
            else if (rGear.Contains(e.Location))
            {
                if (settingsMenu != null)
                {
                    menuOpen = true;
                    Point pt = new Point(rGear.Right, rGear.Bottom + 4);
                    settingsMenu.Show(this, pt, ToolStripDropDownDirection.BelowLeft);
                }
            }
            else if (rRange.Contains(e.Location))
            {
                if (rangeMenu != null)
                {
                    menuOpen = true;
                    Point pt = new Point(rRange.Right, rRange.Bottom + 3);
                    rangeMenu.Show(this, pt, ToolStripDropDownDirection.BelowLeft);
                }
            }
            else if (rAbout.Contains(e.Location))
            {
                ShowAbout();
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
            if (e.KeyCode == Keys.Escape) HidePanel();
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (menuOpen) return;
            if (Environment.TickCount - shownAtTick < 400) return;
            HidePanel();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HidePanel();
                return;
            }
            uiTimer.Stop();
            sampler.FastMode = false;
            base.OnFormClosing(e);
        }

        private AboutDialog aboutDlg;

        public void ShowAbout()
        {
            if (aboutDlg != null && !aboutDlg.IsDisposed)
            {
                aboutDlg.BringToFront();
                aboutDlg.Activate();
                return;
            }
            menuOpen = true;
            aboutDlg = new AboutDialog(AppVersion);
            aboutDlg.FormClosed += delegate
            {
                aboutDlg = null;
                menuOpen = false;
            };
            aboutDlg.Show();
            aboutDlg.Activate();
        }

        public void HidePanel()
        {
            uiTimer.Stop();
            sampler.FastMode = false;
            hoverRow = -1;
            Hide();
        }

        public void ShowNearTray()
        {
            Cooling.RefreshActivePlan();
            sampler.FastMode = true;
            lastVersion = -1;
            UpdateData();
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int x = wa.Right - Width - 8;
            int y = wa.Bottom - Height - 8;
            if (y < wa.Top + 4) y = wa.Top + 4;
            Location = new Point(x, y);
            shownAtTick = Environment.TickCount;
            uiTimer.Start();
            Show();
            Activate();
            Invalidate();
        }
    }

    public class TrayContext : ApplicationContext
    {
        private NotifyIcon niCpu;
        private NotifyIcon niGpu;
        private Flyout flyout;
        private Sampler sampler;
        private System.Windows.Forms.Timer trayTimer;
        private Icon cpuIcon;
        private Icon gpuIcon;
        private string lastCpuKey = "";
        private string lastGpuKey = "";
        private bool admin;
        private ContextMenuStrip menu;
        private ToolStripMenuItem miCool;
        private ToolStripMenuItem miPlans;
        private ToolStripMenuItem miAutoCool;
        private ToolStripMenuItem miShowGpu;
        private ToolStripMenuItem miHeatAlert;
        private ToolStripMenuItem miStartup;
        private int hotCount;
        private int coolCount;
        private int battCount;
        private int acCount;
        private int alertHotCount;
        private int lastAlertTick;
        private bool alertFiredOnce;

        private static readonly Font TileFont2 = new Font("Segoe UI", 17.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        private static readonly Font TileFont3 = new Font("Segoe UI", 12.5f, FontStyle.Bold, GraphicsUnit.Pixel);
        private static readonly SolidBrush TileTextBrush = new SolidBrush(Color.FromArgb(14, 16, 20));
        private static readonly Pen TileEdgePen = new Pen(Color.FromArgb(65, 0, 0, 0), 1f);
        private static readonly StringFormat TileSf = new StringFormat(StringFormatFlags.NoWrap)
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center
        };

        public TrayContext(bool admin, bool showPopup)
        {
            this.admin = admin;
            AppSettings.Load();
            sampler = new Sampler();
            sampler.Start();

            flyout = new Flyout(sampler, admin);

            menu = new ContextMenuStrip();
            menu.Renderer = new DarkMenuRenderer();
            menu.ShowImageMargin = true;
            menu.BackColor = Color.FromArgb(24, 27, 33);
            menu.ForeColor = Color.FromArgb(232, 237, 245);
            menu.Font = new Font("Segoe UI", 9f);
            flyout.AttachMenu(menu);

            ToolStripMenuItem miOpen = new ToolStripMenuItem("Open Clocknip");
            miOpen.Font = new Font(miOpen.Font, FontStyle.Bold);
            miOpen.ForeColor = Color.FromArgb(240, 243, 248);
            miOpen.Click += delegate { ToggleFlyout(); };

            miCool = new ToolStripMenuItem("Cooling Mode");
            miCool.Click += delegate
            {
                bool ok = Cooling.Set(!Cooling.IsOn);
                if (!ok) MessageBox.Show("Could not change the power plan. Try running as administrator.", "Clocknip");
                flyout.Invalidate();
            };

            miPlans = new ToolStripMenuItem("Power Plan");
            miAutoCool = new ToolStripMenuItem("Auto-Cooling");
            BuildAutoCoolMenu();

            miShowGpu = new ToolStripMenuItem("Show GPU Tray Icon");
            miShowGpu.Click += delegate
            {
                AppSettings.ShowGpuTray = !AppSettings.ShowGpuTray;
                AppSettings.Save();
                if (!AppSettings.ShowGpuTray) niGpu.Visible = false;
                else UpdateTrayIcons(true);
            };

            ToolStripMenuItem miDark = new ToolStripMenuItem("Dark Mode");
            miDark.Click += delegate
            {
                AppSettings.DarkMode = !AppSettings.DarkMode;
                AppSettings.Save();
                flyout.ApplyTheme();
                ApplyMenuTheme();
            };

            miHeatAlert = new ToolStripMenuItem("Heat Alerts (>= 85°C)");
            miHeatAlert.Click += delegate
            {
                AppSettings.HeatAlert = !AppSettings.HeatAlert;
                AppSettings.Save();
            };

            miStartup = new ToolStripMenuItem("Start with Windows");
            miStartup.Click += delegate
            {
                bool next = !AppSettings.GetStartWithWindows();
                if (!AppSettings.SetStartWithWindows(next))
                    MessageBox.Show("Could not update startup setting.", "Clocknip");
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
            ToolStripMenuItem miAbout = new ToolStripMenuItem("About Clocknip");
            miAbout.Click += delegate { flyout.ShowAbout(); };
            ToolStripMenuItem miExit = new ToolStripMenuItem("Exit");
            miExit.Click += delegate { ExitThread(); };

            menu.Items.Add(miOpen);
            menu.Items.Add(miCool);
            menu.Items.Add(miPlans);
            menu.Items.Add(miAutoCool);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miShowGpu);
            menu.Items.Add(miDark);
            menu.Items.Add(miHeatAlert);
            menu.Items.Add(miStartup);
            if (miAdmin != null) menu.Items.Add(miAdmin);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miAbout);
            menu.Items.Add(miExit);

            menu.Opening += delegate
            {
                Cooling.RefreshActivePlan();
                miCool.Text = "Cooling Mode: " + (Cooling.IsOn ? "ON" : "OFF");
                miShowGpu.Checked = AppSettings.ShowGpuTray;
                miDark.Checked = AppSettings.DarkMode;
                miHeatAlert.Checked = AppSettings.HeatAlert;
                miStartup.Checked = AppSettings.GetStartWithWindows();
                RebuildPlanSubmenu();
                UpdateAutoCoolChecks();
                ApplyMenuTheme();
            };

            niCpu = new NotifyIcon();
            niCpu.ContextMenuStrip = menu;
            niCpu.Text = "Clocknip CPU";
            niCpu.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ToggleFlyout();
            };

            niGpu = new NotifyIcon();
            niGpu.ContextMenuStrip = menu;
            niGpu.Text = "Clocknip GPU";
            niGpu.Visible = false;
            niGpu.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ToggleFlyout();
            };

            UpdateTrayIcons(true);
            niCpu.Visible = true;

            trayTimer = new System.Windows.Forms.Timer();
            trayTimer.Interval = 1000;
            trayTimer.Tick += delegate { UpdateTrayIcons(false); };
            trayTimer.Start();
            if (showPopup) flyout.ShowNearTray();
        }

        private void ApplyMenuTheme()
        {
            ToolStripRenderer r = AppSettings.DarkMode
                ? (ToolStripRenderer)new DarkMenuRenderer()
                : (ToolStripRenderer)new ToolStripProfessionalRenderer();
            menu.Renderer = r;
            StyleDropDown(menu);
        }

        private static void StyleDropDown(ToolStripDropDown dd)
        {
            bool dark = AppSettings.DarkMode;
            dd.BackColor = dark ? Color.FromArgb(24, 27, 33) : Color.White;
            dd.ForeColor = dark ? Color.FromArgb(232, 237, 245) : Color.FromArgb(28, 30, 34);
            for (int i = 0; i < dd.Items.Count; i++)
            {
                ToolStripItem it = dd.Items[i];
                it.ForeColor = dd.ForeColor;
                ToolStripMenuItem mi = it as ToolStripMenuItem;
                if (mi != null && mi.HasDropDownItems)
                {
                    mi.DropDown.Renderer = dd.Renderer;
                    StyleDropDown(mi.DropDown);
                }
            }
        }

        private class DarkMenuColorTable : ProfessionalColorTable
        {
            private static readonly Color Bg = Color.FromArgb(24, 27, 33);
            private static readonly Color Hover = Color.FromArgb(40, 46, 58);
            private static readonly Color Bd = Color.FromArgb(56, 64, 78);
            public override Color ToolStripDropDownBackground { get { return Bg; } }
            public override Color ImageMarginGradientBegin { get { return Bg; } }
            public override Color ImageMarginGradientMiddle { get { return Bg; } }
            public override Color ImageMarginGradientEnd { get { return Bg; } }
            public override Color MenuBorder { get { return Bd; } }
            public override Color MenuItemBorder { get { return Hover; } }
            public override Color MenuItemSelected { get { return Hover; } }
            public override Color SeparatorDark { get { return Color.FromArgb(44, 50, 62); } }
            public override Color SeparatorLight { get { return Bg; } }
            public override Color CheckBackground { get { return Color.FromArgb(34, 64, 96); } }
            public override Color CheckSelectedBackground { get { return Color.FromArgb(44, 84, 128); } }
        }

        private class DarkMenuRenderer : ToolStripProfessionalRenderer
        {
            public DarkMenuRenderer() : base(new DarkMenuColorTable()) { this.RoundedEdges = true; }
            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = e.Item.Enabled ? Color.FromArgb(232, 237, 245) : Color.FromArgb(120, 128, 142);
                base.OnRenderItemText(e);
            }
            protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
            {
                e.ArrowColor = Color.FromArgb(154, 164, 180);
                base.OnRenderArrow(e);
            }
            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
            {
                Rectangle r = new Rectangle(e.ImageRectangle.X + 2, e.ImageRectangle.Y + 2, e.ImageRectangle.Width - 4, e.ImageRectangle.Height - 4);
                using (SolidBrush bg = new SolidBrush(Color.FromArgb(36, 78, 124)))
                using (Pen p = new Pen(Color.FromArgb(118, 198, 255), 1.8f))
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    e.Graphics.FillRectangle(bg, r);
                    e.Graphics.DrawLines(p, new Point[] {
                        new Point(r.X + 3, r.Y + r.Height / 2),
                        new Point(r.X + r.Width / 2 - 1, r.Bottom - 4),
                        new Point(r.Right - 3, r.Y + 4)
                    });
                }
            }
        }

        private void BuildAutoCoolMenu()
        {
            miAutoCool.DropDownItems.Clear();
            AddAutoCoolItem("Off", 0);
            AddAutoCoolItem("On >= 55°C (auto off <= 45°C)", 55);
            AddAutoCoolItem("On >= 75°C (auto off <= 65°C)", 75);
            AddAutoCoolItem("On >= 80°C (auto off <= 70°C)", 80);
            AddAutoCoolItem("On >= 85°C (auto off <= 75°C)", 85);
            miAutoCool.DropDownItems.Add(new ToolStripSeparator());
            AddAutoCoolItem("On Battery", -1);
        }

        private void AddAutoCoolItem(string text, int mode)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(text);
            item.Tag = mode;
            item.Click += delegate
            {
                AppSettings.AutoCoolMode = mode;
                hotCount = coolCount = battCount = acCount = 0;
                AppSettings.Save();
            };
            miAutoCool.DropDownItems.Add(item);
        }

        private void UpdateAutoCoolChecks()
        {
            for (int i = 0; i < miAutoCool.DropDownItems.Count; i++)
            {
                ToolStripMenuItem item = miAutoCool.DropDownItems[i] as ToolStripMenuItem;
                if (item != null && item.Tag is int)
                    item.Checked = ((int)item.Tag) == AppSettings.AutoCoolMode;
            }
        }

        private void RebuildPlanSubmenu()
        {
            miPlans.DropDownItems.Clear();
            List<Cooling.PowerPlanInfo> plans = Cooling.ListPlans();
            if (plans.Count == 0)
            {
                ToolStripMenuItem empty = new ToolStripMenuItem("(No plans found)");
                empty.Enabled = false;
                miPlans.DropDownItems.Add(empty);
                return;
            }
            for (int i = 0; i < plans.Count; i++)
            {
                Cooling.PowerPlanInfo pi = plans[i];
                ToolStripMenuItem item = new ToolStripMenuItem(pi.Name);
                item.Checked = string.Equals(pi.Guid, Cooling.ActivePlanGuid, StringComparison.OrdinalIgnoreCase);
                item.Click += delegate
                {
                    if (!Cooling.SwitchToPlan(pi.Guid, pi.Name))
                        MessageBox.Show("Could not switch power plan. Try running as administrator.", "Clocknip");
                    flyout.Invalidate();
                };
                miPlans.DropDownItems.Add(item);
            }
        }

        private void ToggleFlyout()
        {
            if (flyout.Visible) flyout.HidePanel();
            else flyout.ShowNearTray();
        }

        private volatile bool autoSwitchBusy;

        private void ApplyAutoCooling(bool on)
        {
            if (autoSwitchBusy) return;
            autoSwitchBusy = true;
            Cooling.IsOn = on;
            Cooling.ActivePlanName = on ? "Clocknip" : "Restoring...";
            if (flyout.Visible) flyout.Invalidate();
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { Cooling.Set(on); }
                catch { }
                autoSwitchBusy = false;
                try
                {
                    if (!flyout.IsDisposed && flyout.IsHandleCreated)
                        flyout.BeginInvoke((MethodInvoker)delegate { if (flyout.Visible) flyout.Invalidate(); });
                }
                catch { }
            });
        }

        private void CheckAutomation(Reading r)
        {
            int mode = AppSettings.AutoCoolMode;
            if (mode > 0 && !double.IsNaN(r.CpuTemp))
            {
                if (!Cooling.IsOn)
                {
                    coolCount = 0;
                    if (r.CpuTemp >= mode) hotCount++;
                    else hotCount = 0;
                    if (hotCount >= 2)
                    {
                        hotCount = 0;
                        ApplyAutoCooling(true);
                    }
                }
                else
                {
                    hotCount = 0;
                    if (r.CpuTemp <= mode - 10) coolCount++;
                    else coolCount = 0;
                    if (coolCount >= 3)
                    {
                        coolCount = 0;
                        ApplyAutoCooling(false);
                    }
                }
            }
            else if (mode == -1)
            {
                if (!r.OnAc)
                {
                    acCount = 0;
                    battCount++;
                    if (battCount >= 2 && !Cooling.IsOn)
                    {
                        ApplyAutoCooling(true);
                    }
                }
                else
                {
                    battCount = 0;
                    acCount++;
                    if (acCount >= 2 && Cooling.IsOn)
                    {
                        ApplyAutoCooling(false);
                    }
                }
            }

            if (AppSettings.HeatAlert)
            {
                bool hotCpu = !double.IsNaN(r.CpuTemp) && r.CpuTemp >= 85;
                bool hotGpu = !double.IsNaN(r.GpuTemp) && r.GpuTemp >= 85;
                if (hotCpu || hotGpu)
                {
                    alertHotCount++;
                    int now = Environment.TickCount;
                    if (alertHotCount >= 3 && (!alertFiredOnce || unchecked(now - lastAlertTick) >= 120000))
                    {
                        alertFiredOnce = true;
                        lastAlertTick = now;
                        string msg = hotCpu
                            ? "CPU reached " + Math.Round(r.CpuTemp).ToString("0", CultureInfo.CurrentCulture) + "°C."
                            : r.GpuLabel + " reached " + Math.Round(r.GpuTemp).ToString("0", CultureInfo.CurrentCulture) + "°C.";
                        if (!Cooling.IsOn) msg += " Consider enabling Cooling Mode.";
                        try { niCpu.ShowBalloonTip(5000, "Clocknip Heat Alert", msg, ToolTipIcon.Warning); } catch { }
                    }
                }
                else alertHotCount = 0;
            }
        }

        private static void CpuTileColors(double t, out Color bg, out Color bar)
        {
            if (double.IsNaN(t)) { bg = Color.FromArgb(190, 198, 210); bar = Color.FromArgb(95, 105, 120); return; }
            if (t < 60) { bg = Color.FromArgb(138, 208, 255); bar = Color.FromArgb(20, 110, 210); return; }
            if (t < 78) { bg = Color.FromArgb(255, 184, 126); bar = Color.FromArgb(210, 96, 12); return; }
            bg = Color.FromArgb(255, 122, 114);
            bar = Color.FromArgb(186, 28, 22);
        }

        private static void GpuTileColors(double t, out Color bg, out Color bar)
        {
            if (double.IsNaN(t)) { bg = Color.FromArgb(190, 198, 210); bar = Color.FromArgb(95, 105, 120); return; }
            if (t < 60) { bg = Color.FromArgb(186, 234, 132); bar = Color.FromArgb(62, 146, 26); return; }
            if (t < 78) { bg = Color.FromArgb(255, 220, 112); bar = Color.FromArgb(196, 128, 8); return; }
            bg = Color.FromArgb(255, 122, 114);
            bar = Color.FromArgb(186, 28, 22);
        }

        private void UpdateTrayIcons(bool force)
        {
            Reading r = sampler.Current;
            if (!force) CheckAutomation(r);

            // CPU tray tile
            double tc = r.CpuTemp;
            string cnum = double.IsNaN(tc) ? "--" : Math.Round(tc).ToString("0", CultureInfo.CurrentCulture);
            string ctip = double.IsNaN(tc)
                ? "Clocknip CPU: needs admin"
                : "Clocknip CPU: " + cnum + "°C (" + Flyout.TempStatus(tc) + ")";
            string ckey = cnum + "|" + Flyout.TempStatus(tc);
            if (force || ckey != lastCpuKey)
            {
                lastCpuKey = ckey;
                Color bg, bar;
                CpuTileColors(tc, out bg, out bar);
                Icon old = cpuIcon;
                cpuIcon = BuildTileIcon(double.IsNaN(tc) ? "--" : cnum, bg, bar, false);
                niCpu.Icon = cpuIcon;
                if (old != null) { try { old.Dispose(); } catch { } }
            }
            niCpu.Text = ctip.Length > 63 ? ctip.Substring(0, 63) : ctip;

            // GPU tray tile (shown when enabled and GPU temperature is available)
            double tg = r.GpuTemp;
            if (!AppSettings.ShowGpuTray || double.IsNaN(tg))
            {
                if (niGpu.Visible) niGpu.Visible = false;
                return;
            }
            string gnum = Math.Round(tg).ToString("0", CultureInfo.CurrentCulture);
            string glabel = string.IsNullOrEmpty(r.GpuLabel) ? "GPU" : r.GpuLabel;
            string gtip = "Clocknip " + glabel + ": " + gnum + "°C (" + Flyout.TempStatus(tg) + ")";
            string gkey = gnum + "|" + Flyout.TempStatus(tg);
            if (force || gkey != lastGpuKey)
            {
                lastGpuKey = gkey;
                Color bg, bar;
                GpuTileColors(tg, out bg, out bar);
                Icon old = gpuIcon;
                gpuIcon = BuildTileIcon(gnum, bg, bar, true);
                niGpu.Icon = gpuIcon;
                if (old != null) { try { old.Dispose(); } catch { } }
            }
            niGpu.Text = gtip.Length > 63 ? gtip.Substring(0, 63) : gtip;
            if (!niGpu.Visible) niGpu.Visible = true;
        }

        public static Icon BuildTileIcon(string text, Color bg, Color bar, bool isGpu)
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);

                float rad = isGpu ? 8f : 4f;
                RectangleF rect = new RectangleF(1, 1, 30, 30);
                using (GraphicsPath p = new GraphicsPath())
                {
                    float d = rad * 2f;
                    p.AddArc(rect.X, rect.Y, d, d, 180, 90);
                    p.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
                    p.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
                    p.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
                    p.CloseFigure();

                    using (SolidBrush b = new SolidBrush(bg)) g.FillPath(b, p);
                    g.SetClip(p);
                    using (SolidBrush bb = new SolidBrush(bar))
                        g.FillRectangle(bb, 1, 26, 30, 5);
                    g.ResetClip();
                    g.DrawPath(TileEdgePen, p);
                }

                Font f = text.Length <= 2 ? TileFont2 : TileFont3;
                g.DrawString(text, f, TileTextBrush, new RectangleF(0, 0, 32, 27), TileSf);

                IntPtr h = bmp.GetHicon();
                try
                {
                    using (Icon tmp = Icon.FromHandle(h))
                    {
                        return (Icon)tmp.Clone();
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
                    trayTimer.Dispose();
                    niCpu.Visible = false;
                    niGpu.Visible = false;
                    niCpu.Dispose();
                    niGpu.Dispose();
                    if (menu != null) menu.Dispose();
                    if (cpuIcon != null) cpuIcon.Dispose();
                    if (gpuIcon != null) gpuIcon.Dispose();
                    flyout.Dispose();
                    sampler.Dispose();
                    if (Cooling.IsOn) Cooling.Set(false);
                }
                catch { }
            }
            base.Dispose(disposing);
        }
    }

    internal sealed class AboutDialog : Form
    {
        private const string RepoUrl = "https://github.com/Andika-RA/clocknip";
        private const string ReleasesUrl = "https://github.com/Andika-RA/clocknip/releases";
        private const string IssuesUrl = "https://github.com/Andika-RA/clocknip/issues";

        private Image logoImg;
        private Font fName, fVer, fBody, fSmall;
        private Rectangle rClose, rRepo, rRel, rIss;
        private bool hoverClose, hoverRepo, hoverRel, hoverIss;
        private string version;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        private static bool IsDark { get { return AppSettings.DarkMode; } }
        private static Color Bg { get { return IsDark ? Color.FromArgb(19, 21, 25) : Color.FromArgb(247, 248, 250); } }
        private static Color CardBg { get { return IsDark ? Color.FromArgb(26, 29, 35) : Color.White; } }
        private static Color Border { get { return IsDark ? Color.FromArgb(43, 48, 58) : Color.FromArgb(224, 228, 235); } }
        private static Color Ink { get { return IsDark ? Color.FromArgb(240, 243, 248) : Color.FromArgb(28, 30, 34); } }
        private static Color Muted { get { return IsDark ? Color.FromArgb(138, 147, 162) : Color.FromArgb(98, 106, 120); } }
        private static readonly Color BrandOrange = Color.FromArgb(245, 130, 56);
        private static readonly Color LinkBlue = Color.FromArgb(66, 168, 255);

        public AboutDialog(string version)
        {
            this.version = version;
            this.Text = "About Clocknip";
            this.FormBorderStyle = FormBorderStyle.None;
            this.StartPosition = FormStartPosition.CenterScreen;
            this.TopMost = true;
            this.ShowInTaskbar = false;
            this.AutoScaleMode = AutoScaleMode.None;
            this.DoubleBuffered = true;
            this.KeyPreview = true;
            this.BackColor = Bg;
            this.ClientSize = new Size(364, 268);
            try { this.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            fName = new Font("Segoe UI", 13.5f, FontStyle.Bold);
            fVer = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            fBody = new Font("Segoe UI", 8.6f);
            fSmall = new Font("Segoe UI", 7.8f);

            try
            {
                using (Stream ls = typeof(AboutDialog).Assembly.GetManifestResourceStream("clocknip-logo.png"))
                {
                    if (ls != null) logoImg = Image.FromStream(ls);
                }
            }
            catch { }

            rRepo = new Rectangle(20, 146, 106, 28);
            rRel = new Rectangle(132, 146, 94, 28);
            rIss = new Rectangle(232, 146, 112, 28);
            rClose = new Rectangle(266, 224, 78, 28);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int dark = IsDark ? 1 : 0;
                DwmSetWindowAttribute(Handle, 20, ref dark, 4);
                int corner = 2;
                DwmSetWindowAttribute(Handle, 33, ref corner, 4);
                int borderCol = IsDark
                    ? ((70 << 16) | (58 << 8) | 52)
                    : ((226 << 16) | (217 << 8) | 212);
                DwmSetWindowAttribute(Handle, 34, ref borderCol, 4);
            }
            catch { }
        }

        private static GraphicsPath Round(Rectangle r, int rad)
        {
            GraphicsPath p = new GraphicsPath();
            int d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        private void DrawLinkBtn(Graphics g, Rectangle r, string text, bool hover)
        {
            using (GraphicsPath gp = Round(r, 7))
            using (SolidBrush fb = new SolidBrush(hover ? Color.FromArgb(IsDark ? 42 : 226, IsDark ? 52 : 236, IsDark ? 68 : 250) : CardBg))
            using (Pen pen = new Pen(hover ? LinkBlue : Border))
            using (SolidBrush tb = new SolidBrush(hover ? LinkBlue : Ink))
            using (StringFormat sf = new StringFormat(StringFormatFlags.NoWrap))
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.FillPath(fb, gp);
                g.DrawPath(pen, gp);
                g.DrawString(text, fSmall, tb, r, sf);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            g.Clear(Bg);

            if (logoImg != null)
                g.DrawImage(logoImg, new Rectangle(20, 20, 42, 42));

            using (SolidBrush ink = new SolidBrush(Ink))
            using (SolidBrush muted = new SolidBrush(Muted))
            using (SolidBrush accent = new SolidBrush(BrandOrange))
            using (Pen sep = new Pen(Border))
            {
                g.DrawString("Clocknip", fName, ink, 74, 18);
                g.DrawString("v" + version + "  ·  MIT License", fVer, accent, 75, 43);

                g.DrawLine(sep, 20, 78, ClientSize.Width - 20, 78);

                g.DrawString(
                    "Lightweight, free, and open-source Windows tray monitor\n" +
                    "for CPU/GPU/SSD temps, battery health, real clock speed,\n" +
                    "and dedicated Cooling Mode.",
                    fBody, ink, new RectangleF(20, 88, ClientSize.Width - 40, 52));

                DrawLinkBtn(g, rRepo, "GitHub Repo", hoverRepo);
                DrawLinkBtn(g, rRel, "Releases", hoverRel);
                DrawLinkBtn(g, rIss, "Report Issue", hoverIss);

                g.DrawString(
                    "Credits: LibreHardwareMonitor (MPL-2.0), PawnIO,\n" +
                    "and HidSharp (Apache-2.0).",
                    fSmall, muted, new RectangleF(20, 186, ClientSize.Width - 40, 34));

                g.DrawLine(sep, 20, 214, ClientSize.Width - 20, 214);
                using (StringFormat lsf = new StringFormat(StringFormatFlags.NoWrap))
                {
                    lsf.LineAlignment = StringAlignment.Center;
                    g.DrawString("Open source  ·  No PRO  ·  No subscriptions", fSmall, muted, new RectangleF(20, 224, 240, 28), lsf);
                }
            }

            using (GraphicsPath cp = Round(rClose, 7))
            using (SolidBrush cb = new SolidBrush(hoverClose ? Color.FromArgb(255, 148, 76) : BrandOrange))
            using (SolidBrush tb = new SolidBrush(Color.White))
            using (StringFormat sf = new StringFormat(StringFormatFlags.NoWrap))
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                g.FillPath(cb, cp);
                g.DrawString("Close", fVer, tb, rClose, sf);
            }
        }

        private static void OpenUrl(string url)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(url);
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch { }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (!rClose.Contains(e.Location) && !rRepo.Contains(e.Location) && !rRel.Contains(e.Location) && !rIss.Contains(e.Location))
            {
                Native.ReleaseCapture();
                Native.SendMessage(Handle, 0xA1, (IntPtr)0x2, IntPtr.Zero);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool hc = rClose.Contains(e.Location);
            bool hr = rRepo.Contains(e.Location);
            bool hl = rRel.Contains(e.Location);
            bool hi = rIss.Contains(e.Location);
            if (hc != hoverClose || hr != hoverRepo || hl != hoverRel || hi != hoverIss)
            {
                hoverClose = hc; hoverRepo = hr; hoverRel = hl; hoverIss = hi;
                Invalidate();
            }
            Cursor = (hc || hr || hl || hi) ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            if (rClose.Contains(e.Location)) Close();
            else if (rRepo.Contains(e.Location)) OpenUrl(RepoUrl);
            else if (rRel.Contains(e.Location)) OpenUrl(ReleasesUrl);
            else if (rIss.Contains(e.Location)) OpenUrl(IssuesUrl);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape) Close();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (logoImg != null) { logoImg.Dispose(); logoImg = null; }
            if (fName != null) { fName.Dispose(); fName = null; }
            if (fVer != null) { fVer.Dispose(); fVer = null; }
            if (fBody != null) { fBody.Dispose(); fBody = null; }
            if (fSmall != null) { fSmall.Dispose(); fSmall = null; }
            base.OnFormClosed(e);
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
