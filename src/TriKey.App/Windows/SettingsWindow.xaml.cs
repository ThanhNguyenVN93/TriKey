using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using TriKey.App.Services;
using TriKey.Core;

namespace TriKey.App.Windows;

public partial class SettingsWindow : Window
{
    private readonly ImeController _ime;
    private readonly Dictionary<string, InputMode> _rules;
    private readonly Dictionary<string, string> _macros;
    private InputMode _initialMode;
    private CancellationTokenSource? _updateCts;
    private bool _closed;
    private bool _updateAppliedPendingRestart;
    private CancellationTokenSource? _rimeCts;
    private bool _rimeBusy;
    private bool _expanded;
    private bool _initializing = true;
    private DispatcherTimer? _toastTimer;
    private Action? _undoAction;

    public SettingsWindow(ImeController ime)
    {
        _ime = ime;
        var c = ime.Config;
        _rules = new(c.AppRules, StringComparer.OrdinalIgnoreCase);
        _macros = new(c.Macros, StringComparer.Ordinal);
        InitializeComponent();
        Closed += OnWindowClosed;
        Loaded += (_, _) => { UpdateExpandedHeight(); ClampToWorkArea(); };
        Localize();
        ApplyExpanded();

        _initialMode = ime.Router.CurrentMode;
        Fill(ModeBox, Compat.GetEnumValues<InputMode>(), _initialMode);
        _ime.ModeChanged += OnImeModeChanged;
        ClipboardCheck.IsChecked = c.Vi.UseClipboardForUnicode;
        ClipboardCheck.ToolTip = ime.Config.Language == "en"
            ? "Temporarily uses clipboard (Ctrl+V) for Vietnamese Unicode when an app blocks SendInput (excluded from Win+V history)."
            : "Tạm dùng clipboard (Ctrl+V) khi app chặn SendInput (tự ẩn khỏi lịch sử Win+V; khôi phục văn bản cũ sau khi dán).";
        BeepCheck.IsChecked = c.BeepOnModeSwitch;
        NotifyCheck.IsChecked = c.ShowModeNotification;
        GameModeCheck.IsChecked = c.GameModeFullscreen;
        ShowOnStartupCheck.IsChecked = c.ShowSettingsOnStartup;
        HideBarCheck.IsChecked = c.HideFloatingBar;
        EnableZhCheck.IsChecked = c.EnableChinese;
        AutoUpdateCheck.IsChecked = c.AutoUpdate;
        Fill(HotkeyBox, ["Ctrl+Space", "Ctrl+Shift", "Alt+Z"], c.Hotkey);
        Fill(ThemeBox, Compat.GetEnumValues<AppThemeMode>(), c.Theme);
        Fill(LanguageBox, ["vi", "en"], c.Language);
        Fill(QuickHotkeyBox, ["Ctrl+.", "Ctrl+Alt+E", "Alt+E", "Off"], c.QuickToolsHotkey);
        Fill(SettingsHotkeyBox, ["Ctrl+Alt+S", "Ctrl+Shift+F5", "Alt+S", "Off"], c.SettingsHotkey);
        Fill(ConvertHotkeyBox, ["Ctrl+Shift+F9", "Ctrl+Alt+C", "Off"], c.ConvertSelectionHotkey);
        Fill(QuickConvertHotkeyBox, ["Ctrl+Shift+F10", "Ctrl+Alt+Q", "Off"], c.QuickConvertHotkey);
        Fill(ConvertToViHotkeyBox, ["Alt+Shift+Z", "Ctrl+Shift+Z", "Off"], c.ConvertToViHotkey);
        Fill(RemoteHotkeyBox, ["Ctrl+Shift+M", "Ctrl+Alt+M", "Off"], c.RemoteShortcutHotkey);
        var jumpOptions = new[] { "Off", "Alt+1", "Alt+2", "Alt+3", "Alt+4", "Alt+5", "Alt+6" };
        Fill(JumpEnBox, jumpOptions, c.JumpEnHotkey);
        Fill(JumpViBox, jumpOptions, c.JumpViHotkey);
        Fill(JumpZhBox, jumpOptions, c.JumpZhHotkey);
        Fill(RuleModeBox, Compat.GetEnumValues<InputMode>(), InputMode.EN);
        Fill(CharsetBox, Compat.GetEnumValues<ViCharset>(), c.Vi.Charset);
        Fill(MethodBox, Compat.GetEnumValues<ViInputMethod>(), c.Vi.InputMethod);
        Fill(PageSizeBox, [5, 6, 7, 8, 9], Compat.Clamp(c.Zh.PageSize, 5, 9));
        var startupMethod = ime.GetStartupMethod();
        StartupCheck.IsChecked = startupMethod != StartupMethod.Disabled;
        RunAsAdminCheck.IsChecked = c.RunAsAdmin;
        BypassUacCheck.IsChecked = c.BypassUacOnStartup;
        UpdateStartupOptionStates();
        StartupCheck.ToolTip = c.Language == "en"
            ? "Automatically start TriKey when you sign in to Windows."
            : "Tự động mở TriKey khi bạn bật máy tính.";
        AppAwareCheck.IsChecked = c.AppAwareMode;
        FreeMarkingCheck.IsChecked = c.Vi.FreeMarking;
        ModernToneCheck.IsChecked = c.Vi.ModernTone;
        SpellCheck.IsChecked = c.Vi.SpellCheck;
        AutoRestoreCheck.IsChecked = c.Vi.AutoRestore;
        FjwzCheck.IsChecked = c.Vi.AllowFJWZ;
        QuickTelexCheck.IsChecked = c.Vi.QuickTelex;
        MacroCheck.IsChecked = c.Vi.MacroEnabled;
        MacroEnglishCheck.IsChecked = c.Vi.MacroInEnglishMode;
        TraditionalCheck.IsChecked = c.Zh.Traditional;
        PunctuationCheck.IsChecked = c.Zh.ZhPunctuation;
        RefreshRules();
        RefreshMacros();
        FixBrowserSuggestCheck.IsChecked = c.Vi.FixBrowserSuggest;
        RetypeCheck.IsChecked = c.Vi.RetypeAfterSwitch;
        TeencodeCheck.IsChecked = c.Vi.Teencode;
        LatexCheck.IsChecked = c.Vi.LatexSymbols;
        AutoCapitalizeCheck.IsChecked = c.Vi.AutoCapitalize;
        AutoSpaceCheck.IsChecked = c.Vi.AutoSpaceAfterPunctuation;
        ShortTypingCheck.IsChecked = c.Vi.ShortTyping;
        TypoCheck.IsChecked = c.Vi.TypoCorrection;
        SpaceSlipCheck.IsChecked = c.Vi.SpaceSlipCorrection;
        VimModeCheck.IsChecked = c.Vi.VimMode;
        PhraseCheck.IsChecked = c.Vi.PhraseCorrection;
        AutoCharsetByFontCheck.IsChecked = c.Vi.AutoCharsetByFont;
        ApplyChineseTabVisibility(c.EnableChinese);
        HookInstantSave();
        _initializing = false;
    }

