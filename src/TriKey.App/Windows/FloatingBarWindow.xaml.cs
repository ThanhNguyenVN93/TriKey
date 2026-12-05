using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TriKey.App.Native;
using TriKey.App.Services;
using TriKey.Core;

namespace TriKey.App.Windows;

public partial class FloatingBarWindow : Window
{
    private readonly ImeController _ime;
    private readonly Action _showTools, _showSettings;

    public FloatingBarWindow(ImeController ime, Action showTools, Action showSettings)
    {
        _ime = ime;
        _showTools = showTools;
        _showSettings = showSettings;
        InitializeComponent();
        _ime.ModeChanged += Refresh;
        _ime.ConfigChanged += Refresh;
        SourceInitialized += (_, _) => NativeMethods.MakeNoActivate(this);
        Loaded += (_, _) => Place();
        Refresh();
    }

    private void Place()
    {
        var area = SystemParameters.WorkArea;
        var x = _ime.Config.FloatingX ?? area.Right - ActualWidth - 24;
        var y = _ime.Config.FloatingY ?? area.Bottom - ActualHeight - 24;
        // A saved position may belong to a monitor that is no longer attached or in a dead corner of VirtualScreen.
        var target = PresentationSource.FromVisual(this)?.CompositionTarget;
        if (target is not null && target.TransformFromDevice is var fromDevice)
        {
            var centerPx = target.TransformToDevice.Transform(new Point(x + ActualWidth / 2, y + ActualHeight / 2));
            var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)centerPx.X, (int)centerPx.Y));
            var workTopLeft = fromDevice.Transform(new Point(screen.WorkingArea.Left, screen.WorkingArea.Top));
            var workBottomRight = fromDevice.Transform(new Point(screen.WorkingArea.Right, screen.WorkingArea.Bottom));
            Left = Compat.Clamp(x, workTopLeft.X, Math.Max(workTopLeft.X, workBottomRight.X - ActualWidth));
            Top = Compat.Clamp(y, workTopLeft.Y, Math.Max(workTopLeft.Y, workBottomRight.Y - ActualHeight));
            return;
        }
        double left = SystemParameters.VirtualScreenLeft, top = SystemParameters.VirtualScreenTop;
        Left = Compat.Clamp(x, left, Math.Max(left, left + SystemParameters.VirtualScreenWidth - ActualWidth));
        Top = Compat.Clamp(y, top, Math.Max(top, top + SystemParameters.VirtualScreenHeight - ActualHeight));
    }

    private void Refresh()
    {
        var mode = _ime.Router.CurrentMode;
        foreach (var button in new[] { EnButton, ViButton, ZhButton })
        {
            if ((string)button.Tag == mode.ToString()) button.SetResourceReference(BackgroundProperty, "AccentBrush");
            else button.SetResourceReference(BackgroundProperty, "ElevatedBrush");
        }
        var en = _ime.Config.Language == "en";
        EnButton.ToolTip = en ? "English mode (no Vietnamese/Chinese input)" : "Chế độ tiếng Anh (tạm tắt gõ dấu)";
        ViButton.ToolTip = en ? "Vietnamese mode" : "Chế độ gõ tiếng Việt";
        ZhButton.ToolTip = en ? "Chinese Pinyin mode" : "Chế độ gõ tiếng Trung (Pinyin)";
        ZhButton.Visibility = _ime.Config.EnableChinese ? Visibility.Visible : Visibility.Collapsed;
        var compact = _ime.Config.CompactFloatingBar;
        PunctuationButton.Content = _ime.Config.Zh.ZhPunctuation ? "，。" : ",.";
        PunctuationButton.ToolTip = _ime.T("bar.punctuation");
        PunctuationButton.Visibility = mode == TriKey.Core.InputMode.ZH && !compact ? Visibility.Visible : Visibility.Collapsed;
        ToolsButton.Visibility = SettingsButton.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        var hotkey = _ime.Config.QuickToolsHotkey;
        ToolsButton.ToolTip = hotkey == "Off" ? _ime.T("menu.quicktools") : $"{_ime.T("menu.quicktools")} ({hotkey})";
        SettingsButton.ToolTip = _ime.T("menu.settings");
        CompactButton.Content = compact ? "»" : "«";
        CompactButton.ToolTip = _ime.T(compact ? "bar.full" : "bar.compact");
    }

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        DragMove();
        _ime.Config.FloatingX = Left;
        _ime.Config.FloatingY = Top;
        _ime.SaveConfig();
    }

    private void OnMode(object sender, RoutedEventArgs e) =>
        _ime.Router.SetMode((TriKey.Core.InputMode)Enum.Parse(typeof(TriKey.Core.InputMode), (string)((Button)sender).Tag));

    private void OnPunctuation(object sender, RoutedEventArgs e)
    {
        _ime.Config.Zh.ZhPunctuation = !_ime.Config.Zh.ZhPunctuation;
        _ime.SaveConfig();
    }

    private void OnTools(object sender, RoutedEventArgs e) => _showTools();

    private void OnSettings(object sender, RoutedEventArgs e) => _showSettings();

    private void OnCompact(object sender, RoutedEventArgs e)
    {
        _ime.Config.CompactFloatingBar = !_ime.Config.CompactFloatingBar;
        _ime.SaveConfig();
    }
}
