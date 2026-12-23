// Full backup and restore of the dashboard layout, wallpaper and bridge data.
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;

namespace HardwareMonitor;

public static class BackupManager
{
    private static readonly string[] BridgeFiles =
    {
        "tablet-layout.json", "hidden-sensors.json", "device.json", "port.txt", "access-key.txt",
    };

    public static int CreateBackup(string zipPath, string dataDir, string bridgeDir)
    {
        if (File.Exists(zipPath)) File.Delete(zipPath);
        int count = 0;
        using (ZipArchive zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var info = new JsonObject
            {
                ["app"] = "Hardware Monitor Companion",
                ["version"] = UpdateChecker.CurrentVersion(),
                ["created"] = DateTime.Now.ToString("o"),
            };
            AddText(zip, "backup-info.json", info.ToJsonString());
            count += AddFile(zip, "layout-cache.json", Path.Combine(dataDir ?? "", "layout-cache.json"));
            count += AddFile(zip, "wallpaper.jpg", Path.Combine(dataDir ?? "", "wallpaper.jpg"));
            foreach (string name in BridgeFiles)
                count += AddFile(zip, "bridge/" + name, Path.Combine(bridgeDir ?? "", name));
        }
        return count;
    }

    public static int RestoreBackup(string zipPath, string dataDir, string bridgeDir)
    {
        using ZipArchive zip = ZipFile.OpenRead(zipPath);
        ZipArchiveEntry infoEntry = zip.GetEntry("backup-info.json");
        if (infoEntry == null) throw new InvalidDataException("Not a Hardware Monitor backup file.");
        try
        {
            string infoText;
            using (var sr = new StreamReader(infoEntry.Open(), Encoding.UTF8)) infoText = sr.ReadToEnd();
            JsonNode info = JsonNode.Parse(infoText);
            if (info == null || info["app"]?.ToString() != "Hardware Monitor Companion") throw new InvalidDataException("Not a Hardware Monitor backup file.");
        }
        catch (InvalidDataException) { throw; }
        catch { throw new InvalidDataException("Not a Hardware Monitor backup file."); }
        Directory.CreateDirectory(dataDir);
        Directory.CreateDirectory(bridgeDir);
        // Restore replaces the known files, so files missing from the backup are removed too.
        foreach (string name in new[] { "layout-cache.json", "wallpaper.jpg" })
        {
            string p = Path.Combine(dataDir, name);
            if (File.Exists(p)) File.Delete(p);
        }
        foreach (string name in BridgeFiles)
        {
            string p = Path.Combine(bridgeDir, name);
            if (File.Exists(p)) File.Delete(p);
        }
        int count = 0;
        foreach (ZipArchiveEntry entry in zip.Entries)
        {
            string target = null;
            if (entry.FullName == "layout-cache.json" || entry.FullName == "wallpaper.jpg")
                target = Path.Combine(dataDir, entry.FullName);
            else if (entry.FullName.StartsWith("bridge/", StringComparison.Ordinal))
            {
                string name = entry.FullName.Substring(7);
                if (Array.IndexOf(BridgeFiles, name) >= 0) target = Path.Combine(bridgeDir, name);
            }
            if (target == null) continue;
            entry.ExtractToFile(target, true);
            count++;
        }
        return count;
    }

    private static void AddText(ZipArchive zip, string entryName, string text)
    {
        ZipArchiveEntry entry = zip.CreateEntry(entryName, CompressionLevel.Optimal);
        using Stream s = entry.Open();
        using var w = new StreamWriter(s, new UTF8Encoding(false));
        w.Write(text);
    }

    private static int AddFile(ZipArchive zip, string entryName, string source)
    {
        try
        {
            if (string.IsNullOrEmpty(source) || !File.Exists(source)) return 0;
            zip.CreateEntryFromFile(source, entryName, CompressionLevel.Optimal);
            return 1;
        }
        catch { return 0; }
    }
}
