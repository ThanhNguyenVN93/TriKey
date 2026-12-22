using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using TriKey.App.Native;
using TriKey.Core;

namespace TriKey.App.Windows;

/// <summary>Lightweight, non-activating on-screen notification pill for mode switches and tray toggles.</summary>
public sealed class ModeOsdWindow : Window
{
    private readonly Border _badge;
    private readonly TextBlock _badgeText;
    private readonly TextBlock _messageText;
    private readonly DispatcherTimer _hideTimer;

    public ModeOsdWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        IsHitTestVisible = false;
        Focusable = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;

        SourceInitialized += (_, _) => NativeMethods.MakeNoActivate(this);

        _badgeText = new TextBlock
        {
            Foreground = Brushes.White,
            FontWeight = FontWeights.Bold,
            FontSize = 13,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _badge = new Border
        {
            Width = 24,
            Height = 24,
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(0, 0, 10, 0),
            Child = _badgeText,
        };

        _messageText = new TextBlock
        {
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _messageText.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(_badge);
        row.Children.Add(_messageText);

        var card = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12, 8, 14, 8),
            Margin = new Thickness(6),
            Child = row,
        };
        card.SetResourceReference(Border.BackgroundProperty, "ElevatedBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        Content = card;

        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1100) };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            Hide();
        };
    }

    public void ShowMessage(string badge, Color badgeColor, string message)
    {
        _badgeText.Text = badge;
        _badge.Background = new SolidColorBrush(badgeColor);
        _messageText.Text = message;

        if (!IsVisible) Show();
        UpdateLayout();
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - 16;
        Top = area.Bottom - ActualHeight - 16;

        _hideTimer.Stop();
        _hideTimer.Start();
    }

    public static (string Badge, Color Color) BadgeForMode(InputMode mode) => mode switch
    {
        InputMode.VI => ("V", Color.FromRgb(0xFF, 0x57, 0x22)),
        InputMode.ZH => ("中", Color.FromRgb(0x22, 0x8B, 0xE6)),
        _ => ("E", Color.FromRgb(0x3B, 0x42, 0x52)),
    };
}
