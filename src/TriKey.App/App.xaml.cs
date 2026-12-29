using System.IO;
using System.Windows;
using System.Windows.Threading;
using TriKey.App.Native;
using TriKey.App.Services;
using TriKey.App.Themes;
using TriKey.App.Windows;
using TriKey.Core;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace TriKey.App;

public partial class App : Application
{
    private Mutex? _mutex;
    private ImeController? _ime;
    private Forms.NotifyIcon? _tray;
    private FloatingBarWindow? _bar;
    private CandidateWindow? _candidates;
    private SettingsWindow? _settings;
    private QuickToolsWindow? _quickTools;
    private SetupWizardWindow? _wizard;
    private ModeOsdWindow? _osd;
    private DispatcherTimer? _notifyTimer;
    private Forms.Timer? _trayClickTimer;
    private Drawing.Font? _boldMenuFont;
    private readonly Dictionary<InputMode, Drawing.Icon> _modeIcons = [];

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Contains(StartupService.RunAsAdminArg, StringComparer.OrdinalIgnoreCase)
            && !StartupService.IsAdministrator())
        {
            StartupService.RestartAsAdmin(StartupService.RestartingArg);
            Shutdown();
            return;
        }

        var isRestarting = e.Args.Contains(StartupService.RestartingArg, StringComparer.OrdinalIgnoreCase);
        bool created = false;
        for (int attempt = 0; attempt < (isRestarting ? 20 : 1); attempt++)
        {
            _mutex = new Mutex(initiallyOwned: true, @"Local\TriKey.SingleInstance", out created);
            if (created) break;
            _mutex.Dispose();
            _mutex = null;
            if (isRestarting) Thread.Sleep(100);
        }

        if (!created)
        {
            Shutdown();
            return;
        }

        CleanupOldExecutable();

        try
        {
            _ime = new ImeController();
            AppLog.Info($"Startup: DataDir={AppDataPaths.GetDataDirectory()}, ConfigPath={_ime.ConfigPath}, WizardCompleted={_ime.Config.WizardCompleted}, IsAdmin={StartupService.IsAdministrator()}");
            if (StartupService.IsAdministrator() && _ime.Config.StartWithWindows && _ime.Config.RunAsAdmin && _ime.Config.BypassUacOnStartup)
            {
                try { _ime.SetStartWithWindows(true, true, true); }
                catch { /* Best-effort sync of scheduled task after elevation. */ }
            }
            ThemeManager.Apply(_ime.Config.Theme);
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnSystemUserPreferenceChanged;
            _candidates = new CandidateWindow(_ime);
            _bar = new FloatingBarWindow(_ime, ShowQuickTools, ShowSettings);
            CreateTray();
            _ime.ModeChanged += OnModeChanged;
            _ime.ConfigChanged += OnConfigChanged;
            _ime.QuickToolsRequested += ToggleQuickTools;
            _ime.SettingsRequested += ShowSettings;
            if (!_ime.Config.HideFloatingBar) _bar.Show();
            _ime.Start();
            if (_ime.Config.ShowSettingsOnStartup) ShowSettings();
            if (!_ime.Config.WizardCompleted) ShowWizard();
            ShowPendingWhatsNewIfAny();
            if (!_ime.Config.ShowSettingsOnStartup && _ime.Config.WizardCompleted)
                ImeController.TrimMemory();
            if (_ime.Config.AutoUpdate)
                _ = CheckSilentUpdateAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "TriKey", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    public bool RestartAsAdmin()
    {
        try { _mutex?.ReleaseMutex(); } catch { }
        _mutex?.Dispose();
        _mutex = null;

        if (StartupService.RestartAsAdmin(StartupService.RestartingArg))
        {
            Shutdown();
            return true;
        }

        _mutex = new Mutex(initiallyOwned: true, @"Local\TriKey.SingleInstance", out _);
        return false;
    }

    private void ShowPendingWhatsNewIfAny()
    {
        if (_ime is null || string.IsNullOrWhiteSpace(_ime.Config.PendingWhatsNewVersion)) return;
        var pendingVer = UpdateService.ParseVersion(_ime.Config.PendingWhatsNewVersion);
        var currentVer = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
        if (pendingVer is null || (currentVer is not null && UpdateService.IsNewer(pendingVer, currentVer)))
            return;

        var notes = UpdateService.FormatReleaseNotes(_ime.Config.PendingWhatsNewNotes, _ime.Config.Language);
        var versionText = pendingVer.ToString(3);
        _ime.Config.PendingWhatsNewVersion = null;
        _ime.Config.PendingWhatsNewNotes = null;
        _ime.SaveConfig();
        new WhatsNewWindow(versionText, notes, _ime.Config.Language, isUpdatePrompt: false).Show();
    }

    private async Task CheckSilentUpdateAsync()
    {
        string? staging = null;
        try
        {
            await Task.Delay(5000);
            var processPath = Compat.GetProcessPath();
            if (string.IsNullOrEmpty(processPath)
                || !string.Equals(Path.GetFileName(processPath), UpdateService.ExeName, StringComparison.OrdinalIgnoreCase))
                return;

            var assembly = System.Reflection.Assembly.GetExecutingAssembly();
            var repository = assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
                .OfType<System.Reflection.AssemblyMetadataAttribute>()
                .FirstOrDefault(a => a.Key == "UpdateRepository")?.Value?.Split('/');
            if (repository is not [var owner, var name]) return;

            var currentVersion = UpdateService.ParseVersion(
                assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                    .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
                    .FirstOrDefault()?.InformationalVersion)
                ?? assembly.GetName().Version
                ?? new Version(1, 0, 0);

            var service = new UpdateService(owner, name);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var release = await service.CheckForUpdateAsync(currentVersion, cts.Token);
            if (release is null) return;

            staging = Path.Combine(Path.GetTempPath(), "TriKey-update-" + Guid.NewGuid().ToString("N"));
            var staged = await service.DownloadAsync(release, staging, cts.Token);
            UpdateService.ApplyStagedUpdate(staged, processPath!);
            if (_ime is not null)
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    _ime.Config.PendingWhatsNewVersion = release.Version.ToString(3);
                    _ime.Config.PendingWhatsNewNotes = release.ReleaseNotes;
                    _ime.SaveConfig();
                });
            }
        }
        catch
        {
            // Silent background update: ignore network/filesystem errors.
        }
        finally
        {
            if (staging is not null)
            {
                try { Directory.Delete(staging, recursive: true); } catch { }
            }
        }
    }

    private static void CleanupOldExecutable()
    {
        var processPath = Compat.GetProcessPath();
        if (string.IsNullOrEmpty(processPath)) return;
        var dir = Path.GetDirectoryName(processPath);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
        foreach (var oldPath in Directory.GetFiles(dir, "*.old"))
        {
            try { File.Delete(oldPath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private void CreateTray()
    {
        foreach (var mode in Compat.GetEnumValues<InputMode>())
            _modeIcons[mode] = CreateModeIcon(mode);
        _tray = new Forms.NotifyIcon
        {
            Icon = _modeIcons.GetValueOrDefault(InputMode.EN, Drawing.SystemIcons.Application),
            Visible = true
        };
        // A single left-click cycles the mode; a double-click opens Settings instead.
        // NotifyIcon fires MouseClick for both clicks of a double-click, so defer the
        // cycle action until we know a second click isn't about to turn it into one.
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button != Forms.MouseButtons.Left) return;
            _trayClickTimer ??= new Forms.Timer { Interval = Forms.SystemInformation.DoubleClickTime };
            _trayClickTimer.Stop();
            _trayClickTimer.Tick -= OnTrayClickTimerTick;
            _trayClickTimer.Tick += OnTrayClickTimerTick;
            _trayClickTimer.Start();
        };
        _tray.DoubleClick += (_, _) =>
        {
            _trayClickTimer?.Stop();
            ShowSettings();
        };
        if (!_ime.Config.EnableChinese) _ime.UnloadChineseIfDisabled();
        BuildTrayMenu();
        UpdateTray();
    }

    private static Drawing.Icon CreateModeIcon(InputMode mode)
    {
        using var bmp = new Drawing.Bitmap(32, 32, Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Drawing.Graphics.FromImage(bmp);
        g.SmoothingMode = Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.PixelOffsetMode = Drawing.Drawing2D.PixelOffsetMode.HighQuality;
        g.TextRenderingHint = Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.Clear(Drawing.Color.Transparent);

        var bg = mode switch
        {
            InputMode.VI => Drawing.Color.FromArgb(255, 0xFF, 0x57, 0x22),
            InputMode.ZH => Drawing.Color.FromArgb(255, 0x22, 0x8B, 0xE6),
            _ => Drawing.Color.FromArgb(255, 0x3B, 0x42, 0x52),
        };
        using var path = new Drawing.Drawing2D.GraphicsPath();
        const float pad = 0f, w = 32f, r = 6f;
        path.AddArc(pad, pad, r * 2, r * 2, 180, 90);
        path.AddArc(pad + w - r * 2, pad, r * 2, r * 2, 270, 90);
        path.AddArc(pad + w - r * 2, pad + w - r * 2, r * 2, r * 2, 0, 90);
        path.AddArc(pad, pad + w - r * 2, r * 2, r * 2, 90, 90);
        path.CloseFigure();

        using var brush = new Drawing.SolidBrush(bg);
        g.FillPath(brush, path);

        var label = mode switch { InputMode.VI => "V", InputMode.ZH => "中", _ => "E" };
        using var font = new Drawing.Font("Segoe UI", mode == InputMode.ZH ? 21f : 25f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Pixel);
        using var sf = new Drawing.StringFormat(Drawing.StringFormat.GenericTypographic)
        {
            Alignment = Drawing.StringAlignment.Center,
            LineAlignment = Drawing.StringAlignment.Center,
        };
        g.DrawString(label, font, Drawing.Brushes.White, new Drawing.RectangleF(0, 0, 32, 32), sf);

        var hIcon = bmp.GetHicon();
        try
        {
            using var wrapped = Drawing.Icon.FromHandle(hIcon);
            return (Drawing.Icon)wrapped.Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(hIcon);
        }
    }

    private void ApplyTrayChange(Action update) => Dispatcher.BeginInvoke(new Action(() =>
    {
        if (_ime is null) return;
        update();
        _ime.ResetEngines();
        _ime.SaveConfig();
    }));

    private void BuildTrayMenu()
    {
        var menu = new Forms.ContextMenuStrip();
        foreach (var mode in Compat.GetEnumValues<InputMode>())
        {
            if (mode == InputMode.ZH && !_ime!.Config.EnableChinese) continue;
            menu.Items.Add(mode.ToString(), null, (_, _) => _ime!.Router.SetMode(mode)).Tag = mode;
        }
        menu.Items.Add($"{_ime!.T("menu.cyclehotkey")} ({_ime.Config.Hotkey})", null, (_, _) => _ime!.Router.Cycle());
        menu.Items.Add(new Forms.ToolStripSeparator());

        var hotkey = _ime!.Config.QuickToolsHotkey;
        var quickTools = hotkey == "Off" ? _ime.T("menu.quicktools") : $"{_ime.T("menu.quicktools")} ({hotkey})";
        menu.Items.Add(quickTools, null, (_, _) => ShowQuickTools());
        menu.Items.Add(_ime.T("menu.converter"), null, (_, _) => ShowQuickTools(QuickToolsTab.Converter));
        menu.Items.Add(new Forms.ToolStripSeparator());

        var onOff = _ime.Config.Language == "en" ? ("On", "Off") : ("Đang bật", "Đang tắt");
        menu.Items.Add(new Forms.ToolStripMenuItem(
            $"{_ime.T("vi.spellcheck")} ({(_ime.Config.Vi.SpellCheck ? onOff.Item1 : onOff.Item2)})", null,
            (_, _) => ApplyTrayChange(() =>
            {
                _ime.Config.Vi.SpellCheck = !_ime.Config.Vi.SpellCheck;
                ShowTrayToggleToast(_ime.T("vi.spellcheck"), _ime.Config.Vi.SpellCheck);
            }))
        { Checked = _ime.Config.Vi.SpellCheck });
        menu.Items.Add(new Forms.ToolStripMenuItem(
            $"{_ime.T("vi.macro")} ({(_ime.Config.Vi.MacroEnabled ? onOff.Item1 : onOff.Item2)})", null,
            (_, _) => ApplyTrayChange(() =>
            {
                _ime.Config.Vi.MacroEnabled = !_ime.Config.Vi.MacroEnabled;
                ShowTrayToggleToast(_ime.T("vi.macro"), _ime.Config.Vi.MacroEnabled);
            }))
        { Checked = _ime.Config.Vi.MacroEnabled });
        menu.Items.Add(_ime.T("menu.macros.edit"), null, (_, _) => { ShowSettings(); _settings?.OpenMacrosTab(); });

        var methodMenu = new Forms.ToolStripMenuItem(_ime.T("vi.method"));
        foreach (var method in Compat.GetEnumValues<ViInputMethod>())
        {
            var m = method;
            methodMenu.DropDownItems.Add(new Forms.ToolStripMenuItem(m.ToString(), null,
                (_, _) => ApplyTrayChange(() => _ime.Config.Vi.InputMethod = m))
            { Checked = _ime.Config.Vi.InputMethod == m });
        }
        menu.Items.Add(methodMenu);

        var charsetMenu = new Forms.ToolStripMenuItem(_ime.T("vi.charset"));
        foreach (var (cs, label) in new[]
        {
            (ViCharset.Unicode, _ime.T("vi.charset") == "Bảng mã" ? "Unicode dựng sẵn" : "Unicode"),
            (ViCharset.UnicodeCompound, _ime.T("vi.charset") == "Bảng mã" ? "Unicode tổ hợp" : "Unicode Compound"),
            (ViCharset.TCVN3, "TCVN3 (ABC)"),
            (ViCharset.VNIWindows, "VNI Windows"),
            (ViCharset.CP1258, "Vietnamese Locale CP 1258"),
            (ViCharset.VIQR, "VIQR"),
        })
        {
            var c = cs;
            charsetMenu.DropDownItems.Add(new Forms.ToolStripMenuItem(label, null,
                (_, _) => ApplyTrayChange(() => _ime.Config.Vi.Charset = c))
            { Checked = _ime.Config.Vi.Charset == c });
        }
        menu.Items.Add(charsetMenu);

        var zhMenu = new Forms.ToolStripMenuItem(_ime.T("settings.chinese"));
        zhMenu.DropDownItems.Add(new Forms.ToolStripMenuItem(_ime.T("general.enablezh"), null,
            (_, _) => ApplyTrayChange(() => _ime.Config.EnableChinese = !_ime.Config.EnableChinese))
        { Checked = _ime.Config.EnableChinese });
        zhMenu.DropDownItems.Add(new Forms.ToolStripSeparator());
        zhMenu.DropDownItems.Add(new Forms.ToolStripMenuItem(_ime.T("zh.traditional"), null,
            (_, _) => ApplyTrayChange(() => _ime.Config.Zh.Traditional = !_ime.Config.Zh.Traditional))
        { Checked = _ime.Config.Zh.Traditional });
        zhMenu.DropDownItems.Add(new Forms.ToolStripMenuItem(_ime.T("zh.punctuation"), null,
            (_, _) => ApplyTrayChange(() => _ime.Config.Zh.ZhPunctuation = !_ime.Config.Zh.ZhPunctuation))
        { Checked = _ime.Config.Zh.ZhPunctuation });
        menu.Items.Add(zhMenu);

        menu.Items.Add(new Forms.ToolStripSeparator());
        _boldMenuFont ??= new Drawing.Font(menu.Font, Drawing.FontStyle.Bold);
        var settingsHotkey = _ime.Config.SettingsHotkey;
        var settingsLabel = settingsHotkey == "Off" ? _ime.T("menu.settings") : $"{_ime.T("menu.settings")} ({settingsHotkey})";
        var settingsItem = new Forms.ToolStripMenuItem(settingsLabel, null,
            (_, _) => ShowSettings()) { Font = _boldMenuFont };
        // Changing Font after construction doesn't resize the item, which left it
        // overlapping the item below when the bold text was wider than the default.
        settingsItem.AutoSize = false;
        settingsItem.Size = Forms.TextRenderer.MeasureText(settingsItem.Text, _boldMenuFont) + new Drawing.Size(40, 8);
        menu.Items.Add(settingsItem);
        menu.Items.Add(_ime.T("settings.tab.about"), null, (_, _) => { ShowSettings(); _settings?.OpenAboutTab(); });
        menu.Items.Add(_ime.T("menu.guide"), null, (_, _) => new GuideWindow(_ime!).Show());
        menu.Items.Add(_ime.T("wizard.title"), null, (_, _) => ShowWizard());
        menu.Items.Add(_ime.T("update.check"), null, (_, _) => { ShowSettings(); _settings?.CheckUpdatesFromTray(); });
        var barToggleLabel = _ime.Config.HideFloatingBar
            ? (_ime.Config.Language == "en" ? "Show floating bar" : "Hiện thanh nổi")
            : (_ime.Config.Language == "en" ? "Hide floating bar" : "Ẩn thanh nổi");
        menu.Items.Add(barToggleLabel, null,
            (_, _) => ApplyTrayChange(() => _ime.Config.HideFloatingBar = !_ime.Config.HideFloatingBar));
        menu.Items.Add(new Forms.ToolStripMenuItem(_ime.T("general.beep"), null,
            (_, _) => ApplyTrayChange(() =>
            {
                _ime.Config.BeepOnModeSwitch = !_ime.Config.BeepOnModeSwitch;
                ShowTrayToggleToast(_ime.T("general.beep"), _ime.Config.BeepOnModeSwitch);
            }))
        { Checked = _ime.Config.BeepOnModeSwitch });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(_ime.T("menu.exit"), null, (_, _) => Shutdown());

        var old = _tray!.ContextMenuStrip;
        _tray.ContextMenuStrip = menu;
        old?.Dispose();
    }

    private void UpdateTray()
    {
        if (_tray is null || _ime is null) return;
        var current = _ime.Router.CurrentMode;
        if (_modeIcons.TryGetValue(current, out var icon)) _tray.Icon = icon;
        _tray.Text = $"TriKey - {current}";
        foreach (var item in _tray.ContextMenuStrip!.Items.OfType<Forms.ToolStripMenuItem>())
            item.Checked = item.Tag is InputMode mode && mode == current;
    }

    private void OnModeChanged()
    {
        UpdateTray();
        if (_ime is null || !_ime.Config.ShowModeNotification) return;
        _notifyTimer ??= CreateNotifyTimer();
        _notifyTimer.Stop();
        _notifyTimer.Start();
    }

    private DispatcherTimer CreateNotifyTimer()
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (_ime is null || !_ime.Config.ShowModeNotification) return;
            var mode = _ime.Router.CurrentMode;
            var (badge, color) = ModeOsdWindow.BadgeForMode(mode);
            (_osd ??= new ModeOsdWindow()).ShowMessage(badge, color, $"{_ime.T("settings.mode")}: {mode}");
        };
        return timer;
    }

    private void ShowTrayToggleToast(string feature, bool enabled)
    {
        var state = _ime?.Config.Language == "en"
            ? (enabled ? "Enabled" : "Disabled")
            : (enabled ? "Đã bật" : "Đã tắt");
        var color = enabled
            ? System.Windows.Media.Color.FromRgb(0x22, 0x8B, 0xE6)
            : System.Windows.Media.Color.FromRgb(0x64, 0x74, 0x8B);
        (_osd ??= new ModeOsdWindow()).ShowMessage(enabled ? "✓" : "✕", color, $"{feature}: {state}");
    }

    private void OnConfigChanged()
    {
        ThemeManager.Apply(_ime!.Config.Theme);
        if (!_ime.Config.EnableChinese && _ime.Router.CurrentMode == InputMode.ZH)
            _ime.Router.SetMode(InputMode.VI);
        if (_ime.Config.HideFloatingBar) _bar?.Hide();
        else _bar?.Show();
        if (!_ime.Config.EnableChinese) _ime.UnloadChineseIfDisabled();
        BuildTrayMenu();
        UpdateTray();
    }

    private void OnTrayClickTimerTick(object? sender, EventArgs e)
    {
        _trayClickTimer!.Stop();
        _ime!.Router.Cycle();
    }

    private void ShowSettings()
    {
        if (_settings is null)
        {
            _settings = new SettingsWindow(_ime!);
            _settings.Closed += (_, _) => _settings = null;
            _settings.Show();
        }
        if (_settings.WindowState == WindowState.Minimized) _settings.WindowState = WindowState.Normal;
        _settings.Activate();
    }

    private void ToggleQuickTools()
    {
        if (_quickTools is null) ShowQuickTools();
        else _quickTools.Close();
    }

    private void ShowQuickTools() => ShowQuickTools(null);

    private void ShowQuickTools(QuickToolsTab? tab)
    {
        if (_quickTools is null)
        {
            _quickTools = new QuickToolsWindow(_ime!);
            _quickTools.Closed += (_, _) => _quickTools = null;
            _quickTools.Show();
        }
        if (tab is { } target) _quickTools.SelectTab(target);
        _quickTools.Activate();
    }

    private void ShowWizard()
    {
        if (_wizard is null)
        {
            _wizard = new SetupWizardWindow(_ime!);
            _wizard.Closed += (_, _) => _wizard = null;
            _wizard.Show();
        }
        _wizard.Activate();
    }

    private void OnSystemUserPreferenceChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category != Microsoft.Win32.UserPreferenceCategory.General || _ime is null) return;
        if (_ime.Config.Theme != AppThemeMode.System) return;
        Dispatcher.BeginInvoke(() => ThemeManager.Apply(AppThemeMode.System));
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnSystemUserPreferenceChanged;
        _notifyTimer?.Stop();
        _osd?.Close();
        _osd = null;
        _trayClickTimer?.Stop();
        _trayClickTimer?.Dispose();
        _ime?.Dispose();
        if (_tray is not null)
        {
            _tray.Visible = false;
            _tray.ContextMenuStrip?.Dispose();
            _tray.Dispose();
            _tray = null;
        }
        foreach (var icon in _modeIcons.Values) icon.Dispose();
        _modeIcons.Clear();
        _boldMenuFont?.Dispose();
        _boldMenuFont = null;
        _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
