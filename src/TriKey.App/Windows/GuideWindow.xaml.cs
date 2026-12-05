using System.Windows;
using TriKey.App.Services;

namespace TriKey.App.Windows;

public partial class GuideWindow : Window
{
    public GuideWindow(ImeController ime)
    {
        InitializeComponent();
        Title = $"TriKey - {ime.T("menu.guide")}";
        CloseButton.Content = ime.Config.Language == "en" ? "Close" : "Đóng";
        GuideText.Text = BuildGuideText(ime);
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private static string BuildGuideText(ImeController ime)
    {
        var switchKey = ime.Config.Hotkey;
        var quickKey = ime.Config.QuickToolsHotkey == "Off" ? "—" : ime.Config.QuickToolsHotkey;
        if (ime.Config.Language == "en")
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
}
