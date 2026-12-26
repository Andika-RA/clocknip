using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace Clocknip
{
    // Reads the Intel integrated GPU temperature from the CPU's GT thermal sensor.
    // It uses the PawnIO kernel driver (via its IntelMCHBAR module, embedded as a
    // resource) to read MCHBAR register 0x59C0 (offset from TjMax) and 0x599C (TjMax).
    internal static class IntelGt
    {
        private const uint DEVICE_TYPE = 41394u << 16;
        private const int FN_NAME_LENGTH = 32;
        private const uint IOCTL_LOAD = DEVICE_TYPE | (0x821u << 2);
        private const uint IOCTL_EXEC = DEVICE_TYPE | (0x841u << 2);
        private const string ResourceName = "IntelMCHBAR.bin";

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr security,
            uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DeviceIoControl(IntPtr handle, uint code, byte[] inBuffer, int inSize,
            byte[] outBuffer, int outSize, out int returned, IntPtr overlapped);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);

        private static bool tried;
        private static bool ready;
        private static IntPtr handle = new IntPtr(-1);
        private static int tjmax = 100;

        private static void Init()
        {
            if (tried) return;
            tried = true;
            try
            {
                IntPtr h = CreateFileW("\\\\?\\GLOBALROOT\\Device\\PawnIO", 0x80000000u | 0x40000000u, 3,
                    IntPtr.Zero, 3, 0x80, IntPtr.Zero);
                if (h == new IntPtr(-1) || h == IntPtr.Zero) return;

                byte[] blob;
                using (Stream s = typeof(IntelGt).Assembly.GetManifestResourceStream(ResourceName))
                {
                    if (s == null) { CloseHandle(h); return; }
                    using (MemoryStream ms = new MemoryStream())
                    {
                        s.CopyTo(ms);
                        blob = ms.ToArray();
                    }
                }
                int ret;
                if (!DeviceIoControl(h, IOCTL_LOAD, blob, blob.Length, null, 0, out ret, IntPtr.Zero))
                {
                    CloseHandle(h);
                    return;
                }

                handle = h;
                uint tj = ReadDword(0x599C);
                int t = (int)((tj >> 16) & 0xFF);
                if (t >= 50 && t <= 130) tjmax = t;
                ready = true;
            }
            catch { }
        }

        private static uint ReadDword(uint offset)
        {
            try
            {
                byte[] input = new byte[FN_NAME_LENGTH + 8];
                byte[] name = Encoding.ASCII.GetBytes("ioctl_read_dword");
                Buffer.BlockCopy(name, 0, input, 0, Math.Min(FN_NAME_LENGTH - 1, name.Length));
                byte[] val = BitConverter.GetBytes((long)offset);
                Buffer.BlockCopy(val, 0, input, FN_NAME_LENGTH, 8);

                byte[] output = new byte[8];
                int ret;
                if (!DeviceIoControl(handle, IOCTL_EXEC, input, input.Length, output, output.Length, out ret, IntPtr.Zero))
                    return 0;
                if (ret < 4) return 0;
                return (uint)BitConverter.ToInt64(output, 0);
            }
            catch { return 0; }
        }

        public static bool TryGetTemperature(out double temp)
        {
            temp = double.NaN;
            Init();
            if (!ready) return false;
            uint reg = ReadDword(0x59C0);
            if ((reg & 0x80000000u) == 0) return false; // VALID bit
            int offset = (int)((reg >> 16) & 0xFF);
            double t = tjmax - offset;
            if (t <= 0 || t > 130) return false;
            temp = t;
            return true;
        }
    }
}
