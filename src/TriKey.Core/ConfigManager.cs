using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TriKey.Core;

public static class AppDataPaths
{
    public static bool IsPortable(string? baseDir = null)
    {
        var dir = baseDir ?? AppContext.BaseDirectory;
        return File.Exists(Path.Combine(dir, "portable.flag"));
    }

    public static string GetDataDirectory(string? baseDir = null)
    {
        var dir = baseDir ?? AppContext.BaseDirectory;
        if (IsPortable(dir)) return dir;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TriKey");
    }

    public static string GetPath(string fileName, string? baseDir = null) =>
        Path.Combine(GetDataDirectory(baseDir), fileName);
}

public static class AppLog
{
    private static readonly object Gate = new();
    private const long MaxBytes = 512 * 1024;

    public static string LogPath => AppDataPaths.GetPath("trikey.log");

    public static void Info(string message) => Write("INFO", message);
    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message}: {ex.GetType().Name}: {ex.Message}");

    private static void Write(string level, string message)
    {
        try
        {
            var path = LogPath;
            var dir = Path.GetDirectoryName(path);
            if (dir is not null) Directory.CreateDirectory(dir);
            lock (Gate)
            {
                if (File.Exists(path) && new FileInfo(path).Length > MaxBytes)
                {
                    var old = path + ".old";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(path, old);
                }
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Logging must never crash the application.
        }
    }
}

public sealed class ConfigManager
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    public ConfigManager(string? path = null) =>
        ConfigPath = path ?? AppDataPaths.GetPath("config.json");

    public string ConfigPath { get; }

    /// <summary>Returns defaults if the file is missing or invalid; an invalid file is backed up to ".bak".</summary>
    public AppConfig Load()
    {
        if (!File.Exists(ConfigPath)) return new AppConfig();
        try
        {
            var config = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(ConfigPath), Json) ?? new AppConfig();
            var rules = new Dictionary<string, InputMode>(StringComparer.OrdinalIgnoreCase);
            foreach (var (app, mode) in config.AppRules ?? [])
                if (!string.IsNullOrWhiteSpace(app)) rules[app] = mode;
            config.AppRules = rules;
            var macros = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (key, value) in config.Macros ?? [])
                if (!string.IsNullOrEmpty(key) && value is not null) macros[key] = value;
            config.Macros = macros;
            config.Hotkey ??= "Ctrl+Space";
            config.QuickToolsHotkey ??= "Ctrl+.";
            config.SettingsHotkey ??= "Ctrl+Alt+S";
            config.ConvertSelectionHotkey ??= "Ctrl+Shift+F9";
            config.QuickConvertHotkey ??= "Ctrl+Shift+F10";
            config.ConvertToViHotkey ??= "Alt+Shift+Z";
            config.RemoteShortcutHotkey ??= "Ctrl+Shift+M";
            config.JumpEnHotkey ??= "Off";
            config.JumpViHotkey ??= "Off";
            config.JumpZhHotkey ??= "Off";
            config.RecentQuickItems = (config.RecentQuickItems ?? [])
                .Where(x => !string.IsNullOrEmpty(x))
                .Distinct(StringComparer.Ordinal)
                .Take(16)
                .ToList();
            config.Language ??= "vi";
            config.Vi ??= new ViSettings();
            config.Vi.SuppressedWords ??= [];
            config.Vi.LearnedBigrams = config.Vi.LearnedBigrams is null
                ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, int>(config.Vi.LearnedBigrams, StringComparer.OrdinalIgnoreCase);
            config.Zh ??= new ZhSettings();
            return config;
        }
        catch (JsonException)
        {
            try { File.Copy(ConfigPath, ConfigPath + ".bak", overwrite: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return new AppConfig();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new AppConfig();
        }
    }

    public void Save(AppConfig config)
    {
        var fullPath = Path.GetFullPath(ConfigPath);
        var dir = Path.GetDirectoryName(fullPath);
        if (dir is not null) Directory.CreateDirectory(dir);
        var temp = fullPath + ".tmp";
        var json = JsonSerializer.Serialize(config, Json);

        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                File.WriteAllText(temp, json);
                if (File.Exists(fullPath))
                {
                    var attrs = File.GetAttributes(fullPath);
                    if ((attrs & FileAttributes.ReadOnly) != 0)
                        File.SetAttributes(fullPath, attrs & ~FileAttributes.ReadOnly);
                }
#if NETFRAMEWORK
                if (File.Exists(fullPath)) File.Delete(fullPath);
                File.Move(temp, fullPath);
#else
                File.Move(temp, fullPath, overwrite: true);
#endif
                return;
            }
            catch (IOException) when (attempt < 2)
            {
                Thread.Sleep(40);
            }
            catch
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                throw;
            }
        }
    }
}
