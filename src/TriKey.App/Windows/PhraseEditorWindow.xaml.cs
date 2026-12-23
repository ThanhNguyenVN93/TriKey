using System.Windows;
using TriKey.Core;

namespace TriKey.App.Windows;

public partial class PhraseEditorWindow : Window
{
    private readonly PhraseCorrector _corrector;

    public PhraseEditorWindow(PhraseCorrector corrector, string language)
    {
        InitializeComponent();
        _corrector = corrector;
        var en = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase);
        Title = en ? "Phrase Typo Dictionary" : "Từ điển sửa cụm từ";
        HintText.Text = en
            ? $"Custom phrase rules (plus {corrector.RuleCount - corrector.CustomRules.Count} built-in rules). Format: wrong phrase → right phrase."
            : $"Quy tắc cụm từ tùy chỉnh (cộng thêm {corrector.RuleCount - corrector.CustomRules.Count} mẫu tích hợp sẵn).";
        WrongBox.ToolTip = en ? "Wrong phrase (2-4 words)" : "Cụm từ hay viết sai";
        RightBox.ToolTip = en ? "Correct phrase" : "Cụm từ đúng";
        AddButton.Content = en ? "Add" : "Thêm";
        RemoveButton.Content = en ? "Remove selected" : "Xóa mục chọn";
        CloseButton.Content = en ? "Done" : "Xong";
        RefreshList();
    }

    private void RefreshList()
    {
        PhraseList.ItemsSource = _corrector.CustomRules
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => $"{kv.Key}  →  {kv.Value}")
            .ToList();
    }

    private void OnAddClick(object sender, RoutedEventArgs e)
    {
        var w = WrongBox.Text.Trim();
        var r = RightBox.Text.Trim();
        if (string.IsNullOrEmpty(w) || string.IsNullOrEmpty(r) || string.Equals(w, r, StringComparison.Ordinal))
            return;
        _corrector.AddRule(w, r);
        _corrector.SaveCustomRules();
        WrongBox.Clear();
        RightBox.Clear();
        RefreshList();
    }

    private void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        if (PhraseList.SelectedItem is not string item) return;
        int idx = item.IndexOf("  →  ", StringComparison.Ordinal);
        if (idx <= 0) return;
        if (_corrector.RemoveCustomRule(item[..idx]))
        {
            _corrector.SaveCustomRules();
            RefreshList();
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
}
