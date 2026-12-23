using System.Windows;
using System.Windows.Controls;
using TriKey.Core;

namespace TriKey.App.Windows;

public partial class CustomKeymapWindow : Window
{
    private static readonly (string Key, string ViLabel, string EnLabel)[] Actions =
    [
        ("acute", "Dấu sắc (á)", "Acute (á)"),
        ("grave", "Dấu huyền (à)", "Grave (à)"),
        ("hook", "Dấu hỏi (ả)", "Hook above (ả)"),
        ("tilde", "Dấu ngã (ã)", "Tilde (ã)"),
        ("dot", "Dấu nặng (ạ)", "Underdot (ạ)"),
        ("remove", "Xóa dấu (z)", "Remove tone (z)"),
        ("hat", "Dấu mũ â ê ô (trống = aa/ee/oo)", "Circumflex â ê ô (empty = aa/ee/oo)"),
        ("horn", "Dấu móc ơ ư", "Horn ơ ư"),
        ("breve", "Dấu trăng ă", "Breve ă"),
        ("bar", "Chữ đ", "Letter đ"),
    ];

    private readonly Dictionary<string, TextBox> _boxes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _target;

    public CustomKeymapWindow(Dictionary<string, string> keymap, string language)
    {
        InitializeComponent();
        _target = keymap;
        var en = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase);
        Title = en ? "Custom Vietnamese Keymap" : "Tùy biến phím dấu tiếng Việt";
        HintText.Text = en
            ? "Enter 1 character per mark. Leave Circumflex empty to use double vowels (aa, ee, oo)."
            : "Nhập 1 ký tự cho mỗi dấu. Để trống Dấu mũ nếu muốn gõ đúp (aa, ee, oo).";
        ResetButton.Content = en ? "Reset Telex" : "Mặc định Telex";
        CancelButton.Content = en ? "Cancel" : "Hủy";
        SaveButton.Content = en ? "Save" : "Lưu";

        for (int i = 0; i < Actions.Length; i++)
        {
            KeyGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var (key, vi, enLabel) = Actions[i];
            var lbl = new TextBlock
            {
                Text = en ? enLabel : vi,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 4, 8, 4),
            };
            Grid.SetRow(lbl, i);
            Grid.SetColumn(lbl, 0);
            KeyGrid.Children.Add(lbl);

            var tb = new TextBox
            {
                MaxLength = 1,
                TextAlignment = TextAlignment.Center,
                Padding = new Thickness(6, 3, 6, 3),
                Margin = new Thickness(0, 3, 0, 3),
                Text = keymap.TryGetValue(key, out var val) ? val : "",
            };
            Grid.SetRow(tb, i);
            Grid.SetColumn(tb, 1);
            KeyGrid.Children.Add(tb);
            _boxes[key] = tb;
        }
    }

    private void OnResetClick(object sender, RoutedEventArgs e)
    {
        var defaults = ViSettings.DefaultCustomKeymap();
        foreach (var (k, tb) in _boxes)
            tb.Text = defaults.TryGetValue(k, out var v) ? v : "";
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        foreach (var (k, tb) in _boxes)
            _target[k] = tb.Text.Trim();
        DialogResult = true;
        Close();
    }
}
