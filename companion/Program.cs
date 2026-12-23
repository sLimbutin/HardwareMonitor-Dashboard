// Entry point and command-line options (port of main.rs).

using HardwareMonitor.Bridge;

namespace HardwareMonitor;

public sealed class Args
{
    public string DataDir;
    public string BridgeHost;
    public string Screenshot;
    public int ScreenshotDelayMs = 2500;
    public (int w, int h)? ScreenshotSize;
    public long? ExitAfterMs;
    public int? SettingsTab;
    public int? CardIdx;
    public int? PreviewProfileIdx;
    public int? EditProfileIdx;
    public int? Port;
    public bool DemoSensors;
    public string DemoGame;
    public bool NoEmbedded;
    public bool BridgeOnly;
    public bool StartInTray;
    public string BridgeDataDir;
    public string Probe;

    public static Args Parse(string[] argv)
    {
        var a = new Args();
        for (int i = 0; i < argv.Length; i++)
        {
            string key = argv[i];
            string Next()
            {
                if (i + 1 < argv.Length) return argv[++i];
                return null;
            }
            switch (key)
            {
                case "--datadir": a.DataDir = Next(); break;
                case "--bridgehost": a.BridgeHost = Next(); break;
                case "--screenshot": a.Screenshot = Next(); break;
                case "--screenshot-delay":
                    if (int.TryParse(Next(), out int sd)) a.ScreenshotDelayMs = sd; else a.ScreenshotDelayMs = 2500;
                    break;
                case "--screenshot-size":
                    {
                        string v = Next();
                        if (!string.IsNullOrEmpty(v))
                        {
                            string[] p = v.Split('x', 'X');
                            if (p.Length == 2 && int.TryParse(p[0], out int w) && int.TryParse(p[1], out int h) && w > 0 && h > 0)
                                a.ScreenshotSize = (w, h);
                        }
                        break;
                    }
                case "--exit-after":
                    if (long.TryParse(Next(), out long ea)) a.ExitAfterMs = ea;
                    break;
                case "--settings-tab":
                    if (int.TryParse(Next(), out int st)) a.SettingsTab = st;
                    break;
                case "--card":
                    if (int.TryParse(Next(), out int ci)) a.CardIdx = ci;
                    break;
                case "--preview-profile":
                    if (int.TryParse(Next(), out int pp)) a.PreviewProfileIdx = pp;
                    break;
                case "--edit-profile":
                    if (int.TryParse(Next(), out int ep)) a.EditProfileIdx = ep;
                    break;
                case "--port":
                    if (int.TryParse(Next(), out int port)) a.Port = port;
                    break;
                case "--demo-sensors": a.DemoSensors = true; break;
                case "--demo-game": a.DemoGame = Next(); break;
                case "--no-embedded": a.NoEmbedded = true; break;
                case "--bridge-only": a.BridgeOnly = true; break;
                case "--tray":
                case "--start-in-tray":
                case "--minimized": a.StartInTray = true; break;
                case "--bridge-datadir": a.BridgeDataDir = Next(); break;
                case "--probe": a.Probe = Next() ?? "probe.log"; break;
            }
        }
        return a;
    }
}

internal static class Program
{
    [STAThread]
    private static void Main(string[] argv)
    {
        Args args = Args.Parse(argv);
        if (!string.IsNullOrEmpty(args.Probe) && argv.Contains("--probe"))
        {
            try { Probe.Run(args.Probe); } catch { }
            return;
        }
        if (args.BridgeOnly)
        {
            string bdir = args.BridgeDataDir ?? BridgeServer.BridgeDataDirDefault();
            int port = args.Port ?? LoadPort(bdir);
            var srv = new BridgeServer(bdir, args.DemoSensors);
            srv.DemoGame = args.DemoGame ?? "";
            string wp = Path.Combine(bdir, "wallpaper.jpg");
            srv.WallpaperPath = File.Exists(wp) ? wp : ThemeExtra.WallpaperPath(args.DataDir ?? ThemeExtra.DataDirDefault());
            if (!srv.Start(port))
            {
                Environment.ExitCode = 2;
                return;
            }
            while (true) Thread.Sleep(3600000);
        }
        try
        {
            ApplicationConfiguration.Initialize();
            Application.AddMessageFilter(new WheelRouter());
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (_, e) => LogCrash(e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (_, e) => LogCrash(e.ExceptionObject as Exception);
            var form = new MainForm(args);
            Application.Run(form);
        }
        catch (Exception ex)
        {
            LogCrash(ex);
        }
    }

    private static int LoadPort(string bdir)
    {
        try
        {
            string p = Path.Combine(bdir, "port.txt");
            if (File.Exists(p) && int.TryParse(File.ReadAllText(p).Trim(), out int port) && port >= 1 && port <= 65535) return port;
        }
        catch { }
        return 8765;
    }

    private static void LogCrash(Exception ex)
    {
        try
        {
            string path = Path.Combine(Path.GetTempPath(), "hwmon-cs-crash.log");
            File.AppendAllText(path, DateTime.Now.ToString("s") + " " + ex + "\n\n");
        }
        catch { }
    }
}
