using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Clocknip
{
    // Reads GPU temperature from Windows WDDM driver performance data (D3DKMTQueryAdapterInfo).
    // Works without admin privileges or kernel drivers on AMD, NVIDIA, and Intel WDDM 2.4+ GPUs
    // whose driver populates D3DKMT_ADAPTER_PERFDATA.Temperature (in 0.1 C units).
    // Adapter handles, labels, and the 64-byte query buffer are cached to avoid per-second
    // enumeration and heap allocation overhead.
    internal static class D3dGpu
    {
        private const uint KMTQAITYPE_ADAPTERREGISTRYINFO = 8;
        private const uint KMTQAITYPE_ADAPTERTYPE = 15;
        private const uint KMTQAITYPE_ADAPTERPERFDATA = 62;
        private const uint ADAPTERTYPE_SOFTWARE_DEVICE = 0x4;
        private const uint ADAPTERTYPE_HYBRID_DISCRETE = 0x10;
        private const int MAX_PATH = 260;

        [StructLayout(LayoutKind.Sequential)]
        private struct LUID
        {
            public uint LowPart;
            public int HighPart;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct D3DKMT_ENUMADAPTERS2
        {
            public uint NumAdapters;
            public IntPtr pAdapters;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct D3DKMT_ADAPTERINFO
        {
            public uint hAdapter;
            public LUID AdapterLuid;
            public uint NumOfSources;
            public uint bPresentMoveRegionsPreferred;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct D3DKMT_QUERYADAPTERINFO
        {
            public uint hAdapter;
            public uint Type;
            public IntPtr pPrivateDriverData;
            public uint PrivateDriverDataSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct D3DKMT_ADAPTER_PERFDATA
        {
            public uint PhysicalAdapterIndex;
            public ulong MemoryFrequency;
            public ulong MaxMemoryFrequency;
            public ulong MaxMemoryFrequencyOC;
            public ulong MemoryBandwidth;
            public ulong PCIEBandwidth;
            public uint FanRPM;
            public uint Power;
            public uint Temperature;
            public byte PowerStateOverride;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct D3DKMT_CLOSEADAPTER
        {
            public uint hAdapter;
        }

        private class AdapterEntry
        {
            public uint Handle;
            public string Label;
            public bool IsDiscrete;
        }

        [DllImport("gdi32.dll")]
        private static extern int D3DKMTEnumAdapters2(ref D3DKMT_ENUMADAPTERS2 pData);

        [DllImport("gdi32.dll")]
        private static extern int D3DKMTQueryAdapterInfo(ref D3DKMT_QUERYADAPTERINFO pData);

        [DllImport("gdi32.dll")]
        private static extern int D3DKMTCloseAdapter(ref D3DKMT_CLOSEADAPTER pData);

        private static readonly object Sync = new object();
        private static readonly List<AdapterEntry> Adapters = new List<AdapterEntry>();
        private static IntPtr perfBuf = IntPtr.Zero;
        private static int perfSize = 0;
        private static bool initialized = false;
        private static int lastEnumTick = 0;

        private static string VendorLabel(string adapterName)
        {
            if (string.IsNullOrEmpty(adapterName)) return "GPU";
            if (adapterName.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0) return "GPU (NVIDIA)";
            if (adapterName.IndexOf("AMD", StringComparison.OrdinalIgnoreCase) >= 0 ||
                adapterName.IndexOf("Radeon", StringComparison.OrdinalIgnoreCase) >= 0) return "GPU (AMD)";
            if (adapterName.IndexOf("Intel", StringComparison.OrdinalIgnoreCase) >= 0) return "GPU (Intel)";
            return "GPU";
        }

        private static void CloseAdaptersLocked()
        {
            for (int i = 0; i < Adapters.Count; i++)
            {
                try
                {
                    D3DKMT_CLOSEADAPTER ca = new D3DKMT_CLOSEADAPTER();
                    ca.hAdapter = Adapters[i].Handle;
                    D3DKMTCloseAdapter(ref ca);
                }
                catch { }
            }
            Adapters.Clear();
        }

        private static void EnsureInitializedLocked()
        {
            if (initialized && Adapters.Count > 0) return;
            int now = Environment.TickCount;
            if (initialized && unchecked(now - lastEnumTick) < 10000) return;
            initialized = true;
            lastEnumTick = now;

            CloseAdaptersLocked();
            if (perfBuf == IntPtr.Zero)
            {
                perfSize = Marshal.SizeOf(typeof(D3DKMT_ADAPTER_PERFDATA));
                perfBuf = Marshal.AllocHGlobal(perfSize);
            }

            IntPtr buf = IntPtr.Zero;
            IntPtr tbuf = IntPtr.Zero;
            IntPtr rbuf = IntPtr.Zero;
            try
            {
                D3DKMT_ENUMADAPTERS2 ea = new D3DKMT_ENUMADAPTERS2();
                if (D3DKMTEnumAdapters2(ref ea) != 0 || ea.NumAdapters == 0 || ea.NumAdapters > 256)
                    return;

                int infoSize = Marshal.SizeOf(typeof(D3DKMT_ADAPTERINFO));
                int count = (int)ea.NumAdapters;
                buf = Marshal.AllocHGlobal(infoSize * count);
                ea.pAdapters = buf;
                if (D3DKMTEnumAdapters2(ref ea) != 0)
                    return;

                int actual = (int)Math.Min(ea.NumAdapters, (uint)count);
                int regSize = MAX_PATH * 2 * 4;
                tbuf = Marshal.AllocHGlobal(4);
                rbuf = Marshal.AllocHGlobal(regSize);

                for (int i = 0; i < actual; i++)
                {
                    D3DKMT_ADAPTERINFO info = (D3DKMT_ADAPTERINFO)Marshal.PtrToStructure(
                        IntPtr.Add(buf, i * infoSize), typeof(D3DKMT_ADAPTERINFO));

                    bool keep = false;
                    try
                    {
                        uint atype = 0;
                        Marshal.WriteInt32(tbuf, 0);
                        D3DKMT_QUERYADAPTERINFO qt = new D3DKMT_QUERYADAPTERINFO();
                        qt.hAdapter = info.hAdapter;
                        qt.Type = KMTQAITYPE_ADAPTERTYPE;
                        qt.pPrivateDriverData = tbuf;
                        qt.PrivateDriverDataSize = 4;
                        if (D3DKMTQueryAdapterInfo(ref qt) == 0)
                            atype = (uint)Marshal.ReadInt32(tbuf);

                        if ((atype & ADAPTERTYPE_SOFTWARE_DEVICE) != 0)
                            continue;

                        // Probe perfdata once to skip adapters whose driver rejects the query.
                        for (int b = 0; b < perfSize; b++) Marshal.WriteByte(perfBuf, b, 0);
                        D3DKMT_QUERYADAPTERINFO qp = new D3DKMT_QUERYADAPTERINFO();
                        qp.hAdapter = info.hAdapter;
                        qp.Type = KMTQAITYPE_ADAPTERPERFDATA;
                        qp.pPrivateDriverData = perfBuf;
                        qp.PrivateDriverDataSize = (uint)perfSize;
                        if (D3DKMTQueryAdapterInfo(ref qp) != 0)
                            continue;

                        string name = null;
                        for (int b = 0; b < regSize; b++) Marshal.WriteByte(rbuf, b, 0);
                        D3DKMT_QUERYADAPTERINFO qr = new D3DKMT_QUERYADAPTERINFO();
                        qr.hAdapter = info.hAdapter;
                        qr.Type = KMTQAITYPE_ADAPTERREGISTRYINFO;
                        qr.pPrivateDriverData = rbuf;
                        qr.PrivateDriverDataSize = (uint)regSize;
                        if (D3DKMTQueryAdapterInfo(ref qr) == 0)
                            name = Marshal.PtrToStringUni(rbuf);

                        AdapterEntry entry = new AdapterEntry();
                        entry.Handle = info.hAdapter;
                        entry.Label = VendorLabel(name);
                        entry.IsDiscrete = (atype & ADAPTERTYPE_HYBRID_DISCRETE) != 0;
                        Adapters.Add(entry);
                        keep = true;
                    }
                    finally
                    {
                        if (!keep)
                        {
                            D3DKMT_CLOSEADAPTER ca = new D3DKMT_CLOSEADAPTER();
                            ca.hAdapter = info.hAdapter;
                            D3DKMTCloseAdapter(ref ca);
                        }
                    }
                }
            }
            catch { }
            finally
            {
                if (rbuf != IntPtr.Zero) Marshal.FreeHGlobal(rbuf);
                if (tbuf != IntPtr.Zero) Marshal.FreeHGlobal(tbuf);
                if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
            }
        }

        public static bool TryGetTemperature(out double temp, out string label)
        {
            temp = double.NaN;
            label = null;
            lock (Sync)
            {
                EnsureInitializedLocked();
                if (Adapters.Count == 0 || perfBuf == IntPtr.Zero) return false;

                double discreteTemp = double.NaN, otherTemp = double.NaN;
                string discreteLabel = null, otherLabel = null;
                bool anyOk = false;

                for (int i = 0; i < Adapters.Count; i++)
                {
                    AdapterEntry entry = Adapters[i];
                    try
                    {
                        for (int b = 0; b < perfSize; b++) Marshal.WriteByte(perfBuf, b, 0);
                        D3DKMT_QUERYADAPTERINFO qp = new D3DKMT_QUERYADAPTERINFO();
                        qp.hAdapter = entry.Handle;
                        qp.Type = KMTQAITYPE_ADAPTERPERFDATA;
                        qp.pPrivateDriverData = perfBuf;
                        qp.PrivateDriverDataSize = (uint)perfSize;
                        if (D3DKMTQueryAdapterInfo(ref qp) != 0) continue;

                        anyOk = true;
                        uint rawTemp = (uint)Marshal.ReadInt32(perfBuf, 56);
                        double t = rawTemp / 10.0;
                        if (t <= 0 || t > 130) continue;

                        if (entry.IsDiscrete)
                        {
                            if (double.IsNaN(discreteTemp) || t > discreteTemp)
                            {
                                discreteTemp = t;
                                discreteLabel = entry.Label;
                            }
                        }
                        else
                        {
                            if (double.IsNaN(otherTemp) || t > otherTemp)
                            {
                                otherTemp = t;
                                otherLabel = entry.Label;
                            }
                        }
                    }
                    catch { }
                }

                if (!anyOk)
                {
                    // Driver reset or adapter change; re-enumerate on next throttled attempt.
                    CloseAdaptersLocked();
                    return false;
                }

                if (!double.IsNaN(discreteTemp))
                {
                    temp = discreteTemp;
                    label = discreteLabel;
                    return true;
                }
                if (!double.IsNaN(otherTemp))
                {
                    temp = otherTemp;
                    label = otherLabel;
                    return true;
                }
                return false;
            }
        }

        public static void Cleanup()
        {
            lock (Sync)
            {
                CloseAdaptersLocked();
                if (perfBuf != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(perfBuf);
                    perfBuf = IntPtr.Zero;
                    perfSize = 0;
                }
                initialized = false;
            }
        }
    }
}
