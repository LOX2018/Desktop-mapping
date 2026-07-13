using System;
using System.IO;
using System.Windows.Forms;
using DesktopStorageManager.Config;
using DesktopStorageManager.UI;

static class Harness
{
    [STAThread]
    static void Main()
    {
        try
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.EnableVisualStyles();
            var cfg = new AppConfig();
            var form = new AppRelocationForm(cfg);
            var timer = new Timer { Interval = 1500 };
            timer.Tick += (s, e) => { timer.Stop(); form.Close(); };
            timer.Start();
            Application.Run(form);
            File.WriteAllText(@"C:\temp\reloc_result.txt", "OK: form shown without exception");
        }
        catch (Exception ex)
        {
            File.WriteAllText(@"C:\temp\reloc_result.txt", "EXCEPTION:\n" + ex);
        }
    }
}
