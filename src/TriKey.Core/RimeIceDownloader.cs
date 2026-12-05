using System.IO.Compression;
using System.Net;
using System.Net.Http;

namespace TriKey.Core;

/// <summary>Downloads the rime-ice Chinese dictionaries and unpacks the *.dict.yaml files.</summary>
public static class RimeIceDownloader
{
    private const string SourceUrl = "https://github.com/iDvel/rime-ice/releases/latest/download/cn_dicts.zip";
    private const long MaxZipBytes = 100L * 1024 * 1024;
    private const long MaxExtractedBytes = 300L * 1024 * 1024;
    private const int MaxEntries = 500;
    private const int MaxRedirects = 5;

    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        Compat.EnsureTls12();
        return new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
        });
    }

    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TriKey", "rime-ice");

    /// <summary>Returns the number of dictionary files written to <see cref="DefaultDirectory"/>.</summary>
    public static async Task<int> DownloadAsync(CancellationToken token = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        cts.CancelAfter(TimeSpan.FromMinutes(5));
        var staging = Path.Combine(Path.GetTempPath(), "TriKey-rime-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(staging);
            var zipPath = Path.Combine(staging, "dicts.zip");
            await DownloadZipAsync(zipPath, cts.Token).ConfigureAwait(false);
            return await Task.Run(() => ExtractArchive(zipPath, Path.Combine(staging, "out"), DefaultDirectory, cts.Token),
                cts.Token).ConfigureAwait(false);
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static bool IsAllowedUri(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps
        && uri.IsDefaultPort
        && string.IsNullOrEmpty(uri.UserInfo)
        && (string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase));

    private static async Task DownloadZipAsync(string path, CancellationToken token)
    {
        var uri = new Uri(SourceUrl);
        for (var hop = 0; hop <= MaxRedirects; hop++)
        {
            if (!IsAllowedUri(uri)) throw new InvalidOperationException("Download URL is not allowed.");
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.ParseAdd("TriKey-Updater");
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);

            if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found
                    or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or (HttpStatusCode)308
                && response.Headers.Location is { } location)
            {
                uri = location.IsAbsoluteUri ? location : new Uri(uri, location);
                continue;
            }

            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > MaxZipBytes)
                throw new InvalidDataException("Download exceeds the size limit.");
            using var source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            using var output = File.Create(path);
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
            {
                if ((total += read) > MaxZipBytes) throw new InvalidDataException("Download exceeds the size limit.");
                await output.WriteAsync(buffer, 0, read, token).ConfigureAwait(false);
            }
            return;
        }
        throw new InvalidOperationException("Too many redirects.");
    }

    public static int ExtractArchive(string zipPath, string stagingDir, string targetDir, CancellationToken token = default)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        if (zip.Entries.Count > MaxEntries) throw new InvalidDataException("Archive has too many entries.");
        var root = Path.GetFullPath(stagingDir);
        if (!root.EndsWith(Path.DirectorySeparatorChar)) root += Path.DirectorySeparatorChar;
        Directory.CreateDirectory(root);

        long total = 0;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var buffer = new byte[81920];
        foreach (var entry in zip.Entries)
        {
            if (!Path.GetFullPath(Path.Combine(root, entry.FullName)).StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Archive entry escapes the destination folder.");
            if (!entry.Name.EndsWith(".dict.yaml", StringComparison.OrdinalIgnoreCase)) continue;
            // Flattened: the engine only reads the top level of the dictionary folder.
            if (entry.Name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !names.Add(entry.Name))
                throw new InvalidDataException("Invalid or duplicate dictionary name.");

            using var source = entry.Open();
            using var output = File.Create(Path.Combine(root, entry.Name));
            int read;
            while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                token.ThrowIfCancellationRequested();
                if ((total += read) > MaxExtractedBytes) throw new InvalidDataException("Content exceeds the size limit.");
                output.Write(buffer, 0, read);
            }
        }
        if (names.Count == 0) throw new InvalidDataException("Archive contains no *.dict.yaml files.");

        // Only publish once the whole archive unpacked cleanly; back up overwritten files for rollback.
        Directory.CreateDirectory(targetDir);
        var backupDir = Path.Combine(root, "_backup");
        Directory.CreateDirectory(backupDir);
        var moved = new List<(string Dest, string? Backup)>();
        try
        {
            foreach (var name in names)
            {
                var dest = Path.Combine(targetDir, name);
                string? backup = null;
                if (File.Exists(dest))
                {
                    backup = Path.Combine(backupDir, name);
                    Compat.MoveOverwrite(dest, backup);
                }
                moved.Add((dest, backup));
                Compat.MoveOverwrite(Path.Combine(root, name), dest);
            }
            return names.Count;
        }
        catch
        {
            for (var i = moved.Count - 1; i >= 0; i--)
            {
                var (dest, backup) = moved[i];
                try
                {
                    if (File.Exists(dest)) File.Delete(dest);
                    if (backup is not null && File.Exists(backup)) Compat.MoveOverwrite(backup, dest);
                }
                catch { }
            }
            throw;
        }
    }
}
