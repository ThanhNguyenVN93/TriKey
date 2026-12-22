namespace TriKey.Core;

/// <summary>
/// Tracks Vim Normal/Command-line mode inside terminal windows so navigation/editing commands
/// like <c>ciw</c>, <c>dd</c>, <c>:%s</c> are not transformed into Vietnamese.
/// </summary>
public sealed class VimModeTracker
{
    private const int VkEscape = 0x1B;
    private const int VkOemOpenBrackets = 0xDB; // '['

    public bool IsNormalOrCommandMode { get; private set; }

    public void Reset() => IsNormalOrCommandMode = false;

    public void OnKey(int vkCode, char ch, bool ctrl)
    {
        if (vkCode == VkEscape || (ctrl && vkCode == VkOemOpenBrackets))
        {
            IsNormalOrCommandMode = true;
            return;
        }

        if (!IsNormalOrCommandMode || ctrl) return;

        // Standard Vim keys that enter Insert/Replace mode.
        if (ch is 'i' or 'I' or 'a' or 'A' or 'o' or 'O' or 's' or 'S' or 'R')
            IsNormalOrCommandMode = false;
    }
}
