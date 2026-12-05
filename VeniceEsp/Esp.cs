using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

sealed class Esp : Form
{
    readonly List<Ent> _snap = new();
    readonly object _lock = new();
    IntPtr _hwnd;
    long _base;
    int _pid;
    bool _attached;
    bool _busy;

    const int WS_EX_LAYERED = 0x80000, WS_EX_TRANSPARENT = 0x20,
              WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;

    protected override CreateParams CreateParams
    {
        get { var cp = base.CreateParams; cp.ExStyle |= WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE; return cp; }
    }

    public Esp()
    {
        FormBorderStyle = FormBorderStyle.None; TopMost = true; ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual; BackColor = Color.Black; TransparencyKey = Color.Empty;
        Bounds = Screen.PrimaryScreen.WorkingArea;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        var t = new System.Windows.Forms.Timer { Interval = 16 };
        t.Tick += Tick;
        t.Start();
    }

    void Tick(object s, EventArgs e)
    {
        if ((Native.GetAsyncKeyState(0x74) & 1) != 0) _ = RefreshAsync();

        if (!_attached)
        {
            if (!TryAttach()) { O.Status = "waiting for Roblox…"; Invalidate(); return; }
            new Thread(Loop) { IsBackground = true }.Start();
            _ = RefreshAsync();
        }

        Track();
        Invalidate();
    }

    bool TryAttach()
    {
        var p = Process.GetProcessesByName("RobloxPlayerBeta").FirstOrDefault();
        if (p == null) return false;
        Mem.H = Native.OpenProcess(0x0410, false, p.Id);
        if (Mem.H == IntPtr.Zero) { O.Status = "OpenProcess failed — run as admin"; return false; }
        _pid = p.Id;
        _base = p.MainModule.BaseAddress.ToInt64();
        Native.EnumWindows((h, _) =>
        {
            Native.GetWindowThreadProcessId(h, out var pid);
            if (pid == _pid && Native.IsWindowVisible(h) && Native.GetWindowTextLength(h) > 0) { _hwnd = h; return false; }
            return true;
        }, IntPtr.Zero);
        if (_hwnd == IntPtr.Zero) return false;
        _attached = true;
        return true;
    }

    void Track()
    {
        if (_hwnd == IntPtr.Zero || !Native.GetClientRect(_hwnd, out var r)) return;
        var pt = new Native.POINT();
        Native.ClientToScreen(_hwnd, ref pt);
        var nb = new Rectangle(pt.X, pt.Y, r.R - r.L, r.B - r.T);
        if (Bounds != nb) Bounds = nb;
    }

    public async Task RefreshAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            O.Build = O.DetectBuild();
            if (O.Build == null) { O.Status = "Roblox not installed"; return; }

            if (O.LoadCache(O.Build, out var cached) && await TryApplyAsync(cached))
                O.Status = "cache " + O.Build;

            var (json, note) = await O.FetchAsync(O.Build);
            if (json == null) { O.Status = "fetch: " + note; return; }

            Dictionary<string, int> fresh;
            try { fresh = O.Parse(json, out _); }
            catch (Exception ex) { O.Status = "parse fail: " + ex.Message; return; }

