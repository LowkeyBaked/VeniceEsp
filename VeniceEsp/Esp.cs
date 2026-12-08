using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Policy;
using System.Windows.Forms;
using static Native;

namespace VeniceEsp
{
    internal sealed class Esp : Form
    {
        public static Esp Instance;

        readonly Timer _timer = new() { Interval = 15 };
        readonly Font _font = new("Segoe UI", 8f, FontStyle.Bold, GraphicsUnit.Point);

        IntPtr _screenDc, _memDc, _dib, _bits;
        Bitmap _bmp;
        Graphics _g;
        int _w, _h, _ox, _oy;

        public Esp()
        {
            Instance = this;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            _timer.Tick += (_, _) => Render();
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT
                            | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        public void StartRender()
        {
            Build();
            Show();
            if (_w > 0 && _h > 0)
                Native.SetWindowPos(Handle, Native.HWND_TOPMOST, _ox, _oy, _w, _h, Native.SWP_NOACTIVATE);
            _timer.Start();
        }

        public void StopRender()
        {
            _timer.Stop();
            Hide();
        }

        void Build()
        {
            Release();

            var vs = SystemInformation.VirtualScreen;
            _w = vs.Width;
            _h = vs.Height;
            _ox = vs.Left;
            _oy = vs.Top;
            if (_w <= 0 || _h <= 0) return;

            _screenDc = Native.GetDC(IntPtr.Zero);
            _memDc = Native.CreateCompatibleDC(_screenDc);

            var bmi = new Native.BITMAPINFO
            {
                bmiHeader = new Native.BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<Native.BITMAPINFOHEADER>(),
                    biWidth = _w,
                    biHeight = -_h,
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0
                }
            };

            _dib = Native.CreateDIBSection(_memDc, ref bmi, 0, out _bits, IntPtr.Zero, 0);
            if (_dib == IntPtr.Zero) return;

            Native.SelectObject(_memDc, _dib);
            _bmp = new Bitmap(_w, _h, _w * 4, PixelFormat.Format32bppPArgb, _bits);
            _g = Graphics.FromImage(_bmp);
            _g.SmoothingMode = SmoothingMode.AntiAlias;
            _g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            _g.PixelOffsetMode = PixelOffsetMode.Half;
        }

        void Release()
        {
            _g?.Dispose(); _g = null;
            _bmp?.Dispose(); _bmp = null;
            if (_dib != IntPtr.Zero) { Native.DeleteObject(_dib); _dib = IntPtr.Zero; }
            if (_memDc != IntPtr.Zero) { Native.DeleteDC(_memDc); _memDc = IntPtr.Zero; }
            if (_screenDc != IntPtr.Zero) { Native.ReleaseDC(IntPtr.Zero, _screenDc); _screenDc = IntPtr.Zero; }
        }

        void Render()
        {
            if (!IsHandleCreated || _g == null) return;

            var vs = SystemInformation.VirtualScreen;
            if (vs.Width != _w || vs.Height != _h || vs.Left != _ox || vs.Top != _oy)
            {
                Build();
                if (_w > 0 && _h > 0)
                    Native.SetWindowPos(Handle, Native.HWND_TOPMOST, _ox, _oy, _w, _h, Native.SWP_NOACTIVATE);
            }

            if (_g == null) return;

            _g.CompositingMode = CompositingMode.SourceCopy;
            _g.Clear(Color.Transparent);
            _g.CompositingMode = CompositingMode.SourceOver;

            if (Engine.Attached && Engine.VmValid && Engine.Hwnd != IntPtr.Zero)
                Draw();

            _g.Flush(FlushIntention.Sync);
            Push();
        }

        void Push()
        {
            var dst = new POINT { X = _ox, Y = _oy };
            var size = new SIZE { cx = _w, cy = _h };
            var src = new POINT();
            var blend = new BLENDFUNCTION
            {
                BlendOp = 0,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = Native.AC_SRC_ALPHA
            };

            Native.UpdateLayeredWindow(Handle, _screenDc, ref dst, ref size,
                _memDc, ref src, 0, ref blend, Native.ULW_ALPHA);
        }

