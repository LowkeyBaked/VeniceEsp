using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

namespace VeniceEsp
{
    internal static class Offsets
    {
        const string PinnedBase = "https://offsets.imtheo.lol/v1/offsets/version-";
        const string LatestUrl = "https://offsets.imtheo.lol/v1/offsets/latest";

        static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
        static readonly string CacheDir =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VeniceEsp");

        static string CachePath(string v) => Path.Combine(CacheDir, $"offsets-{v}.json");

        public static volatile bool Ready;
        public static volatile string Version;

        static string _status = "No offsets loaded.";
        public static event Action<string> StatusChanged;

        public static string StatusText
        {
            get => _status;
            set { _status = value; StatusChanged?.Invoke(value); }
        }

        static volatile Dictionary<string, long> _t;

        static readonly (string Key, string Name)[] Required =
        {
            ("veThis", "VisualEngine::This"),
            ("dmThis", "DataModel::This"),
            ("vm", "ViewMatrix"),
            ("dataModel", "DataModel"),
            ("children", "Instance::Children"),
            ("name", "Instance::Name"),
            ("className", "Instance::ClassName"),
            ("primitive", "BasePart::Primitive"),
            ("position", "Primitive::Position"),
            ("size", "Primitive::Size"),
            ("health", "Humanoid::Health"),
            ("maxHealth", "Humanoid::MaxHealth"),
            ("teamColor", "Team::TeamColor"),
            ("displayName", "Player::DisplayName"),
            ("team", "Player::Team"),
            ("humanoid", "Humanoid"),
            ("character", "Player::Character"),
            ("humanoidRootPart", "HumanoidRootPart"),
            ("localPlayer", "LocalPlayer"),
            ("workspace", "Workspace"),
            ("players", "Players"),
            ("instanceThis", "Instance::This"),
            ("stringLength", "Misc::StringLength"),
            ("camera", "VisualEngine::Camera"),
        };

        static readonly (string Key, string Name)[] Optional =
        {
            ("cameraCframe", "Camera::CFrame"),
            ("cameraPos", "Camera::Position"),
            ("currentCamera", "Workspace::CurrentCamera"),
        };

        public static long Get(string k) => _t[k];
        public static bool Has(string k) => _t.ContainsKey(k);

        public static long StringLength
        {
            get { _t.TryGetValue("stringLength", out long v); return v; }
        }

        public static string DetectBuild()
        {
            try
            {
                var procs = System.Diagnostics.Process.GetProcessesByName("RobloxPlayerBeta");
                if (procs.Length > 0)
                {
                    var dir = Path.GetDirectoryName(procs[0].MainModule?.FileName ?? "");
                    if (dir != null)
                    {
                        var leaf = Path.GetFileName(dir);
                        if (leaf.StartsWith("version-")) return leaf;
                    }
                }
            }
            catch { }

            try
            {
                var root = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "Versions");
                if (Directory.Exists(root))
                {
                    var dirs = Directory.GetDirectories(root);
                    Array.Sort(dirs);
                    for (int i = dirs.Length - 1; i >= 0; i--)
                    {
                        var leaf = Path.GetFileName(dirs[i]);
                        if (leaf.StartsWith("version-")) return leaf;
                    }
                }
            }
            catch { }

            return null;
        }

        public static bool TryStartup()
        {
            var build = DetectBuild();
            if (build == null) return false;

            var cached = LoadCache(build);
            if (cached == null) return false;

            Install(cached);
            StatusText = $"Cached offsets {Version}";
            return true;
        }

        public static void Install(Dictionary<string, long> t)
        {
            _t = t;
            Ready = t != null;
        }

        public static Dictionary<string, long> Snapshot() => Ready ? _t : null;

