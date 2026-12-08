using System;
using System.Drawing;
using System.Windows.Forms;

namespace VeniceEsp
{
    internal sealed class MenuForm : Form
    {
        readonly Esp _esp;
        readonly Label _status = new();
        readonly Button _attach = new();
        readonly Button _detach = new();

        public MenuForm(Esp esp)
        {
            _esp = esp;
            Text = "Venice ESP";
            ClientSize = new Size(268, 250);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            TopMost = true;
            BackColor = Color.FromArgb(24, 24, 27);
            ForeColor = Color.Gainsboro;
            Font = new Font("Segoe UI", 9f);

            int y = 12;

            _status.SetBounds(12, y, 244, 32);
            _status.Text = Offsets.StatusText;
            _status.ForeColor = Color.Silver;
            Controls.Add(_status);
            y += 40;

            _attach.SetBounds(12, y, 118, 30);
            _attach.Text = "Attach";
            _attach.Click += OnAttach;
            Controls.Add(_attach);

            _detach.SetBounds(138, y, 118, 30);
            _detach.Text = "Detach";
            _detach.Enabled = false;
            _detach.Click += (_, _) => { Engine.Detach("Detached."); Sync(); };
            Controls.Add(_detach);
            y += 42;

            AddToggle("Box", 12, y, () => Config.DrawBox, v => Config.DrawBox = v); y += 26;
            AddToggle("Name", 12, y, () => Config.DrawName, v => Config.DrawName = v); y += 26;
            AddToggle("Distance", 12, y, () => Config.DrawDistance, v => Config.DrawDistance = v); y += 26;
            AddToggle("Health bar", 12, y, () => Config.DrawHealth, v => Config.DrawHealth = v); y += 34;

            var refresh = new Button { Text = "Refresh offsets", Bounds = new Rectangle(12, y, 244, 26) };
            refresh.Click += (_, _) =>
            {
                if (!Engine.Attached) { _status.Text = "Attach first."; return; }
                _ = Offsets.RefreshAsync(Engine.Base);
            };
            Controls.Add(refresh);

            var hint = new Label
            {
                Text = "Insert — hide/show this menu",
                ForeColor = Color.DimGray,
                Bounds = new Rectangle(12, y + 30, 244, 20)
            };
            Controls.Add(hint);

            Engine.Detached += OnDetached;
            Offsets.StatusChanged += OnStatus;

            if (!Offsets.Ready && !Offsets.TryStartup())
                _ = Offsets.FetchAsync();
        }

        void AddToggle(string label, int x, int y, Func<bool> get, Action<bool> set)
        {
            var cb = new CheckBox
            {
                Text = label,
                Bounds = new Rectangle(x, y, 200, 22),
                Checked = get(),
                ForeColor = Color.Gainsboro
            };
            cb.CheckedChanged += (_, _) => set(cb.Checked);
            Controls.Add(cb);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.RegisterHotKey(Handle, 1, 0, Native.VK_INSERT);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            Native.UnregisterHotKey(Handle, 1);
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY && m.WParam.ToInt32() == 1)
            {
                Visible = !Visible;
                if (Visible) Activate();
                return;
            }
            base.WndProc(ref m);
        }

        void OnAttach(object sender, EventArgs e)
        {
            if (Engine.Attach(out string msg))
            {
                _esp.StartRender();
                _status.Text = "Attached.";
            }
            else
            {
                _status.Text = msg;
            }
            Sync();
        }

        void OnDetached(string reason)
        {
            if (IsDisposed) return;
            BeginInvoke(new Action(() =>
            {
                _esp.StopRender();
                _status.Text = reason ?? "Detached.";
                Sync();
            }));
        }

        void OnStatus(string s)
        {
            if (IsDisposed) return;
            BeginInvoke(new Action(() => _status.Text = s));
        }

        void Sync()
        {
            _attach.Enabled = !Engine.Attached;
            _detach.Enabled = Engine.Attached;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            Engine.Detach("Closing.");
            base.OnFormClosing(e);
        }
    }
}