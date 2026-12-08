using System;
using System.Threading;
using System.Windows.Forms;

namespace VeniceEsp
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            using var mutex = new Mutex(true, "VeniceEsp.Single", out bool fresh);
            if (!fresh) return;

            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool proceed;
            Splash.Attach();
            try { proceed = Splash.Run(); }
            finally { Splash.Detach(); }

            if (!proceed) return;

            var esp = new Esp();
            Application.Run(new MenuForm(esp));
        }
    }
}