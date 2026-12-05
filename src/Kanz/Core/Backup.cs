using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace Kanz.Core;

/// <summary>Local daily backups. No cloud, no account: zips in the data folder, last 30 kept.</summary>
public static class Backup
{
    public static string Dir(Store store) => Path.Combine(store.DataDir, "backups");

    public static string? RunDaily(Store store, int keep = 30)
    {
        try
        {
            var dir = Dir(store);
            Directory.CreateDirectory(dir);
            var today = DateTime.Now.ToString("yyyyMMdd");
            var path = Path.Combine(dir, $"kanz-{today}.zip");
            var last = store.GetSetting("last_backup", "");
            if (last == today && File.Exists(path)) return null;

            Exporter.ToBackupZip(store, path, store.DataDir);
            store.SetSetting("last_backup", today);

            foreach (var old in Directory.GetFiles(dir, "kanz-*.zip").OrderByDescending(f => f).Skip(keep))
            {
                try { File.Delete(old); } catch { }
            }
            return path;
        }
        catch { return null; }
    }

    public static List<(string Name, long Size, DateTime When)> List(Store store)
    {
        var dir = Dir(store);
        if (!Directory.Exists(dir)) return new List<(string, long, DateTime)>();
        return Directory.GetFiles(dir, "kanz-*.zip")
            .Select(f => (Path.GetFileName(f), new FileInfo(f).Length, File.GetLastWriteTime(f)))
            .OrderByDescending(x => x.Item3)
            .ToList();
    }

    /// <summary>Restores a backup zip by importing the library file it carries.</summary>
    public static ImportResult? Restore(Store store, string zipPath)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "kanz-restore-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tmp);
            ZipFile.ExtractToDirectory(zipPath, tmp, true);
            var json = Path.Combine(tmp, "library.json");
            var csv = Path.Combine(tmp, "bookmarks.csv");
            var html = Path.Combine(tmp, "bookmarks.html");
            var pick = new[] { json, csv, html }.FirstOrDefault(File.Exists);
            if (pick is null) return null;
            return Importer.ImportFile(pick, store);
        }
        finally
        {
            try { Directory.Delete(tmp, true); } catch { }
        }
    }
}