    private void RefreshRimeStatus()
    {
        RimeStatusText.Text = string.Format(_ime.T("zh.dict.status"), _ime.Chinese.DictionaryCount);
        RimeStatusText.ToolTip = _ime.Config.Zh.ExternalDictionaryDir ?? RimeIceDownloader.DefaultDirectory;
    }

    private void SetRimeBusy(bool busy)
    {
        _rimeBusy = busy;
        if (_closed) return;
        DownloadRimeButton.IsEnabled = BrowseRimeButton.IsEnabled = ReloadRimeButton.IsEnabled = !busy;
        if (busy) RimeStatusText.Text = "…";
        else RefreshRimeStatus();
    }

    private async Task ReloadRimeAsync(CancellationToken token = default)
    {
        await _ime.Chinese.ReloadDictionariesAsync(token);
        _ime.ResetEngines();
    }

    private async Task RunRimeTaskAsync(Func<Task> action)
    {
        if (_rimeBusy || _closed) return;
        SetRimeBusy(true);
        try
        {
            await action();
        }
        catch (OperationCanceledException) when (_closed)
        {
        }
        catch (Exception ex)
        {
            if (!_closed) MessageBox.Show(this, ex.Message, "TriKey");
        }
        finally
        {
            SetRimeBusy(false);
        }
    }

    private void OnReloadRime(object sender, RoutedEventArgs e) => _ = RunRimeTaskAsync(() => ReloadRimeAsync());

