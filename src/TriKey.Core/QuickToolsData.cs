using System.Globalization;
using System.Text;

namespace TriKey.Core;

public sealed record QuickToolCategory(string NameVi, string NameEn, IReadOnlyList<string> Items);

public static class QuickToolsData
{
    private static QuickToolCategory Cat(string vi, string en, string items) =>
        new(vi, en, items.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static QuickToolCategory List(string vi, string en, params string[] items) =>
        new(vi, en, items);

    public static IReadOnlyList<QuickToolCategory> Emojis { get; } =
    [
        Cat("Mặt cười", "Smileys", "😀 😃 😄 😁 😆 😅 🤣 😂 🙂 😉 😊 😇 🥰 😍 😘 😋 😜 🤔 😐 🙄 😴 😢 😭 😡 😱 😎"),
        Cat("Cử chỉ", "Gestures", "👍 👎 👌 ✌️ 🤞 👏 🙌 🙏 💪 👋 🤝 👉 👈 👆 👇"),
        Cat("Trái tim", "Hearts", "❤️ 🧡 💛 💚 💙 💜 🖤 🤍 💔 💕 💖"),
        Cat("Động vật & Thiên nhiên", "Animals & Nature", "🐶 🐱 🐭 🐰 🦊 🐻 🐼 🐯 🦁 🐮 🐷 🐸 🌸 🌹 🌻 🌲 🌙 ⭐ ☀️ 🌧️"),
        Cat("Ăn uống", "Food & Drink", "🍎 🍌 🍉 🍓 🍜 🍚 🍞 🍕 🍔 🍰 ☕ 🍵 🍺 🥤"),
        Cat("Đồ vật", "Objects", "🎉 🎁 🎂 🔥 ✨ 💡 📌 📎 📅 💻 📱 ⌨️ 🔒 🔑 ✅ ❌ ⚠️ 🚀"),
    ];

    public static IReadOnlyList<QuickToolCategory> Kaomojis { get; } =
    [
        List("Biểu cảm ASCII cổ điển", "Classic ASCII Emoticons",
            ":-)", ";-)", ":-D", "^_^", ";)", ":)", "^_~", "^___^", ":-P", ":-(", "XD", "<3", @"¯\_(ツ)_/¯"),
        List("Vui vẻ", "Happy",
            "(❁´◡`❁)", "(●'◡'●)", "╰(*°▽°*)╯", "(ﾉ◕ヮ◕)ﾉ*:･ﾟ✧", "o(≧▽≦)o", "(*^▽^*)", "(✿◠‿◠)", "(^//^)", @"(*/ω\*)"),
        List("Chào hỏi & Dễ thương", "Greeting & Cute",
            "(づ｡◕‿‿◕｡)づ", "(っ◔◡◔)っ ♥", "ʕ•ᴥ•ʔ", "(｡･ω･｡)ﾉ♡", "(=^･ω･^=)", "( ´ ▽ ` )ﾉ", "ヽ(・∀・)ﾉ"),
        List("Buồn & Khóc", "Sad & Crying",
            "(╥﹏╥)", "(っ˘̩╭╮˘̩)っ", "(ಥ﹏ಥ)", "(┬┬﹏┬┬)", "(；′⌒`)", "(´；ω；`)"),
        List("Tức giận & Bất lực", "Angry & Speechless",
            "(╯°□°）╯︵ ┻━┻", "┬─┬ノ( º _ ºノ)", "ಠ_ಠ", "(¬_¬\")", "(╬▔皿▔)╯", "(-_-;)", "(・_・;)"),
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
    private static readonly (string Keywords, string[] Items)[] Keywords =
    [
        ("tim yeu heart love", "❤️ 🧡 💛 💚 💙 💜 🖤 🤍 💔 💕 💖 🥰 😍 😘 <3 (｡･ω･｡)ﾉ♡".Split(' ')),
        ("cuoi vui smile laugh happy", "😀 😃 😄 😁 😆 😅 🤣 😂 🙂 😉 😊 😇 :-) :-D ^_^ (❁´◡`❁) (●'◡'●) ╰(*°▽°*)╯ (*^▽^*)".Split(' ')),
        ("khoc buon cry sad", "😢 😭 :-( (╥﹏╥) (ಥ﹏ಥ) (┬┬﹏┬┬) (´；ω；`)".Split(' ')),
        ("gian tuc angry table flip", ["😡", "(╯°□°）╯︵ ┻━┻", "┬─┬ノ( º _ ºノ)", "(╬▔皿▔)╯", "ಠ_ಠ"]),
        ("like thich dong y thumbs ok", "👍 👌".Split(' ')),
        ("vo tay clap", "👏 🙌".Split(' ')),
        ("lua hot fire", ["🔥"]),
        ("sao star sparkles", "⭐ ★ ☆ ✨ (ﾉ◕ヮ◕)ﾉ*:･ﾟ✧".Split(' ')),
        ("hoa flower", "🌸 🌹 🌻 (✿◠‿◠)".Split(' ')),
        ("sinh nhat qua birthday gift party", "🎉 🎁 🎂".Split(' ')),
        ("ca phe tra coffee tea", "☕ 🍵".Split(' ')),
        ("check dung tick yes", "✅ ✓".Split(' ')),
        ("sai cross no", "❌ ✗".Split(' ')),
        ("canh bao warning", ["⚠️"]),
        ("mui ten arrow", "← → ↑ ↓ ↔ ↕ ⇐ ⇒ ⇑ ⇓ ⇔ ↖ ↗ ↘ ↙ ➜ ➤".Split(' ')),
        ("tien money currency", "₫ $ € £ ¥ ₩ ₽ ₹ ฿ ¢ ₱ ₿".Split(' ')),
        ("vnd dong viet nam", ["₫"]),
        ("do degree", ["°"]),
        ("can sqrt", ["√"]),
        ("tong sum", ["∑"]),
        ("vo cuc infinity", ["∞"]),
        ("ban quyen copyright trademark", "© ® ™".Split(' ')),
        ("kaomoji ascii emoticon bieu cam", [":-)", ";-)", "^_^", "(❁´◡`❁)", "(●'◡'●)", "╰(*°▽°*)╯", @"¯\_(ツ)_/¯", "(╯°□°）╯︵ ┻━┻", "ಠ_ಠ"]),
        ("nhun vai shrug", [@"¯\_(ツ)_/¯"]),
        ("om chao hug greet wave", ["👋", "(づ｡◕‿‿◕｡)づ", "(っ◔◡◔)っ ♥", "( ´ ▽ ` )ﾉ", "ヽ(・∀・)ﾉ"]),
        ("meo gau cat bear cute de thuong", ["🐱", "🐻", "ʕ•ᴥ•ʔ", "(=^･ω･^=)", "(✿◠‿◠)", @"(*/ω\*)"]),
        ("nhay mat wink", ["😉", ";-)", ";)", "^_~"]),
    ];

    /// <summary>Items whose VI/EN keyword or category name matches the query (exact words first, then prefix); diacritics are ignored.</summary>
    public static IReadOnlyList<string> Search(string query)
    {
        var needle = Fold(query);
        if (needle.Length == 0) return [];
        var raw = query.Trim();
        var categories = Emojis.Concat(Kaomojis).Concat(SpecialCharacters).ToList();
        bool Exact(string text) => (" " + Fold(text) + " ").Contains(" " + needle + " ", StringComparison.Ordinal);
        bool Prefix(string text) => (" " + Fold(text)).Contains(" " + needle, StringComparison.Ordinal);

        return Keywords.Where(k => Exact(k.Keywords)).SelectMany(k => k.Items)
            .Concat(categories.Where(c => Exact(c.NameVi) || Exact(c.NameEn)).SelectMany(c => c.Items))
            .Concat(categories.SelectMany(c => c.Items).Where(i => i == raw))
            .Concat(Keywords.Where(k => Prefix(k.Keywords)).SelectMany(k => k.Items))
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
