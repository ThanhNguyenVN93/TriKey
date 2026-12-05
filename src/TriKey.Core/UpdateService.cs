using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TriKey.Core;

public sealed record ReleaseInfo(Version Version, string ZipName, string ZipUrl, string ChecksumsUrl, string? ReleaseNotes = null);

public sealed class UpdateService
{
    public const string ExeName = "TriKey.exe";
    private const long MaxZipBytes = 200L * 1024 * 1024;
    private const long MaxExeBytes = 300L * 1024 * 1024;
    private const int MaxMetadataBytes = 1024 * 1024;
    private const int MaxRedirects = 5;

    private static readonly HttpClient DefaultHttp = CreateDefaultHttpClient();

    private static HttpClient CreateDefaultHttpClient()
    {
        Compat.EnsureTls12();
        return new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false,
        })
        {
            Timeout = TimeSpan.FromSeconds(100),
        };
    }

    private readonly HttpClient _http;
    private readonly bool _customHttp;
    private readonly string _latestReleaseUrl;

    /// <summary>The repository is supplied by the application; there is deliberately no default.</summary>
    public UpdateService(string owner, string repository, HttpClient? http = null)
    {
        if (!Regex.IsMatch(owner, @"^[A-Za-z0-9-]+$") || !Regex.IsMatch(repository, @"^[A-Za-z0-9_.-]+$")
            || repository is "." or "..")
            throw new ArgumentException("Invalid GitHub repository.");
        AllowedAssetPrefix = $"https://github.com/{owner}/{repository}/releases/download/";
        _latestReleaseUrl = $"https://api.github.com/repos/{owner}/{repository}/releases/latest";
        _customHttp = http is not null;
        _http = http ?? DefaultHttp;
    }

    public string AllowedAssetPrefix { get; }

    public static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var match = Regex.Match(text!.Trim(), @"^[vV]?(\d{1,9})\.(\d{1,9})(?:\.(\d{1,9}))?(?:\+[0-9A-Za-z.-]+)?$");
        if (!match.Success) return null;
        return new Version(int.Parse(match.Groups[1].Value), int.Parse(match.Groups[2].Value),
            match.Groups[3].Success ? int.Parse(match.Groups[3].Value) : 0);
    }

    public static bool IsNewer(Version candidate, Version current) =>
        Normalize(candidate).CompareTo(Normalize(current)) > 0;

    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));

    public ReleaseInfo? ParseRelease(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (Flag(root, "draft") || Flag(root, "prerelease")) return null;
            var version = ParseVersion(root.GetProperty("tag_name").GetString());
            if (version is null) return null;

#if NETFRAMEWORK
            var arch = "net48";
#else
            var arch = Environment.Is64BitProcess ? "win-x64" : "win-x86";
#endif
            var zipName = $"TriKey-v{version.ToString(3)}-{arch}.zip";
            string? zipUrl = null, sumsUrl = null;
            foreach (var asset in root.GetProperty("assets").EnumerateArray())
            {
                var name = asset.GetProperty("name").GetString();
                var url = asset.GetProperty("browser_download_url").GetString();
                if (!IsAllowedUrl(url)) continue;
                if (name == zipName) zipUrl = url;
                else if (name == "SHA256SUMS.txt") sumsUrl = url;
            }
            var body = root.TryGetProperty("body", out var bodyProp) && bodyProp.ValueKind == JsonValueKind.String
                ? bodyProp.GetString()
                : null;
            return zipUrl is null || sumsUrl is null ? null : new ReleaseInfo(version, zipName, zipUrl, sumsUrl, body);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    public static string FormatReleaseNotes(string? body, string language)
    {
        if (string.IsNullOrWhiteSpace(body)) return string.Empty;
        var text = body.Trim();
        var tag = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? "[EN]" : "[VI]";
        var otherTag = tag == "[EN]" ? "[VI]" : "[EN]";
        var start = text.IndexOf(tag, StringComparison.OrdinalIgnoreCase);
        if (start >= 0)
        {
            start += tag.Length;
            var end = text.IndexOf(otherTag, start, StringComparison.OrdinalIgnoreCase);
            text = (end >= 0 ? text.Substring(start, end - start) : text.Substring(start)).Trim();
        }
        return text.Length > 800 ? text.Substring(0, 800).TrimEnd() + "..." : text;
    }

    private static bool Flag(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    // Compare the canonicalised URL and unescaped path segments so traversal segments cannot escape the prefix.
    private bool IsAllowedUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        return uri.Scheme == Uri.UriSchemeHttps
            && uri.IsDefaultPort
            && string.IsNullOrEmpty(uri.UserInfo)
            && string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)
            && uri.AbsoluteUri.StartsWith(AllowedAssetPrefix, StringComparison.Ordinal)
            && !HasPathTraversal(uri);
    }

    private static bool HasPathTraversal(Uri uri)
    {
        var rawPath = uri.AbsolutePath;
        if (rawPath.Contains("%2f", StringComparison.OrdinalIgnoreCase)
            || rawPath.Contains("%5c", StringComparison.OrdinalIgnoreCase)
            || rawPath.Contains('\\'))
            return true;
        var decoded = Uri.UnescapeDataString(rawPath);
        foreach (var segment in decoded.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries))
            if (segment is "." or "..") return true;
        return false;
    }

    private static bool IsAllowedApiUri(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps
        && uri.IsDefaultPort
        && string.IsNullOrEmpty(uri.UserInfo)
        && string.Equals(uri.Host, "api.github.com", StringComparison.OrdinalIgnoreCase)
        && !HasPathTraversal(uri);

    private bool IsAllowedDownloadUri(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps
        && uri.IsDefaultPort
        && string.IsNullOrEmpty(uri.UserInfo)
        && !HasPathTraversal(uri)
        && (uri.AbsoluteUri.StartsWith(AllowedAssetPrefix, StringComparison.Ordinal)
            || uri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase));

    /// <summary>Checks a file against a "hash  filename" checksum list.</summary>
    public static bool VerifySha256(string filePath, string checksums, string fileName)
    {
        foreach (var line in checksums.Split('\n'))
        {
            var parts = line.Trim().Split([' ', '\t'], 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2 || parts[0].Length != 64 || !parts[0].All(Uri.IsHexDigit)
                || parts[1].Trim().TrimStart('*') != fileName)
                continue;
            using var stream = File.OpenRead(filePath);
            return string.Equals(Compat.Sha256Hex(stream), parts[0],
                StringComparison.OrdinalIgnoreCase);
        }
        return false;
    }

    /// <summary>Extracts TriKey.exe and its runtime files from the zip into destinationDir and returns TriKey.exe path.</summary>
    public static string ExtractExe(string zipPath, string destinationDir, long maxBytes = MaxExeBytes)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var root = Path.GetFullPath(destinationDir);
        if (!root.EndsWith(Path.DirectorySeparatorChar)) root += Path.DirectorySeparatorChar;
        foreach (var entry in zip.Entries)
        {
            var full = Path.GetFullPath(Path.Combine(root, entry.FullName));
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Archive entry escapes the destination folder.");
        }

        var runtimeEntries = zip.Entries
            .Where(e => !string.IsNullOrEmpty(e.Name)
                && string.Equals(e.FullName, e.Name, StringComparison.Ordinal)
                && IsRuntimeExtension(Path.GetExtension(e.Name)))
            .ToList();
        var exeMatches = runtimeEntries.Where(e => string.Equals(e.Name, ExeName, StringComparison.OrdinalIgnoreCase)).ToList();
        if (exeMatches.Count != 1) throw new InvalidDataException($"Archive must contain exactly one {ExeName}.");
        if (runtimeEntries.Sum(e => e.Length) > maxBytes) throw new InvalidDataException("Release exceeds the size limit.");

        Directory.CreateDirectory(root);
        var extracted = new List<string>(runtimeEntries.Count);
        long total = 0;
        try
        {
            foreach (var entry in runtimeEntries)
            {
                var target = Path.Combine(root, entry.Name);
                extracted.Add(target);
                using var source = entry.Open();
                using var output = File.Create(target);
                total += CopyLimited(source, output, maxBytes - total);
            }
            return Path.Combine(root, ExeName);
        }
        catch
        {
            foreach (var file in extracted) TryDelete(file);
            throw;
        }
    }

    private static bool IsRuntimeExtension(string ext) =>
        string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase)
        || string.Equals(ext, ".dll", StringComparison.OrdinalIgnoreCase)
        || string.Equals(ext, ".config", StringComparison.OrdinalIgnoreCase);

    private static long CopyLimited(Stream source, Stream destination, long maxBytes)
    {
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            if ((total += read) > maxBytes) throw new InvalidDataException("Content exceeds the size limit.");
            destination.Write(buffer, 0, read);
        }
        return total;
    }

    /// <summary>
    /// Swaps the staged exe and sibling runtime files into place, keeping the old ones as ".old".
    /// Windows allows renaming running exes/dlls, so the caller only needs to restart afterwards.
    /// </summary>
    public static void ApplyStagedUpdate(string stagedExe, string targetExe)
    {
        var stagedFull = Path.GetFullPath(stagedExe);
        var targetFull = Path.GetFullPath(targetExe);
        if (!File.Exists(stagedFull)) throw new FileNotFoundException("Staged update not found.", stagedExe);
        if (string.Equals(stagedFull, targetFull, StringComparison.OrdinalIgnoreCase)) return;

        var stagedDir = Path.GetDirectoryName(stagedFull)!;
        var targetDir = Path.GetDirectoryName(targetFull)!;
        var pairs = new List<(string Src, string Dst)> { (stagedFull, targetFull) };
        foreach (var file in Directory.GetFiles(stagedDir))
        {
            var name = Path.GetFileName(file);
            if (string.Equals(Path.GetFullPath(file), stagedFull, StringComparison.OrdinalIgnoreCase)) continue;
            var ext = Path.GetExtension(name);
            if (string.Equals(ext, ".dll", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, ".config", StringComparison.OrdinalIgnoreCase))
                pairs.Add((Path.GetFullPath(file), Path.Combine(targetDir, name)));
        }

        var swapped = new List<(string Dst, string? Backup, bool HadTarget)>();
        try
        {
            foreach (var (src, dst) in pairs)
            {
                if (string.Equals(src, dst, StringComparison.OrdinalIgnoreCase)) continue;
                var backup = dst + ".old";
                if (File.Exists(backup)) File.Delete(backup);
                var hadTarget = File.Exists(dst);
                if (hadTarget) File.Move(dst, backup);
                swapped.Add((dst, backup, hadTarget));
                File.Move(src, dst);
            }
        }
        catch
        {
            for (var i = swapped.Count - 1; i >= 0; i--)
            {
                var (dst, backup, hadTarget) = swapped[i];
                try
                {
                    if (File.Exists(dst)) File.Delete(dst);
                    if (hadTarget && backup is not null && File.Exists(backup)) File.Move(backup, dst);
                }
                catch { }
            }
            throw;
        }
    }

    public async Task<ReleaseInfo?> CheckForUpdateAsync(Version current, CancellationToken token = default)
    {
        using var response = await SendGetAsync(new Uri(_latestReleaseUrl), IsAllowedApiUri,
            "application/vnd.github+json", token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var json = await ReadBoundedStringAsync(response.Content, MaxMetadataBytes, token).ConfigureAwait(false);
        var release = ParseRelease(json);
        return release is not null && IsNewer(release.Version, current) ? release : null;
    }

    /// <summary>Downloads, verifies and extracts a release; returns the staged exe path.</summary>
    public async Task<string> DownloadAsync(ReleaseInfo release, string stagingDir, CancellationToken token = default)
    {
        Directory.CreateDirectory(stagingDir);
        var zipPath = Path.Combine(stagingDir, release.ZipName);
        var sumsPath = Path.Combine(stagingDir, "SHA256SUMS.txt");
        try
        {
            await DownloadFileAsync(release.ZipUrl, zipPath, MaxZipBytes, token).ConfigureAwait(false);
            await DownloadFileAsync(release.ChecksumsUrl, sumsPath, MaxMetadataBytes, token).ConfigureAwait(false);
            var sums = File.ReadAllText(sumsPath);
            if (!VerifySha256(zipPath, sums, release.ZipName)) throw new InvalidDataException("SHA-256 mismatch.");
            return ExtractExe(zipPath, stagingDir);
        }
        catch
        {
            TryDelete(zipPath);
            TryDelete(sumsPath);
            throw;
        }
    }

    private async Task DownloadFileAsync(string url, string path, long maxBytes, CancellationToken token)
    {
        if (!IsAllowedUrl(url)) throw new InvalidOperationException("Download URL is not allowed.");
        using var response = await SendGetAsync(new Uri(url), IsAllowedDownloadUri, null, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        try
        {
            using var source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            using var output = File.Create(path);
            var buffer = new byte[81920];
            long total = 0;
            using var readCts = CancellationTokenSource.CreateLinkedTokenSource(token);
            while (true)
            {
                readCts.CancelAfter(TimeSpan.FromSeconds(30));
                var read = await source.ReadAsync(buffer, 0, buffer.Length, readCts.Token).ConfigureAwait(false);
                if (read == 0) break;
                if ((total += read) > maxBytes) throw new InvalidDataException("Download exceeds the size limit.");
                await output.WriteAsync(buffer, 0, read, readCts.Token).ConfigureAwait(false);
            }
        }
        catch
        {
            TryDelete(path);
            throw;
        }
    }

    private async Task<HttpResponseMessage> SendGetAsync(Uri initialUri, Func<Uri, bool> isAllowedUri,
        string? acceptHeader, CancellationToken token)
    {
        var currentUri = initialUri;
        for (var hop = 0; hop <= MaxRedirects; hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);
            request.Headers.UserAgent.ParseAdd("TriKey-Updater");
            if (acceptHeader is not null) request.Headers.Accept.ParseAdd(acceptHeader);

            var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token)
                .ConfigureAwait(false);
            if (response.RequestMessage?.RequestUri is { } finalUri && !isAllowedUri(finalUri))
            {
                response.Dispose();
                throw new InvalidOperationException("Redirect URL is not allowed.");
            }
            if (!_customHttp && IsRedirect(response.StatusCode) && response.Headers.Location is { } location)
            {
                response.Dispose();
                if (hop == MaxRedirects) throw new InvalidOperationException("Too many redirects.");
                var nextUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
                if (!isAllowedUri(nextUri)) throw new InvalidOperationException("Redirect URL is not allowed.");
                currentUri = nextUri;
                continue;
            }
            return response;
        }
        throw new InvalidOperationException("Too many redirects.");
    }

    private static bool IsRedirect(HttpStatusCode status) => status is HttpStatusCode.MovedPermanently
        or HttpStatusCode.Found or HttpStatusCode.SeeOther
        or HttpStatusCode.TemporaryRedirect or (HttpStatusCode)308;

    private static async Task<string> ReadBoundedStringAsync(HttpContent content, int maxBytes, CancellationToken token)
    {
        using var stream = await content.ReadAsStreamAsync().ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = new byte[16384];
        int total = 0, read;
        while ((read = await stream.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
        {
            if ((total += read) > maxBytes) throw new InvalidDataException("Metadata exceeds the size limit.");
            ms.Write(buffer, 0, read);
        }
        return Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
