using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace TriKey.App.Windows;

public partial class RemoteShortcutWindow : Window
{
    private readonly IReadOnlyDictionary<string, string> _macros;
    private readonly bool _en;

    public string? SelectedExpansion { get; private set; }

    public RemoteShortcutWindow(IReadOnlyDictionary<string, string> macros, string language)
    {
        InitializeComponent();
        _macros = macros;
        _en = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase);
        Title = _en ? "TriKey - Remote Shortcut" : "TriKey - Gõ tắt từ xa";
        TitleHint.Text = _en
            ? "Type shortcut code and press Enter to paste via Clipboard:"
            : "Nhập mã gõ tắt rồi nhấn Enter để dán qua Clipboard:";
        Loaded += (_, _) =>
        {
            Activate();
            CodeBox.Focus();
            RefreshSuggestions();
        };
    }

    private void OnCodeChanged(object sender, TextChangedEventArgs e) => RefreshSuggestions();

    private void RefreshSuggestions()
    {
        var query = CodeBox.Text.Trim();
        var matches = _macros
            .Where(kv => string.IsNullOrEmpty(query) || kv.Key.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Take(8)
            .Select(kv => $"{kv.Key}  →  {kv.Value}")
            .ToList();

        SuggestList.ItemsSource = matches;
        SuggestList.Visibility = matches.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (matches.Count > 0) SuggestList.SelectedIndex = 0;

        if (_macros.TryGetValue(query, out var exact))
            PreviewText.Text = exact;
        else if (matches.Count > 0)
            PreviewText.Text = matches[0];
        else
            PreviewText.Text = _en ? "(No matching macro)" : "(Không có mã gõ tắt khớp)";
    }

    private void CommitCurrent()
    {
        var query = CodeBox.Text.Trim();
        if (_macros.TryGetValue(query, out var exact))
        {
            SelectedExpansion = exact;
            DialogResult = true;
            Close();
            return;
        }
        if (SuggestList.SelectedItem is string item)
        {
            int idx = item.IndexOf("  →  ", StringComparison.Ordinal);
            if (idx > 0 && _macros.TryGetValue(item[..idx], out var val))
            {
                SelectedExpansion = val;
                DialogResult = true;
                Close();
                return;
            }
        }
        DialogResult = false;
        Close();
    }

    private void OnCodeKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
            Close();
        }
        else if (e.Key == Key.Enter)
        {
            e.Handled = true;
            CommitCurrent();
        }
        else if (e.Key == Key.Down && SuggestList.Items.Count > 0)
        {
            SuggestList.SelectedIndex = Math.Min(SuggestList.SelectedIndex + 1, SuggestList.Items.Count - 1);
            e.Handled = true;
        }
        else if (e.Key == Key.Up && SuggestList.Items.Count > 0)
        {
            SuggestList.SelectedIndex = Math.Max(SuggestList.SelectedIndex - 1, 0);
            e.Handled = true;
        }
    }

    private void OnSuggestDoubleClick(object sender, MouseButtonEventArgs e) => CommitCurrent();
}
