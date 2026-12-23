using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TriKey.Core;

public static class AppDataPaths
{
    public static bool IsPortable(string? baseDir = null)
    {
        var dir = baseDir ?? AppContext.BaseDirectory;
        return File.Exists(Path.Combine(dir, "portable.flag"))
            || File.Exists(Path.Combine(dir, "config.json"));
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
        var dir = Path.GetDirectoryName(Path.GetFullPath(ConfigPath));
        if (dir is not null) Directory.CreateDirectory(dir);
        var temp = ConfigPath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(config, Json));
#if NETFRAMEWORK
        if (File.Exists(ConfigPath)) File.Delete(ConfigPath);
        File.Move(temp, ConfigPath);
#else
        File.Move(temp, ConfigPath, overwrite: true);
#endif
    }
}
