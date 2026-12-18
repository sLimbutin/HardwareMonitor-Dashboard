// Checks the public GitHub release feed for a newer version of Hardware Monitor.

using System.Net.Http;
using System.Text.Json.Nodes;

namespace HardwareMonitor;

public sealed class UpdateCheckResult
{
    public bool Ok;
    public bool UpdateAvailable;
    public string CurrentVersion = "";
    public string LatestVersion = "";
    public string ReleaseUrl = "";
    public string InstallerUrl = "";
    public string InstallerName = "";
    public long InstallerSize = 0;
    public string InstallerSha256 = "";
    public string LinuxUrl = "";
    public string LinuxName = "";
    public long LinuxSize = 0;
    public string LinuxSha256 = "";
    public string Error = "";
}

public static class UpdateChecker
{
    public const string Repo = "sLimbutin/HardwareMonitor-Dashboard";
    public const string ReleasesUrl = "https://github.com/" + Repo + "/releases/latest";

    public static string CurrentVersion()
    {
        Version v = typeof(UpdateChecker).Assembly.GetName().Version;
        if (v == null) return "0.0.0";
        return v.Major + "." + v.Minor + "." + Math.Max(0, v.Build);
    }

    public static async Task<UpdateCheckResult> CheckAsync(string currentVersion = null, string apiUrl = null)
    {
        var res = new UpdateCheckResult { CurrentVersion = currentVersion ?? CurrentVersion() };
        try
        {
            string url = apiUrl;
            if (string.IsNullOrWhiteSpace(url))
                url = Environment.GetEnvironmentVariable("HWM_UPDATE_API");
            if (string.IsNullOrWhiteSpace(url))
                url = "https://api.github.com/repos/" + Repo + "/releases/latest";
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("HardwareMonitorCompanion/" + res.CurrentVersion);
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            using HttpResponseMessage resp = await http.GetAsync(url).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                res.Error = "HTTP " + (int)resp.StatusCode;
                return res;
            }
            string txt = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            JsonObject o = JsonNode.Parse(txt) as JsonObject;
            string tag = o?["tag_name"]?.GetValue<string>() ?? "";
            string html = o?["html_url"]?.GetValue<string>() ?? "";
            if (tag.Trim().Length == 0)
            {
                res.Error = "No release tag";
                return res;
            }
            res.LatestVersion = tag.Trim().TrimStart('v', 'V');
            res.ReleaseUrl = html.Trim().Length > 0 ? html.Trim() : ReleasesUrl;
            if (o["assets"] is JsonArray assets)
            {
                foreach (JsonNode n in assets)
                {
                    if (n is not JsonObject a) continue;
                    string name = a["name"]?.ToString() ?? "";
                    string assetUrl = a["browser_download_url"]?.ToString() ?? "";
                    if (assetUrl.Length == 0) continue;
                    bool exact = name.Equals("HardwareMonitorCompanion-Setup.exe", StringComparison.OrdinalIgnoreCase);
                    bool setup = exact || (name.StartsWith("HardwareMonitorCompanion-Setup", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
                    bool linux = name.StartsWith("HardwareMonitorCompanion-", StringComparison.OrdinalIgnoreCase) &&
                                 name.Contains("-linux-", StringComparison.OrdinalIgnoreCase) &&
                                 name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase);
                    if (linux)
                    {
                        bool x64 = name.Contains("linux-x64", StringComparison.OrdinalIgnoreCase);
                        if (res.LinuxUrl.Length == 0 || x64)
                        {
                            res.LinuxUrl = assetUrl;
                            res.LinuxName = name;
                            res.LinuxSize = 0;
                            res.LinuxSha256 = "";
                            if (a["size"] is JsonValue lsv)
                            {
                                if (lsv.TryGetValue<long>(out long ll)) res.LinuxSize = ll;
                                else if (lsv.TryGetValue<int>(out int liv)) res.LinuxSize = liv;
                            }
                            string ldigest = a["digest"]?.ToString() ?? "";
                            if (ldigest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                                res.LinuxSha256 = ldigest.Substring(7).Trim();
                        }
                        continue;
                    }
                    if (!setup) continue;
                    if (res.InstallerUrl.Length > 0 && !exact) continue;
                    res.InstallerUrl = assetUrl;
                    res.InstallerName = name;
                    res.InstallerSize = 0;
                    res.InstallerSha256 = "";
                    if (a["size"] is JsonValue sv)
                    {
                        if (sv.TryGetValue<long>(out long l)) res.InstallerSize = l;
                        else if (sv.TryGetValue<int>(out int iv)) res.InstallerSize = iv;
                    }
                    string digest = a["digest"]?.ToString() ?? "";
                    if (digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                        res.InstallerSha256 = digest.Substring(7).Trim();
                    if (exact && res.LinuxUrl.Length > 0) break;
                }
            }
            res.UpdateAvailable = CompareVersions(res.LatestVersion, res.CurrentVersion) > 0;
            res.Ok = true;
        }
        catch (Exception ex)
        {
            res.Error = ex.Message;
        }
        return res;
    }

    public static int CompareVersions(string a, string b)
    {
        int[] pa = ParseVersion(a);
        int[] pb = ParseVersion(b);
        for (int i = 0; i < 3; i++)
        {
            int c = pa[i].CompareTo(pb[i]);
            if (c != 0) return c;
        }
        return 0;
    }

    private static int[] ParseVersion(string s)
    {
        var parts = new int[3];
        if (string.IsNullOrWhiteSpace(s)) return parts;
        string clean = s.Trim().TrimStart('v', 'V');
        int cut = clean.IndexOfAny(new[] { '-', '+', ' ' });
        if (cut >= 0) clean = clean[..cut];
        string[] bits = clean.Split('.');
        for (int i = 0; i < 3 && i < bits.Length; i++)
            int.TryParse(bits[i], out parts[i]);
        return parts;
    }
}
