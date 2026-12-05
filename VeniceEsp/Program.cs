using System;
using System.Windows.Forms;

static class Program
{
    [STAThread]
    static void Main()
    {
        Native.SetProcessDpiAwareness(2);
        Application.Run(new Esp());
    }
}