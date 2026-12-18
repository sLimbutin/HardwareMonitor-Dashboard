// Automatic update download, verification and restart for the Linux companion.
using System.Buffers.Binary;
using System.Diagnostics;
using System.Formats.Tar;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

namespace HardwareMonitor;

public static class LinuxUpdateInstaller
{
    private const long MaxArchiveBytes = 200L * 1024 * 1024;
    private const long MaxBinaryBytes = 256L * 1024 * 1024;
    private const string BinaryName = "HardwareMonitorCompanion";
    private static readonly object LogLock = new();

    private const string HelperScript = """"
#!/bin/sh
trap '' HUP INT TERM QUIT
pid="$1"
new="$2"
target="$3"
workdir="$4"
shift 4
i=0
while kill -0 "$pid" 2>/dev/null; do
  i=$((i + 1))
  if [ "$i" -ge 150 ]; then
    echo "Auto-update: old process $pid did not stop; update not installed." >&2
    exit 1
  fi
  sleep 0.2
done
if ! chmod 755 "$new"; then
  echo "Auto-update: cannot mark the new binary executable." >&2
  exit 1
fi
if ! mv -f "$new" "$target"; then
  echo "Auto-update: cannot replace $target." >&2
  exit 1
fi
cd "$workdir" 2>/dev/null || cd "$(dirname "$target")" || exit 1
echo "Auto-update: started the new version from $target"
exec "$target" "$@"
"""";

    public static void Start(string currentVersion, string apiUrl, string[] args, Action requestStop)
    {
        var t = new Thread(() => Run(currentVersion, apiUrl, args, requestStop))
        {
            IsBackground = true,
            Name = "hwm-auto-update",
        };
        t.Start();
    }

