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
