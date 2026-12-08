using System;
using System.Runtime.InteropServices;
using System.Text;

namespace VeniceEsp
{
    internal static class Mem
    {
        public static IntPtr H;

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool ReadProcessMemory(IntPtr h, IntPtr addr, byte[] buf, int size, out IntPtr read);

        public static bool Read(IntPtr addr, byte[] buf)
        {
            if (H == IntPtr.Zero || addr == IntPtr.Zero) return false;
            return ReadProcessMemory(H, addr, buf, buf.Length, out var n) && n == buf.Length;
        }

        public static bool Read<T>(IntPtr addr, out T val) where T : unmanaged
        {
            val = default;
            int sz = Marshal.SizeOf<T>();
            var buf = new byte[sz];
            if (!Read(addr, buf)) return false;
            val = MemoryMarshal.Read<T>(buf);
            return true;
        }

        public static IntPtr ReadPtr(IntPtr addr) => Read<IntPtr>(addr, out var p) ? p : IntPtr.Zero;

        public static float ReadF(IntPtr addr) => Read<float>(addr, out var f) ? f : 0f;

        public static string ReadStr(IntPtr addr, int max = 128)
        {
            if (!Read<int>(addr + Offsets.StringLength, out int len)) return "";
            if (len <= 0) return "";

            if (len <= 15)
            {
                var buf = new byte[Math.Min(len, max)];
                return Read(addr, buf) ? Encoding.UTF8.GetString(buf) : "";
            }

            var p = ReadPtr(addr);
            if (p == IntPtr.Zero) return "";
            var big = new byte[Math.Min(len, max)];
            return Read(p, big) ? Encoding.UTF8.GetString(big) : "";
        }
    }
}