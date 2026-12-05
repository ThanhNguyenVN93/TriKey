using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TriKey.App.Services;
using TriKey.Core;

namespace TriKey.App.Windows;

public enum QuickToolsTab { Emoji, Kaomoji, Symbols, Converter, Ai, Handwriting, Guide }

public partial class QuickToolsWindow : Window
{
    private enum AiProvider { Anthropic, OpenAI, Gemini }

    // No auto-redirect: the API key headers must never follow a redirect to another host.
    private static readonly HttpClient Http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        Compat.EnsureTls12();
        return new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(60),
        };
    }

    // Offline fallback: common Simplified characters by stroke count (no shape matching).
    private static readonly string[] ByStrokeCount =
    [
        "一乙",
        "二十人八九了力又入几儿七",
        "三大小上下口土工女子山川也个么之",
        "中文日月水火木天心手方不五六公分今",
        "四他世出生本正白目田石电打去外民",
        "好字吗有在次老同自会回西多名问因",
        "我你还这没来两声快时听医走",
        "的国学明和朋些事到现",
        "是说很看点要南面春",
        "家高钱请课难爱能起真",
        "做得情常唱第您",
        "喜谢就最道喝等",
    ];

    private readonly ImeController _ime;
    private readonly CancellationTokenSource _cts = new();
    private bool _closed;
    private int _inFlight;
    private bool _translating;
    private bool _recognizing;
    private bool _hasTranslation;
    private int _strokeVersion;

    private static readonly FontFamily EmojiFont = new("Segoe UI Emoji, Segoe UI Symbol, Segoe UI");
    private static readonly FontFamily KaomojiFont = new("Segoe UI Symbol, Segoe UI, Microsoft YaHei UI");
    private static readonly HashSet<string> EmojiItems = [.. QuickToolsData.Emojis.SelectMany(c => c.Items)];
    private static readonly HashSet<string> KaomojiItems = [.. QuickToolsData.Kaomojis.SelectMany(c => c.Items)];
    private bool _pinned;

    public QuickToolsWindow(ImeController ime)
    {
        _ime = ime;
        // Read before this window takes the foreground.
        var caret = ime.GetCaretScreenPoint();
        InitializeComponent();
        SourceInitialized += (_, _) => PlaceNear(caret);
        Loaded += (_, _) =>
        {
            Activate();
            SearchBox.Focus();
        };
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || ProviderBox.IsDropDownOpen || TargetBox.IsDropDownOpen) return;
            e.Handled = true;
            Close();
            _ime.RestoreLastWindowFocus();
        };
        SearchBox.GotKeyboardFocus += (_, _) => _ime.SuspendComposition = true;
        SearchBox.LostKeyboardFocus += (_, _) => _ime.SuspendComposition = false;
        SearchLabel.Text = ime.T("tools.search");
        RecentLabel.Text = ime.T("tools.recent");
        PinToggle.ToolTip = ime.T("tools.keepopen");
        RefreshRecent();
        Closed += (_, _) =>
        {
            _closed = true;
            _ime.SuspendComposition = false;
            _cts.Cancel();
            if (_inFlight == 0) _cts.Dispose();
        };
        var english = ime.Config.Language == "en";
        Title = ime.T("menu.quicktools");
        EmojiTab.Header = ime.T("tools.emoji");
        KaomojiTab.Header = ime.T("tools.kaomoji");
        SymbolTab.Header = ime.T("tools.symbols");
        ConverterTab.Header = ime.T("tools.converter");
        GuideTab.Header = ime.T("tools.guide");
        Fill(EmojiPanel, QuickToolsData.Emojis, english);
        Fill(KaomojiPanel, QuickToolsData.Kaomojis, english);
        Fill(SymbolPanel, QuickToolsData.SpecialCharacters, english);

        ConverterHintText.Text = ime.T("tools.conv.hint");
        ConvPasteButton.Content = ime.T("tools.conv.paste");
        ConvCopyButton.Content = ime.T("tools.conv.copy");
        ConvInsertButton.Content = ime.T("tools.conv.insert");
        ConvStripButton.Content = ime.T("tools.conv.strip");
        ConvUpperButton.Content = ime.T("tools.conv.upper");
        ConvLowerButton.Content = ime.T("tools.conv.lower");
        ConvTitleButton.Content = ime.T("tools.conv.title");
        ConvS2TButton.Content = ime.T("tools.conv.s2t");
        ConvT2SButton.Content = ime.T("tools.conv.t2s");
        GuideText.Text = BuildGuideText();

        ProviderBox.SelectionChanged += (_, _) => OnProviderChanged();
        ProviderBox.ItemsSource = Compat.GetEnumValues<AiProvider>();
        ProviderBox.SelectedIndex = 0;
        TargetBox.ItemsSource = new[] { "Tiếng Việt", "中文", "English" };
        TargetBox.SelectedIndex = 0;
        TranslateButton.Content = english ? "Translate" : "Dịch";
        InsertButton.Content = english ? "Insert" : "Chèn";
        InsertButton.IsEnabled = false;

        HandwritingTab.Header = ime.T("tools.handwriting");
        UndoButton.Content = ime.T("tools.undo");
        ClearButton.Content = ime.T("tools.clear");
        RecognizeButton.Content = ime.T("tools.ai.recognize");
        HandwritingCanvas.DefaultDrawingAttributes = new DrawingAttributes { Color = Colors.Black, Width = 5, Height = 5 };
        HandwritingCanvas.Strokes.StrokesChanged += (_, _) => ShowStrokeCandidates();
    }

    private AiProvider Provider => ProviderBox.SelectedItem is AiProvider p ? p : AiProvider.Anthropic;

    private static string DefaultModel(AiProvider provider) => provider switch
    {
        AiProvider.OpenAI => "gpt-4o-mini",
        AiProvider.Gemini => "gemini-2.5-flash",
        _ => "claude-haiku-4-5",
    };

    private void OnProviderChanged()
    {
        KeyBox.Clear();   // never send one provider's key to another
        ModelBox.Text = DefaultModel(Provider);
        NoticeText.Text = _ime.Config.Language == "en"
            ? $"Optional. Text to translate and handwriting images are sent to {Provider} with your own API key. The key is not saved."
            : $"Tùy chọn. Văn bản cần dịch và ảnh chữ viết tay được gửi tới {Provider} bằng API key của bạn. Key không được lưu.";
    }

    private void Fill(Panel panel, IReadOnlyList<QuickToolCategory> categories, bool english)
    {
        foreach (var category in categories)
        {
            panel.Children.Add(new TextBlock { Text = english ? category.NameEn : category.NameVi, Margin = new Thickness(0, 6, 0, 2) });
            var wrap = new WrapPanel();
            foreach (var item in category.Items) wrap.Children.Add(InsertableButton(item));
            panel.Children.Add(wrap);
        }
    }

    public void SelectTab(QuickToolsTab tab)
    {
        SearchBox.Clear();
        ToolTabs.SelectedItem = tab switch
        {
            QuickToolsTab.Kaomoji => KaomojiTab,
            QuickToolsTab.Symbols => SymbolTab,
            QuickToolsTab.Converter => ConverterTab,
            QuickToolsTab.Ai => AiTab,
            QuickToolsTab.Handwriting => HandwritingTab,
            QuickToolsTab.Guide => GuideTab,
            _ => EmojiTab,
        };
    }

    private string BuildGuideText()
    {
        var switchKey = _ime.Config.Hotkey;
        var quickKey = _ime.Config.QuickToolsHotkey == "Off" ? "—" : _ime.Config.QuickToolsHotkey;
        if (_ime.Config.Language == "en")
        {
            return $"""
                • Switch EN / VI / ZH: {switchKey} (or click Floating Bar / Tray)
                • Quick Tools (Emoji, Kaomoji, Symbols, Converter, AI, Handwriting): {quickKey}
                • Quick Search: type keywords in Search box and press Enter to insert the top match; click 📌 to keep the window open.

                [Vietnamese]
                • Telex: s(á) f(à) r(ả) x(ã) j(ạ) z(clear) | aa(â) aw(ă) ee(ê) oo(ô) ow(ơ) uw(ư) dd(đ)
                • VNI: 1(á) 2(à) 3(ả) 4(ã) 5(ạ) 0(clear) | 6(^) 7(ơ/ư) 8(ă) 9(đ)
                • Tray right-click: quickly toggle Spell Check, Macros, Input Method, Charset, or open Macros directly.

                [Chinese Pinyin]
                • Space/1..9: commit | ↓/↑: expand/collapse 9x5 grid | - / =: page
                • Use ' to split syllables (e.g. xi'an). Right-click tray or Settings for Traditional/Simplified & rime-ice.

                [Clipboard Converter]
                • Leave the box empty and click any convert button to convert your current Clipboard in-place, or paste text to preview first.
                """;
        }
        return $"""
            • Chuyển EN / VI / ZH: {switchKey} (hoặc bấm trên thanh nổi / khay hệ thống)
            • Mở Công cụ nhanh (Emoji, Kaomoji, Ký tự, Chuyển mã, AI, Viết tay): {quickKey}
            • Tìm nhanh: gõ từ khóa vào ô Tìm kiếm rồi bấm Enter để chèn kết quả đầu tiên; bấm 📌 để giữ cửa sổ mở.

            [Tiếng Việt]
            • Telex: s(sắc) f(huyền) r(hỏi) x(ngã) j(nặng) z(xóa dấu) | aa(â) aw(ă) ee(ê) oo(ô) ow(ơ) uw(ư) dd(đ)
            • VNI: 1(sắc) 2(huyền) 3(hỏi) 4(ngã) 5(nặng) 0(xóa dấu) | 6(^) 7(ơ/ư) 8(ă) 9(đ)
            • Chuột phải icon khay: bật/tắt nhanh Chính tả, Gõ tắt, Kiểu gõ, Bảng mã hoặc mở thẳng Soạn gõ tắt.

            [Tiếng Trung Pinyin]
            • Space/1..9: chọn từ | ↓/↑: mở rộng/thu gọn lưới 9×5 | - / =: lật trang
            • Dùng dấu ' để tách âm tiết (vd: xi'an). Chuột phải khay hoặc mở Cài đặt để đổi Phồn thể / tải từ điển rime-ice.

            [Chuyển mã Clipboard]
            • Để trống ô rồi bấm nút chuyển đổi để xử lý trực tiếp văn bản đang copy trong Clipboard và tự chép lại, hoặc dán vào ô để xem trước.
            """;
    }

    private void ApplyConversion(Func<string, string> convert)
    {
        var input = ConverterBox.Text;
        var fromClipboard = string.IsNullOrEmpty(input);
        if (fromClipboard)
        {
            try
            {
                if (Clipboard.ContainsText()) input = Clipboard.GetText();
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or UnauthorizedAccessException)
            {
                ConverterStatusText.Text = ex.Message;
                return;
            }
        }
        if (string.IsNullOrEmpty(input))
        {
            ConverterStatusText.Text = _ime.T("tools.conv.empty");
            return;
        }
        if (input.Length > TextConverter.MaxConvertChars)
        {
            ConverterStatusText.Text = _ime.T("tools.conv.toolong");
            return;
        }
        var output = convert(input);
        ConverterBox.Text = output;
        if (!fromClipboard)
        {
            ConverterStatusText.Text = _ime.T("tools.conv.done");
            return;
        }
        try
        {
            Clipboard.SetText(output);
            ConverterStatusText.Text = _ime.T("tools.conv.copied");
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or UnauthorizedAccessException)
        {
            ConverterStatusText.Text = ex.Message;
        }
    }

    private void OnConvPaste(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Clipboard.ContainsText())
            {
                ConverterBox.Text = Clipboard.GetText();
                ConverterStatusText.Text = "";
            }
            else
            {
                ConverterStatusText.Text = _ime.T("tools.conv.empty");
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or UnauthorizedAccessException)
        {
            ConverterStatusText.Text = ex.Message;
        }
    }

    private void OnConvCopy(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(ConverterBox.Text))
        {
            ConverterStatusText.Text = _ime.T("tools.conv.empty");
            return;
        }
        try
        {
            Clipboard.SetText(ConverterBox.Text);
            ConverterStatusText.Text = _ime.T("tools.conv.copied");
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or UnauthorizedAccessException)
        {
            ConverterStatusText.Text = ex.Message;
        }
    }

    private void OnConvInsert(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(ConverterBox.Text))
        {
            ConverterStatusText.Text = _ime.T("tools.conv.empty");
            return;
        }
        _ = InsertAsync(ConverterBox.Text, remember: false, autoClose: false);
    }

    private void OnConvTcvnToUni(object sender, RoutedEventArgs e) => ApplyConversion(TextConverter.TcvnToUnicode);
    private void OnConvUniToTcvn(object sender, RoutedEventArgs e) => ApplyConversion(TextConverter.UnicodeToTcvn);
    private void OnConvVniToUni(object sender, RoutedEventArgs e) => ApplyConversion(TextConverter.VniToUnicode);
    private void OnConvUniToVni(object sender, RoutedEventArgs e) => ApplyConversion(TextConverter.UnicodeToVni);
    private void OnConvStrip(object sender, RoutedEventArgs e) => ApplyConversion(TextConverter.StripVietnameseAccents);
    private void OnConvUpper(object sender, RoutedEventArgs e) => ApplyConversion(TextConverter.ToUpperCase);
    private void OnConvLower(object sender, RoutedEventArgs e) => ApplyConversion(TextConverter.ToLowerCase);
    private void OnConvTitle(object sender, RoutedEventArgs e) => ApplyConversion(TextConverter.ToTitleCase);
    private void OnConvS2T(object sender, RoutedEventArgs e) => ApplyConversion(TextConverter.ToTraditionalChinese);
    private void OnConvT2S(object sender, RoutedEventArgs e) => ApplyConversion(TextConverter.ToSimplifiedChinese);

    private Button InsertableButton(string text, bool autoClose = true)
    {
        var isKaomoji = KaomojiItems.Contains(text);
        var button = isKaomoji
            ? new Button
            {
                Content = text,
                FontFamily = KaomojiFont,
                FontSize = 13.5,
                MinWidth = 128,
                Padding = new Thickness(8, 5, 8, 5),
                Margin = new Thickness(2),
            }
            : new Button { Content = text, FontSize = 18, MinWidth = 36, Padding = new Thickness(4) };
        if (!isKaomoji && EmojiItems.Contains(text)) button.FontFamily = EmojiFont;
        button.Click += (_, _) => _ = InsertAsync(text, remember: true, autoClose: autoClose);
        return button;
    }

    private async Task InsertAsync(string text, bool remember, bool autoClose)
    {
        if (_closed) return;
        var ok = await _ime.InsertIntoLastWindowAsync(text);
        if (_closed) return;
        if (remember)
        {
            _ime.AddRecentQuickItem(text);
            // Only fill an empty bar: reordering it while pinned would move buttons under the mouse.
            if (RecentPanel.Children.Count == 0) RefreshRecent();
        }
        if (ok && autoClose && !_pinned) Close();
    }

    private void RefreshRecent()
    {
        RecentPanel.Children.Clear();
        foreach (var item in _ime.Config.RecentQuickItems) RecentPanel.Children.Add(InsertableButton(item));
        RecentBar.Visibility = RecentPanel.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnTogglePin(object sender, RoutedEventArgs e)
    {
        _pinned = !_pinned;
        if (_pinned) PinToggle.SetResourceReference(BackgroundProperty, "AccentBrush");
        else PinToggle.ClearValue(BackgroundProperty);
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        var searching = SearchBox.Text.Trim().Length > 0;
        SearchPanel.Children.Clear();
        foreach (var item in QuickToolsData.Search(SearchBox.Text)) SearchPanel.Children.Add(InsertableButton(item));
        SearchResults.Visibility = searching ? Visibility.Visible : Visibility.Collapsed;
        ToolTabs.Visibility = searching ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        var matches = QuickToolsData.Search(SearchBox.Text);
        if (matches.Count > 0) _ = InsertAsync(matches[0], remember: true, autoClose: true);
    }

    /// <summary>Places the window by the caret (physical pixels), inside that monitor's working area.</summary>
    private void PlaceNear(Point caret)
    {
        if (PresentationSource.FromVisual(this)?.CompositionTarget is not { } target) return;
        var fromDevice = target.TransformFromDevice;
        var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)caret.X, (int)caret.Y)).WorkingArea;
        var topLeft = fromDevice.Transform(new Point(area.Left, area.Top));
        var bottomRight = fromDevice.Transform(new Point(area.Right, area.Bottom));
        var point = fromDevice.Transform(caret);
        var y = point.Y + Height > bottomRight.Y ? point.Y - Height - 30 : point.Y;   // flip above the caret
        Left = Compat.Clamp(point.X, topLeft.X, Math.Max(topLeft.X, bottomRight.X - Width));
        Top = Compat.Clamp(y, topLeft.Y, Math.Max(topLeft.Y, bottomRight.Y - Height));
    }

    // ---- AI ----

    private async void OnTranslate(object sender, RoutedEventArgs e)
    {
        if (_translating || _closed) return;
        var key = KeyBox.Password.Trim();
        var text = SourceBox.Text.Trim();
        if (key.Length == 0 || text.Length == 0) return;

        _translating = true;
        _inFlight++;
        _hasTranslation = false;
        TranslateButton.IsEnabled = false;
        InsertButton.IsEnabled = false;
        OutputBox.Text = "…";
        try
        {
            var (ok, output) = await AskAsync(key,
                $"Translate the user's text into {TargetBox.SelectedItem}. Reply with the translation only.", text, null);
            if (_closed) return;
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
            if (--_inFlight == 0 && _closed) _cts.Dispose();
            if (!_closed)
            {
                TranslateButton.IsEnabled = true;
                InsertButton.IsEnabled = _hasTranslation;
            }
        }
    }

    /// <summary>Sends one prompt, optionally with a PNG image, to the selected provider.</summary>
    private async Task<(bool Ok, string Text)> AskAsync(string key, string system, string text, byte[]? png)
    {
        if (key.Any(c => c <= 0x20 || c >= 0x7F))
            return (false, _ime.Config.Language == "en" ? "Invalid API key format." : "API key không hợp lệ.");

        var token = _cts.Token;
        var provider = Provider;
        var model = ModelBox.Text.Trim();
        if (model.Length == 0) model = DefaultModel(provider);
        var image = png is null ? null : System.Convert.ToBase64String(png);

        var url = provider switch
        {
            AiProvider.OpenAI => "https://api.openai.com/v1/chat/completions",
            AiProvider.Gemini =>
                $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(model)}:generateContent",
            _ => "https://api.anthropic.com/v1/messages",
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, url);
        object body;
        switch (provider)
        {
            case AiProvider.OpenAI:
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                var content = new List<object> { new { type = "text", text } };
                if (image is not null)
                    content.Add(new { type = "image_url", image_url = new { url = "data:image/png;base64," + image } });
                body = new
                {
                    model,
                    messages = new object[] { new { role = "system", content = system }, new { role = "user", content } },
                };
                break;
            }
            case AiProvider.Gemini:
            {
                request.Headers.Add("x-goog-api-key", key);   // header, so the key never appears in a URL
                var parts = new List<object> { new { text } };
                if (image is not null) parts.Add(new { inline_data = new { mime_type = "image/png", data = image } });
                body = new
                {
                    system_instruction = new { parts = new[] { new { text = system } } },
                    contents = new[] { new { role = "user", parts } },
                };
                break;
            }
            default:
            {
                request.Headers.Add("x-api-key", key);
                request.Headers.Add("anthropic-version", "2023-06-01");
                var content = new List<object> { new { type = "text", text } };
                if (image is not null)
                    content.Add(new { type = "image", source = new { type = "base64", media_type = "image/png", data = image } });
                body = new { model, max_tokens = 2048, system, messages = new[] { new { role = "user", content } } };
                break;
            }
        }
        request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var response = await Http.SendAsync(request, token);
        var responseBody = await response.Content.ReadAsStringAsync();
        return ParseResponse(provider, response, responseBody);
    }

    private static (bool Ok, string Text) ParseResponse(AiProvider provider, HttpResponseMessage response, string body)
    {
        try
        {
            using var json = JsonDocument.Parse(body);
            var root = json.RootElement;
            if (response.IsSuccessStatusCode)
            {
                var result = provider switch
                {
                    AiProvider.OpenAI => root.GetProperty("choices")[0].GetProperty("message")
                        .GetProperty("content").GetString() ?? "",
                    AiProvider.Gemini => JoinText(root.GetProperty("candidates")[0].GetProperty("content")
                        .GetProperty("parts")),
                    _ => JoinText(root.GetProperty("content")),
                };
                if (result.Length > 0) return (true, result);
            }
            if (root.TryGetProperty("error", out var err)
                && err.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String)
                return (false, msg.GetString() ?? $"HTTP {(int)response.StatusCode}");
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException
            or IndexOutOfRangeException)
        {
        }
        if (string.IsNullOrWhiteSpace(body))
            return (false, $"HTTP {(int)response.StatusCode} {response.ReasonPhrase}");
        var preview = body.Length > 500 ? body[..500] + "…" : body;
        return (false, $"HTTP {(int)response.StatusCode}: {preview}");
    }

    // Anthropic content blocks and Gemini parts both carry their text in a "text" property.
    private static string JoinText(JsonElement blocks) => string.Concat(blocks.EnumerateArray()
        .Select(b => b.TryGetProperty("text", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null));

    private void OnInsert(object sender, RoutedEventArgs e)
    {
        if (!_translating && _hasTranslation && OutputBox.Text.Length > 0)
            _ = InsertAsync(OutputBox.Text, remember: false, autoClose: false);
    }

    // ---- handwriting ----

    private void ShowStrokeCandidates()
    {
        _strokeVersion++;
        HandwritingCandidates.Children.Clear();
        HandwritingStatus.Text = "";
        var count = HandwritingCanvas.Strokes.Count;
        if (count < 1 || count > ByStrokeCount.Length) return;
        foreach (var c in ByStrokeCount[count - 1])
            HandwritingCandidates.Children.Add(InsertableButton(c.ToString(), autoClose: false));
    }

    private void OnUndoStroke(object sender, RoutedEventArgs e)
    {
        var strokes = HandwritingCanvas.Strokes;
        if (strokes.Count > 0) strokes.RemoveAt(strokes.Count - 1);
    }

    private void OnClearStrokes(object sender, RoutedEventArgs e) => HandwritingCanvas.Strokes.Clear();

    private byte[] RenderStrokes()
    {
        var width = Math.Max(1, (int)HandwritingCanvas.ActualWidth);
        var height = Math.Max(1, (int)HandwritingCanvas.ActualHeight);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
            HandwritingCanvas.Strokes.Draw(dc);
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private async void OnRecognize(object sender, RoutedEventArgs e)
    {
        if (_recognizing || _closed || HandwritingCanvas.Strokes.Count == 0) return;
        var key = KeyBox.Password.Trim();
        if (key.Length == 0)
        {
            HandwritingStatus.Text = _ime.Config.Language == "en"
                ? "Enter an API key in the AI tab first."
                : "Hãy nhập API key ở thẻ AI trước.";
            return;
        }

        var version = _strokeVersion;
        _recognizing = true;
        _inFlight++;
        RecognizeButton.IsEnabled = false;
        HandwritingStatus.Text = "…";
        try
        {
            var (ok, output) = await AskAsync(key,
                "Recognize the handwritten Chinese in the image. Reply only with up to 5 candidates, "
                + "most likely first, separated by spaces.",
                "Recognize this handwriting.", RenderStrokes());
            if (_closed || version != _strokeVersion) return;
            if (!ok)
            {
                HandwritingStatus.Text = output;
                return;
            }
            HandwritingStatus.Text = "";
            HandwritingCandidates.Children.Clear();
            foreach (var candidate in output.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(5))
                HandwritingCandidates.Children.Add(InsertableButton(candidate, autoClose: false));
        }
        catch (OperationCanceledException) when (_closed)
        {
        }
        catch (Exception ex)
        {
            if (!_closed && version == _strokeVersion) HandwritingStatus.Text = ex.Message;
        }
        finally
        {
            _recognizing = false;
            if (--_inFlight == 0 && _closed) _cts.Dispose();
            if (!_closed) RecognizeButton.IsEnabled = true;
        }
    }
}
