using System.IO.Compression;

namespace TriKey.Core;

/// <summary>Exports and imports TriKey user data (config, custom phrases, Chinese userdb) as a single zip archive.</summary>
public static class BackupService
{
    private static readonly HashSet<string> AllowedEntries = new(StringComparer.OrdinalIgnoreCase)
    {
        "config.json",
        "phrases.txt",
        "userdb.json",
    };

    public static int ExportBackup(string zipPath, string? dataDir = null)
    {
        var dir = dataDir ?? AppDataPaths.GetDataDirectory();
        if (File.Exists(zipPath)) File.Delete(zipPath);

        int count = 0;
        using var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var fileName in AllowedEntries)
        {
            var full = Path.Combine(dir, fileName);
            if (!File.Exists(full)) continue;
            archive.CreateEntryFromFile(full, fileName, CompressionLevel.Optimal);
            count++;
        }
        return count;
    }

    public static int ImportBackup(string zipPath, string? dataDir = null)
    {
        var dir = dataDir ?? AppDataPaths.GetDataDirectory();
        Directory.CreateDirectory(dir);
        var fullDir = Path.GetFullPath(dir);
        if (!fullDir.EndsWith(Path.DirectorySeparatorChar))
            fullDir += Path.DirectorySeparatorChar;

        int count = 0;
        using var archive = ZipFile.OpenRead(zipPath);
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name) || !AllowedEntries.Contains(entry.FullName))
                continue;

            var destPath = Path.GetFullPath(Path.Combine(dir, entry.Name));
            if (!destPath.StartsWith(fullDir, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Invalid backup entry path.");

            entry.ExtractToFile(destPath, overwrite: true);
            count++;
        }
        return count;
    }
}
