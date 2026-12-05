using System;
using System.Runtime.InteropServices;
using System.Text;

static class Mem
{
    public static IntPtr H;

    public static bool Read(long addr, byte[] buf)
    {
        if (addr < 0x10000 || addr > 0x7FFFFFFFFFFF) return false;
        return Native.ReadProcessMemory(H, (IntPtr)addr, buf, buf.Length, out var n) && n.ToInt64() == buf.Length;
    }

    public static T Read<T>(long addr) where T : struct
    {
        var b = new byte[Marshal.SizeOf<T>()];
        return Read(addr, b) ? MemoryMarshal.Read<T>(b) : default;
    }

    public static float[] ReadFloats(long addr, int n)
    {
        var b = new byte[n * 4];
        if (!Read(addr, b)) return null;
        var r = new float[n];
        Buffer.BlockCopy(b, 0, r, 0, b.Length);
        return r;
    }

    public static string ReadStr(long addr)
    {
        var len = Read<int>(addr + O.Get("Misc::StringLength"));
        if (len <= 0 || len > 256) return null;
        var b = new byte[len];
        if (len <= 15) { if (!Read(addr, b)) return null; }
        else { var p = Read<long>(addr); if (!Read(p, b)) return null; }
        return Encoding.ASCII.GetString(b);
    }

    public static bool Valid(long p) => p > 0x10000 && p < 0x7FFFFFFFFFFF;

    public static long[] Children(long inst)
    {
        var b = Read<long>(inst + O.Get("Instance::ChildrenStart"));
        var e = Read<long>(inst + O.Get("Instance::ChildrenEnd"));
        if (!Valid(b) || !Valid(e) || e <= b) return Array.Empty<long>();
        int n = (int)Math.Min((e - b) / 16, 4096);
        var raw = new byte[n * 16];
        if (!Read(b, raw)) return Array.Empty<long>();
        var o = new long[n];
        for (int i = 0; i < n; i++) o[i] = BitConverter.ToInt64(raw, i * 16);
        return o;
    }

    public static long Resolve(long raw)
    {
        if (!Valid(raw)) return 0;
        var nameOff = O.Get("Instance::NameContainer");
        if (ReadStr(raw + nameOff) != null) return raw;
        var shifted = raw + O.Get("Instance::This");
        return ReadStr(shifted + nameOff) != null ? shifted : 0;
    }

    public static string ClassName(long inst)
    {
        var d = Read<long>(inst + O.Get("Instance::ClassDescriptor"));
        return Valid(d) ? ReadStr(d + O.Get("Instance::ClassName")) : null;
    }

    public static long FindChild(long parent, string name)
    {
        var nameOff = O.Get("Instance::NameContainer");
        foreach (var raw in Children(parent))
        {
            var c = Resolve(raw);
            if (c != 0 && ReadStr(c + nameOff) == name) return c;
        }
        return 0;
    }
}