        static Dictionary<string, long> Parse(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var t = new Dictionary<string, long>(StringComparer.Ordinal);

            string version = root.TryGetProperty("Roblox Version", out var vEl) ? vEl.GetString() : null;
            if (!root.TryGetProperty("Offsets", out var offs))
                throw new InvalidDataException("no Offsets node");

            foreach (var (key, name) in Required)
                t[key] = ReadHex(offs, name);

            foreach (var (key, name) in Optional)
            {
                if (offs.TryGetProperty(name, out var o) && o.ValueKind == JsonValueKind.String)
                {
                    long v = Convert.ToInt64(o.GetString(), 16);
                    if (v > 0 && v <= 0x40000000) t[key] = v;
                }
            }

            Version = version;
            return t;
        }

        static long ReadHex(JsonElement offs, string name)
        {
            if (!offs.TryGetProperty(name, out var el) || el.ValueKind != JsonValueKind.String)
                throw new InvalidDataException($"missing offset {name}");
            long v = Convert.ToInt64(el.GetString(), 16);
            if (v < 0 || v > 0x40000000) throw new InvalidDataException($"bad offset {name}");
            return v;
        }

        public static void SaveCache(string version, string json)
        {
            try
            {
                Directory.CreateDirectory(CacheDir);
                File.WriteAllText(CachePath(version), json);
            }
            catch { }
        }

        public static Dictionary<string, long> LoadCache(string version)
        {
            try
            {
                var p = CachePath(version);
                return File.Exists(p) ? Parse(File.ReadAllText(p)) : null;
            }
            catch { return null; }
        }

        public static string CachedVersionFor(string build)
        {
            try { return File.Exists(CachePath(build)) ? build : null; }
            catch { return null; }
        }

        public static void LoadCacheInto(string build)
        {
            var t = LoadCache(build);
            if (t != null) Install(t);
        }

        public static bool Canary(IntPtr baseAddr, IntPtr ve)
        {

        public static bool Canary(IntPtr baseAddr, IntPtr ve)
        {
            if (baseAddr == IntPtr.Zero || ve == IntPtr.Zero || !Ready) return false;
            try
            {
                var vm = new float[16];
                var raw = new byte[64];
                if (!Mem.Read(baseAddr + Get("vm"), raw)) return false;
                Buffer.BlockCopy(raw, 0, vm, 0, 64);
                if (MathF.Abs(vm[12]) + MathF.Abs(vm[13]) + MathF.Abs(vm[14]) < 1f) return false;

                var prim = Mem.ReadPtr(ve);
                if (prim == IntPtr.Zero) return false;
                var dim = new float[3];
                var db = new byte[12];
                if (!Mem.Read(prim + Get("size"), db)) return false;
                Buffer.BlockCopy(db, 0, dim, 0, 12);
                if (dim[0] < 100f) return false;
            }
            catch { return false; }
            return true;
        }

        public static async Task FetchAsync()
        {
            var build = DetectBuild();
            string url = build != null ? PinnedBase + build : LatestUrl;

            try
            {
                var json = await Http.GetStringAsync(url).ConfigureAwait(false);
                var t = Parse(json);
                SaveCache(Version ?? build ?? "latest", json);
                Install(t);
                StatusText = $"Offsets {Version} ({t.Count} keys)"
                             + (build == null ? " [latest, unpinned]" : "");
            }
            catch (Exception ex)
            {
                StatusText = $"Fetch failed: {ex.Message}";
            }
        }

        public static async Task RefreshAsync(IntPtr baseAddr)
        {
            await FetchAsync().ConfigureAwait(false);
            if (!Ready) return;

            IntPtr ve = baseAddr == IntPtr.Zero ? IntPtr.Zero : Mem.ReadPtr(baseAddr + Get("veThis"));
            var t = Snapshot();
            if (t == null || Canary(baseAddr, ve)) return;

            var prev = t;
            Install(null);
            StatusText = "Canary rejected fresh offsets; reverting.";
            await Task.Delay(50).ConfigureAwait(false);
            Install(prev);
            StatusText = $"Reverted to previous offsets {Version}";
        }
    }
}