    public static bool IsDisabledByEnv()
    {
        string v = (Environment.GetEnvironmentVariable("HWM_NO_AUTO_UPDATE") ?? "").Trim();
        return v.Equals("1", StringComparison.OrdinalIgnoreCase) ||
               v.Equals("true", StringComparison.OrdinalIgnoreCase) ||
               v.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
               v.Equals("on", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when this process runs from a writable copy named HardwareMonitorCompanion.</summary>
    public static bool IsUpdatableCopy()
    {
        try
        {
            if (!OperatingSystem.IsLinux()) return false;
            string exe = Environment.ProcessPath ?? "";
            if (exe.Length == 0) return false;
            exe = Path.GetFullPath(exe);
            if (!string.Equals(Path.GetFileName(exe), BinaryName, StringComparison.Ordinal)) return false;
            string dir = Path.GetDirectoryName(exe) ?? "";
            if (dir.Length == 0) return false;
            string norm = exe.Replace('\\', '/');
            if (norm.Contains("/bin/Debug/", StringComparison.Ordinal) ||
                norm.Contains("/bin/Release/", StringComparison.Ordinal))
                return false;
            if (!File.Exists(exe)) return false;

            // The binary is replaced by renaming a new file in the same folder, so the folder must be writable.
            string probe = Path.Combine(dir, ".hwm-update-probe-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            try
            {
                using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
            }
            finally
            {
                try { if (File.Exists(probe)) File.Delete(probe); } catch { }
            }
            return true;
        }
        catch { return false; }
    }

    private static void Log(string message)
    {
        lock (LogLock)
        {
            try
            {
                Console.WriteLine("Auto-update: " + message);
                Console.Out.Flush();
            }
            catch { }
        }
    }

    private static void Run(string currentVersion, string apiUrl, string[] args, Action requestStop)
    {
        string newPath = "";
        try
        {
            // Development builds and read-only copies are never changed automatically.
            if (!IsUpdatableCopy()) return;

            Log("checking for updates...");
            UpdateCheckResult res = UpdateChecker.CheckAsync(currentVersion, apiUrl).GetAwaiter().GetResult();
            if (!res.Ok)
            {
                Log("check failed: " + (string.IsNullOrEmpty(res.Error) ? "unknown error" : res.Error));
                return;
            }
            if (!res.UpdateAvailable)
            {
                Log("version " + currentVersion + " is current.");
                return;
            }

            Log("version " + res.LatestVersion + " is available.");
            if (string.IsNullOrWhiteSpace(res.LinuxUrl) || string.IsNullOrWhiteSpace(res.LinuxSha256))
            {
                Log("the release has no Linux package or SHA-256 digest; download it manually from " + res.ReleaseUrl);
                return;
            }
            if (!IsAllowedUrl(res.LinuxUrl)) throw new InvalidOperationException("invalid update URL");
            string expectedSha = res.LinuxSha256.Trim().ToLowerInvariant();
            if (expectedSha.Length != 64 || !expectedSha.All(IsHex))
                throw new InvalidOperationException("the release SHA-256 digest is not valid");
            if (res.LinuxSize < 0 || res.LinuxSize > MaxArchiveBytes)
                throw new InvalidOperationException("the release package size is not valid");

            string exe = Path.GetFullPath(Environment.ProcessPath ?? "");
            string dir = Path.GetDirectoryName(exe) ?? "";
            if (dir.Length == 0 || !IsUpdatableCopy()) return;

            string tempDir = Path.Combine(Path.GetTempPath(),
                "hwm-update-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tempDir);
            string archivePath = Path.Combine(tempDir, "update.tar.gz");

            Log("downloading " + (string.IsNullOrWhiteSpace(res.LinuxName) ? "Linux package" : res.LinuxName) + "...");
            DownloadAndVerify(res.LinuxUrl, archivePath, res.LinuxSize, expectedSha);
            newPath = Path.Combine(dir, BinaryName + ".new." + Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            ExtractBinary(archivePath, newPath);
            try { File.Delete(archivePath); } catch { }
            File.SetUnixFileMode(newPath,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);

            string helper = Path.Combine(tempDir, "apply-update.sh");
            File.WriteAllText(helper, HelperScript.Replace("\r\n", "\n") + "\n", new UTF8Encoding(false));

            var psi = new ProcessStartInfo("/bin/sh")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = dir,
            };
            psi.ArgumentList.Add(helper);
            psi.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            psi.ArgumentList.Add(newPath);
            psi.ArgumentList.Add(exe);
            psi.ArgumentList.Add(dir);
            foreach (string a in args ?? Array.Empty<string>()) psi.ArgumentList.Add(a);

            Process helperProcess = Process.Start(psi);
            if (helperProcess == null) throw new InvalidOperationException("could not start the update helper");
            Log("verified and staged version " + res.LatestVersion + "; restarting...");
            requestStop?.Invoke();
        }
        catch (Exception ex)
        {
            Log("automatic update skipped: " + ex.Message);
            try { if (newPath.Length > 0 && File.Exists(newPath)) File.Delete(newPath); } catch { }
        }
    }

    private static bool IsHex(char c) =>
        (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');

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

    private static void DownloadAndVerify(string url, string path, long expectedSize, string expectedSha)
    {
        using var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            ConnectTimeout = TimeSpan.FromSeconds(20),
            AutomaticDecompression = DecompressionMethods.None,
        };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("HardwareMonitorCompanion/" + UpdateChecker.CurrentVersion());
        using HttpResponseMessage resp = http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
        if (!resp.IsSuccessStatusCode) throw new InvalidOperationException("HTTP " + (int)resp.StatusCode);
        Uri finalUri = resp.RequestMessage?.RequestUri;
        if (finalUri == null || !IsAllowedUrl(finalUri.ToString()))
            throw new InvalidOperationException("invalid update URL");

        long done = 0;
        using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
        using (Stream input = resp.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
        using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.SequentialScan))
        {
            byte[] buffer = new byte[81920];
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
            {
                done += read;
                if (done > MaxArchiveBytes) throw new InvalidOperationException("the update package is too large");
                if (expectedSize > 0 && done > expectedSize) throw new InvalidOperationException("the update package is larger than expected");
                file.Write(buffer, 0, read);
                hash.AppendData(buffer, 0, read);
            }
            file.Flush(true);
            if (done <= 0) throw new InvalidOperationException("the update package is empty");
            if (expectedSize > 0 && done != expectedSize) throw new InvalidOperationException("the update package size does not match");
            string actual = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            if (!actual.Equals(expectedSha, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("the update package checksum does not match");
        }
    }

    private static void ExtractBinary(string archivePath, string outPath)
    {
        try
        {
            bool found = false;
            using (FileStream fs = File.OpenRead(archivePath))
            using (var gz = new GZipStream(fs, CompressionMode.Decompress))
            using (var tar = new TarReader(gz))
            {
                TarEntry entry;
                while ((entry = tar.GetNextEntry()) != null)
                {
                    string name = (entry.Name ?? "").Replace('\\', '/');
                    while (name.StartsWith("./", StringComparison.Ordinal)) name = name.Substring(2);
                    if (!string.Equals(name, BinaryName, StringComparison.Ordinal)) continue;
                    if (entry.EntryType != TarEntryType.RegularFile &&
                        entry.EntryType != TarEntryType.V7RegularFile &&
                        entry.EntryType != TarEntryType.ContiguousFile)
                        throw new InvalidOperationException("the update package entry is not a regular file");
                    if (entry.Length > MaxBinaryBytes) throw new InvalidOperationException("the update binary is too large");
                    Stream data = entry.DataStream ?? throw new InvalidOperationException("the update binary is empty");
                    long total = 0;
                    using (var output = new FileStream(outPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.SequentialScan))
                    {
                        byte[] buffer = new byte[81920];
                        int read;
                        while ((read = data.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            total += read;
                            if (total > MaxBinaryBytes) throw new InvalidOperationException("the update binary is too large");
                            output.Write(buffer, 0, read);
                        }
                        output.Flush(true);
                    }
                    if (total <= 0) throw new InvalidOperationException("the update binary is empty");
                    found = true;
                    break;
                }
            }
            if (!found) throw new InvalidOperationException("the update package does not contain " + BinaryName);
            ValidateElf(outPath);
        }
        catch
        {
            try { if (File.Exists(outPath)) File.Delete(outPath); } catch { }
            throw;
        }
    }

    private static void ValidateElf(string path)
    {
        using FileStream fs = File.OpenRead(path);
        Span<byte> header = stackalloc byte[20];
        if (fs.Read(header) < header.Length) throw new InvalidOperationException("the update binary is too small");
        if (header[0] != 0x7F || header[1] != (byte)'E' || header[2] != (byte)'L' || header[3] != (byte)'F')
            throw new InvalidOperationException("the update file is not a Linux program");
        if (header[4] != 2 || header[5] != 1) throw new InvalidOperationException("the update program is not a 64-bit little-endian x64 binary");
        ushort machine = BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(18, 2));
        if (machine != 0x3E) throw new InvalidOperationException("the update program is not for x86-64");
    }
}
