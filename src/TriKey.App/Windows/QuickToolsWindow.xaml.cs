using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using TriKey.App.Services;
using TriKey.Core;

namespace TriKey.App.Windows;

public partial class QuickToolsWindow : Window
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };
    private readonly ImeController _ime;
    private readonly CancellationTokenSource _cts = new();
    private bool _closed;
    private bool _translating;
    private bool _hasTranslation;

    public QuickToolsWindow(ImeController ime)
    {
        _ime = ime;
        InitializeComponent();
        Closed += (_, _) => { _closed = true; _cts.Cancel(); _cts.Dispose(); };
        var english = ime.Config.Language == "en";
        Title = ime.T("menu.quicktools");
        EmojiTab.Header = ime.T("tools.emoji");
        SymbolTab.Header = ime.T("tools.symbols");
        Fill(EmojiPanel, QuickToolsData.Emojis, english);
        Fill(SymbolPanel, QuickToolsData.SpecialCharacters, english);
        NoticeText.Text = english
            ? "Optional. The text you translate is sent to Anthropic with your own API key. The key is not saved."
            : "Tùy chọn. Văn bản cần dịch được gửi tới Anthropic bằng API key của bạn. Key không được lưu.";
        TargetBox.ItemsSource = new[] { "Tiếng Việt", "中文", "English" };
        TargetBox.SelectedIndex = 0;
        TranslateButton.Content = english ? "Translate" : "Dịch";
        InsertButton.Content = english ? "Insert" : "Chèn";
    }

    private void Fill(Panel panel, IReadOnlyList<QuickToolCategory> categories, bool english)
    {
        foreach (var category in categories)
        {
            panel.Children.Add(new TextBlock { Text = english ? category.NameEn : category.NameVi, Margin = new Thickness(0, 6, 0, 2) });
            var wrap = new WrapPanel();
            foreach (var item in category.Items)
            {
                var button = new Button { Content = item, FontSize = 18, MinWidth = 36, Padding = new Thickness(4) };
                button.Click += (_, _) => _ime.InsertIntoLastWindow(item);
                wrap.Children.Add(button);
            }
            panel.Children.Add(wrap);
        }
    }

    private async void OnTranslate(object sender, RoutedEventArgs e)
    {
        if (_translating || _closed) return;
        var key = KeyBox.Password.Trim();
        var text = SourceBox.Text.Trim();
        if (key.Length == 0 || text.Length == 0) return;

        var model = ModelBox.Text.Trim();
        if (model.Length == 0) model = "claude-haiku-4-5";

        _translating = true;
        _hasTranslation = false;
        TranslateButton.IsEnabled = false;
        InsertButton.IsEnabled = false;
        OutputBox.Text = "…";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages");
            request.Headers.Add("x-api-key", key);
            request.Headers.Add("anthropic-version", "2023-06-01");
            request.Content = JsonContent.Create(new
            {
                model,
                max_tokens = 2048,
                system = $"Translate the user's text into {TargetBox.SelectedItem}. Reply with the translation only.",
                messages = new[] { new { role = "user", content = text } },
            });
            using var response = await Http.SendAsync(request, _cts.Token);
            var body = await response.Content.ReadAsStringAsync(_cts.Token);
            if (_closed) return;

            var (ok, output) = ExtractTranslationResponse(response, body);
            _hasTranslation = ok;
            OutputBox.Text = output;
        }
        catch (OperationCanceledException) when (_closed)
        {
        }
        catch (Exception ex)
        {
            if (!_closed)
            {
                _hasTranslation = false;
                OutputBox.Text = ex.Message;
            }
        }
        finally
        {
            _translating = false;
            if (!_closed)
            {
                TranslateButton.IsEnabled = true;
                InsertButton.IsEnabled = _hasTranslation;
            }
        }
    }

    private static (bool Ok, string Text) ExtractTranslationResponse(HttpResponseMessage response, string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            if (response.IsSuccessStatusCode && root.TryGetProperty("content", out var content)
                && content.ValueKind == JsonValueKind.Array)
            {
                var parts = content.EnumerateArray()
                    .Where(b => b.TryGetProperty("type", out var t) && t.GetString() == "text"
                        && b.TryGetProperty("text", out var v) && v.ValueKind == JsonValueKind.String)
                    .Select(b => b.GetProperty("text").GetString());
                var result = string.Concat(parts);
                return (result.Length > 0, result);
            }
            if (root.TryGetProperty("error", out var err)
                && err.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String)
                return (false, msg.GetString() ?? $"HTTP {(int)response.StatusCode}");
        }
        catch (JsonException)
        {
        }
        return (false, string.IsNullOrWhiteSpace(body)
            ? $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}"
            : $"HTTP {(int)response.StatusCode}: {body}");
    }

    private void OnInsert(object sender, RoutedEventArgs e)
    {
        if (!_translating && _hasTranslation && OutputBox.Text.Length > 0) _ime.InsertIntoLastWindow(OutputBox.Text);
    }
}
