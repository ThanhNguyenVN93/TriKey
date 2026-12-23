using System.Windows;
using System.Windows.Input;

namespace TriKey.App.Windows;

public partial class RetypePreviewWindow : Window
{
    public string ResultText => RestoredBox.Text;

    public RetypePreviewWindow(string original, string restored, string language)
    {
        InitializeComponent();
        var en = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase);
        Title = en ? "TriKey - Restore Vietnamese (E → V)" : "TriKey - Khôi phục dấu (E → V)";
        OriginalLabel.Text = en ? "Original text" : "Văn bản gốc";
        RestoredLabel.Text = en ? "Restored Vietnamese (editable)" : "Bản khôi phục dấu (có thể sửa)";
        CancelButton.Content = en ? "Cancel" : "Hủy";
        ApplyButton.Content = en ? "Apply" : "Áp dụng";

        OriginalBox.Text = original;
        RestoredBox.Text = restored;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { DialogResult = false; Close(); }
        };
    }

    private void OnApplyClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
