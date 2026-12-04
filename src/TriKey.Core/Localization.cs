namespace TriKey.Core;

public static class Localization
{
    private static readonly Dictionary<string, (string Vi, string En)> Strings = new(StringComparer.Ordinal)
    {
        ["app.name"] = ("TriKey", "TriKey"),
        ["common.ok"] = ("Đồng ý", "OK"),
        ["common.cancel"] = ("Hủy", "Cancel"),
        ["common.save"] = ("Lưu", "Save"),
        ["common.next"] = ("Tiếp", "Next"),
        ["common.back"] = ("Quay lại", "Back"),
        ["common.finish"] = ("Hoàn tất", "Finish"),
        ["common.preview"] = ("Xem trước", "Preview"),
        ["common.add"] = ("Thêm", "Add"),
        ["common.remove"] = ("Xóa", "Remove"),
        ["menu.settings"] = ("Cài đặt", "Settings"),
        ["menu.quicktools"] = ("Công cụ nhanh", "Quick Tools"),
        ["menu.exit"] = ("Thoát", "Exit"),
        ["wizard.title"] = ("Thiết lập ban đầu", "Setup Wizard"),
        ["wizard.method"] = ("Kiểu gõ tiếng Việt", "Vietnamese input method"),
        ["wizard.hotkey"] = ("Phím tắt chuyển chế độ", "Mode switch hotkey"),
        ["wizard.bar"] = ("Giao diện thanh nổi", "Floating bar style"),
        ["bar.compact"] = ("Tối giản", "Compact"),
        ["bar.full"] = ("Đầy đủ", "Full"),
        ["bar.punctuation"] = ("Dấu câu", "Punctuation"),
        ["settings.general"] = ("Chung", "General"),
        ["settings.vietnamese"] = ("Tiếng Việt", "Vietnamese"),
        ["settings.chinese"] = ("Tiếng Trung", "Chinese"),
        ["general.startup"] = ("Khởi động cùng Windows", "Start with Windows"),
        ["general.darkmode"] = ("Giao diện tối", "Dark mode"),
        ["general.language"] = ("Ngôn ngữ", "Language"),
        ["general.appaware"] = ("Tự đổi chế độ theo ứng dụng", "Switch mode per application"),
        ["vi.charset"] = ("Bảng mã", "Character set"),
        ["vi.method"] = ("Kiểu gõ", "Input method"),
        ["vi.freemarking"] = ("Bỏ dấu tự do", "Free tone placement"),
        ["vi.moderntone"] = ("Đặt dấu kiểu mới (oà, uý)", "Modern tone placement (oà, uý)"),
        ["vi.spellcheck"] = ("Kiểm tra chính tả", "Spell check"),
        ["vi.autorestore"] = ("Tự khôi phục từ sai", "Auto-restore invalid words"),
        ["vi.fjwz"] = ("Cho phép f j w z", "Allow f j w z"),
        ["vi.quicktelex"] = ("Gõ nhanh", "Quick Telex"),
        ["vi.macro"] = ("Gõ tắt", "Macros"),
        ["vi.macro.english"] = ("Gõ tắt cả khi ở chế độ EN", "Expand macros in EN mode"),
        ["zh.pagesize"] = ("Số từ gợi ý", "Candidates per page"),
        ["zh.traditional"] = ("Chữ Phồn thể", "Traditional Chinese"),
        ["zh.punctuation"] = ("Dấu câu thông minh", "Smart punctuation"),
        ["zh.userdict"] = ("Từ điển cá nhân", "Personal dictionary"),
        ["zh.pin"] = ("📌 Ghim lên đầu", "📌 Pin to top"),
        ["zh.unpin"] = ("Bỏ ghim", "Unpin"),
        ["zh.delete"] = ("🗑️ Xóa từ này", "🗑️ Delete this word"),
        ["vi.clipboard"] = ("Dùng clipboard cho Unicode", "Use clipboard for Unicode"),
        ["general.beep"] = ("Kêu bíp khi chuyển chế độ", "Beep on mode switch"),
        ["general.notify"] = ("Thông báo khi chuyển chế độ", "Notify on mode switch"),
        ["general.showonstartup"] = ("Hiện bảng này khi khởi động", "Show this window on startup"),
        ["settings.expand"] = ("Mở rộng ▾", "Expand ▾"),
        ["settings.collapse"] = ("Thu gọn ▴", "Collapse ▴"),
        ["settings.control"] = ("Điều khiển", "Controls"),
        ["settings.mode"] = ("Chế độ", "Mode"),
        ["settings.other"] = ("Tùy chọn khác", "Other options"),
        ["settings.macros"] = ("Tùy chọn gõ tắt", "Macro options"),
        ["settings.system"] = ("Hệ thống", "System"),
        ["settings.tab.vi"] = ("1. Tiếng Việt/UniKey", "1. Vietnamese/UniKey"),
        ["settings.tab.macro"] = ("2. Gõ tắt & Ứng dụng", "2. Macros & Apps"),
        ["settings.tab.zh"] = ("3. Tiếng Trung (Rime)", "3. Chinese (Rime)"),
        ["tools.emoji"] = ("Emoji", "Emoji"),
        ["tools.symbols"] = ("Ký tự đặc biệt", "Special characters"),
        ["update.check"] = ("Kiểm tra cập nhật", "Check for updates"),
        ["update.available"] = ("Có phiên bản mới", "A new version is available"),
        ["update.latest"] = ("Bạn đang dùng bản mới nhất", "You are up to date"),
    };

    public static IEnumerable<string> Keys => Strings.Keys;

    /// <summary>Returns the key itself when it is unknown. Any language other than "en" is Vietnamese.</summary>
    public static string Get(string key, string language = "vi") =>
        Strings.TryGetValue(key, out var value)
            ? string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? value.En : value.Vi
            : key;
}
