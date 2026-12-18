// Port of locale.rs (windows-bridge/PcLocale.cs): Windows display language of the user, for example "fi-FI".
using System.Runtime.InteropServices;

namespace HardwareMonitor.Bridge;

public static class Locale
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetUserDefaultLocaleName([Out] char[] lpLocaleName, int cchLocaleName);

    public static string PcLocaleName()
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                char[] buf = new char[85];
                int n = GetUserDefaultLocaleName(buf, buf.Length);
                if (n > 1)
                {
                    int end = Array.IndexOf(buf, '\0');
                    if (end < 0) end = buf.Length;
                    if (end > 0)
                    {
                        string s = new string(buf, 0, end);
                        if (!string.IsNullOrEmpty(s)) return s;
                    }
                }
            }
            catch
            {
                // fall through to environment variables
            }
        }
        foreach (string key in new[] { "LANG", "LC_ALL", "LC_MESSAGES" })
        {
            string v = Environment.GetEnvironmentVariable(key);
            if (string.IsNullOrEmpty(v)) continue;
            v = v.Trim();
            v = TrimEndSuffix(v, ".UTF-8");
            v = TrimEndSuffix(v, ".utf8");
            if (!string.IsNullOrEmpty(v)) return v.Replace('_', '-');
        }
        return "en-US";
    }

    private static string TrimEndSuffix(string s, string suffix)
    {
        while (s.EndsWith(suffix, StringComparison.Ordinal))
        {
            s = s[..^suffix.Length];
        }
        return s;
    }
}
