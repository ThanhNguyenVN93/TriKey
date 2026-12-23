using System.Windows;
using TriKey.Core;

namespace TriKey.App.Windows;

public partial class WhatsNewWindow : Window
{
    public WhatsNewWindow(string versionText, string? releaseNotes, string language, bool isUpdatePrompt)
    {
        InitializeComponent();
        string T(string key) => TriKey.Core.Localization.Get(key, language);

        Title = $"TriKey - {T("update.whatsnew")}";
        if (isUpdatePrompt)
        {
            HeadingText.Text = $"{T("update.available")}: {versionText}";
            SubheadingText.Text = T("update.whatsnew");
            PrimaryButton.Content = T("update.now");
            CancelButton.Content = T("update.later");
        }
        else
        {
            HeadingText.Text = string.Format(T("update.updated.title"), versionText);
            SubheadingText.Text = T("update.whatsnew");
            PrimaryButton.Content = T("settings.close");
            CancelButton.Visibility = Visibility.Collapsed;
        }

        NotesText.Text = string.IsNullOrWhiteSpace(releaseNotes)
            ? (string.Equals(language, "en", StringComparison.OrdinalIgnoreCase)
                ? "Bug fixes and stability improvements."
                : "Sửa lỗi và cải thiện độ ổn định.")
            : releaseNotes.Trim();
    }

    private void OnPrimaryClick(object sender, RoutedEventArgs e)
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
