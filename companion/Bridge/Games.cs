// Port of games.rs (windows-bridge/GameCatalog.cs): games that RivaTuner Statistics Server knows about.
using System.Runtime.InteropServices;
using System.Text;

namespace HardwareMonitor.Bridge;

public static class Games
{
    private static readonly IntPtr HKEY_LOCAL_MACHINE = new(unchecked((int)0x80000002u));
    private const uint KEY_READ = 0x20019;
    private const uint KEY_WOW64_64KEY = 0x0100;

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int RegOpenKeyExW(IntPtr hKey, string lpSubKey, uint ulOptions, uint samDesired, out IntPtr phkResult);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, EntryPoint = "RegQueryValueExW")]
    private static extern int RegQueryValueExW_Size(IntPtr hKey, string lpValueName, IntPtr lpReserved, out uint lpType, IntPtr lpData, ref uint lpcbData);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, EntryPoint = "RegQueryValueExW")]
    private static extern int RegQueryValueExW_Buf(IntPtr hKey, string lpValueName, IntPtr lpReserved, out uint lpType, byte[] lpData, ref uint lpcbData);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern int RegCloseKey(IntPtr hKey);

    private static string RegString(string subkey, string value)
    {
        try
        {
            int rc = RegOpenKeyExW(HKEY_LOCAL_MACHINE, subkey, 0, KEY_READ | KEY_WOW64_64KEY, out IntPtr hkey);
            if (rc != 0)
            {
                rc = RegOpenKeyExW(HKEY_LOCAL_MACHINE, subkey, 0, KEY_READ, out hkey);
            }
            if (rc != 0 || hkey == IntPtr.Zero) return "";
            try
            {
                uint cb = 0;
                if (RegQueryValueExW_Size(hkey, value, IntPtr.Zero, out _, IntPtr.Zero, ref cb) == 0 && cb > 0 && cb < 65536)
                {
                    byte[] buf = new byte[cb + 2];
                    uint cb2 = cb;
                    if (RegQueryValueExW_Buf(hkey, value, IntPtr.Zero, out _, buf, ref cb2) == 0)
                    {
                        var w = new List<char>();
                        int i = 0;
                        while (i + 1 < (int)cb2)
                        {
                            char c = (char)(buf[i] | (buf[i + 1] << 8));
                            if (c == 0) break;
                            w.Add(c);
                            i += 2;
                        }
                        return new string(w.ToArray());
                    }
                }
                return "";
            }
            finally
            {
                RegCloseKey(hkey);
            }
        }
        catch
        {
            return "";
        }
    }

    private static List<string> ProfileDirs()
    {
        var roots = new List<string>();
        foreach (string key in new[] { @"SOFTWARE\WOW6432Node\Unwinder\RTSS", @"SOFTWARE\Unwinder\RTSS" })
        {
            string d = RegString(key, "InstallDir");
            if (!string.IsNullOrEmpty(d) && !roots.Contains(d)) roots.Add(d);
        }
        string pf86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)") ?? "";
        if (!string.IsNullOrEmpty(pf86))
        {
            roots.Add(Path.Combine(pf86, "RivaTuner Statistics Server"));
        }
        string pf = Environment.GetEnvironmentVariable("ProgramFiles") ?? "";
        if (!string.IsNullOrEmpty(pf))
        {
            roots.Add(Path.Combine(pf, "RivaTuner Statistics Server"));
        }
        var dirs = new List<string>();
        foreach (string root in roots)
        {
            if (string.IsNullOrEmpty(root)) continue;
            string p = Path.Combine(root, "Profiles");
            if (Directory.Exists(p) && !dirs.Contains(p)) dirs.Add(p);
        }
        return dirs;
    }

    private static void Add(List<string> list, List<string> seen, string name)
    {
        if (string.IsNullOrEmpty(name)) return;
        string n = name.Trim();
        string file = FileName(n);
        if (!string.IsNullOrEmpty(file)) n = file;
        if (string.IsNullOrEmpty(n)) return;
        if (n.ToLowerInvariant().Contains("rtsshooks")) return;
        string low = n.ToLowerInvariant();
        if (!seen.Contains(low))
        {
            seen.Add(low);
            list.Add(n);
        }
    }

    private static string FileName(string name)
    {
        string trimmed = name.TrimEnd('\\', '/');
        int idx = trimmed.LastIndexOfAny(new[] { '\\', '/' });
        return idx >= 0 ? trimmed[(idx + 1)..] : trimmed;
    }

    public static List<string> Detect(RtssSample rtss)
    {
        var games = new List<string>();
        var seen = new List<string>();
        if (rtss == null) return games;
        if (rtss.Active) Add(games, seen, rtss.App);
        if (rtss.Apps != null)
        {
            foreach (string a in rtss.Apps) Add(games, seen, a);
        }

        var profileGames = new List<string>();
        foreach (string dir in ProfileDirs())
        {
            string[] entries;
            try
            {
                entries = Directory.GetFiles(dir);
            }
            catch
            {
                continue;
            }
            foreach (string path in entries)
            {
                try
                {
                    if (!File.Exists(path)) continue;
                    string fname = Path.GetFileName(path);
                    if (string.IsNullOrEmpty(fname)) continue;
                    if (!fname.ToLowerInvariant().EndsWith(".cfg", StringComparison.Ordinal)) continue;
                    if (fname.Length <= 4) continue;
                    string name = fname[..^4].Trim();
                    if (!name.ToLowerInvariant().EndsWith(".exe", StringComparison.Ordinal)) continue;
                    if (name.ToLowerInvariant().Contains("rtsshooks")) continue;
                    string low = name.ToLowerInvariant();
                    if (seen.Contains(low)) continue;
                    bool dup = false;
                    foreach (string g in profileGames)
                    {
                        if (g.ToLowerInvariant() == low)
                        {
                            dup = true;
                            break;
                        }
                    }
                    if (dup) continue;
                    profileGames.Add(name);
                }
                catch
                {
                    // skip unreadable entries
                }
            }
        }
        profileGames.Sort((a, b) => string.CompareOrdinal(a.ToLowerInvariant(), b.ToLowerInvariant()));
        games.AddRange(profileGames);
        return games;
    }
}
