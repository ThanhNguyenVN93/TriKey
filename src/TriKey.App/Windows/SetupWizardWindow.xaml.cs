using System.Windows;
using TriKey.App.Services;
using TriKey.Core;

namespace TriKey.App.Windows;

public partial class SetupWizardWindow : Window
{
    private readonly ImeController _ime;
    private readonly (ViInputMethod Method, string Hotkey, bool Compact, InputMode Mode) _original;
    private int _step;
    private bool _finished;

    public SetupWizardWindow(ImeController ime)
    {
        _ime = ime;
        var config = ime.Config;
        _original = (config.Vi.InputMethod, config.Hotkey, config.CompactFloatingBar, ime.Router.CurrentMode);
        InitializeComponent();

        Title = ime.T("wizard.title");
        VniRadio.IsChecked = config.Vi.InputMethod == ViInputMethod.VNI;
        TelexRadio.IsChecked = VniRadio.IsChecked != true;
        CtrlShiftRadio.IsChecked = config.Hotkey == "Ctrl+Shift";
        AltZRadio.IsChecked = config.Hotkey == "Alt+Z";
        CtrlSpaceRadio.IsChecked = CtrlShiftRadio.IsChecked != true && AltZRadio.IsChecked != true;
        CompactRadio.Content = ime.T("bar.compact");
        FullRadio.Content = ime.T("bar.full");
        CompactRadio.IsChecked = config.CompactFloatingBar;
        FullRadio.IsChecked = !config.CompactFloatingBar;
        PreviewButton.Content = ime.T("common.preview");
        BackButton.Content = ime.T("common.back");

        // While previewing, every choice takes effect immediately.
        foreach (var radio in new[] { TelexRadio, VniRadio, CtrlSpaceRadio, CtrlShiftRadio, AltZRadio, CompactRadio, FullRadio })
            radio.Checked += (_, _) => { if (TryBox.Visibility == Visibility.Visible) ApplyChoices(); };

        Closed += OnClosed;
        ShowStep();
    }

    private void ShowStep()
    {
        MethodStep.Visibility = _step == 0 ? Visibility.Visible : Visibility.Collapsed;
        HotkeyStep.Visibility = _step == 1 ? Visibility.Visible : Visibility.Collapsed;
        BarStep.Visibility = _step == 2 ? Visibility.Visible : Visibility.Collapsed;
        StepTitle.Text = $"{_step + 1}/3  " + _ime.T(_step switch { 0 => "wizard.method", 1 => "wizard.hotkey", _ => "wizard.bar" });
        BackButton.IsEnabled = _step > 0;
        NextButton.Content = _ime.T(_step == 2 ? "common.finish" : "common.next");
    }

    private void ApplyChoices()
    {
        var config = _ime.Config;
        config.Vi.InputMethod = VniRadio.IsChecked == true ? ViInputMethod.VNI : ViInputMethod.Telex;
        config.Hotkey = CtrlShiftRadio.IsChecked == true ? "Ctrl+Shift" : AltZRadio.IsChecked == true ? "Alt+Z" : "Ctrl+Space";
        config.CompactFloatingBar = CompactRadio.IsChecked == true;
        _ime.ResetEngines();
        _ime.SaveConfig();
    }

    private void OnPreview(object sender, RoutedEventArgs e)
    {
        TryBox.Visibility = Visibility.Visible;
        ApplyChoices();
        _ime.Router.SetMode(InputMode.VI);
        TryBox.Focus();
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        _step = Math.Max(0, _step - 1);
        ShowStep();
    }

    private void OnNext(object sender, RoutedEventArgs e)
    {
        if (_step < 2)
        {
            _step++;
            ShowStep();
            return;
        }
        _finished = true;
        _ime.Config.WizardCompleted = true;
        ApplyChoices();
        Close();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        if (_finished) return;
        (_ime.Config.Vi.InputMethod, _ime.Config.Hotkey, _ime.Config.CompactFloatingBar, var mode) = _original;
        _ime.ResetEngines();
        _ime.Router.SetMode(mode);
        _ime.SaveConfig();
    }
}
