// Z32 KVM by soybean_alien
using Microsoft.Win32;

namespace Z32KVM;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        // One copy only: a second launch just exits, the first keeps living in the tray.
        using var mutex = new Mutex(true, @"Local\Z32KVM.SingleInstance", out bool first);
        if (!first) return;
        ApplicationConfiguration.Initialize();
        var form = new MainForm();
        if (args.Contains("--show")) form.RestoreFromTray();   // installer "launch" and manual testing
        Application.Run();
        GC.KeepAlive(form);
    }
}

/// <summary>"Start with Windows" via the per-user Run key (no admin needed).</summary>
static class Startup
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "Z32 KVM";

    public static bool Enabled
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(Key); return k?.GetValue(Name) != null; }
    }

    public static void Toggle()
    {
        using var k = Registry.CurrentUser.CreateSubKey(Key);
        if (Enabled) k.DeleteValue(Name, false);
        else k.SetValue(Name, $"\"{Environment.ProcessPath}\"");
    }
}
