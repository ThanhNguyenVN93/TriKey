using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using TriKey.App.Services;
using TriKey.Core;

namespace TriKey.App.Windows;

public partial class SettingsWindow : Window
{
    private readonly ImeController _ime;
    private readonly Dictionary<string, InputMode> _rules;
    private readonly Dictionary<string, string> _macros;
    private CancellationTokenSource? _updateCts;
    private bool _closed;
    private bool _updateAppliedPendingRestart;

    public SettingsWindow(ImeController ime)
    {
        _ime = ime;
        var c = ime.Config;
        _rules = new(c.AppRules, StringComparer.OrdinalIgnoreCase);
        _macros = new(c.Macros, StringComparer.Ordinal);
        InitializeComponent();
        Closed += OnWindowClosed;
        Localize();

        Fill(HotkeyBox, ["Ctrl+Space", "Ctrl+Shift", "Alt+Z"], c.Hotkey);
        Fill(LanguageBox, ["vi", "en"], c.Language);
        Fill(RuleModeBox, Enum.GetValues<InputMode>(), InputMode.EN);
        Fill(CharsetBox, Enum.GetValues<ViCharset>(), c.Vi.Charset);
        Fill(MethodBox, Enum.GetValues<ViInputMethod>(), c.Vi.InputMethod);
        Fill(PageSizeBox, [5, 6, 7, 8, 9], Math.Clamp(c.Zh.PageSize, 5, 9));
        StartupCheck.IsChecked = c.StartWithWindows;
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
        GeneralTab.Header = t("settings.general");
        VietnameseTab.Header = t("settings.vietnamese");
        ChineseTab.Header = t("settings.chinese");
        HotkeyLabel.Text = t("wizard.hotkey");
        LanguageLabel.Text = t("general.language");
        StartupCheck.Content = t("general.startup");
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
        SaveButton.Content = t("common.save");
        CancelButton.Content = t("common.cancel");
    }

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
        var c = _ime.Config;
        c.Hotkey = (string)HotkeyBox.SelectedItem;
        c.Language = (string)LanguageBox.SelectedItem;
        c.DarkMode = DarkCheck.IsChecked == true;
        c.AppAwareMode = AppAwareCheck.IsChecked == true;
        // Mutate in place: the engines hold references to these collections.
        c.AppRules.Clear();
        foreach (var (app, mode) in _rules) c.AppRules[app] = mode;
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
        try
        {
            _ime.SetStartWithWindows(StartupCheck.IsChecked == true);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            MessageBox.Show(this, ex.Message, "TriKey");
        }
        _ime.ResetEngines();
        _ime.SaveConfig();
        Close();
    }

    public void CheckUpdatesFromTray() => OnCheckUpdates(UpdateButton, new RoutedEventArgs());

    private void OnCancel(object sender, RoutedEventArgs e) => Close();

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _closed = true;
        _updateCts?.Cancel();
        _updateCts?.Dispose();
        _updateCts = null;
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
            if (MessageBox.Show(this, $"{_ime.T("update.available")}: {release.Version}", "TriKey",
                    MessageBoxButton.OKCancel) != MessageBoxResult.OK || _closed) return;

            var processPath = Environment.ProcessPath;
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
            UpdateService.ApplyStagedUpdate(staged, processPath);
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