    // Like the user dictionary, the folder choice is persisted immediately.
    private void OnBrowseRime(object sender, RoutedEventArgs e)
    {
        if (_rimeBusy || _closed) return;
        using var dialog = new System.Windows.Forms.FolderBrowserDialog();
        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK || _closed || _rimeBusy) return;
        _ime.Config.Zh.ExternalDictionaryDir = dialog.SelectedPath;
        _ime.SaveConfig();
        _ = RunRimeTaskAsync(() => ReloadRimeAsync());
    }

    private async void OnDownloadRime(object sender, RoutedEventArgs e)
    {
        if (_rimeBusy || _rimeCts is not null || _closed) return;
        var cts = _rimeCts = new CancellationTokenSource();
        try
        {
            await RunRimeTaskAsync(async () =>
            {
                await RimeIceDownloader.DownloadAsync(cts.Token);
                if (_closed) return;
                _ime.Config.Zh.ExternalDictionaryDir = null;   // use the download folder
                _ime.SaveConfig();
                await ReloadRimeAsync(cts.Token);
            });
        }
        finally
        {
            _rimeCts = null;
            cts.Dispose();
        }
    }

    private static void Fill<T>(ComboBox box, IEnumerable<T> items, T selected)
    {
        box.ItemsSource = items.ToList();
        box.SelectedItem = selected;
        if (box.SelectedIndex < 0) box.SelectedIndex = 0;
    }

    private void Localize()
    {
        var t = _ime.T;
        var en = _ime.Config.Language == "en";
        Title = $"TriKey - {t("menu.settings")}";
        VietnameseTab.Header = t("settings.tab.vi");
        MacroTab.Header = t("settings.tab.macro");
        ChineseTab.Header = t("settings.tab.zh");
        ControlGroup.Header = t("settings.control");
        ModeLabel.Text = t("settings.mode");
        OtherGroup.Header = t("settings.other");
        MacroGroup.Header = t("settings.macros");
        SystemGroup.Header = t("settings.system");
        SystemTab.Header = t("settings.tab.system");
        AboutTab.Header = t("settings.tab.about");
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        var verText = version is not null ? $"{version.Major}.{version.Minor}.{version.Build}" : "1.0.0";
        var meta = $"{string.Format(t("about.version"), verText)} · {t("about.tagline")}";
        if (StartupService.IsAdministrator()) meta += $" · {t("about.admin")}";
        AboutMetaText.Text = meta;
        AboutDescText.Text = t("about.description");
        AppearanceGroup.Header = t("about.appearance");
        AboutLangLabel.Text = t("general.language");
        AboutThemeLabel.Text = t("general.theme");
        AboutThemeSystemBtn.Content = t("theme.system");
        AboutThemeLightBtn.Content = t("theme.light");
        AboutThemeDarkBtn.Content = t("theme.dark");
        StatsBackupGroup.Header = t("about.statsbackup");
        StatsResetButton.Content = t("about.stats.reset");
        ExportBackupButton.Content = t("about.backup.export");
        ImportBackupButton.Content = t("about.backup.import");
        RefreshStatsDisplay();
        RefreshAboutAppearanceButtons();
        MacroListLabel.Text = t("vi.macro");
        EditMacrosButton.Content = t("settings.tab.macro");
        ClipboardCheck.Content = t("vi.clipboard");
        FixBrowserSuggestCheck.Content = t("vi.fixbrowser");
        RetypeCheck.Content = t("vi.retype");
        RetypeCheck.ToolTip = en
            ? "Automatically retype Vietnamese words if you forgot to switch from EN to VI."
            : "Tự động chuyển lại chữ có dấu khi bạn lỡ gõ tiếng Việt ở chế độ EN rồi bấm chuyển sang VI.";
        TeencodeCheck.Content = t("vi.teencode");
        TeencodeCheck.ToolTip = en
            ? "Keep Vietnamese diacritics on chat/teencode spellings (zậy, fải, đag...)."
            : "Giữ dấu cho các từ kiểu chat/teencode (zậy, fải, đag, dzô...).";
        LatexCheck.Content = t("vi.latex");
        LatexCheck.ToolTip = en
            ? "Type LaTeX commands like \\alpha, \\sum, \\leq followed by Space to insert Unicode math symbols."
            : "Gõ lệnh LaTeX như \\alpha, \\sum, \\leq rồi Space để chèn ký hiệu toán học.";
        AutoCapitalizeCheck.Content = t("vi.autocapitalize");
        AutoCapitalizeCheck.ToolTip = en
            ? "Automatically capitalize the first letter after '.', '!', '?' + Space or Enter."
            : "Tự động viết hoa chữ cái đầu câu sau dấu '.', '!', '?' + Space hoặc Enter.";
        AutoSpaceCheck.Content = t("vi.autospace");
        AutoSpaceCheck.ToolTip = en
            ? "Automatically insert a space after punctuation (.,!?;:) when typing the next word."
            : "Tự động thêm dấu cách sau dấu câu (.,!?;:) khi bạn gõ tiếp từ sau (vd: chào.bạn → chào. bạn).";
        ShortTypingCheck.Content = t("vi.shorttyping");
        ShortTypingCheck.ToolTip = en
            ? "Shorten onsets (z→đ, f→ph, j→gi, q→qu) and finals (g→ng, h→nh, k→ch) in Telex/VNI."
            : "Gõ tắt phụ âm đầu (z→đ, f→ph, j→gi, q→qu) và cuối (g→ng, h→nh, k→ch) bằng Telex/VNI.";
        TypoCheck.Content = t("vi.typocorrection");
        TypoCheck.ToolTip = en
            ? "Automatically fix adjacent swapped-key typos using the Vietnamese dictionary (e.g. phmis → phím)."
            : "Tự sửa lỗi gõ đảo 2 phím cạnh nhau bằng từ điển tiếng Việt (vd: phmis → phím).";
        SpaceSlipCheck.Content = t("vi.spaceslip");
        SpaceSlipCheck.ToolTip = en
            ? "Fix words when Space is pressed one key too early or late (e.g. truowc sddi → trước đi)."
            : "Tự sửa khi lỡ bấm Space sớm/muộn 1 phím (vd: truowc sddi → trước đi).";
        VimModeCheck.Content = t("vi.vimmode");
        PhraseCheck.Content = t("vi.phrase");
        AutoCharsetByFontCheck.Content = t("vi.autofont");
        CustomKeymapButton.Content = t("vi.customkeymap");
        PhraseEditorButton.Content = t("vi.phraseeditor");
        VimModeCheck.ToolTip = en
            ? "Pause Vietnamese transforms after Esc or Ctrl+[ in terminal apps until Insert mode (i/a/o...)."
            : "Tạm tắt bỏ dấu tiếng Việt sau khi bấm Esc hoặc Ctrl+[ trong Terminal cho tới khi vào lại Insert mode (i/a/o...).";
        DownloadRimeButton.Content = t("zh.dict.download");
        BrowseRimeButton.Content = t("zh.dict.browse");
        ReloadRimeButton.Content = t("zh.dict.reload");
        BeepCheck.Content = t("general.beep");
        NotifyCheck.Content = t("general.notify");
        GameModeCheck.Content = t("general.gamemode");
        ShowOnStartupCheck.Content = t("general.showonstartup");
        HideBarCheck.Content = t("general.hidebar");
        EnableZhCheck.Content = t("general.enablezh");
        AutoUpdateCheck.Content = t("general.autoupdate");
        StartupCheck.ToolTip = en ? "Automatically start TriKey when you sign in to Windows." : "Tự động mở TriKey khi bạn bật máy tính.";
        RunAsAdminCheck.ToolTip = en ? "Allows typing in Administrator apps (Task Manager, games, system tools)." : "Cho phép gõ tiếng Việt trong các phần mềm chạy quyền Admin (Task Manager, game...).";
        BypassUacCheck.ToolTip = en ? "Uses Windows Task Scheduler so you don't see the UAC prompt on every startup." : "Dùng Task Scheduler để không bị hỏi lại bảng xác nhận UAC mỗi lần mở máy.";
        ShowOnStartupCheck.ToolTip = en ? "Open this Settings window automatically when TriKey starts." : "Tự động mở bảng Cài đặt này mỗi khi khởi động TriKey.";
        HideBarCheck.ToolTip = en ? "Hide the floating bar on screen and keep only the System Tray icon." : "Ẩn thanh nổi trên màn hình, chỉ giữ lại biểu tượng nhỏ ở khay hệ thống.";
        EnableZhCheck.ToolTip = en ? "Disable this if you only type Vietnamese/English (2-step hotkey switch)." : "Bỏ tích nếu bạn chỉ gõ Việt/Anh (phím tắt chỉ đảo 2 lần như UniKey/EVKey).";
        AutoUpdateCheck.ToolTip = en ? "Silently download updates in the background on startup." : "Tự động kiểm tra và tải bản cập nhật mới ngầm khi khởi động.";
        BeepCheck.ToolTip = en ? "Play a short beep sound when switching input modes." : "Phát tiếng bíp nhỏ khi chuyển đổi giữa các chế độ gõ.";
        NotifyCheck.ToolTip = en ? "Show a notification when switching input modes." : "Hiện thông báo ngắn khi chuyển đổi chế độ gõ.";
        ThemeBox.ToolTip = en ? "Follow Windows theme, Light, or Dark." : "Theo chủ đề Windows, Sáng, hoặc Tối.";
        AppAwareCheck.ToolTip = en ? "Remember and switch input mode automatically per application." : "Tự động nhớ và chuyển chế độ gõ riêng cho từng ứng dụng.";
        FreeMarkingCheck.ToolTip = en ? "Allow typing tone marks anywhere in the word (e.g. hoa + s -> hóa)." : "Cho phép bỏ dấu ở bất kỳ vị trí nào trong từ đang gõ.";
        ModernToneCheck.ToolTip = en ? "Place tone on the second vowel (oà, uý instead of òa, úy)." : "Đặt dấu thanh theo kiểu mới (oà, uý thay vì òa, úy).";
        SpellCheck.ToolTip = en ? "Skip tone/diacritic rules for invalid Vietnamese syllables." : "Tự động bỏ qua quy tắc bỏ dấu nếu từ không đúng chính tả tiếng Việt.";
        AutoRestoreCheck.ToolTip = en ? "Restore original English keystrokes if the word is invalid Vietnamese." : "Tự động khôi phục lại chữ gốc (tiếng Anh) nếu từ gõ sai chính tả.";
        FjwzCheck.ToolTip = en ? "Allow f, j, w, z as initial consonants." : "Cho phép gõ các phụ âm đầu f, j, w, z.";
        QuickTelexCheck.ToolTip = en ? "Type cc->ch, gg->gi, kk->kh, nn->ng, qq->qu, pp->ph, tt->th." : "Gõ nhanh phụ âm kép: cc->ch, gg->gi, kk->kh, nn->ng, qq->qu, pp->ph, tt->th.";
        MacroCheck.ToolTip = en ? "Automatically expand abbreviations defined in your macro list." : "Tự động thay thế từ viết tắt thành cụm từ đầy đủ.";
        MacroEnglishCheck.ToolTip = en ? "Allow macro expansion even when in EN mode." : "Cho phép dùng gõ tắt ngay cả khi đang ở chế độ tiếng Anh (EN).";
        DonateButton.ToolTip = en ? "Support TriKey development." : "Ủng hộ tác giả phát triển TriKey.";
        FeedbackButton.ToolTip = en ? "Report bugs or suggest features on GitHub." : "Gửi góp ý hoặc báo lỗi trực tiếp trên GitHub.";
        UpdateButton.ToolTip = en ? "Check for a newer version of TriKey." : "Kiểm tra phiên bản TriKey mới nhất.";
        HotkeyLabel.Text = t("wizard.hotkey");
        ThemeLabel.Text = t("general.theme");
        LanguageLabel.Text = t("general.language");
        QuickHotkeyLabel.Text = t("settings.quickhotkey");
        SettingsHotkeyLabel.Text = t("settings.settingshotkey");
        ConvertHotkeyLabel.Text = t("settings.converthotkey");
        QuickConvertHotkeyLabel.Text = t("settings.quickconverthotkey");
        ConvertToViHotkeyLabel.Text = t("settings.converttovihotkey");
        RemoteHotkeyLabel.Text = t("settings.remotehotkey");
        JumpHotkeysLabel.Text = t("settings.jumphotkeys");
        JumpEnLabel.Text = t("settings.jump.en");
        JumpViLabel.Text = t("settings.jump.vi");
        JumpZhLabel.Text = t("settings.jump.zh");
        SearchPlaceholder.Text = t("settings.search");
        DiagButton.Content = t("settings.diag");
        UndoButton.Content = t("tools.undo");
        StartupCheck.Content = t("general.startup");
        RunAsAdminCheck.Content = t("general.runasadmin");
        BypassUacCheck.Content = t("general.bypassuac");
        AppAwareCheck.Content = t("general.appaware");
        CharsetLabel.Text = t("vi.charset");
        MethodLabel.Text = t("vi.method");
        FreeMarkingCheck.Content = t("vi.freemarking");
        ModernToneCheck.Content = t("vi.moderntone");
        SpellCheck.Content = t("vi.spellcheck");
        AutoRestoreCheck.Content = t("vi.autorestore");
        FjwzCheck.Content = t("vi.fjwz");
        QuickTelexCheck.Content = t("vi.quicktelex");
        MacroCheck.Content = t("vi.macro");
        MacroEnglishCheck.Content = t("vi.macro.english");
        PageSizeLabel.Text = t("zh.pagesize");
        TraditionalCheck.Content = t("zh.traditional");
        PunctuationCheck.Content = t("zh.punctuation");
        DictionaryLabel.Text = t("zh.userdict");
        PinButton.Content = t("zh.pin");
        UnpinButton.Content = t("zh.unpin");
        DeleteWordButton.Content = t("zh.delete");
        AddRuleButton.Content = AddMacroButton.Content = AddWordButton.Content = t("common.add");
        RemoveRuleButton.Content = RemoveMacroButton.Content = t("common.remove");
        ImportMacrosButton.Content = t("common.import");
        ExportMacrosButton.Content = t("common.export");
        UpdateButton.Content = t("update.check");
        FeedbackButton.Content = t("menu.feedback");
        DonateButton.Content = t("menu.donate");
        CloseButton.Content = t("settings.close");
    }

    private void ApplyExpanded()
    {
        if (_expanded) UpdateExpandedHeight();
        SearchBar.Visibility = _expanded ? Visibility.Visible : Visibility.Collapsed;
        Tabs.Visibility = _expanded ? Visibility.Visible : Visibility.Collapsed;
        ExpandButton.Content = new AccessText { Text = _ime.T(_expanded ? "settings.collapse" : "settings.expand") };
        if (_expanded && IsLoaded)
            Dispatcher.BeginInvoke(ClampToWorkArea, DispatcherPriority.Loaded);
    }

    private void UpdateExpandedHeight()
    {
        if (!_expanded) return;
        Tabs.Height = Compat.Clamp(GetWorkArea().Height - 280, 240, 430);
    }

    private Rect GetWorkArea()
    {
        var target = PresentationSource.FromVisual(this)?.CompositionTarget;
        if (target is not null && target.TransformFromDevice is var fromDevice)
        {
            var centerPx = target.TransformToDevice.Transform(new Point(Left + ActualWidth / 2, Top + ActualHeight / 2));
            var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)centerPx.X, (int)centerPx.Y));
            var topLeft = fromDevice.Transform(new Point(screen.WorkingArea.Left, screen.WorkingArea.Top));
            var bottomRight = fromDevice.Transform(new Point(screen.WorkingArea.Right, screen.WorkingArea.Bottom));
            return new Rect(topLeft, bottomRight);
        }
        return SystemParameters.WorkArea;
    }

    private void ClampToWorkArea()
    {
        var area = GetWorkArea();
        Left = Compat.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - ActualWidth));
        Top = Compat.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - ActualHeight));
    }

    private void OnToggleExpanded(object sender, RoutedEventArgs e)
    {
        _expanded = !_expanded;
        ApplyExpanded();
    }

    public void OpenMacrosTab()
    {
        if (!_expanded)
        {
            _expanded = true;
            ApplyExpanded();
        }
        Tabs.SelectedItem = MacroTab;
    }

    public void OpenAboutTab()
    {
        if (!_expanded)
        {
            _expanded = true;
            ApplyExpanded();
        }
        Tabs.SelectedItem = AboutTab;
    }

    private void OnEnableChineseChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        ApplyChineseTabVisibility(EnableZhCheck.IsChecked == true);
    }

    private void ApplyChineseTabVisibility(bool enabled)
    {
        ChineseTab.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        if (!enabled && Tabs.SelectedItem == ChineseTab)
            Tabs.SelectedItem = SystemTab;

        var selectedMode = ModeBox.SelectedItem is InputMode m ? m : _initialMode;
        if (!enabled && selectedMode == InputMode.ZH) selectedMode = InputMode.EN;
        var modes = Compat.GetEnumValues<InputMode>().Where(mode => enabled || mode != InputMode.ZH);
        Fill(ModeBox, modes, selectedMode);

        if (enabled)
        {
            RefreshDictionary();
            RefreshRimeStatus();
        }
    }

    private void OnEditMacros(object sender, RoutedEventArgs e) => Tabs.SelectedItem = MacroTab;

    private void RefreshRules() => RuleList.ItemsSource =
        _rules.Select(r => new Row(r.Key, $"{r.Key}  →  {r.Value}")).ToList();

    private void RefreshMacros() => MacroList.ItemsSource =
        _macros.Select(m => new Row(m.Key, $"{m.Key}  →  {m.Value}")).ToList();

    private void RefreshDictionary() => DictionaryList.ItemsSource = _ime.Chinese.GetUserEntries()
        .Select(e => new WordRow(e, $"{(e.Pinned ? "📌 " : "")}{e.Word}  [{e.Pinyin}]  ×{e.Count}")).ToList();

    private sealed record Row(string Key, string Text)
    {
        public override string ToString() => Text;
    }

    private sealed record WordRow(UserEntry Entry, string Text)
    {
        public override string ToString() => Text;
    }

    private void OnAddRule(object sender, RoutedEventArgs e)
    {
        var app = Path.GetFileName(RuleAppBox.Text.Trim());
        if (app.Length == 0) return;
        if (!app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) app += ".exe";
        _rules[app] = (InputMode)RuleModeBox.SelectedItem;
        RuleAppBox.Clear();
        RefreshRules();
        PersistRulesAndMacros(app);
    }

    private void OnRemoveRule(object sender, RoutedEventArgs e)
    {
        if (RuleList.SelectedItem is Row row && _rules.Remove(row.Key))
        {
            RefreshRules();
            PersistRulesAndMacros(row.Key);
        }
    }

    private void OnAddMacro(object sender, RoutedEventArgs e)
    {
        var key = MacroKeyBox.Text.Trim();
        if (key.Length == 0 || MacroValueBox.Text.Length == 0) return;
        _macros[key] = MacroValueBox.Text;
        MacroKeyBox.Clear();
        MacroValueBox.Clear();
        RefreshMacros();
        PersistRulesAndMacros(key);
    }

    private void OnRemoveMacro(object sender, RoutedEventArgs e)
    {
        if (MacroList.SelectedItem is Row row && _macros.Remove(row.Key))
        {
            RefreshMacros();
            PersistRulesAndMacros(row.Key);
        }
    }

    private void OnImportMacros(object sender, RoutedEventArgs e)
    {
        using var dialog = new System.Windows.Forms.OpenFileDialog
        {
            Filter = "Macro files (*.txt)|*.txt|All files (*.*)|*.*",
        };
        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK || _closed) return;
        try
        {
            var parsed = MacroFileHelper.Parse(File.ReadAllText(dialog.FileName, System.Text.Encoding.UTF8));
            if (parsed.Count == 0) return;
            foreach (var (k, v) in parsed) _macros[k] = v;
            RefreshMacros();
            PersistRulesAndMacros($"{parsed.Count} macros");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "TriKey");
        }
    }

    private void OnExportMacros(object sender, RoutedEventArgs e)
    {
        using var dialog = new System.Windows.Forms.SaveFileDialog
        {
            Filter = "Macro files (*.txt)|*.txt|All files (*.*)|*.*",
            FileName = "trikey-macros.txt",
        };
        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK || _closed) return;
        try
        {
            File.WriteAllText(dialog.FileName, MacroFileHelper.Format(_macros), System.Text.Encoding.UTF8);
            ShowSavedToast("Macros", null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "TriKey");
        }
    }

    private void PersistRulesAndMacros(string label)
    {
        var c = _ime.Config;
        c.AppRules.Clear();
        foreach (var (app, ruleMode) in _rules) c.AppRules[app] = ruleMode;
        c.Macros.Clear();
        foreach (var (k, v) in _macros) c.Macros[k] = v;
        _ime.ResetEngines();
        _ime.SaveConfig();
        ShowSavedToast(label, null);
    }

    // Dictionary changes are persisted immediately by the engine.
    private void EditWord(Action<string, string> action)
    {
        if (DictionaryList.SelectedItem is not WordRow row) return;
        action(row.Entry.Word, row.Entry.Pinyin);
        RefreshDictionary();
    }

    private void OnPinWord(object sender, RoutedEventArgs e) => EditWord(_ime.Chinese.PinCandidate);

    private void OnUnpinWord(object sender, RoutedEventArgs e) => EditWord(_ime.Chinese.UnpinCandidate);

    private void OnDeleteWord(object sender, RoutedEventArgs e) => EditWord(_ime.Chinese.DeleteCandidate);

    private void OnAddWord(object sender, RoutedEventArgs e)
    {
        var word = WordBox.Text.Trim();
        var pinyin = PinyinBox.Text.Replace(" ", "").Replace("'", "").ToLowerInvariant();
        if (word.Length == 0 || pinyin.Length == 0) return;
        _ime.Chinese.PinCandidate(word, pinyin);
        WordBox.Clear();
        PinyinBox.Clear();
        RefreshDictionary();
    }

    private void HookInstantSave()
    {
        void BindCheck(CheckBox box, Func<string> label, Action apply)
        {
            RoutedEventHandler handler = (_, _) =>
            {
                if (_initializing || _closed) return;
                var prev = !(box.IsChecked == true);
                apply();
                _ime.UnloadChineseIfDisabled();
                _ime.ResetEngines();
                _ime.SaveConfig();
                ShowSavedToast(label(), () =>
                {
                    box.IsChecked = prev;
                    apply();
                    _ime.UnloadChineseIfDisabled();
                    _ime.ResetEngines();
                    _ime.SaveConfig();
                });
            };
            box.Checked += handler;
            box.Unchecked += handler;
        }

        void BindCombo<T>(ComboBox box, Func<string> label, Func<T> getPrev, Action<T> apply)
        {
            var last = getPrev();
            box.SelectionChanged += (_, _) =>
            {
                if (_initializing || _closed || box.SelectedItem is not T next) return;
                var prev = last;
                last = next;
                apply(next);
                _ime.ResetEngines();
                _ime.SaveConfig();
                ShowSavedToast(label(), () =>
                {
                    last = prev;
                    box.SelectedItem = prev;
                    apply(prev);
                    _ime.ResetEngines();
                    _ime.SaveConfig();
                });
            };
        }

        var c = _ime.Config;
        BindCombo(ModeBox, () => ModeLabel.Text, () => _initialMode, m =>
        {
            if (m != _ime.Router.CurrentMode) _ime.Router.SetMode(m);
        });
        BindCombo(CharsetBox, () => CharsetLabel.Text, () => c.Vi.Charset, v => c.Vi.Charset = v);
        BindCombo(MethodBox, () => MethodLabel.Text, () => c.Vi.InputMethod, v => c.Vi.InputMethod = v);
        BindCombo(HotkeyBox, () => HotkeyLabel.Text, () => c.Hotkey, v => c.Hotkey = v);
        BindCombo(ThemeBox, () => ThemeLabel.Text, () => c.Theme, v =>
        {
            c.Theme = v;
            RefreshAboutAppearanceButtons();
        });
        BindCombo(LanguageBox, () => LanguageLabel.Text, () => c.Language, v =>
        {
            c.Language = v;
            Localize();
        });
        BindCombo(QuickHotkeyBox, () => QuickHotkeyLabel.Text, () => c.QuickToolsHotkey, v => c.QuickToolsHotkey = v);
        BindCombo(SettingsHotkeyBox, () => SettingsHotkeyLabel.Text, () => c.SettingsHotkey, v => c.SettingsHotkey = v);
        BindCombo(ConvertHotkeyBox, () => ConvertHotkeyLabel.Text, () => c.ConvertSelectionHotkey, v => c.ConvertSelectionHotkey = v);
        BindCombo(QuickConvertHotkeyBox, () => QuickConvertHotkeyLabel.Text, () => c.QuickConvertHotkey, v => c.QuickConvertHotkey = v);
        BindCombo(ConvertToViHotkeyBox, () => ConvertToViHotkeyLabel.Text, () => c.ConvertToViHotkey, v => c.ConvertToViHotkey = v);
        BindCombo(RemoteHotkeyBox, () => RemoteHotkeyLabel.Text, () => c.RemoteShortcutHotkey, v => c.RemoteShortcutHotkey = v);
        BindCombo(JumpEnBox, () => JumpEnLabel.Text, () => c.JumpEnHotkey, v => c.JumpEnHotkey = v);
        BindCombo(JumpViBox, () => JumpViLabel.Text, () => c.JumpViHotkey, v => c.JumpViHotkey = v);
        BindCombo(JumpZhBox, () => JumpZhLabel.Text, () => c.JumpZhHotkey, v => c.JumpZhHotkey = v);
        BindCombo(PageSizeBox, () => PageSizeLabel.Text, () => c.Zh.PageSize, v => c.Zh.PageSize = v);

        BindCheck(ShowOnStartupCheck, () => (string)ShowOnStartupCheck.Content, () => c.ShowSettingsOnStartup = ShowOnStartupCheck.IsChecked == true);
        BindCheck(HideBarCheck, () => (string)HideBarCheck.Content, () => c.HideFloatingBar = HideBarCheck.IsChecked == true);
        BindCheck(EnableZhCheck, () => (string)EnableZhCheck.Content, () => c.EnableChinese = EnableZhCheck.IsChecked == true);
        BindCheck(AutoUpdateCheck, () => (string)AutoUpdateCheck.Content, () => c.AutoUpdate = AutoUpdateCheck.IsChecked == true);
        BindCheck(BeepCheck, () => (string)BeepCheck.Content, () => c.BeepOnModeSwitch = BeepCheck.IsChecked == true);
        BindCheck(NotifyCheck, () => (string)NotifyCheck.Content, () => c.ShowModeNotification = NotifyCheck.IsChecked == true);
        BindCheck(GameModeCheck, () => (string)GameModeCheck.Content, () => c.GameModeFullscreen = GameModeCheck.IsChecked == true);
        BindCheck(AppAwareCheck, () => (string)AppAwareCheck.Content, () => c.AppAwareMode = AppAwareCheck.IsChecked == true);
        BindCheck(FreeMarkingCheck, () => (string)FreeMarkingCheck.Content, () => c.Vi.FreeMarking = FreeMarkingCheck.IsChecked == true);
        BindCheck(ModernToneCheck, () => (string)ModernToneCheck.Content, () => c.Vi.ModernTone = ModernToneCheck.IsChecked == true);
        BindCheck(SpellCheck, () => (string)SpellCheck.Content, () => c.Vi.SpellCheck = SpellCheck.IsChecked == true);
        BindCheck(AutoRestoreCheck, () => (string)AutoRestoreCheck.Content, () => c.Vi.AutoRestore = AutoRestoreCheck.IsChecked == true);
        BindCheck(FjwzCheck, () => (string)FjwzCheck.Content, () => c.Vi.AllowFJWZ = FjwzCheck.IsChecked == true);
        BindCheck(QuickTelexCheck, () => (string)QuickTelexCheck.Content, () => c.Vi.QuickTelex = QuickTelexCheck.IsChecked == true);
        BindCheck(ClipboardCheck, () => (string)ClipboardCheck.Content, () => c.Vi.UseClipboardForUnicode = ClipboardCheck.IsChecked == true);
        BindCheck(FixBrowserSuggestCheck, () => (string)FixBrowserSuggestCheck.Content, () => c.Vi.FixBrowserSuggest = FixBrowserSuggestCheck.IsChecked == true);
        BindCheck(RetypeCheck, () => (string)RetypeCheck.Content, () => c.Vi.RetypeAfterSwitch = RetypeCheck.IsChecked == true);
        BindCheck(TeencodeCheck, () => (string)TeencodeCheck.Content, () => c.Vi.Teencode = TeencodeCheck.IsChecked == true);
        BindCheck(LatexCheck, () => (string)LatexCheck.Content, () => c.Vi.LatexSymbols = LatexCheck.IsChecked == true);
        BindCheck(AutoCapitalizeCheck, () => (string)AutoCapitalizeCheck.Content, () => c.Vi.AutoCapitalize = AutoCapitalizeCheck.IsChecked == true);
        BindCheck(AutoSpaceCheck, () => (string)AutoSpaceCheck.Content, () => c.Vi.AutoSpaceAfterPunctuation = AutoSpaceCheck.IsChecked == true);
        BindCheck(ShortTypingCheck, () => (string)ShortTypingCheck.Content, () => c.Vi.ShortTyping = ShortTypingCheck.IsChecked == true);
        BindCheck(TypoCheck, () => (string)TypoCheck.Content, () => c.Vi.TypoCorrection = TypoCheck.IsChecked == true);
        BindCheck(SpaceSlipCheck, () => (string)SpaceSlipCheck.Content, () => c.Vi.SpaceSlipCorrection = SpaceSlipCheck.IsChecked == true);
        BindCheck(VimModeCheck, () => (string)VimModeCheck.Content, () => c.Vi.VimMode = VimModeCheck.IsChecked == true);
        BindCheck(PhraseCheck, () => (string)PhraseCheck.Content, () => c.Vi.PhraseCorrection = PhraseCheck.IsChecked == true);
        BindCheck(AutoCharsetByFontCheck, () => (string)AutoCharsetByFontCheck.Content, () => c.Vi.AutoCharsetByFont = AutoCharsetByFontCheck.IsChecked == true);
        BindCheck(MacroCheck, () => (string)MacroCheck.Content, () => c.Vi.MacroEnabled = MacroCheck.IsChecked == true);
        BindCheck(MacroEnglishCheck, () => (string)MacroEnglishCheck.Content, () => c.Vi.MacroInEnglishMode = MacroEnglishCheck.IsChecked == true);
        BindCheck(TraditionalCheck, () => (string)TraditionalCheck.Content, () => c.Zh.Traditional = TraditionalCheck.IsChecked == true);
        BindCheck(PunctuationCheck, () => (string)PunctuationCheck.Content, () => c.Zh.ZhPunctuation = PunctuationCheck.IsChecked == true);
    }

    private void ShowSavedToast(string label, Action? undoAction)
    {
        _undoAction = undoAction;
        UndoButton.Visibility = undoAction is not null ? Visibility.Visible : Visibility.Collapsed;
        ToastText.Text = string.Format(_ime.T("settings.saved"), label.TrimEnd(':'));
        ToastBorder.Visibility = Visibility.Visible;
        _toastTimer ??= CreateToastTimer();
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    private DispatcherTimer CreateToastTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            ToastBorder.Visibility = Visibility.Collapsed;
            _undoAction = null;
        };
        return timer;
    }

    private void OnUndoToast(object sender, RoutedEventArgs e)
    {
        var undo = _undoAction;
        _undoAction = null;
        _toastTimer?.Stop();
        ToastBorder.Visibility = Visibility.Collapsed;
        if (undo is null || _closed) return;
        _initializing = true;
        try { undo(); }
        finally { _initializing = false; }
    }

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        var query = SearchBox.Text.Trim();
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        if (query.Length < 2) return;

        foreach (TabItem tab in Tabs.Items)
        {
            if (tab.Visibility != Visibility.Visible || tab.Content is not DependencyObject root) continue;
            var match = FindMatchingControl(root, query);
            if (match is null) continue;
            Tabs.SelectedItem = tab;
            Dispatcher.BeginInvoke(() =>
            {
                if (match is FrameworkElement fe) fe.BringIntoView();
                match.Focus();
            }, DispatcherPriority.Background);
            return;
        }
    }

    private static Control? FindMatchingControl(DependencyObject parent, string query)
    {
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is CheckBox cb && cb.Content is string text
                && text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                return cb;
            if (child is TextBlock tb && !string.IsNullOrEmpty(tb.Text)
                && tb.Text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                && i + 1 < count && System.Windows.Media.VisualTreeHelper.GetChild(parent, i + 1) is Control nextControl)
                return nextControl;
            var nested = FindMatchingControl(child, query);
            if (nested is not null) return nested;
        }
        return null;
    }

    private void OnDiagnostics(object sender, RoutedEventArgs e)
    {
        var en = _ime.Config.Language == "en";
        var isAdmin = StartupService.IsAdministrator();
        var hotkeys = new[] { _ime.Config.Hotkey, _ime.Config.QuickToolsHotkey, _ime.Config.SettingsHotkey, _ime.Config.ConvertSelectionHotkey }
            .Where(h => !string.Equals(h, "Off", StringComparison.OrdinalIgnoreCase)).ToList();
        var hasDupHotkey = hotkeys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != hotkeys.Count;
        var dictEntries = _ime.Config.EnableChinese ? _ime.Chinese.DictionaryCount : 0;

        var lines = en
            ? new[]
            {
                $"• Privilege (UIPI): {(isAdmin ? "Administrator (can type in elevated apps)" : "Standard user (won't type into Task Manager/Admin apps)")}",
                $"• Mode: {_ime.Router.CurrentMode} | Method: {_ime.Config.Vi.InputMethod} | Charset: {_ime.Config.Vi.Charset}",
                $"• Hotkey conflict: {(hasDupHotkey ? "WARNING — duplicate hotkeys detected" : "None")}",
                $"• Chinese (rime-ice): {(_ime.Config.EnableChinese ? $"{dictEntries:N0} entries loaded" : "Disabled")}",
                $"• App rules: {_ime.Config.AppRules.Count} | Macros: {_ime.Config.Macros.Count}",
            }
            : new[]
            {
                $"• Quyền (UIPI): {(isAdmin ? "Administrator (gõ được vào mọi app Admin)" : "Người dùng thường (không gõ được vào Task Manager/app Admin)")}",
                $"• Chế độ: {_ime.Router.CurrentMode} | Kiểu gõ: {_ime.Config.Vi.InputMethod} | Bảng mã: {_ime.Config.Vi.Charset}",
                $"• Xung đột phím tắt: {(hasDupHotkey ? "CẢNH BÁO — có phím tắt bị trùng nhau" : "Không có")}",
                $"• Từ điển Trung (rime-ice): {(_ime.Config.EnableChinese ? $"Đã nạp {dictEntries:N0} mục từ" : "Đang tắt")}",
                $"• Quy tắc theo app: {_ime.Config.AppRules.Count} | Gõ tắt: {_ime.Config.Macros.Count}",
            };

        MessageBox.Show(this, string.Join("\n", lines), $"TriKey — {_ime.T("settings.diag")}");
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnDonate(object sender, RoutedEventArgs e)
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("http://nguyenthanhdev.com/donate")
        {
            UseShellExecute = true,
        });
        if (!_ime.Config.DonateThanked)
        {
            _ime.Config.DonateThanked = true;
            _ime.SaveConfig();
            MessageBox.Show(this, _ime.T("donate.thanks"), "TriKey");
        }
    }

    private void OnFeedback(object sender, RoutedEventArgs e)
    {
        var repository = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "UpdateRepository")?.Value?.Split('/');
        if (repository is not [var owner, var name])
        {
            MessageBox.Show(this, _ime.Config.Language == "en"
                ? "No repository is configured for this build."
                : "Bản dựng này chưa cấu hình kho lưu trữ.", "TriKey");
            return;
        }
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo($"https://github.com/{owner}/{name}/issues")
        {
            UseShellExecute = true,
        });
    }

    public void CheckUpdatesFromTray() => OnCheckUpdates(UpdateButton, new RoutedEventArgs());

    private void OnStartupOptionChanged(object sender, RoutedEventArgs e)
    {
        UpdateStartupOptionStates();
        if (_initializing || _closed) return;

        var startWithWindows = StartupCheck.IsChecked == true;
        var runAsAdmin = startWithWindows && RunAsAdminCheck.IsChecked == true;
        var bypassUac = runAsAdmin && BypassUacCheck.IsChecked == true;
        var needsElevationRestart = runAsAdmin && !StartupService.IsAdministrator();

        try
        {
            if (needsElevationRestart && bypassUac)
            {
                _ime.Config.StartWithWindows = startWithWindows;
                _ime.Config.RunAsAdmin = runAsAdmin;
                _ime.Config.BypassUacOnStartup = bypassUac;
            }
            else
            {
                _ime.SetStartWithWindows(startWithWindows, runAsAdmin, bypassUac);
            }
            _ime.SaveConfig();
            ShowSavedToast(_ime.T("general.startup"), null);
            if (needsElevationRestart) ((App)Application.Current).RestartAsAdmin();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException
            or InvalidOperationException or AggregateException or System.Runtime.InteropServices.COMException)
        {
            MessageBox.Show(this, ex.Message, "TriKey");
        }
    }

    private void UpdateStartupOptionStates()
    {
        var startupEnabled = StartupCheck.IsChecked == true;
        RunAsAdminCheck.IsEnabled = startupEnabled;
        BypassUacCheck.IsEnabled = startupEnabled && RunAsAdminCheck.IsChecked == true;
    }

    private void OnImeModeChanged()
    {
        if (_closed) return;
        _initialMode = _ime.Router.CurrentMode;
        ModeBox.SelectedItem = _initialMode;
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _closed = true;
        _toastTimer?.Stop();
        _ime.ModeChanged -= OnImeModeChanged;
        _updateCts?.Cancel();   // disposed by OnCheckUpdates
        _rimeCts?.Cancel();     // disposed by OnDownloadRime
        Dispatcher.BeginInvoke(ImeController.TrimMemory, DispatcherPriority.ApplicationIdle);
    }

    private async void OnCheckUpdates(object sender, RoutedEventArgs e)
    {
        if (!UpdateButton.IsEnabled || _closed) return;
        if (_updateAppliedPendingRestart)
        {
            MessageBox.Show(this, _ime.Config.Language == "en"
                ? "An update has already been staged. Please restart TriKey to apply it."
                : "Bản cập nhật đã sẵn sàng. Hãy khởi động lại TriKey để áp dụng.", "TriKey");
            return;
        }

        var assembly = Assembly.GetExecutingAssembly();
        var repository = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "UpdateRepository")?.Value?.Split('/');
        if (repository is not [var owner, var name])
        {
            MessageBox.Show(this, _ime.Config.Language == "en"
                ? "No update repository is configured for this build."
                : "Bản dựng này chưa cấu hình kho cập nhật.", "TriKey");
            return;
        }

        var currentVersion = UpdateService.ParseVersion(
            assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion)
            ?? assembly.GetName().Version
            ?? new Version(1, 0, 0);

        var cts = new CancellationTokenSource();
        _updateCts = cts;
        UpdateButton.IsEnabled = false;
        string? staging = null;
        try
        {
            var service = new UpdateService(owner, name);
            var release = await service.CheckForUpdateAsync(currentVersion, cts.Token);
            if (_closed) return;
            if (release is null)
            {
                MessageBox.Show(this, _ime.T("update.latest"), "TriKey");
                return;
            }
            var notes = UpdateService.FormatReleaseNotes(release.ReleaseNotes, _ime.Config.Language);
            var dialog = new WhatsNewWindow(release.Version.ToString(3), notes, _ime.Config.Language, isUpdatePrompt: true)
            {
                Owner = this,
            };
            if (dialog.ShowDialog() != true || _closed) return;

            var processPath = Compat.GetProcessPath();
            if (string.IsNullOrEmpty(processPath)
                || !string.Equals(Path.GetFileName(processPath), UpdateService.ExeName, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, _ime.Config.Language == "en"
                    ? "Self-update is only supported when running the packaged TriKey.exe."
                    : "Chỉ hỗ trợ tự cập nhật khi chạy từ tệp đóng gói TriKey.exe.", "TriKey");
                return;
            }

            staging = Path.Combine(Path.GetTempPath(), "TriKey-update-" + Guid.NewGuid().ToString("N"));
            var staged = await service.DownloadAsync(release, staging, cts.Token);
            if (_closed) return;
            UpdateService.ApplyStagedUpdate(staged, processPath!);
            _updateAppliedPendingRestart = true;
            MessageBox.Show(this, _ime.Config.Language == "en"
                ? "Updated. Restart TriKey to use the new version."
                : "Đã cập nhật. Hãy khởi động lại TriKey để dùng bản mới.", "TriKey");
        }
        catch (OperationCanceledException) when (_closed)
        {
        }
        catch (Exception ex)
        {
            if (!_closed) MessageBox.Show(this, ex.Message, "TriKey");
        }
        finally
        {
            if (staging is not null)
            {
                try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            if (_updateCts == cts) _updateCts = null;
            cts.Dispose();
            if (!_closed) UpdateButton.IsEnabled = true;
        }
    }

    private void OnCustomKeymap(object sender, RoutedEventArgs e)
    {
        var dlg = new CustomKeymapWindow(_ime.Config.Vi.CustomKeymap, _ime.Config.Language) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            _ime.SaveConfig();
            ShowSavedToast(_ime.T("vi.customkeymap"), null);
        }
    }

    private void OnPhraseEditor(object sender, RoutedEventArgs e)
    {
        var dlg = new PhraseEditorWindow(_ime.PhraseCorrector, _ime.Config.Language) { Owner = this };
        dlg.ShowDialog();
    }

    private void RefreshStatsDisplay()
    {
        if (AboutStatsText is null) return;
        var s = _ime.Stats.Snapshot();
        var total = s.WordsVi + s.WordsZh + s.WordsEn;
        AboutStatsText.Text = string.Format(_ime.T("about.stats.format"),
            total, s.WordsVi, s.WordsZh, s.WordsEn, s.Corrections, s.PeakWpm);
    }

    private void OnResetStats(object sender, RoutedEventArgs e)
    {
        _ime.Stats.Reset();
        RefreshStatsDisplay();
    }

    private void OnExportBackup(object sender, RoutedEventArgs e)
    {
        _ime.SaveConfig();
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "Zip archive (*.zip)|*.zip",
            FileName = $"TriKey-backup-{DateTime.Now:yyyyMMdd}.zip",
        };
        if (dlg.ShowDialog(this) != true) return;
        int count = BackupService.ExportBackup(dlg.FileName);
        MessageBox.Show(this, string.Format(_ime.T("about.backup.exported"), count), "TriKey");
    }

    private void OnImportBackup(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Zip archive (*.zip)|*.zip",
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            int count = BackupService.ImportBackup(dlg.FileName);
            _ime.ReloadAfterBackupImport();
            MessageBox.Show(this, string.Format(_ime.T("about.backup.imported"), count), "TriKey");
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "TriKey");
        }
    }

    private void OnAboutLangClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string lang } && !string.Equals(LanguageBox.SelectedItem as string, lang, StringComparison.Ordinal))
            LanguageBox.SelectedItem = lang;
    }

    private void OnAboutThemeClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string raw } && Enum.TryParse<AppThemeMode>(raw, out var mode)
            && ThemeBox.SelectedItem as AppThemeMode? != mode)
        {
            ThemeBox.SelectedItem = mode;
        }
    }

    private void RefreshAboutAppearanceButtons()
    {
        if (AboutLangViBtn is null) return;
        var lang = _ime.Config.Language;
        StyleSegmentButton(AboutLangViBtn, !string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase));
        StyleSegmentButton(AboutLangEnBtn, string.Equals(lang, "en", StringComparison.OrdinalIgnoreCase));

        var theme = _ime.Config.Theme;
        StyleSegmentButton(AboutThemeSystemBtn, theme == AppThemeMode.System);
        StyleSegmentButton(AboutThemeLightBtn, theme == AppThemeMode.Light);
        StyleSegmentButton(AboutThemeDarkBtn, theme == AppThemeMode.Dark);
    }

    private static void StyleSegmentButton(Button button, bool active)
    {
        if (active)
        {
            button.SetResourceReference(BackgroundProperty, "SecondaryAccentBrush");
            button.Foreground = System.Windows.Media.Brushes.White;
            button.BorderThickness = new Thickness(0);
            button.FontWeight = FontWeights.SemiBold;
        }
        else
        {
            button.SetResourceReference(BackgroundProperty, "ElevatedBrush");
            button.SetResourceReference(ForegroundProperty, "TextBrush");
            button.BorderThickness = new Thickness(1);
            button.FontWeight = FontWeights.Normal;
        }
    }
}
