using System.IO;
using System.Windows;
using TriKey.App.Services;
using TriKey.App.Themes;
using TriKey.App.Windows;
using TriKey.Core;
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

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _mutex = new Mutex(initiallyOwned: true, @"Local\TriKey.SingleInstance", out var created);
        if (!created)
        {
            _mutex.Dispose();
            _mutex = null;
            Shutdown();
            return;
        }

        CleanupOldExecutable();

        try
        {
            _ime = new ImeController();
            ThemeManager.Apply(_ime.Config.DarkMode);
            _candidates = new CandidateWindow(_ime);
            _bar = new FloatingBarWindow(_ime, ShowQuickTools, ShowSettings);
            CreateTray();
            _ime.ModeChanged += UpdateTray;
            _ime.ConfigChanged += OnConfigChanged;
            _bar.Show();
            _ime.Start();
            if (!_ime.Config.WizardCompleted) ShowWizard();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "TriKey", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private static void CleanupOldExecutable()
    {
        var processPath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(processPath)) return;
        var oldPath = processPath + ".old";
        try { if (File.Exists(oldPath)) File.Delete(oldPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void CreateTray()
    {
        _tray = new Forms.NotifyIcon { Icon = System.Drawing.SystemIcons.Application, Visible = true };
        _tray.DoubleClick += (_, _) => ShowSettings();
        BuildTrayMenu();
        UpdateTray();
    }

    private void BuildTrayMenu()
    {
        var menu = new Forms.ContextMenuStrip();
        foreach (var mode in Enum.GetValues<InputMode>())
            menu.Items.Add(mode.ToString(), null, (_, _) => _ime!.Router.SetMode(mode)).Tag = mode;
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(_ime!.T("menu.quicktools"), null, (_, _) => ShowQuickTools());
        menu.Items.Add(_ime.T("menu.settings"), null, (_, _) => ShowSettings());
        menu.Items.Add(_ime.T("wizard.title"), null, (_, _) => ShowWizard());
        menu.Items.Add(_ime.T("update.check"), null, (_, _) => { ShowSettings(); _settings?.CheckUpdatesFromTray(); });
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(_ime.T("menu.exit"), null, (_, _) => Shutdown());
        var old = _tray!.ContextMenuStrip;
        _tray.ContextMenuStrip = menu;
        old?.Dispose();
    }

    private void UpdateTray()
    {
        if (_tray is null || _ime is null) return;
        _tray.Text = $"TriKey - {_ime.Router.CurrentMode}";
        foreach (var item in _tray.ContextMenuStrip!.Items.OfType<Forms.ToolStripMenuItem>())
            item.Checked = item.Tag is InputMode mode && mode == _ime.Router.CurrentMode;
    }

    private void OnConfigChanged()
    {
        ThemeManager.Apply(_ime!.Config.DarkMode);
        BuildTrayMenu();
        UpdateTray();
    }

    private void ShowSettings()
    {
        if (_settings is null)
        {
            _settings = new SettingsWindow(_ime!);
            _settings.Closed += (_, _) => _settings = null;
            _settings.Show();
        }
        _settings.Activate();
    }

    private void ShowQuickTools()
    {
        if (_quickTools is null)
        {
            _quickTools = new QuickToolsWindow(_ime!);
            _quickTools.Closed += (_, _) => _quickTools = null;
            _quickTools.Show();
        }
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

    protected override void OnExit(ExitEventArgs e)
    {
        _ime?.Dispose();
        if (_tray is not null)
        {
            _tray.Visible = false;
            _tray.ContextMenuStrip?.Dispose();
            _tray.Dispose();
        }
        _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
