// Log file and diagnostics report for troubleshooting.
using System.Text;
using HardwareMonitor.Bridge;

namespace HardwareMonitor;

public static class Diagnostics
{
    private static readonly object _lock = new();
    private static string _logPath = "";

    public static string LogPath => _logPath;
    public static string LogDir => string.IsNullOrEmpty(_logPath) ? "" : (Path.GetDirectoryName(_logPath) ?? "");

    public static void Init(string dataDir)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(dataDir)) return;
            Directory.CreateDirectory(dataDir);
            string path = Path.Combine(dataDir, "companion.log");
            try
            {
                var fi = new FileInfo(path);
                if (fi.Exists && fi.Length > 512 * 1024)
                {
                    string old = path + ".old";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(path, old);
                }
            }
            catch { }
            lock (_lock) _logPath = path;
            Write("App started v" + UpdateChecker.CurrentVersion());
        }
        catch { }
    }

    public static void Write(string message)
    {
        string path;
        lock (_lock) path = _logPath;
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            lock (_lock)
                File.AppendAllText(path, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + (message ?? "") + Environment.NewLine);
        }
        catch { }
    }

    public static string Tail(int maxLines)
    {
        string path;
        lock (_lock) path = _logPath;
        if (string.IsNullOrEmpty(path)) return "(no log file)";
        try
        {
            if (!File.Exists(path)) return "(no log entries yet)";
            string all;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var sr = new StreamReader(fs))
                all = sr.ReadToEnd();
            string[] lines = all.Replace("\r\n", "\n").Split('\n');
            int count = Math.Max(1, Math.Min(maxLines, lines.Length));
            return string.Join("\n", lines, lines.Length - count, count).TrimEnd();
        }
        catch (Exception ex) { return "(cannot read log: " + ex.Message + ")"; }
    }

    public static string BuildReport(MainForm app)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Hardware Monitor Companion v" + app.UpdateCurrentVersion);
        sb.AppendLine("Time: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        sb.AppendLine("OS: " + Environment.OSVersion.VersionString + " (" + System.Runtime.InteropServices.RuntimeInformation.OSArchitecture + ")");
        sb.AppendLine("Exe: " + (Environment.ProcessPath ?? ""));
        sb.AppendLine("Data folder: " + app.DataDir);
        sb.AppendLine("Bridge data folder: " + app.BridgeDir);
        if (app.Bridge != null)
        {
            sb.AppendLine("Bridge: " + (app.Bridge.Running ? "running on port " + app.Bridge.Port : "stopped"));
            sb.AppendLine("Tablet address: " + BridgeServer.PrimaryIp() + ":" + app.Bridge.Port);
            sb.AppendLine("Sensors: " + app.Bridge.Current().Count + " · " + app.Bridge.NativeStatus + " · " + app.Bridge.PawnioStatus + " · " + app.Bridge.FpsStatus);
            sb.AppendLine("LAN access key: " + (app.Bridge.AccessKey.Length > 0 ? "set" : "off"));
        }
        else
        {
            sb.AppendLine("Bridge: " + (string.IsNullOrEmpty(app.BridgeError) ? "external bridge mode (not started in this app)" : app.BridgeError));
        }
        sb.AppendLine("Tablet: " + (app.Device != null ? app.Device.DisplayName() + " · " + app.Device.AndroidText() + " · " + app.Device.Width + "x" + app.Device.Height : "not connected"));
        sb.AppendLine("Start with Windows: " + AutoStart.StatusText());
        sb.AppendLine("Update: current v" + app.UpdateCurrentVersion
            + (app.UpdateAvailable ? " · available v" + app.UpdateLatestVersion : "")
            + (app.UpdateInstallError.Length > 0 ? " · error: " + app.UpdateInstallError : ""));
        sb.AppendLine("Log file: " + LogPath);
        sb.AppendLine();
        sb.AppendLine("Recent log:");
        sb.AppendLine(Tail(20));
        return sb.ToString();
    }
}
