using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using static Native;

namespace VeniceEsp
{
    internal struct Ent
    {
        public string Name;
        public Vec3 Pos;
        public Vec3 Size;
        public float Dist;
        public float Health;
        public float MaxHealth;
        public System.Drawing.Color Team;
    }

    internal static class Engine
    {
        static int _attached;
        static IntPtr _hProc;
        static IntPtr _base;
        static IntPtr _hwnd;
        static Process _proc;
        static Thread _thread;
        static readonly object _lock = new();
        static List<Ent> _snap = new();

        public static IntPtr Base => _base;
        public static IntPtr Hwnd => _hwnd;
        public static bool Attached => Volatile.Read(ref _attached) == 1;

        public static int OriginX, OriginY, ClientW, ClientH;
        public static bool VmValid;

        public static event Action<string> Detached;

        public static Ent[] Snapshot()
        {
            lock (_lock) return _snap.ToArray();
        }

        public static bool Attach(out string msg)
        {
            if (Attached) { msg = "Already attached."; return true; }
            if (!Offsets.Ready) { msg = "Offsets not loaded yet."; return false; }

            var procs = Process.GetProcessesByName("RobloxPlayerBeta");
            if (procs.Length == 0) { msg = "Roblox is not running."; return false; }
            _proc = procs.OrderByDescending(p => p.MainWindowHandle != IntPtr.Zero).First();

            IntPtr baseAddr = IntPtr.Zero;
            try { baseAddr = _proc.MainModule.BaseAddress; }
            catch (Exception ex) { msg = "MainModule failed: " + ex.Message; return false; }

            IntPtr h = Native.OpenProcess(
                Native.PROCESS_QUERY_INFORMATION | Native.PROCESS_VM_READ, false, _proc.Id);
            if (h == IntPtr.Zero) { msg = "OpenProcess failed."; return false; }

            _hProc = h;
            Mem.H = h;
            _base = baseAddr;

            IntPtr ve = Mem.ReadPtr(baseAddr + Offsets.Get("veThis"));
            if (ve == IntPtr.Zero)
            {
                Mem.H = IntPtr.Zero;
                Native.CloseHandle(h);
                _hProc = IntPtr.Zero;
                _base = IntPtr.Zero;
                msg = "VisualEngine null — offsets likely stale, press Refresh.";
                return false;
            }

            _hwnd = FindWindow(_proc.Id);
            if (_hwnd == IntPtr.Zero)
            {
                Mem.H = IntPtr.Zero;
                Native.CloseHandle(h);
                _hProc = IntPtr.Zero;
                _base = IntPtr.Zero;
                msg = "No game window found.";
                return false;
            }

            Interlocked.Exchange(ref _attached, 1);
            _thread = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
            _thread.Start();

            _ = Offsets.RefreshAsync(_base);
            msg = "Attached.";
            return true;
        }

        public static void Detach(string reason = null)
        {
            if (Interlocked.Exchange(ref _attached, 0) == 0) return;

            var t = _thread;
            _thread = null;
            if (t != null && t.IsAlive && t != Thread.CurrentThread) t.Join(250);

            lock (_lock) _snap = new List<Ent>();
            VmValid = false;

            if (_hProc != IntPtr.Zero)
            {
                Mem.H = IntPtr.Zero;
                Native.CloseHandle(_hProc);
                _hProc = IntPtr.Zero;
            }

            _base = IntPtr.Zero;
            _hwnd = IntPtr.Zero;

            Detached?.Invoke(reason);
        }

