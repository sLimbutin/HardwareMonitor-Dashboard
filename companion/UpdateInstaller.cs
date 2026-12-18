// Downloads, verifies and applies a companion update without opening a browser.

using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

namespace HardwareMonitor;

public static class UpdateInstaller
{
    public static string CurrentExePath()
    {
        try
        {
            string p = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(p)) return p;
        }
        catch { }
        try { return Process.GetCurrentProcess().MainModule?.FileName ?? ""; } catch { return ""; }
    }

    public static string CurrentInstallDir()
    {
        string exe = CurrentExePath();
        return exe.Length > 0 ? (Path.GetDirectoryName(exe) ?? "") : "";
    }

    /// True for a copy installed by HardwareMonitorCompanion-Setup.exe (it has uninstall.exe next to the app).
    public static bool IsInstalledCopy()
    {
        try
        {
            string dir = CurrentInstallDir();
            return dir.Length > 0 && File.Exists(Path.Combine(dir, "uninstall.exe")) && File.Exists(Path.Combine(dir, "HardwareMonitorCompanion.exe"));
        }
        catch { return false; }
    }

    private static bool IsAllowedUrl(string url)
    {
        if (!Uri.TryCreate(url ?? "", UriKind.Absolute, out Uri uri)) return false;
        if (uri.Scheme == Uri.UriSchemeHttps) return true;
        if (uri.Scheme == Uri.UriSchemeHttp)
        {
            // Local mock servers for tests only.
            string h = uri.Host.ToLowerInvariant();
            return uri.IsLoopback || h == "localhost" || h == "10.0.2.2";
        }
        return false;
    }

    public static async Task<string> DownloadAsync(UpdateCheckResult res, Action<long, long> progress = null, CancellationToken ct = default)
    {
        if (res == null || string.IsNullOrWhiteSpace(res.InstallerUrl)) throw new InvalidOperationException("No installer download URL");
        if (!IsAllowedUrl(res.InstallerUrl)) throw new InvalidOperationException("Invalid update URL");
        string dir = Path.Combine(Path.GetTempPath(), "HardwareMonitorUpdate");
        Directory.CreateDirectory(dir);
        string target = Path.Combine(dir, "HardwareMonitorCompanion-Setup.exe");
        string part = target + ".part";
        try { if (File.Exists(part)) File.Delete(part); } catch { }

        using var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            ConnectTimeout = TimeSpan.FromSeconds(20),
            AutomaticDecompression = DecompressionMethods.None,
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("HardwareMonitorCompanion/" + UpdateChecker.CurrentVersion());
        using HttpResponseMessage resp = await http.GetAsync(res.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) throw new InvalidOperationException("HTTP " + (int)resp.StatusCode);

        long total = resp.Content.Headers.ContentLength ?? res.InstallerSize;
        long done = 0;
        using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        using (Stream input = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        using (var file = new FileStream(part, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 81920, true))
        {
            byte[] buffer = new byte[81920];
            int read;
            while ((read = await input.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false)) > 0)
            {
                await file.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                hash.AppendData(buffer, 0, read);
                done += read;
                progress?.Invoke(done, total);
            }
            file.Flush(true);
            byte[] digest = hash.GetHashAndReset();
            long length = file.Length;
            if (length <= 0) throw new InvalidOperationException("The update file is empty");
            if (res.InstallerSize > 0 && length != res.InstallerSize) throw new InvalidOperationException("The update file has the wrong size");
            if (!string.IsNullOrEmpty(res.InstallerSha256))
            {
                string actual = Convert.ToHexString(digest).ToLowerInvariant();
                if (!actual.Equals(res.InstallerSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The update file checksum does not match");
            }
            file.Position = 0;
            int b0 = file.ReadByte(), b1 = file.ReadByte();
            if (b0 != 'M' || b1 != 'Z') throw new InvalidOperationException("The update file is not a Windows program");
        }
        File.Move(part, target, true);
        progress?.Invoke(done, Math.Max(done, total));
        return target;
    }

    private static string EscapePs(string s) => (s ?? "").Replace("'", "''");

    /// <summary>Starts a hidden helper that waits for this app to exit, runs the installer silently and starts the new app.</summary>
    public static void LaunchApplyAndExit(string installerPath)
    {
        if (!File.Exists(installerPath)) throw new FileNotFoundException("The update file is missing", installerPath);
        if (!IsInstalledCopy()) throw new InvalidOperationException("Automatic install is available only for the installed companion");
        string exe = CurrentExePath();
        string dir = CurrentInstallDir();
        string work = Path.Combine(Path.GetTempPath(), "HardwareMonitorUpdate");
        Directory.CreateDirectory(work);
        string helper = Path.Combine(work, "apply-update.ps1");
        string log = Path.Combine(work, "apply-update.log");
        try { if (File.Exists(log)) File.Delete(log); } catch { }
        int pid = Environment.ProcessId;
        string script = "$ErrorActionPreference = 'Stop'\n" +
            "$log = '" + EscapePs(log) + "'\n" +
            "function Write-Log([string]$m) { try { Add-Content -LiteralPath $log -Value ((Get-Date).ToString('s') + ' ' + $m) } catch { } }\n" +
            "try {\n" +
            "    $old = Get-Process -Id " + pid + " -ErrorAction SilentlyContinue\n" +
            "    if ($old) { try { [void]$old.WaitForExit(20000) } catch { } }\n" +
            "    $psi = New-Object System.Diagnostics.ProcessStartInfo\n" +
            "    $psi.FileName = '" + EscapePs(installerPath) + "'\n" +
            "    $psi.Arguments = '/S /dir:\"" + EscapePs(dir) + "\"'\n" +
            "    $psi.UseShellExecute = $false\n" +
            "    $psi.CreateNoWindow = $true\n" +
            "    $proc = [System.Diagnostics.Process]::Start($psi)\n" +
            "    if ($null -eq $proc) { throw 'installer did not start' }\n" +
            "    $proc.WaitForExit()\n" +
            "    Write-Log ('installer exit=' + $proc.ExitCode)\n" +
            "    if ($proc.ExitCode -eq 0 -and (Test-Path -LiteralPath '" + EscapePs(exe) + "')) {\n" +
            "        Start-Process -FilePath '" + EscapePs(exe) + "' -WorkingDirectory '" + EscapePs(dir) + "'\n" +
            "        Write-Log 'restarted'\n" +
            "    }\n" +
            "    Remove-Item -LiteralPath '" + EscapePs(installerPath) + "' -Force -ErrorAction SilentlyContinue\n" +
            "} catch {\n" +
            "    Write-Log ('error: ' + $_.Exception.Message)\n" +
            "}\n";
        File.WriteAllText(helper, script, new UTF8Encoding(true));
        var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + helper + "\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = work,
        };
        Process.Start(psi);
    }
}
