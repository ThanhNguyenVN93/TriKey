namespace TriKey.Core;

public enum InputMode { EN, VI, ZH }
public enum ViInputMethod { Telex, VNI, VIQR, Custom }
public enum ViCharset { Unicode, UnicodeCompound, TCVN3, VNIWindows, CP1258, VIQR }
public enum AppThemeMode { System, Light, Dark }

/// <summary>A key press. VkCode is the Windows virtual-key code; Char is the produced character or '\0'.</summary>
public sealed record KeyEvent(int VkCode, char Char, bool IsShift = false, bool IsCtrl = false, bool IsAlt = false);

/// <summary>Consumed is the number of input letters this candidate covers.</summary>
public sealed record CandidateItem(string Text, string Pinyin = "", double Weight = 0, bool IsPinned = false, int Consumed = 0);

public sealed class EngineResult
{
    public bool Handled { get; init; }
    public string CommitText { get; init; } = "";
    public int BackspaceCount { get; init; }
    public string Preedit { get; init; } = "";
    public IReadOnlyList<CandidateItem> Candidates { get; init; } = [];
    public int TotalCandidates { get; init; }
    public int PageIndex { get; init; }
    public int PageSize { get; init; }

    public static EngineResult PassThrough => new();
}

public interface IEngine
{
    EngineResult ProcessKey(KeyEvent key);
    void Reset();
}

public sealed class ViSettings
{
    public ViInputMethod InputMethod { get; set; } = ViInputMethod.Telex;
    public ViCharset Charset { get; set; } = ViCharset.Unicode;
    public bool FreeMarking { get; set; } = true;
    public bool ModernTone { get; set; } = true;
    public bool SpellCheck { get; set; } = true;
    public bool AutoRestore { get; set; } = true;
    public bool AllowFJWZ { get; set; }
    public bool QuickTelex { get; set; }
    public bool MacroEnabled { get; set; } = true;
    public bool MacroInEnglishMode { get; set; }
    public bool UseClipboardForUnicode { get; set; }
    public bool FixBrowserSuggest { get; set; } = true;
    public bool RetypeAfterSwitch { get; set; } = true;
    public bool Teencode { get; set; }
    public bool LatexSymbols { get; set; }
    public bool AutoCapitalize { get; set; }
    public bool AutoSpaceAfterPunctuation { get; set; }
    public bool ShortTyping { get; set; }
    public bool TypoCorrection { get; set; }
    public bool SpaceSlipCorrection { get; set; }
    public bool VimMode { get; set; }
    public bool PhraseCorrection { get; set; } = true;
    public bool AutoCharsetByFont { get; set; } = true;
    public List<string> SuppressedWords { get; set; } = [];
    public Dictionary<string, int> LearnedBigrams { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> CustomKeymap { get; set; } = DefaultCustomKeymap();

    public static Dictionary<string, string> DefaultCustomKeymap() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["acute"] = "s",
        ["grave"] = "f",
        ["hook"] = "r",
        ["tilde"] = "x",
        ["dot"] = "j",
        ["remove"] = "z",
        ["hat"] = "",
        ["horn"] = "w",
        ["breve"] = "w",
        ["bar"] = "d",
    };
}

public sealed class ZhSettings
{
    public int PageSize { get; set; } = 5;
    public bool Traditional { get; set; }
    public bool ZhPunctuation { get; set; } = true;
    public bool AutoLearn { get; set; } = true;
    public string? ExternalDictionaryDir { get; set; }
}

public sealed class AppConfig
{
    public string Hotkey { get; set; } = "Ctrl+Space";
    public string QuickToolsHotkey { get; set; } = "Ctrl+.";
    /// <summary>Opens the Settings window. "Off" disables.</summary>
    public string SettingsHotkey { get; set; } = "Ctrl+Alt+S";
    /// <summary>Converts selected legacy text to Unicode. "Off" disables.</summary>
    public string ConvertSelectionHotkey { get; set; } = "Ctrl+Shift+F9";
    /// <summary>Opens the multi-action Quick Convert menu on selection. "Off" disables.</summary>
    public string QuickConvertHotkey { get; set; } = "Ctrl+Shift+F10";
    /// <summary>Restores Vietnamese diacritics on selected raw text with preview. "Off" disables.</summary>
    public string ConvertToViHotkey { get; set; } = "Alt+Shift+Z";
    /// <summary>Opens the floating Remote Shortcut input box. "Off" disables.</summary>
    public string RemoteShortcutHotkey { get; set; } = "Ctrl+Shift+M";
    /// <summary>Direct-jump hotkeys to a specific mode (e.g. "Alt+1"), on top of the cycle hotkey above. "Off" disables.</summary>
    public string JumpEnHotkey { get; set; } = "Off";
    public string JumpViHotkey { get; set; } = "Off";
    public string JumpZhHotkey { get; set; } = "Off";
    public List<string> RecentQuickItems { get; set; } = [];
    public bool StartWithWindows { get; set; }
    public bool RunAsAdmin { get; set; }
    public bool BypassUacOnStartup { get; set; }
    public bool AppAwareMode { get; set; } = true;
    public AppThemeMode Theme { get; set; } = AppThemeMode.Dark;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool DarkMode
    {
        get => Theme == AppThemeMode.Dark;
        set => Theme = value ? AppThemeMode.Dark : AppThemeMode.Light;
    }
    public string Language { get; set; } = "vi";
    public bool CompactFloatingBar { get; set; }
    public bool HideFloatingBar { get; set; }
    public bool EnableChinese { get; set; } = true;
    public bool DonateThanked { get; set; }
    public bool AutoUpdate { get; set; } = true;
    public bool WizardCompleted { get; set; }
    public bool BeepOnModeSwitch { get; set; }
    public bool ShowModeNotification { get; set; }
    public bool ShowSettingsOnStartup { get; set; }
    public bool SettingsExpanded { get; set; }
    public bool GameModeFullscreen { get; set; } = true;
    public string? PendingWhatsNewVersion { get; set; }
    public string? PendingWhatsNewNotes { get; set; }
    public double? FloatingX { get; set; }
    public double? FloatingY { get; set; }
    public Dictionary<string, InputMode> AppRules { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Code.exe"] = InputMode.EN,
        ["WINWORD.EXE"] = InputMode.VI,
        ["WeChat.exe"] = InputMode.ZH,
    };
    public Dictionary<string, string> Macros { get; set; } = new(StringComparer.Ordinal);
    public ViSettings Vi { get; set; } = new();
    public ZhSettings Zh { get; set; } = new();
}