        static IntPtr FindWindow(int pid)
        {
            IntPtr found = IntPtr.Zero;
            Native.EnumWindows((h, _) =>
            {
                Native.GetWindowThreadProcessId(h, out uint p);
                if (p == (uint)pid && Native.IsWindowVisible(h))
                {
                    found = h;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        static IntPtr Resolve(IntPtr raw)
        {
            if (raw == IntPtr.Zero) return IntPtr.Zero;
            var p = Mem.ReadPtr(raw + Offsets.Get("primitive"));
            if (p != IntPtr.Zero) return p;
            var q = Mem.ReadPtr(raw + Offsets.Get("instanceThis"));
            return q == IntPtr.Zero ? IntPtr.Zero : Mem.ReadPtr(q + Offsets.Get("primitive"));
        }

        static List<IntPtr> Children(IntPtr parent)
        {
            var result = new List<IntPtr>(32);
            if (parent == IntPtr.Zero) return result;

            IntPtr start = Mem.ReadPtr(parent + Offsets.Get("children"));
            IntPtr end = Mem.ReadPtr(parent + Offsets.Get("children") + 8);
            if (start == IntPtr.Zero || end == IntPtr.Zero || end <= start) return result;

            long count = (long)(end - start) / 16;
            if (count > 4096) count = 4096;

            for (int i = 0; i < count; i++)
            {
                IntPtr child = Mem.ReadPtr(start + i * 16);
                if (child != IntPtr.Zero) result.Add(child);
            }
            return result;
        }

        static IntPtr FindChild(IntPtr parent, string name)
        {
            foreach (var c in Children(parent))
                if (Mem.ReadStr(c + Offsets.Get("name")) == name) return c;
            return IntPtr.Zero;
        }

        static Vec3 ReadVec(IntPtr instance, string key)
        {
            var prim = Resolve(instance);
            if (prim == IntPtr.Zero) return default;
            var buf = new byte[12];
            if (!Mem.Read(prim + Offsets.Get(key), buf)) return default;
            return new Vec3(BitConverter.ToSingle(buf, 0),
                            BitConverter.ToSingle(buf, 4),
                            BitConverter.ToSingle(buf, 8));
        }

        static Vec3 CameraPos(IntPtr ve, IntPtr workspace, Vec3 localPos)
        {
            IntPtr cam = IntPtr.Zero;

            if (ve != IntPtr.Zero)
            {
                cam = Mem.ReadPtr(ve + Offsets.Get("camera"));
                if (cam == IntPtr.Zero && Offsets.Has("currentCamera") && workspace != IntPtr.Zero)
                    cam = Mem.ReadPtr(workspace + Offsets.Get("currentCamera"));
            }

            if (cam != IntPtr.Zero)
            {
                IntPtr frame = Offsets.Has("cameraCframe")
                    ? cam + Offsets.Get("cameraCframe")
                    : Offsets.Has("cameraPos") ? cam + Offsets.Get("cameraPos") : IntPtr.Zero;

                if (frame != IntPtr.Zero)
                {
                    var buf = new byte[12];
                    if (Mem.Read(frame, buf))
                    {
                        var p = new Vec3(BitConverter.ToSingle(buf, 0),
                                         BitConverter.ToSingle(buf, 4),
                                         BitConverter.ToSingle(buf, 8));
                        if (p.X != 0f || p.Y != 0f || p.Z != 0f) return p;
                    }
                }
            }

            return new Vec3(localPos.X, localPos.Y + 2f, localPos.Z);
        }

        static int Clamp(float f) => (int)MathF.Round(Math.Clamp(f, 0f, 1f) * 255f);

        static void Loop()
        {
            int iter = 0;
            var vm = new float[16];
            var vmRaw = new byte[64];

            while (Attached)
            {
                try
                {
                    if (++iter % 40 == 0 && _proc.HasExited)
                    {
                        var esp = Esp.Instance;
                        if (esp != null && esp.IsHandleCreated)
                            esp.BeginInvoke(new Action(() => Detach("Roblox closed.")));
                        return;
                    }

                    if (Offsets.Ready)
                        Tick(vm, vmRaw);
                }
                catch { }

                Thread.Sleep(6);
            }
        }

        static void Tick(float[] vm, byte[] vmRaw)
        {
            IntPtr baseAddr = _base;
            if (baseAddr == IntPtr.Zero) return;

            IntPtr ve = Mem.ReadPtr(baseAddr + Offsets.Get("veThis"));
            if (ve == IntPtr.Zero) return;

            IntPtr dm = Resolve(Mem.ReadPtr(ve + Offsets.Get("dmThis")));
            if (dm == IntPtr.Zero) return;

            IntPtr workspace = FindChild(dm, "Workspace");
            if (workspace == IntPtr.Zero) return;

            IntPtr players = FindChild(workspace, "Players");
            if (players == IntPtr.Zero) return;

            IntPtr local = FindChild(players, "LocalPlayer");
            if (local == IntPtr.Zero) return;

            IntPtr localChar = Offsets.Has("character")
                ? Mem.ReadPtr(local + Offsets.Get("character"))
                : IntPtr.Zero;
            if (localChar == IntPtr.Zero) localChar = FindChild(local, "Character");
            if (localChar == IntPtr.Zero) return;

            IntPtr localHrp = FindChild(localChar, "HumanoidRootPart");
            if (localHrp == IntPtr.Zero) return;

            Vec3 localPos = ReadVec(localHrp, "position");
            Vec3 eye = CameraPos(ve, workspace, localPos);

            if (!Mem.Read(baseAddr + Offsets.Get("vm"), vmRaw)) return;
            Buffer.BlockCopy(vmRaw, 0, vm, 0, 64);

            var client = new Native.RECT();
            if (!Native.GetClientRect(_hwnd, out client)) return;
            int w = client.Right, h = client.Bottom;
            if (w <= 0 || h <= 0) return;

            var origin = new POINT();
            if (!Native.ClientToScreen(_hwnd, ref origin)) return;

            var list = new List<Ent>(64);

            foreach (var plr in Children(players))
            {
                if (plr == local) continue;

                string name = Mem.ReadStr(plr + Offsets.Get("name"));
                if (string.IsNullOrWhiteSpace(name)) continue;

                IntPtr ch = Offsets.Has("character")
                    ? Mem.ReadPtr(plr + Offsets.Get("character"))
                    : IntPtr.Zero;
                if (ch == IntPtr.Zero) ch = FindChild(plr, "Character");
                if (ch == IntPtr.Zero) continue;

                IntPtr hrp = FindChild(ch, "HumanoidRootPart");
                if (hrp == IntPtr.Zero) continue;

                Vec3 pos = ReadVec(hrp, "position");
                if (pos.X == 0f && pos.Y == 0f && pos.Z == 0f) continue;

                float dist = (pos - eye).Len();
                if (dist > Config.MaxDistance || dist < 0.5f) continue;

                var size = ReadVec(hrp, "size");
                if (size.X <= 0f) size = new Vec3(4f, 5f, 2f);

                float hp = 100f, maxHp = 100f;
                IntPtr hum = FindChild(ch, "Humanoid");
                if (hum != IntPtr.Zero)
                {
                    hp = Mem.ReadF(hum + Offsets.Get("health"));
                    maxHp = Mem.ReadF(hum + Offsets.Get("maxHealth"));
                }

                var col = System.Drawing.Color.Lime;
                IntPtr team = Mem.ReadPtr(plr + Offsets.Get("team"));
                if (team != IntPtr.Zero)
                {
                    var c = new byte[12];
                    if (Mem.Read(team + Offsets.Get("teamColor"), c))
                        col = System.Drawing.Color.FromArgb(
                            Clamp(BitConverter.ToSingle(c, 0)),
                            Clamp(BitConverter.ToSingle(c, 4)),
                            Clamp(BitConverter.ToSingle(c, 8)));
                }

                list.Add(new Ent
                {
                    Name = name,
                    Pos = pos,
                    Size = size,
                    Dist = dist,
                    Health = hp,
                    MaxHealth = maxHp,
                    Team = col
                });
            }

            list.Sort((a, b) => a.Dist.CompareTo(b.Dist));

            OriginX = origin.X;
            OriginY = origin.Y;
            ClientW = w;
            ClientH = h;
            VmValid = true;

            lock (_lock) _snap = list;
        }
    }
}