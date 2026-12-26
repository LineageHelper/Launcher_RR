using System.IO;

namespace Launcher;

static class Program
{
    public static Mutex? Lock;

    [STAThread]
    static void Main(string[] args)
    {
        // после самообновления старый процесс может ещё закрываться
        Lock = new Mutex(false, "MyLauncher.SingleInstance");
        try { if (!Lock.WaitOne(args.Contains("--updated") ? 10000 : 0)) return; }
        catch (AbandonedMutexException) { }

        try { File.Delete(Environment.ProcessPath + ".old"); } catch { }
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(args.Contains("--autostart")));
    }
}
