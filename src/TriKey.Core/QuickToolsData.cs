using System.Globalization;
using System.Text;

namespace TriKey.Core;

public sealed record QuickToolCategory(string NameVi, string NameEn, IReadOnlyList<string> Items);

public static class QuickToolsData
{
    private static QuickToolCategory Cat(string vi, string en, string items) =>
        new(vi, en, items.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    public static IReadOnlyList<QuickToolCategory> Emojis { get; } =
    [
        Cat("Mặt cười", "Smileys", "😀 😃 😄 😁 😆 😅 🤣 😂 🙂 😉 😊 😇 🥰 😍 😘 😋 😜 🤔 😐 🙄 😴 😢 😭 😡 😱 😎"),
        Cat("Cử chỉ", "Gestures", "👍 👎 👌 ✌️ 🤞 👏 🙌 🙏 💪 👋 🤝 👉 👈 👆 👇"),
        Cat("Trái tim", "Hearts", "❤️ 🧡 💛 💚 💙 💜 🖤 🤍 💔 💕 💖"),
        Cat("Động vật & Thiên nhiên", "Animals & Nature", "🐶 🐱 🐭 🐰 🦊 🐻 🐼 🐯 🦁 🐮 🐷 🐸 🌸 🌹 🌻 🌲 🌙 ⭐ ☀️ 🌧️"),
        Cat("Ăn uống", "Food & Drink", "🍎 🍌 🍉 🍓 🍜 🍚 🍞 🍕 🍔 🍰 ☕ 🍵 🍺 🥤"),
        Cat("Đồ vật", "Objects", "🎉 🎁 🎂 🔥 ✨ 💡 📌 📎 📅 💻 📱 ⌨️ 🔒 🔑 ✅ ❌ ⚠️ 🚀"),
    ];

    public static IReadOnlyList<QuickToolCategory> SpecialCharacters { get; } =
    [
        Cat("Toán học", "Math", "± × ÷ = ≠ ≈ ≤ ≥ ∞ √ ∑ ∏ ∫ ∂ ∆ π µ ° ‰ ∈ ∉ ⊂ ⊃ ∪ ∩ ∀ ∃ ½ ⅓ ¼ ² ³"),
        Cat("Mũi tên", "Arrows", "← → ↑ ↓ ↔ ↕ ⇐ ⇒ ⇑ ⇓ ⇔ ↖ ↗ ↘ ↙ ➜ ➤"),
        Cat("Tiền tệ", "Currency", "₫ $ € £ ¥ ₩ ₽ ₹ ฿ ¢ ₱ ₿"),
        Cat("Dấu câu", "Punctuation", "… — – • · « » “ ” ‘ ’ § ¶ † ‡ © ® ™"),
        Cat("Tiếng Trung", "Chinese punctuation", "， 。 、 ； ： ？ ！ 「 」 『 』 《 》 【 】 （ ） ～"),
        Cat("Hình khối", "Shapes", "■ □ ▪ ▫ ▲ △ ▼ ▽ ◆ ◇ ○ ● ◎ ★ ☆ ✓ ✗"),
    ];

    // Extra VI/EN keywords (written without diacritics); category names are searchable too.
    private static readonly (string Keywords, string Items)[] Keywords =
    [
        ("tim yeu heart love", "❤️ 🧡 💛 💚 💙 💜 🖤 🤍 💔 💕 💖 🥰 😍 😘"),
        ("cuoi vui smile laugh happy", "😀 😃 😄 😁 😆 😅 🤣 😂 🙂 😉 😊 😇"),
        ("khoc buon cry sad", "😢 😭"),
        ("gian tuc angry", "😡"),
        ("like thich dong y thumbs ok", "👍 👌"),
        ("vo tay clap", "👏 🙌"),
        ("lua hot fire", "🔥"),
        ("sao star", "⭐ ★ ☆ ✨"),
        ("hoa flower", "🌸 🌹 🌻"),
        ("sinh nhat qua birthday gift party", "🎉 🎁 🎂"),
        ("ca phe tra coffee tea", "☕ 🍵"),
        ("check dung tick yes", "✅ ✓"),
        ("sai cross no", "❌ ✗"),
        ("canh bao warning", "⚠️"),
        ("mui ten arrow", "← → ↑ ↓ ↔ ↕ ⇐ ⇒ ⇑ ⇓ ⇔ ↖ ↗ ↘ ↙ ➜ ➤"),
        ("tien money currency", "₫ $ € £ ¥ ₩ ₽ ₹ ฿ ¢ ₱ ₿"),
        ("vnd dong viet nam", "₫"),
        ("do degree", "°"),
        ("can sqrt", "√"),
        ("tong sum", "∑"),
        ("vo cuc infinity", "∞"),
        ("ban quyen copyright trademark", "© ® ™"),
    ];

    /// <summary>Items whose VI/EN keyword or category name matches the query (exact words first, then prefix); diacritics are ignored.</summary>
    public static IReadOnlyList<string> Search(string query)
    {
        var needle = Fold(query);
        if (needle.Length == 0) return [];
        var raw = query.Trim();
        var categories = Emojis.Concat(SpecialCharacters).ToList();
        bool Exact(string text) => (" " + Fold(text) + " ").Contains(" " + needle + " ", StringComparison.Ordinal);
        bool Prefix(string text) => (" " + Fold(text)).Contains(" " + needle, StringComparison.Ordinal);

        return Keywords.Where(k => Exact(k.Keywords)).SelectMany(k => k.Items.Split(' '))
            .Concat(categories.Where(c => Exact(c.NameVi) || Exact(c.NameEn)).SelectMany(c => c.Items))
            .Concat(categories.SelectMany(c => c.Items).Where(i => i == raw))
            .Concat(Keywords.Where(k => Prefix(k.Keywords)).SelectMany(k => k.Items.Split(' ')))
            .Concat(categories.Where(c => Prefix(c.NameVi) || Prefix(c.NameEn)).SelectMany(c => c.Items))
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    private static string Fold(string text)
    {
        var folded = text.Trim().ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark);
        return string.Concat(folded);
    }
}
