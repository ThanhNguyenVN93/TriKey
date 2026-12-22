using System.Text;

namespace TriKey.Core;

/// <summary>
/// Tracks recent ASCII keystrokes while Vietnamese mode is off so switching back to VI can
/// retype forgotten words with diacritics ("Cứu chữ").
/// </summary>
public sealed class RetypeBuffer
{
    public const int MaxLength = 200;

    private readonly StringBuilder _buffer = new();

    public bool HasText => _buffer.Length > 0;

    public string Text => _buffer.ToString();

    public void Clear() => _buffer.Clear();

    public void NoteBackspace()
    {
        if (_buffer.Length > 0) _buffer.Length--;
    }

    public void NoteChar(char c)
    {
        if (c is < ' ' or > '~')
        {
            Clear();
            return;
        }

        _buffer.Append(c);
        if (_buffer.Length <= MaxLength) return;

        var start = _buffer.Length - MaxLength;
        var space = -1;
        for (var i = start; i < _buffer.Length; i++)
        {
            if (_buffer[i] == ' ') { space = i; break; }
        }
        _buffer.Remove(0, space >= 0 ? space + 1 : _buffer.Length);
    }

    /// <summary>
    /// Replays the buffered keystrokes through a fresh <see cref="VietnameseEngine"/> and returns
    /// the replacement if any Vietnamese transformation occurred. Always clears the buffer.
    /// </summary>
    public (int BackspaceCount, string Replacement)? Replay(ViSettings settings, IReadOnlyDictionary<string, string>? macros = null)
    {
        if (_buffer.Length == 0) return null;
        var raw = _buffer.ToString();
        _buffer.Clear();

        // Only retype if there is at least one letter.
        var hasLetter = false;
        foreach (var ch in raw)
        {
            if ((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z')) { hasLetter = true; break; }
        }
        if (!hasLetter) return null;

        var engine = new VietnameseEngine(settings, macros);
        var output = new StringBuilder(raw.Length + 8);
        foreach (var ch in raw)
            ApplySimulatedKey(engine, output, ch);

        // Flush the trailing word through EndWord so AutoRestore/Macro checks run on it too.
        ApplySimulatedKey(engine, output, ' ');
        if (output.Length > 0 && output[^1] == ' ') output.Length--;

        var converted = output.ToString();
        if (converted.Length == 0 || converted == raw) return null;

        var common = 0;
        while (common < raw.Length && common < converted.Length && raw[common] == converted[common]) common++;
        return (raw.Length - common, converted[common..]);
    }

    private static void ApplySimulatedKey(VietnameseEngine engine, StringBuilder output, char ch)
    {
        var ev = ch == ' ' ? new KeyEvent(0x20, ' ') : new KeyEvent(0, ch);
        var res = engine.ProcessKey(ev);
        if (!res.Handled)
        {
            output.Append(ch);
            return;
        }
        var bs = Math.Min(res.BackspaceCount, output.Length);
        output.Length -= bs;
        output.Append(res.CommitText);
    }
}
