// Lists running desktop apps (executables) for the game profile selector.
// RTSS is not used to discover games. It only reports the fullscreen app.
using System.Diagnostics;

namespace HardwareMonitor.Bridge;

public static class Games
{
    private static readonly HashSet<string> Skip = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "ApplicationFrameHost", "SearchHost", "StartMenuExperienceHost",
        "ShellExperienceHost", "TextInputHost", "LockApp", "Taskmgr", "dwm", "SystemSettings",
        "HardwareMonitorCompanion", "HardwareMonitor", "Widgets", "WidgetService",
    };

    private static string FileName(string name)
    {
        string trimmed = (name ?? "").Trim().Trim('"').TrimEnd('\\', '/');
        int idx = trimmed.LastIndexOfAny(new[] { '\\', '/' });
        return idx >= 0 ? trimmed[(idx + 1)..] : trimmed;
    }

    private static string ExeName(string processName)
    {
        string n = (processName ?? "").Trim();
        if (n.Length == 0) return "";
        if (!n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n += ".exe";
        return n;
    }

    public static List<string> RunningApps(RtssSample rtss = null)
    {
        var apps = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string name)
        {
            string n = ExeName(FileName(name));
            if (n.Length <= 4) return;
            string stem = n[..^4];
            if (Skip.Contains(stem)) return;
            if (seen.Add(n)) apps.Add(n);
        }

        try
        {
            foreach (Process p in Process.GetProcesses())
            {
                try
                {
                    if (p.Id == Environment.ProcessId) continue;
                    if (p.MainWindowHandle == IntPtr.Zero) continue;
                    Add(p.ProcessName);
                }
                catch
                {
                    // process exited or access denied
                }
                finally
                {
                    try { p.Dispose(); } catch { }
                }
            }
        }
        catch
        {
            // process list unavailable
        }

        if (rtss != null && rtss.Active && !string.IsNullOrEmpty(rtss.App)) Add(rtss.App);
        apps.Sort((a, b) => string.Compare(a, b, StringComparison.OrdinalIgnoreCase));
        return apps;
    }
}