        void Draw()
        {
            int gw = Engine.ClientW, gh = Engine.ClientH;
            if (gw <= 0 || gh <= 0) return;

            float ox = Engine.OriginX - _ox;
            float oy = Engine.OriginY - _oy;

            var vm = new float[16];
            var raw = new byte[64];
            if (!Mem.Read(Engine.Base + Offsets.Get("vm"), raw)) return;
            Buffer.BlockCopy(raw, 0, vm, 0, 64);

            foreach (var e in Engine.Snapshot())
            {
                float hw = e.Size.X * 0.5f + 0.2f;
                float top = e.Pos.Y + e.Size.Y * 0.5f + 1.5f;
                float bot = e.Pos.Y - e.Size.Y * 0.5f;

                Span<Vec3> corners = stackalloc Vec3[8]
                {
                    new(e.Pos.X - hw, top, e.Pos.Z - hw),
                    new(e.Pos.X + hw, top, e.Pos.Z - hw),
                    new(e.Pos.X - hw, top, e.Pos.Z + hw),
                    new(e.Pos.X + hw, top, e.Pos.Z + hw),
                    new(e.Pos.X - hw, bot, e.Pos.Z - hw),
                    new(e.Pos.X + hw, bot, e.Pos.Z - hw),
                    new(e.Pos.X - hw, bot, e.Pos.Z + hw),
                    new(e.Pos.X + hw, bot, e.Pos.Z + hw),
                };

                float minX = float.MaxValue, minY = float.MaxValue;
                float maxX = float.MinValue, maxY = float.MinValue;
                bool any = false;

                foreach (var c in corners)
                {
                    if (!W2S(c, vm, gw, gh, out float sx, out float sy)) continue;
                    any = true;
                    if (sx < minX) minX = sx;
                    if (sx > maxX) maxX = sx;
                    if (sy < minY) minY = sy;
                    if (sy > maxY) maxY = sy;
                }

                if (!any || maxX - minX < 1f || maxY - minY < 1f) continue;

                var rect = new RectangleF(minX + ox, minY + oy, maxX - minX, maxY - minY);
                using var pen = new Pen(e.Team, 1.4f);

                if (Config.DrawBox)
                    _g.DrawRectangle(pen, rect.X, rect.Y, rect.Width, rect.Height);

                if (Config.DrawHealth && e.MaxHealth > 0f)
                {
                    float frac = Math.Clamp(e.Health / e.MaxHealth, 0f, 1f);
                    float bh = rect.Height * frac;
                    using var trough = new SolidBrush(Color.FromArgb(160, 0, 0, 0));
                    using var fill = new SolidBrush(frac > 0.5f ? Color.Lime : frac > 0.25f ? Color.Gold : Color.Red);
                    _g.FillRectangle(trough, rect.X - 5f, rect.Y, 3f, rect.Height);
                    _g.FillRectangle(fill, rect.X - 5f, rect.Y + rect.Height - bh, 3f, bh);
                }

                float ty = rect.Y - 15f;
                if (ty < 2f) ty = rect.Y + 2f;

                if (Config.DrawName)
                    Shadow(e.Name, rect.X, ty, e.Team);

                if (Config.DrawDistance)
                    Shadow($"{e.Dist:0} studs", rect.X, ty + 12f, Color.White);
            }
        }

        void Shadow(string text, float x, float y, Color c)
        {
            using var back = new SolidBrush(Color.FromArgb(200, 0, 0, 0));
            using var fore = new SolidBrush(c);
            _g.DrawString(text, _font, back, x + 1f, y + 1f);
            _g.DrawString(text, _font, fore, x, y);
        }

        static bool W2S(Vec3 p, float[] vm, int w, int h, out float sx, out float sy)
        {
            sx = sy = 0f;
            float cw = vm[3] * p.X + vm[7] * p.Y + vm[11] * p.Z + vm[15];
            if (cw <= 0.01f) return false;

            float cx = vm[0] * p.X + vm[4] * p.Y + vm[8] * p.Z + vm[12];
            float cy = vm[1] * p.X + vm[5] * p.Y + vm[9] * p.Z + vm[13];

            sx = (cx / cw * 0.5f + 0.5f) * w;
            sy = (-cy / cw * 0.5f + 0.5f) * h;
            return true;
        }
    }
}