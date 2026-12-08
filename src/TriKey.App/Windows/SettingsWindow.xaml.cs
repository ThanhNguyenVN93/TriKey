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
        ShowOnStartupCheck.IsChecked = c.ShowSettingsOnStartup;
        HideBarCheck.IsChecked = c.HideFloatingBar;
        EnableZhCheck.IsChecked = c.EnableChinese;
        AutoUpdateCheck.IsChecked = c.AutoUpdate;
        Fill(HotkeyBox, ["Ctrl+Space", "Ctrl+Shift", "Alt+Z"], c.Hotkey);
        Fill(LanguageBox, ["vi", "en"], c.Language);
        Fill(QuickHotkeyBox, ["Ctrl+.", "Ctrl+Alt+E", "Alt+E", "Off"], c.QuickToolsHotkey);
        Fill(SettingsHotkeyBox, ["Off", "Ctrl+Alt+S", "Alt+S"], c.SettingsHotkey);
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
        DarkCheck.IsChecked = c.DarkMode;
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
        RefreshDictionary();
        FixBrowserSuggestCheck.IsChecked = c.Vi.FixBrowserSuggest;
        RefreshRimeStatus();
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
        MacroListLabel.Text = t("vi.macro");
        EditMacrosButton.Content = t("settings.tab.macro");
        ClipboardCheck.Content = t("vi.clipboard");
        FixBrowserSuggestCheck.Content = t("vi.fixbrowser");
        DownloadRimeButton.Content = t("zh.dict.download");
        BrowseRimeButton.Content = t("zh.dict.browse");
        ReloadRimeButton.Content = t("zh.dict.reload");
        BeepCheck.Content = t("general.beep");
        NotifyCheck.Content = t("general.notify");
        ShowOnStartupCheck.Content = t("general.showonstartup");
        HideBarCheck.Content = t("general.hidebar");
        EnableZhCheck.Content = t("general.enablezh");
        AutoUpdateCheck.Content = t("general.autoupdate");
        var en = _ime.Config.Language == "en";
        StartupCheck.ToolTip = en ? "Automatically start TriKey when you sign in to Windows." : "Tự động mở TriKey khi bạn bật máy tính.";
        RunAsAdminCheck.ToolTip = en ? "Allows typing in Administrator apps (Task Manager, games, system tools)." : "Cho phép gõ tiếng Việt trong các phần mềm chạy quyền Admin (Task Manager, game...).";
        BypassUacCheck.ToolTip = en ? "Uses Windows Task Scheduler so you don't see the UAC prompt on every startup." : "Dùng Task Scheduler để không bị hỏi lại bảng xác nhận UAC mỗi lần mở máy.";
        ShowOnStartupCheck.ToolTip = en ? "Open this Settings window automatically when TriKey starts." : "Tự động mở bảng Cài đặt này mỗi khi khởi động TriKey.";
        HideBarCheck.ToolTip = en ? "Hide the floating bar on screen and keep only the System Tray icon." : "Ẩn thanh nổi trên màn hình, chỉ giữ lại biểu tượng nhỏ ở khay hệ thống.";
        EnableZhCheck.ToolTip = en ? "Disable this if you only type Vietnamese/English (2-step hotkey switch)." : "Bỏ tích nếu bạn chỉ gõ Việt/Anh (phím tắt chỉ đảo 2 lần như UniKey/EVKey).";
        AutoUpdateCheck.ToolTip = en ? "Silently download updates in the background on startup." : "Tự động kiểm tra và tải bản cập nhật mới ngầm khi khởi động.";
        BeepCheck.ToolTip = en ? "Play a short beep sound when switching input modes." : "Phát tiếng bíp nhỏ khi chuyển đổi giữa các chế độ gõ.";
        NotifyCheck.ToolTip = en ? "Show a notification when switching input modes." : "Hiện thông báo ngắn khi chuyển đổi chế độ gõ.";
        DarkCheck.ToolTip = en ? "Switch between Dark and Light interface." : "Chuyển đổi giữa giao diện Tối và Sáng.";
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
        LanguageLabel.Text = t("general.language");
        QuickHotkeyLabel.Text = t("settings.quickhotkey");
        SettingsHotkeyLabel.Text = t("settings.settingshotkey");
        JumpHotkeysLabel.Text = t("settings.jumphotkeys");
        JumpEnLabel.Text = t("settings.jump.en");
        JumpViLabel.Text = t("settings.jump.vi");
        JumpZhLabel.Text = t("settings.jump.zh");
        StartupCheck.Content = t("general.startup");
        RunAsAdminCheck.Content = t("general.runasadmin");
        BypassUacCheck.Content = t("general.bypassuac");
        DarkCheck.Content = t("general.darkmode");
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
        UpdateButton.Content = t("update.check");
        FeedbackButton.Content = t("menu.feedback");
        DonateButton.Content = t("menu.donate");
        SaveButton.Content = t("common.save");
        CancelButton.Content = t("common.cancel");
    }

    private void ApplyExpanded()
    {
        var expanded = _ime.Config.SettingsExpanded;
        if (expanded) UpdateExpandedHeight();
        Tabs.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        ExpandButton.Content = new AccessText { Text = _ime.T(expanded ? "settings.collapse" : "settings.expand") };
        if (expanded && IsLoaded)
            Dispatcher.BeginInvoke(ClampToWorkArea, DispatcherPriority.Loaded);
    }

    private void UpdateExpandedHeight()
    {
        if (!_ime.Config.SettingsExpanded) return;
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

    // Persisted immediately, so the layout is remembered even after Cancel.
    private void OnToggleExpanded(object sender, RoutedEventArgs e)
    {
        _ime.Config.SettingsExpanded = !_ime.Config.SettingsExpanded;
        ApplyExpanded();
        _ime.SaveConfig();
    }

    public void OpenMacrosTab()
    {
        if (!_ime.Config.SettingsExpanded)
        {
            _ime.Config.SettingsExpanded = true;
            ApplyExpanded();
            _ime.SaveConfig();
        }
        Tabs.SelectedItem = MacroTab;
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
    }

    private void OnRemoveRule(object sender, RoutedEventArgs e)
    {
        if (RuleList.SelectedItem is Row row && _rules.Remove(row.Key)) RefreshRules();
    }

    private void OnAddMacro(object sender, RoutedEventArgs e)
    {
        var key = MacroKeyBox.Text.Trim();
        if (key.Length == 0 || MacroValueBox.Text.Length == 0) return;
        _macros[key] = MacroValueBox.Text;
        MacroKeyBox.Clear();
        MacroValueBox.Clear();
        RefreshMacros();
    }

    private void OnRemoveMacro(object sender, RoutedEventArgs e)
    {
        if (MacroList.SelectedItem is Row row && _macros.Remove(row.Key)) RefreshMacros();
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

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var jumpEn = (string)JumpEnBox.SelectedItem;
        var jumpVi = (string)JumpViBox.SelectedItem;
        var jumpZh = (string)JumpZhBox.SelectedItem;
        var assigned = new[] { jumpEn, jumpVi, jumpZh }.Where(x => x != "Off").ToList();
        if (assigned.Count != assigned.Distinct(StringComparer.Ordinal).Count())
        {
            MessageBox.Show(this, _ime.Config.Language == "en"
                ? "Two or more modes are assigned the same jump hotkey. Pick a different one for each."
                : "Hai hoặc nhiều chế độ đang dùng chung một phím tắt nhảy nhanh. Hãy chọn phím khác nhau cho mỗi chế độ.",
                "TriKey");
            return;
        }

        var c = _ime.Config;
        c.Hotkey = (string)HotkeyBox.SelectedItem;
        c.Language = (string)LanguageBox.SelectedItem;
        c.QuickToolsHotkey = (string)QuickHotkeyBox.SelectedItem;
        c.SettingsHotkey = (string)SettingsHotkeyBox.SelectedItem;
        c.JumpEnHotkey = jumpEn;
        c.JumpViHotkey = jumpVi;
        c.JumpZhHotkey = jumpZh;
        c.DarkMode = DarkCheck.IsChecked == true;
        c.AppAwareMode = AppAwareCheck.IsChecked == true;
        // Mutate in place: the engines hold references to these collections.
        c.AppRules.Clear();
        foreach (var (app, ruleMode) in _rules) c.AppRules[app] = ruleMode;
        c.Macros.Clear();
        foreach (var (key, value) in _macros) c.Macros[key] = value;
        c.Vi.Charset = (ViCharset)CharsetBox.SelectedItem;
        c.Vi.InputMethod = (ViInputMethod)MethodBox.SelectedItem;
        c.Vi.FreeMarking = FreeMarkingCheck.IsChecked == true;
        c.Vi.ModernTone = ModernToneCheck.IsChecked == true;
        c.Vi.SpellCheck = SpellCheck.IsChecked == true;
        c.Vi.AutoRestore = AutoRestoreCheck.IsChecked == true;
        c.Vi.AllowFJWZ = FjwzCheck.IsChecked == true;
        c.Vi.QuickTelex = QuickTelexCheck.IsChecked == true;
        c.Vi.MacroEnabled = MacroCheck.IsChecked == true;
        c.Vi.MacroInEnglishMode = MacroEnglishCheck.IsChecked == true;
        c.Zh.PageSize = (int)PageSizeBox.SelectedItem;
        c.Zh.Traditional = TraditionalCheck.IsChecked == true;
        c.Zh.ZhPunctuation = PunctuationCheck.IsChecked == true;
        var startWithWindows = StartupCheck.IsChecked == true;
        var runAsAdmin = startWithWindows && RunAsAdminCheck.IsChecked == true;
        var bypassUac = runAsAdmin && BypassUacCheck.IsChecked == true;
        var needsElevationRestart = runAsAdmin && !StartupService.IsAdministrator();

        if (needsElevationRestart)
        {
            if (!bypassUac)
            {
                try { _ime.SetStartWithWindows(startWithWindows, runAsAdmin, false); }
                catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException
                    or InvalidOperationException or AggregateException or System.Runtime.InteropServices.COMException)
                {
                    MessageBox.Show(this, ex.Message, "TriKey");
                }
            }
            else
            {
                c.StartWithWindows = startWithWindows;
                c.RunAsAdmin = runAsAdmin;
                c.BypassUacOnStartup = bypassUac;
            }
        }
        else
        {
            try
            {
                _ime.SetStartWithWindows(startWithWindows, runAsAdmin, bypassUac);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException
                or InvalidOperationException or AggregateException or System.Runtime.InteropServices.COMException)
            {
                MessageBox.Show(this, ex.Message, "TriKey");
            }
        }
        c.Vi.UseClipboardForUnicode = ClipboardCheck.IsChecked == true;
        c.Vi.FixBrowserSuggest = FixBrowserSuggestCheck.IsChecked == true;
        c.BeepOnModeSwitch = BeepCheck.IsChecked == true;
        c.ShowModeNotification = NotifyCheck.IsChecked == true;
        c.ShowSettingsOnStartup = ShowOnStartupCheck.IsChecked == true;
        c.HideFloatingBar = HideBarCheck.IsChecked == true;
        c.EnableChinese = EnableZhCheck.IsChecked == true;
        c.AutoUpdate = AutoUpdateCheck.IsChecked == true;
        _ime.ResetEngines();
        _ime.SaveConfig();
        // Only when the user picked a different mode; app rules may have switched it meanwhile.
        var mode = (InputMode)ModeBox.SelectedItem;
        if (mode != _initialMode) _ime.Router.SetMode(mode);
        var restartNow = needsElevationRestart && MessageBox.Show(this, _ime.Config.Language == "en"
            ? "Run as Administrator needs a restart to take effect. Restart TriKey now? (Choosing No applies it the next time TriKey starts.)"
            : "Chạy với quyền Admin cần khởi động lại để có hiệu lực. Khởi động lại TriKey ngay bây giờ không? (Chọn Không sẽ áp dụng vào lần TriKey khởi động kế tiếp.)",
            "TriKey", MessageBoxButton.YesNo) == MessageBoxResult.Yes;
        Close();
        if (restartNow) ((App)Application.Current).RestartAsAdmin();
    }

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

    private void OnStartupOptionChanged(object sender, RoutedEventArgs e) => UpdateStartupOptionStates();

    private void UpdateStartupOptionStates()
    {
        var startupEnabled = StartupCheck.IsChecked == true;
        RunAsAdminCheck.IsEnabled = startupEnabled;
        BypassUacCheck.IsEnabled = startupEnabled && RunAsAdminCheck.IsChecked == true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();

    private void OnImeModeChanged()
    {
        if (_closed) return;
        _initialMode = _ime.Router.CurrentMode;
        ModeBox.SelectedItem = _initialMode;
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _closed = true;
        _ime.ModeChanged -= OnImeModeChanged;
        _updateCts?.Cancel();   // disposed by OnCheckUpdates
        _rimeCts?.Cancel();     // disposed by OnDownloadRime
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
            var prompt = string.IsNullOrEmpty(notes)
                ? $"{_ime.T("update.available")}: {release.Version}"
                : $"{_ime.T("update.available")}: {release.Version}\n\n{notes}";
            if (MessageBox.Show(this, prompt, "TriKey",
                    MessageBoxButton.OKCancel) != MessageBoxResult.OK || _closed) return;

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
}
