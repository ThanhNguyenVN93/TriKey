using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TriKey.App.Windows;

public enum QuickConvertAction
{
    ToUnicode,
    StripAccents,
    UpperCase,
    LowerCase,
    TitleCase,
    ToTraditional,
    ToSimplified,
}

public partial class QuickConvertWindow : Window
{
    private static readonly (QuickConvertAction Action, string Vi, string En)[] Items =
    [
        (QuickConvertAction.ToUnicode, "1. Chuyển về Unicode (TCVN3 / VNI)", "1. Convert to Unicode (TCVN3 / VNI)"),
        (QuickConvertAction.StripAccents, "2. Bỏ dấu tiếng Việt", "2. Strip Vietnamese accents"),
        (QuickConvertAction.UpperCase, "3. IN HOA toàn bộ", "3. UPPERCASE"),
        (QuickConvertAction.LowerCase, "4. chữ thường toàn bộ", "4. lowercase"),
        (QuickConvertAction.TitleCase, "5. Viết Hoa Đầu Từ", "5. Title Case"),
        (QuickConvertAction.ToTraditional, "6. Giản thể → Phồn thể", "6. Simplified → Traditional"),
        (QuickConvertAction.ToSimplified, "7. Phồn thể → Giản thể", "7. Traditional → Simplified"),
    ];

    public QuickConvertAction? SelectedAction { get; private set; }

    public QuickConvertWindow(string language)
    {
        InitializeComponent();
        var en = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase);
        Title = en ? "TriKey - Quick Convert" : "TriKey - Chuyển đổi văn bản";

        foreach (var (action, vi, enText) in Items)
        {
            var btn = new Button
            {
                Content = en ? enText : vi,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(12, 7, 12, 7),
                Margin = new Thickness(0, 2, 0, 2),
                Tag = action,
            };
            btn.SetResourceReference(BackgroundProperty, "ElevatedBrush");
            btn.SetResourceReference(ForegroundProperty, "TextBrush");
            btn.SetResourceReference(BorderBrushProperty, "BorderBrush");
            btn.Click += (_, _) => Select(action);
            ActionPanel.Children.Add(btn);
        }

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                DialogResult = false;
                Close();
                return;
            }
            int idx = e.Key switch
            {
                >= Key.D1 and <= Key.D7 => e.Key - Key.D1,
                >= Key.NumPad1 and <= Key.NumPad7 => e.Key - Key.NumPad1,
                _ => -1,
            };
            if (idx >= 0 && idx < Items.Length)
            {
                e.Handled = true;
                Select(Items[idx].Action);
            }
        };
    }

    private void Select(QuickConvertAction action)
    {
        SelectedAction = action;
        DialogResult = true;
        Close();
    }
}
