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
}
