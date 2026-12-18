// Hardware Monitor Companion for Linux: headless sensor bridge with a local web dashboard.
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using HardwareMonitor.Bridge;

namespace HardwareMonitor;

internal static class Program
{
    private static readonly string AppVersion = UpdateChecker.CurrentVersion();

    private sealed class Options
    {
        public int? Port;
        public string DataDir;
        public string LayoutFile;
        public string WallpaperFile;
        public bool DemoSensors;
        public string DemoGame = "";
        public long? ExitAfterMs;
        public bool PrintSensors;
        public string CheckUpdateApi;
        public bool CheckUpdate;
        public bool NoAutoUpdate;
        public bool Help;
        public bool Version;
    }

    private static Options ParseArgs(string[] argv)
    {
        var o = new Options();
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
                case "--port":
                    if (int.TryParse(Next(), out int port)) o.Port = port;
                    break;
                case "--bridge-datadir":
                case "--datadir":
                    o.DataDir = Next();
                    break;
                case "--layout":
                    o.LayoutFile = Next();
                    break;
                case "--wallpaper":
                    o.WallpaperFile = Next();
                    break;
                case "--demo-sensors":
                    o.DemoSensors = true;
                    break;
                case "--demo-game":
                    o.DemoGame = Next() ?? "";
                    break;
                case "--exit-after":
                    if (long.TryParse(Next(), out long ms)) o.ExitAfterMs = ms;
                    break;
                case "--print-sensors":
                    o.PrintSensors = true;
                    break;
                case "--check-update":
                    o.CheckUpdate = true;
                    break;
                case "--update-api":
                    o.CheckUpdateApi = Next();
                    break;
                case "--no-auto-update":
                    o.NoAutoUpdate = true;
                    break;
                case "--help":
                case "-h":
                    o.Help = true;
                    break;
                case "--version":
                case "-v":
                    o.Version = true;
                    break;
            }
        }
        return o;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("Hardware Monitor Companion " + AppVersion + " for Linux");
        Console.WriteLine();
        Console.WriteLine("Usage: HardwareMonitorCompanion [options]");
        Console.WriteLine();
        Console.WriteLine("  --port <n>              Bridge HTTP port (default: port.txt in the data folder, or 8765)");
        Console.WriteLine("  --bridge-datadir <dir>  Folder for tablet-layout.json, device.json, wallpaper.jpg and port.txt");
        Console.WriteLine("                          (default: $XDG_DATA_HOME/HardwareMonitorBridge or ~/.local/share/HardwareMonitorBridge)");
        Console.WriteLine("  --layout <file>         Import a layout JSON file at start");
        Console.WriteLine("  --wallpaper <file>      Share a wallpaper JPEG with the tablet");
        Console.WriteLine("  --demo-sensors          Use moving demo sensor values");
        Console.WriteLine("  --demo-game <name>      Game name shown in demo mode");
        Console.WriteLine("  --print-sensors         Read the local Linux sensors, print them and exit");
        Console.WriteLine("  --check-update          Check GitHub for a newer release and exit");
        Console.WriteLine("  --no-auto-update       Do not check for or install updates automatically at startup");
        Console.WriteLine("  --update-api <url>      Use a custom release feed URL with --check-update or automatic updates");
        Console.WriteLine("  --exit-after <ms>       Stop after the given number of milliseconds");
        Console.WriteLine("  --version               Print the version and exit");
        Console.WriteLine("  --help                  Show this help");
        Console.WriteLine();
        Console.WriteLine("Open http://127.0.0.1:<port>/ in a browser for the dashboard and layout editor.");
    }

    private static string ReadLayoutFile(string path)
    {
        string full = Path.GetFullPath(path);
        if (!File.Exists(full)) throw new FileNotFoundException("Layout file not found: " + full);
        return File.ReadAllText(full);
    }

    private static void PrintSensors()
    {
        ISensorProvider provider = SensorProviderFactory.Create();
        var sink = new Sink();
        provider.Read(sink);
        Thread.Sleep(350);
        sink = new Sink();
        bool ok = provider.Read(sink);
        Console.WriteLine("Linux sensors: " + sink.Entries.Count + " (ok=" + (ok ? "true" : "false") + ")");
        for (int i = 0; i < sink.Entries.Count; i++)
        {
            SensorEntry e = sink.Entries[i];
            double v = i < sink.Values.Count ? sink.Values[i] : 0;
            Console.WriteLine($"{e.Id}\t{v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)}\t{e.Unit}\t{e.Group}\t{e.Name}");
        }
        var top = provider.ReadTopProcesses();
        Console.WriteLine("Top CPU processes: " + string.Join(", ", top.Cpu.Select(p => p.Name + "=" + p.Value.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%")));
        Console.WriteLine("Top RAM processes: " + string.Join(", ", top.Ram.Select(p => p.Name + "=" + p.Value.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "MB")));
        if (!ok) Console.WriteLine("Error: " + provider.EngineError);
    }

    private static int LoadPort(string dataDir)
    {
        try
        {
            string p = Path.Combine(dataDir, "port.txt");
            if (File.Exists(p) && int.TryParse(File.ReadAllText(p).Trim(), out int port) && port >= 1 && port <= 65535) return port;
        }
        catch { }
        return 8765;
    }

    private static async Task<int> CheckUpdate(string apiUrl)
    {
        UpdateCheckResult res = await UpdateChecker.CheckAsync(AppVersion, apiUrl);
        if (!res.Ok)
        {
            Console.WriteLine("Update check failed: " + res.Error);
            return 1;
        }
        Console.WriteLine("Current version: " + res.CurrentVersion);
        Console.WriteLine("Latest version:  " + res.LatestVersion);
        if (res.UpdateAvailable)
        {
            Console.WriteLine("Update available: " + res.ReleaseUrl);
            if (!string.IsNullOrEmpty(res.LinuxUrl)) Console.WriteLine("Linux package: " + res.LinuxUrl);
        }
        else
        {
            Console.WriteLine("You have the latest version.");
        }
        return 0;
    }

    private static int Main(string[] argv)
    {
        Options o = ParseArgs(argv);
        if (o.Version)
        {
            Console.WriteLine("Hardware Monitor Companion " + AppVersion + " (Linux)");
            return 0;
        }
        if (o.Help)
        {
            PrintHelp();
            return 0;
        }
        if (o.CheckUpdate)
        {
            try { return CheckUpdate(o.CheckUpdateApi).GetAwaiter().GetResult(); }
            catch (Exception ex)
            {
                Console.WriteLine("Update check failed: " + ex.Message);
                return 1;
            }
        }
        if (o.PrintSensors)
        {
            try { PrintSensors(); return 0; }
            catch (Exception ex)
            {
                Console.WriteLine("Sensor read failed: " + ex.Message);
                return 1;
            }
        }

        string bridgeDataDir = string.IsNullOrWhiteSpace(o.DataDir) ? BridgeServer.BridgeDataDirDefault() : Path.GetFullPath(o.DataDir);
        int port = o.Port ?? LoadPort(bridgeDataDir);
        string defaultLayoutJson = WebUi.DefaultLayoutJson();
        var server = new BridgeServer(bridgeDataDir, o.DemoSensors);
        server.DemoGame = o.DemoGame;
        server.WebUiHtml = WebUi.Build(AppVersion, defaultLayoutJson);

        if (!string.IsNullOrWhiteSpace(o.LayoutFile))
        {
            try
            {
                string layoutJson = ReadLayoutFile(o.LayoutFile);
                if (!server.ImportLayout(layoutJson))
                {
                    Console.Error.WriteLine("Cannot import layout: " + o.LayoutFile + " is not a valid layout JSON file.");
                    return 2;
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Cannot import layout: " + ex.Message);
                return 2;
            }
        }
        else
        {
            server.SeedLayoutIfEmpty(defaultLayoutJson);
        }

        string wallpaperPath = "";
        if (!string.IsNullOrWhiteSpace(o.WallpaperFile))
        {
            try
            {
                string src = Path.GetFullPath(o.WallpaperFile);
                if (!File.Exists(src)) throw new FileNotFoundException("Wallpaper file not found: " + src);
                Directory.CreateDirectory(bridgeDataDir);
                string dest = Path.Combine(bridgeDataDir, "wallpaper.jpg");
                if (!string.Equals(src, dest, StringComparison.Ordinal)) File.Copy(src, dest, true);
                wallpaperPath = dest;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Cannot use wallpaper: " + ex.Message);
                return 2;
            }
        }
        else
        {
            string existing = Path.Combine(bridgeDataDir, "wallpaper.jpg");
            if (File.Exists(existing)) wallpaperPath = existing;
        }
        server.WallpaperPath = wallpaperPath;

        if (!server.Start(port))
        {
            Console.Error.WriteLine("Cannot start the bridge: " + server.ServerError);
            return 2;
        }

        Console.WriteLine("Hardware Monitor Companion " + AppVersion + " (Linux)");
        Console.WriteLine("Bridge:  listening on TCP port " + server.Port + " (UDP discovery 48765)");
        Console.WriteLine("Web UI:  http://127.0.0.1:" + server.Port + "/");
        Console.WriteLine("Tablet:  " + BridgeServer.PrimaryIp() + ":" + server.Port);
        Console.WriteLine("Data:    " + bridgeDataDir);
        Console.WriteLine("Sensors: " + (o.DemoSensors ? "demo values" : "Linux /proc and /sys"));
        Console.WriteLine("Press Ctrl+C to stop.");
        Console.Out.Flush();

        var stop = new ManualResetEventSlim(false);
        Console.CancelKeyPress += (s, e) =>
        {
            e.Cancel = true;
            stop.Set();
        };
        AppDomain.CurrentDomain.ProcessExit += (s, e) =>
        {
            try { server.Stop(); } catch { }
        };
        if (!o.DemoSensors && !o.ExitAfterMs.HasValue && !o.NoAutoUpdate && !LinuxUpdateInstaller.IsDisabledByEnv())
            LinuxUpdateInstaller.Start(AppVersion, o.CheckUpdateApi, argv, () => stop.Set());
        try
        {
            using PosixSignalRegistration sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx =>
            {
                ctx.Cancel = true;
                stop.Set();
            });
            using PosixSignalRegistration sigint = PosixSignalRegistration.Create(PosixSignal.SIGINT, ctx =>
            {
                ctx.Cancel = true;
                stop.Set();
            });
            if (o.ExitAfterMs.HasValue) stop.Wait((int)Math.Clamp(o.ExitAfterMs.Value, 1, int.MaxValue));
            else stop.Wait();
        }
        catch
        {
            if (o.ExitAfterMs.HasValue) stop.Wait((int)Math.Clamp(o.ExitAfterMs.Value, 1, int.MaxValue));
            else stop.Wait();
        }
        server.Stop();
        return 0;
    }
}