            if (await TryApplyAsync(fresh))
            {
                O.SaveCache(O.Build, json);
                O.Status = $"live {O.Build} ({note})";
            }
            else O.Status = "new set failed canary, kept old";
        }
        finally { _busy = false; }
    }

    async Task<bool> TryApplyAsync(Dictionary<string, int> table)
    {
        var prev = O.Snapshot();
        O.Install(table);
        for (int i = 0; i < 3; i++)
        {
            if (Canary()) return true;
            await Task.Delay(150);
        }
        if (prev != null) O.Install(prev);
        return false;
    }

    bool Canary()
    {
        try
        {
            if (_base == 0 || !O.Ready) return false;
            var dm = DataModel();
            if (dm == 0) return false;
            var ve = Mem.Read<long>(_base + O.Get("VisualEngine::Pointer"));
            if (!Mem.Valid(ve)) return false;
            var vm = Mem.ReadFloats(ve + O.Get("VisualEngine::ViewMatrix"), 16);
            var dim = Mem.ReadFloats(ve + O.Get("VisualEngine::Dimensions"), 2);
            if (vm == null || dim == null || dim[0] < 100) return false;
            return MathF.Abs(vm[12]) + MathF.Abs(vm[13]) + MathF.Abs(vm[14]) > 1f;
        }
        catch { return false; }
    }

    long DataModel()
    {
        var fake = Mem.Read<long>(_base + O.Get("FakeDataModel::Pointer"));
        if (!Mem.Valid(fake)) return 0;
        var dm = Mem.Read<long>(fake + O.Get("FakeDataModel::RealDataModel"));
        return Mem.Valid(dm) && Mem.ClassName(dm) == "DataModel" ? dm : 0;
    }

    static bool W2S(Vec3 w, float[] m, float vw, float vh, out float sx, out float sy)
    {
        float cx = w.X * m[0] + w.Y * m[4] + w.Z * m[8] + m[12];
        float cy = w.X * m[1] + w.Y * m[5] + w.Z * m[9] + m[13];
        float cw = w.X * m[3] + w.Y * m[7] + w.Z * m[11] + m[15];
        sx = sy = 0;
        if (cw < 0.1f) return false;
        sx = vw * 0.5f * (1f + cx / cw);
        sy = vh * 0.5f * (1f - cy / cw);
        return true;
    }

    void Loop()
    {
        while (true)
        {
            Thread.Sleep(8);
            if (!O.Ready) { Thread.Sleep(100); continue; }
            var list = new List<Ent>();
            try
            {
                var dm = DataModel();
                if (dm == 0 || Mem.Read<byte>(dm + O.Get("DataModel::GameLoaded")) == 0) continue;

                var ve = Mem.Read<long>(_base + O.Get("VisualEngine::Pointer"));
                if (!Mem.Valid(ve)) continue;
                var vm = Mem.ReadFloats(ve + O.Get("VisualEngine::ViewMatrix"), 16);
                var dim = Mem.ReadFloats(ve + O.Get("VisualEngine::Dimensions"), 2);
                if (vm == null || dim == null || dim[0] < 100) continue;
                float vw = dim[0], vh = dim[1];

                var ws = Mem.Read<long>(dm + O.Get("DataModel::Workspace"));
                var players = Mem.FindChild(dm, "Players");
                if (!Mem.Valid(ws) || players == 0) continue;

                var local = Mem.Read<long>(players + O.Get("Player::LocalPlayer"));
                var localModel = Mem.Valid(local) ? Mem.Read<long>(local + O.Get("Player::ModelInstance")) : 0;
                Vec3 eye = default;
                if (Mem.Valid(localModel))
                {
                    var lh = Mem.Read<long>(localModel + O.Get("Humanoid::HumanoidRootPart"));
                    if (Mem.Valid(lh))
                    {
                        var lp = Mem.Read<long>(lh + O.Get("BasePart::Primitive"));
                        if (Mem.Valid(lp)) eye = Mem.Read<Vec3>(lp + O.Get("Primitive::Position"));
                    }
                }

                foreach (var raw in Mem.Children(players))
                {
                    var pl = Mem.Resolve(raw);
                    if (pl == 0 || pl == local || Mem.ClassName(pl) != "Player") continue;

                    var model = Mem.Read<long>(pl + O.Get("Player::ModelInstance"));
                    if (!Mem.Valid(model)) continue;
                    var hrp = Mem.Read<long>(model + O.Get("Humanoid::HumanoidRootPart"));
                    if (!Mem.Valid(hrp)) continue;
                    var prim = Mem.Read<long>(hrp + O.Get("BasePart::Primitive"));
                    if (!Mem.Valid(prim) || Mem.Read<byte>(prim + O.Get("Primitive::Validate")) == 0) continue;

                    var pos = Mem.Read<Vec3>(prim + O.Get("Primitive::Position"));
                    var size = Mem.Read<Vec3>(prim + O.Get("Primitive::Size"));
                    var hum = Mem.FindChild(model, "Humanoid");
                    if (hum == 0) continue;
                    float hp = Mem.Read<float>(hum + O.Get("Humanoid::Health"));
                    if (hp <= 0 || float.IsNaN(hp)) continue;
                    float maxHp = Math.Max(Mem.Read<float>(hum + O.Get("Humanoid::MaxHealth")), 1f);

                    float half = size.Y * 0.5f;
                    if (!W2S(new Vec3 { X = pos.X, Y = pos.Y + half + 1.5f, Z = pos.Z }, vm, vw, vh, out var hx, out var hy)) continue;
                    if (!W2S(new Vec3 { X = pos.X, Y = pos.Y - half, Z = pos.Z }, vm, vw, vh, out var bx, out var by)) continue;
                    int h = (int)(by - hy);
                    if (h < 4 || h > 3000) continue;

                    var c3 = Mem.Read<Vec3>(pl + O.Get("Player::TeamColor"));
                    var col = Color.Lime;
                    if (c3.X + c3.Y + c3.Z > 0)
                        col = Color.FromArgb(255, (int)(c3.X * 255), (int)(c3.Y * 255), (int)(c3.Z * 255));

                    list.Add(new Ent
                    {
                        X = (int)hx,
                        Y = (int)hy,
                        Top = (int)hy,
                        Bottom = (int)by,
                        W = Math.Max(h / 2, 2),
                        Name = Mem.ReadStr(pl + O.Get("Instance::NameContainer")) ?? "?",
                        Dist = (pos - eye).Length(),
                        Hp = hp,
                        MaxHp = maxHp,
                        Team = col
                    });
                }
            }
            catch { }
            lock (_lock) { _snap.Clear(); _snap.AddRange(list); }
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        using var pen = new Pen(Color.Lime, 1.5f);
        using var white = new SolidBrush(Color.White);
        using var cyan = new SolidBrush(Color.Cyan);
        using var font = new Font("Consolas", 8f);

        g.DrawString(O.Status, font, cyan, 10, 10);

        lock (_lock)
        {
            foreach (var en in _snap)
            {
                pen.Color = en.Team;
                g.DrawRectangle(pen, en.X - en.W / 2, en.Top, en.W, en.Bottom - en.Top);

                float frac = Math.Clamp(en.Hp / en.MaxHp, 0f, 1f);
                int bh = en.Bottom - en.Top;
                g.FillRectangle(Brushes.Black, en.X - en.W / 2 - 5, en.Top, 3, bh);
                g.FillRectangle(frac > 0.5f ? Brushes.Lime : frac > 0.25f ? Brushes.Orange : Brushes.Red,
                    en.X - en.W / 2 - 5, en.Bottom - (int)(bh * frac), 3, (int)(bh * frac));

                g.DrawString(en.Name, font, white, en.X - en.W / 2, en.Top - 13);
                g.DrawString($"{en.Dist:0}m", font, white, en.X - en.W / 2, en.Bottom + 1);
            }
        }
    }
}