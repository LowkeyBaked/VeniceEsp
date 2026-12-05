using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;

static class O
{
    static Dictionary<string, int> _t = new();
    public static volatile bool Ready;
    public static string Status = "idle";
    public static string Build;

    public static int Get(string k) => _t[k];
    public static Dictionary<string, int> Snapshot() => Ready ? new(_t) : null;
    public static void Install(Dictionary<string, int> t) { _t = t; Ready = true; }

    static readonly string[] Required =
    {
        "FakeDataModel::Pointer", "FakeDataModel::RealDataModel",
        "VisualEngine::Pointer", "VisualEngine::ViewMatrix", "VisualEngine::Dimensions",
        "Instance::This", "Instance::NameContainer", "Instance::ChildrenStart", "Instance::ChildrenEnd",
        "Instance::ClassDescriptor", "Instance::ClassName", "Misc::StringLength",
        "DataModel::GameLoaded", "DataModel::Workspace",
        "Player::LocalPlayer", "Player::ModelInstance", "Player::TeamColor",
        "Humanoid::Health", "Humanoid::MaxHealth", "Humanoid::HumanoidRootPart",
        "BasePart::Primitive", "Primitive::Position", "Primitive::Size", "Primitive::Validate"
    };

    public static Dictionary<string, int> Parse(string json, out string version)
    {
        version = null;
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("error", out var err)) throw new Exception(err.GetString());
        if (!root.TryGetProperty("Offsets", out var offs)) throw new Exception("no Offsets node");
        version = root.GetProperty("Roblox Version").GetString();

        var flat = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var cls in offs.EnumerateObject())
            foreach (var f in cls.Value.EnumerateObject())
            {
                long v = f.Value.ValueKind == JsonValueKind.Number
                    ? f.Value.GetInt64()
                    : Convert.ToInt64(f.Value.GetString(), 16);
                if (v < 0 || v > 0x40000000) continue;
                flat[$"{cls.Name}::{f.Name}"] = (int)v;
            }

        var missing = Required.Where(k => !flat.ContainsKey(k)).ToArray();
        if (missing.Length > 0) throw new Exception("missing: " + string.Join(", ", missing));
        return flat;
    }

    public static string DetectBuild()
    {
        var proc = System.Diagnostics.Process.GetProcessesByName("RobloxPlayerBeta").FirstOrDefault();
        if (proc != null)
            try
            {
                var d = Path.GetFileName(Path.GetDirectoryName(proc.MainModule.FileName));
                if (d?.StartsWith("version-") == true) return d;
            }
            catch { }

        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "Versions");
        if (!Directory.Exists(root)) return null;
        return Directory.GetDirectories(root, "version-*")
            .Where(d => File.Exists(Path.Combine(d, "RobloxPlayerBeta.exe")))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .Select(Path.GetFileName)
            .FirstOrDefault();
    }

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(6) };

    static string CacheDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VeniceEsp");

    public static void SaveCache(string build, string json)
    {
        try { Directory.CreateDirectory(CacheDir); File.WriteAllText(Path.Combine(CacheDir, build + ".json"), json); } catch { }
    }

    public static bool LoadCache(string build, out Dictionary<string, int> table)
    {
        table = null;
        try
        {
            var p = Path.Combine(CacheDir, build + ".json");
            if (!File.Exists(p)) return false;
            table = Parse(File.ReadAllText(p), out _);
            return true;
        }
        catch { return false; }
    }

    static async Task<string> TryGet(string url)
    {
        try
        {
            using var r = await Http.GetAsync(url).ConfigureAwait(false);
            if (!r.IsSuccessStatusCode) return null;
            var s = await r.Content.ReadAsStringAsync().ConfigureAwait(false);
            return s.Length > 4_000_000 ? null : s;
        }
        catch { return null; }
    }

    public static async Task<(string json, string note)> FetchAsync(string build)
    {
        var pinned = await TryGet($"https://offsets.imtheo.lol/{build}/offsets.json").ConfigureAwait(false);
        if (pinned != null && !pinned.Contains("\"error\"")) return (pinned, "pinned");

        var latest = await TryGet("https://offsets.imtheo.lol/offsets.json").ConfigureAwait(false);
        if (latest == null) return (null, "network failed");
        try
        {
            Parse(latest, out var ver);
            return (latest, ver == build ? "latest=match" : $"latest is {ver}, build is {build}");
        }
        catch (Exception ex) { return (null, "parse fail: " + ex.Message); }
    }
}