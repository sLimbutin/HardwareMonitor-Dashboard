// Manages the Windows logon task for "Start with Windows".
using System.Diagnostics;

namespace HardwareMonitor;

public static class AutoStart
{
    public const string TaskName = "HardwareMonitorCompanion";

    public static bool IsEnabled()
    {
        return Run("/Query /TN " + TaskName, out _) == 0;
    }

    public static bool Enable(string exePath, out string error)
    {
        error = "";
        if (string.IsNullOrWhiteSpace(exePath)) { error = "App path not found"; return false; }
        string args = "/Create /F /SC ONLOGON /TN " + TaskName + " /TR \"\\\"" + exePath + "\\\" --tray\" /RL HIGHEST";
        int code = Run(args, out string output);
        if (code == 0) return true;
        error = string.IsNullOrEmpty(output) ? "schtasks failed with code " + code : output;
        return false;
    }

    public static bool Disable(out string error)
    {
        error = "";
        int code = Run("/Delete /TN " + TaskName + " /F", out string output);
        if (code == 0) return true;
        error = string.IsNullOrEmpty(output) ? "schtasks failed with code " + code : output;
        return false;
    }

    public static string StatusText()
    {
        if (!OperatingSystem.IsWindows()) return "Not available on this system";
        return IsEnabled() ? "On (starts in the tray at sign-in)" : "Off";
    }

    private static int Run(string args, out string output)
    {
        output = "";
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe", args)
            {
                CreateNoWindow = true, UseShellExecute = false,
                RedirectStandardOutput = true, RedirectStandardError = true,
            };
            using Process p = Process.Start(psi);
            if (p == null) { output = "schtasks did not start"; return -1; }
            string stdout = p.StandardOutput.ReadToEnd();
            string stderr = p.StandardError.ReadToEnd();
            bool exited = p.WaitForExit(10000);
            output = (stdout + " " + stderr).Trim();
            return exited ? p.ExitCode : -1;
        }
        catch (Exception ex)
        {
            output = ex.Message;
            return -1;
        }
    }
}
