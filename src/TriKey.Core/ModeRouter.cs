namespace TriKey.Core;

public sealed class ModeRouter
{
    private readonly AppConfig _config;

    public ModeRouter(AppConfig config, InputMode initial = InputMode.EN)
    {
        _config = config;
        CurrentMode = initial;
    }

    public InputMode CurrentMode { get; private set; }

    private static readonly HashSet<string> AutocompleteProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome.exe", "msedge.exe", "brave.exe", "opera.exe", "vivaldi.exe", "coccoc.exe", "firefox.exe", "excel.exe",
    };

    private static readonly HashSet<string> TerminalProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "WindowsTerminal.exe", "wt.exe", "cmd.exe", "powershell.exe", "pwsh.exe",
        "OpenConsole.exe", "conhost.exe", "mintty.exe", "wezterm-gui.exe", "alacritty.exe", "kitty.exe",
    };

    private static readonly HashSet<string> TerminalOrEditorProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "WindowsTerminal.exe", "wt.exe", "cmd.exe", "powershell.exe", "pwsh.exe",
        "OpenConsole.exe", "conhost.exe", "mintty.exe", "wezterm-gui.exe", "alacritty.exe", "kitty.exe",
        "Code.exe", "Code - Insiders.exe", "Cursor.exe", "Windsurf.exe", "VSCodium.exe", "Antigravity.exe",
    };

    /// <summary>Accepts a process name or full path.</summary>
    public static bool IsBrowserOrExcelProcess(string? name) =>
        NormalizeExeName(name) is { } file && AutocompleteProcesses.Contains(file);

    /// <summary>Accepts a process name or full path.</summary>
    public static bool IsTerminalProcess(string? name) =>
        NormalizeExeName(name) is { } file && TerminalProcesses.Contains(file);

    /// <summary>Accepts a process name or full path. Macros are suppressed in terminals and code editors.</summary>
    public static bool IsTerminalOrCodeEditorProcess(string? name) =>
        NormalizeExeName(name) is { } file && TerminalOrEditorProcesses.Contains(file);

    private static string? NormalizeExeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var trimmed = name.Trim();
        var file = trimmed[(trimmed.LastIndexOfAny(['\\', '/']) + 1)..];
        if (file.Length == 0) return null;
        if (!file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) file += ".exe";
        return file;
    }

    public event Action<InputMode>? ModeChanged;

    public InputMode Cycle()
    {
        SetMode(CurrentMode switch
        {
            InputMode.EN => InputMode.VI,
            InputMode.VI => _config.EnableChinese ? InputMode.ZH : InputMode.EN,
            _ => InputMode.EN,
        });
        return CurrentMode;
    }

    public void SetMode(InputMode mode)
    {
        if (!_config.EnableChinese && mode == InputMode.ZH) mode = InputMode.EN;
        if (mode == CurrentMode) return;
        CurrentMode = mode;
        ModeChanged?.Invoke(mode);
    }

    /// <summary>Accepts a process name or full path. Returns true if a rule matched.</summary>
    public bool OnForegroundAppChanged(string? processName)
    {
        if (!_config.AppAwareMode || NormalizeExeName(processName) is not { } name) return false;
        foreach (var (app, mode) in _config.AppRules)
        {
            if (!string.Equals(app, name, StringComparison.OrdinalIgnoreCase)) continue;
            SetMode(mode);
            return true;
        }
        return false;
    }
}
