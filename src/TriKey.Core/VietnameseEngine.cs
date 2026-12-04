using System.Text;

namespace TriKey.Core;

public sealed class VietnameseEngine : IEngine
{
    private enum Mark { None, Hat, Breve, Horn, Bar }

    private readonly record struct Letter(char Base, Mark Mark, bool Upper);

    private sealed record Snapshot(
        Letter[] Letters,
        int Tone,
        string Raw,
        bool Locked,
        bool Transformed,
        bool Undone,
        int LastToneRawLen,
        int LastMarkRawLen);

    private const int VkBack = 0x08, VkTab = 0x09, VkReturn = 0x0D;

    private readonly ViSettings _settings;
    private readonly IReadOnlyDictionary<string, string> _macros;

    private readonly List<Letter> _letters = [];
    private readonly List<Snapshot> _history = [];
    private readonly StringBuilder _raw = new();
    private int _tone;          // 0 none, 1 sắc, 2 huyền, 3 hỏi, 4 ngã, 5 nặng
    private bool _locked;       // no further transforms in this word
    private bool _transformed;
    private bool _undone;
    private bool _standaloneW;
    private int _lastToneRawLen = -1;
    private int _lastMarkRawLen = -1;

    public VietnameseEngine(ViSettings settings, IReadOnlyDictionary<string, string>? macros = null)
    {
        _settings = settings;
        _macros = macros ?? new Dictionary<string, string>();
    }

    public void Reset()
    {
        _letters.Clear();
        _history.Clear();
        _raw.Clear();
        _tone = 0;
        _locked = _transformed = _undone = _standaloneW = false;
        _lastToneRawLen = _lastMarkRawLen = -1;
    }

    public EngineResult ProcessKey(KeyEvent key) => Process(key, englishOnly: false);

    /// <summary>EN mode: no Vietnamese transforms, only macro expansion (if enabled).</summary>
    public EngineResult ProcessMacroOnly(KeyEvent key)
    {
        if (!_settings.MacroEnabled || !_settings.MacroInEnglishMode)
        {
            Reset();
            return EngineResult.PassThrough;
        }
        return Process(key, englishOnly: true);
    }

    private EngineResult Process(KeyEvent key, bool englishOnly)
    {
        if (key.IsCtrl || key.IsAlt)
        {
            Reset();
            return EngineResult.PassThrough;
        }

        if (key.VkCode == VkBack)
        {
            Backspace();
            return EngineResult.PassThrough;
        }

        if (key.VkCode is VkReturn or VkTab)
            return EndWord(key.VkCode == VkReturn ? "\n" : "\t", englishOnly);

        var c = key.Char;
        if (c == '\0' || char.IsControl(c))
        {
            // Navigation keys move the caret, so the tracked word is stale. Bare modifiers are ignored.
            if (key.VkCode is not (0x10 or 0x11 or 0x12 or 0x14 or >= 0xA0 and <= 0xA5)) Reset();
            return EngineResult.PassThrough;
        }

        if (!IsWordChar(c, englishOnly)) return EndWord(c.ToString(), englishOnly);

        var before = Encode(Display());
        _history.Add(new Snapshot([.. _letters], _tone, _raw.ToString(), _locked, _transformed, _undone,
            _lastToneRawLen, _lastMarkRawLen));
        _raw.Append(c);
        if (englishOnly) _letters.Add(Plain(c));
        else Apply(c);

        return Diff(before, Encode(Display()), Encode(c.ToString()), c);
    }

    private bool IsWordChar(char c, bool englishOnly)
    {
        if (Compat.IsAsciiLetter(c)) return true;
        if (englishOnly) return Compat.IsAsciiDigit(c);
        return _settings.InputMethod switch
        {
            ViInputMethod.VNI => Compat.IsAsciiDigit(c) && _letters.Count > 0,
            // VIQR punctuation only counts as a mark when it can apply to the current word.
            ViInputMethod.VIQR => _letters.Count > 0 && !_locked &&
                ("'`?~.".Contains(c) ? _letters.Any(IsVowel)
                    : c == '^' ? _letters.Any(l => l.Base is 'a' or 'e' or 'o')
                    : c == '(' ? _letters.Any(l => l.Base == 'a')
                    : c == '+' ? _letters.Any(l => l.Base is 'o' or 'u')
                    : c == '0' && _tone != 0),
            _ => false,
        };
    }

    private static EngineResult Diff(string before, string after, string typed, char c)
    {
        if (after == before + c && typed == c.ToString()) return EngineResult.PassThrough;
        var common = 0;
        while (common < before.Length && common < after.Length && before[common] == after[common]) common++;
        return new EngineResult
        {
            Handled = true,
            BackspaceCount = before.Length - common,
            CommitText = after[common..],
        };
    }

    private void Backspace()
    {
        if (_letters.Count == 0) { Reset(); return; }
        // With two-unit encodings one backspace may delete only the mark; we can no longer track reliably.
        var previous = Display();
        var last = previous[^1].ToString();
        if (Encode(last).Length > 1) { Reset(); return; }

        var target = _letters.Count - 1;
        var tonePos = _tone == 0 ? -1 : TonePosition(Normalized());
        var index = _history.FindLastIndex(s => s.Letters.Length == target);
        var remaining = _letters.Take(target).ToArray();
        var tone = tonePos == target || !remaining.Any(IsVowel) ? 0 : _tone;
        if (target == 0) { Reset(); return; }

        var raw = index >= 0 ? _history[index].Raw : new string(remaining.Select(l => Cased(l.Base, l.Upper)).ToArray());
        var lastToneRawLen = index >= 0 ? _history[index].LastToneRawLen : -1;
        var lastMarkRawLen = index >= 0 ? _history[index].LastMarkRawLen : -1;
        if (index >= 0) _history.RemoveRange(index, _history.Count - index);
        else _history.Clear();

        _letters.Clear();
        _letters.AddRange(remaining);
        _tone = tone;
        _raw.Clear().Append(raw);
        _transformed = tone != 0 || remaining.Any(l => l.Mark != Mark.None);
        _locked = false;
        _standaloneW = false;
        _lastToneRawLen = lastToneRawLen;
        _lastMarkRawLen = lastMarkRawLen;
        // If deleting the last letter shifted the tone position (e.g. ModernTone=false on "hoàn"),
        // the on-screen text no longer matches Display(), so reset tracking cleanly.
        if (Display() != previous[..^1]) Reset();
    }

    private EngineResult EndWord(string breakText, bool englishOnly)
    {
        if (_letters.Count == 0)
        {
            Reset();
            return EngineResult.PassThrough;
        }

        var shown = Display();
        var raw = _raw.ToString();
        string? replacement = null;

        if (_settings.MacroEnabled && (_macros.TryGetValue(shown, out var expansion) || _macros.TryGetValue(raw, out expansion)))
            replacement = expansion;
        else if (!englishOnly && _settings.SpellCheck && _settings.AutoRestore && _transformed
            && (!_undone || HasAnyMarkOrTone()) && !IsValidSyllable())
            replacement = raw;

        Reset();
        if (replacement is null || replacement == shown) return EngineResult.PassThrough;
        return new EngineResult
        {
            Handled = true,
            BackspaceCount = Encode(shown).Length,
            CommitText = Encode(replacement) + breakText,
        };
    }

    // ---- key transforms ----

    private static Letter Plain(char c) => new(char.ToLowerInvariant(c), Mark.None, char.IsUpper(c));

    private static char Cased(char c, bool upper) => upper ? char.ToUpperInvariant(c) : c;

    private static bool IsVowel(Letter l) => "aeiouy".Contains(l.Base);

    private void Apply(char c)
    {
        var k = char.ToLowerInvariant(c);
        if (k != 'w') _standaloneW = false;
        if (!_locked && _letters.Count == 0 && _settings.SpellCheck && !_settings.AllowFJWZ
            && _settings.InputMethod == ViInputMethod.Telex && k is 'f' or 'j' or 'z')
            _locked = true;

        if (_locked) { _letters.Add(Plain(c)); return; }

        var handled = _settings.InputMethod switch
        {
            ViInputMethod.VNI => ApplyVni(c),
            ViInputMethod.VIQR => ApplyViqr(c, k),
            _ => ApplyTelex(c, k),
        };
        if (!handled) _letters.Add(Plain(c));
    }

    private bool ApplyTelex(char c, char k)
    {
        if (_settings.QuickTelex && _letters.Count > 0 && _letters[^1] is { Mark: Mark.None } prev && prev.Base == k)
        {
            var second = k switch { 'c' or 'k' or 'p' or 't' => 'h', 'g' => 'i', 'n' => 'g', 'q' => 'u', _ => '\0' };
            if (second != '\0')
            {
                _letters.Add(new Letter(second, Mark.None, char.IsUpper(c)));
                _transformed = true;
                return true;
            }
        }

        return k switch
        {
            's' => SetTone(1, c),
            'f' => SetTone(2, c),
            'r' => SetTone(3, c),
            'x' => SetTone(4, c),
            'j' => SetTone(5, c),
            'z' => SetTone(0, c),
            'a' or 'e' or 'o' => SetMark(c, Mark.Hat, k.ToString()),
            'd' => SetBar(c),
            'w' => ApplyW(c),
            _ => false,
        };
    }

    private bool ApplyVni(char c) => c switch
    {
        >= '1' and <= '5' => SetTone(c - '0', c),
        '0' => SetTone(0, c),
        '6' => SetMark(c, Mark.Hat, "aeo"),
        '7' => SetHorn(c),
        '8' => SetMark(c, Mark.Breve, "a"),
        '9' => SetBar(c),
        _ => false,
    };

    private bool ApplyViqr(char c, char k) => c switch
    {
        '\'' => SetTone(1, c),
        '`' => SetTone(2, c),
        '?' => SetTone(3, c),
        '~' => SetTone(4, c),
        '.' => SetTone(5, c),
        '0' => SetTone(0, c),
        '^' => SetMark(c, Mark.Hat, "aeo"),
        '(' => SetMark(c, Mark.Breve, "a"),
        '+' => SetHorn(c),
        _ => k == 'd' && SetBar(c),
    };

    private bool SetTone(int tone, char c)
    {
        if (!_letters.Any(IsVowel)) return false;
        // "gi" and "qu" alone: the glide may still carry a tone for "gì", but not for "qu".
        if (_letters.Count == 2 && _letters[0].Base == 'q') return false;
        if (tone == 0)
        {
            if (_tone == 0) return false;
            _tone = 0;
            _transformed = true;
            _lastToneRawLen = -1;
            return true;
        }
        if (_tone == tone)
        {
            _tone = 0;
            // In Telex, tone keys (s/f/r/x/j) collide with English doubled consonants (class, coffee, array, error);
            // keep _undone false in Telex so AutoRestore restores the full raw word on word end.
            Undo(c, _settings.InputMethod != ViInputMethod.Telex && _lastToneRawLen >= 0 && _raw.Length == _lastToneRawLen + 1);
            return true;
        }
        _tone = tone;
        _transformed = true;
        _lastToneRawLen = _raw.Length;
        return true;
    }

    private void Undo(char c, bool consecutive)
    {
        _letters.Add(Plain(c));
        _locked = true;
        if (consecutive) _undone = true;
    }

    private bool HasAnyMarkOrTone() => _tone != 0 || _letters.Any(l => l.Mark != Mark.None);

    private bool HasConsonantThenVowelAfter(int index)
    {
        var seenConsonant = false;
        for (var k = index + 1; k < _letters.Count; k++)
        {
            if (IsVowel(_letters[k]))
            {
                if (seenConsonant) return true;
            }
            else
            {
                seenConsonant = true;
            }
        }
        return false;
    }

    private int FindTarget(string bases)
    {
        for (var i = _letters.Count - 1; i >= 0; i--)
        {
            if (bases.Contains(_letters[i].Base)) return i;
            if (!_settings.FreeMarking) break;
        }
        return -1;
    }

    private bool SetMark(char c, Mark mark, string bases)
    {
        var i = FindTarget(bases);
        if (i < 0) return false;
        // Free marking may jump over a final consonant, but never across a consonant+vowel boundary into an earlier syllable.
        if (HasConsonantThenVowelAfter(i)
            || _letters.Skip(i + 1).Count(IsVowel) > (bases.Length == 1 && mark == Mark.Hat ? 1 : 2))
            return false;
        var target = _letters[i];
        if (target.Mark == mark)
        {
            _letters[i] = target with { Mark = Mark.None };
            Undo(c, _lastMarkRawLen >= 0 && _raw.Length == _lastMarkRawLen + 1);
            return true;
        }
        _letters[i] = target with { Mark = mark };
        _transformed = true;
        _lastMarkRawLen = _raw.Length;
        return true;
    }

    private bool SetBar(char c)
    {
        var i = _letters.Count - 1;
        if (_settings.FreeMarking && i >= 0 && _letters[0].Base == 'd') i = 0;
        if (i < 0 || _letters[i].Base != 'd') return false;
        // "đ" only occurs word-initially in Vietnamese syllables; skip mid/end-word "dd" when spellcheck is active.
        if (_settings.SpellCheck && i > 0) return false;
        if (_letters[i].Mark == Mark.Bar)
        {
            if (i != _letters.Count - 1 && _settings.InputMethod != ViInputMethod.VNI) return false;
            _letters[i] = _letters[i] with { Mark = Mark.None };
            Undo(c, _lastMarkRawLen >= 0 && _raw.Length == _lastMarkRawLen + 1);
            return true;
        }
        _letters[i] = _letters[i] with { Mark = Mark.Bar };
        _transformed = true;
        _lastMarkRawLen = _raw.Length;
        return true;
    }

    private int FindUo()
    {
        for (var i = _letters.Count - 2; i >= 0; i--)
            if (_letters[i].Base == 'u' && _letters[i + 1].Base == 'o' && !(i > 0 && _letters[i - 1].Base == 'q'))
                return i;
        return -1;
    }

    private bool SetHorn(char c)
    {
        var uo = FindUo();
        if (uo >= 0 && !HasConsonantThenVowelAfter(uo + 1))
        {
            if (_letters[uo].Mark == Mark.Horn && _letters[uo + 1].Mark == Mark.Horn)
            {
                _letters[uo] = _letters[uo] with { Mark = Mark.None };
                _letters[uo + 1] = _letters[uo + 1] with { Mark = Mark.None };
                Undo(c, _lastMarkRawLen >= 0 && _raw.Length == _lastMarkRawLen + 1);
                return true;
            }
            _letters[uo] = _letters[uo] with { Mark = Mark.Horn };
            _letters[uo + 1] = _letters[uo + 1] with { Mark = Mark.Horn };
            _transformed = true;
            _lastMarkRawLen = _raw.Length;
            return true;
        }

        var i = FindTarget("ou");
        if (i < 0 || HasConsonantThenVowelAfter(i)) return false;
        // In "ua"/"ui"-like clusters the horn belongs to the u.
        if (_letters[i].Base == 'u' && i > 0 && _letters[i - 1].Base == 'u') i--;
        if (_letters[i].Mark == Mark.Horn)
        {
            _letters[i] = _letters[i] with { Mark = Mark.None };
            Undo(c, _lastMarkRawLen >= 0 && _raw.Length == _lastMarkRawLen + 1);
            return true;
        }
        _letters[i] = _letters[i] with { Mark = Mark.Horn };
        _transformed = true;
        _lastMarkRawLen = _raw.Length;
        return true;
    }

    private bool ApplyW(char c)
    {
        var last = _letters.Count - 1;
        // A w that created a standalone ư: pressing w again yields a literal w.
        if (_standaloneW && last >= 0 && _letters[last] is { Base: 'u', Mark: Mark.Horn })
        {
            _letters[last] = Plain(c);
            _locked = _undone = true;
            _standaloneW = false;
            return true;
        }

        var a = -1;
        for (var i = last; i >= 0; i--)
        {
            if (_letters[i].Base is 'a' or 'o' or 'u') { a = i; break; }
            if (!_settings.FreeMarking) break;
        }

        if (a >= 0 && !HasConsonantThenVowelAfter(a))
        {
            // "ua" -> "ưa" (mưa), but "qua" -> "quă"; "oa" -> "oă".
            if (_letters[a].Base == 'a')
            {
                if (a > 0 && _letters[a - 1].Base == 'u' && !(a > 1 && _letters[a - 2].Base == 'q'))
                {
                    var u = _letters[a - 1];
                    _letters[a - 1] = u with { Mark = u.Mark == Mark.Horn ? Mark.None : Mark.Horn };
                    if (u.Mark == Mark.Horn) Undo(c, _lastMarkRawLen >= 0 && _raw.Length == _lastMarkRawLen + 1);
                    else { _transformed = true; _lastMarkRawLen = _raw.Length; }
                    return true;
                }
                return SetMark(c, Mark.Breve, "a");
            }
            return SetHorn(c);
        }

        if (_letters.Count == 0 && _settings.AllowFJWZ) return false;
        _letters.Add(new Letter('u', Mark.Horn, char.IsUpper(c)));
        _transformed = true;
        _standaloneW = true;
        _lastMarkRawLen = _raw.Length;
        return true;
    }

    // ---- rendering ----

    private static readonly string[] VowelRows =
    [
        "aáàảãạ", "ăắằẳẵặ", "âấầẩẫậ", "eéèẻẽẹ", "êếềểễệ", "iíìỉĩị",
        "oóòỏõọ", "ôốồổỗộ", "ơớờởỡợ", "uúùủũụ", "ưứừửữự", "yýỳỷỹỵ",
    ];

    private static char BaseChar(Letter l) => (l.Base, l.Mark) switch
    {
        ('a', Mark.Hat) => 'â',
        ('a', Mark.Breve) => 'ă',
        ('e', Mark.Hat) => 'ê',
        ('o', Mark.Hat) => 'ô',
        ('o', Mark.Horn) => 'ơ',
        ('u', Mark.Horn) => 'ư',
        ('d', Mark.Bar) => 'đ',
        _ => l.Base,
    };

    /// <summary>Letters with the implicit "ươ" applied ("uwo" + more letters).</summary>
    private Letter[] Normalized()
    {
        Letter[] letters = [.. _letters];
        for (var i = 0; i + 2 < letters.Length; i++)
            if (letters[i] is { Base: 'u', Mark: Mark.Horn } && letters[i + 1] is { Base: 'o', Mark: Mark.None })
                letters[i + 1] = letters[i + 1] with { Mark = Mark.Horn };
        return letters;
    }

    private static (int Start, int End) VowelCluster(Letter[] letters)
    {
        var start = 0;
        if (letters.Length > 1 && letters[0].Base == 'q' && letters[1].Base == 'u') start = 2;
        else if (letters.Length > 2 && letters[0].Base == 'g' && letters[1].Base == 'i' && IsVowel(letters[2])) start = 2;
        while (start < letters.Length && !IsVowel(letters[start])) start++;
        var end = start;
        while (end < letters.Length && IsVowel(letters[end])) end++;
        return (start, end);
    }

    private int TonePosition(Letter[] letters)
    {
        var (start, end) = VowelCluster(letters);
        var count = end - start;
        if (count == 0) return -1;
        for (var i = end - 1; i >= start; i--)
            if (letters[i].Mark != Mark.None) return i;
        if (count == 1) return start;
        var hasFinal = end < letters.Length;
        if (count >= 3) return hasFinal ? end - 1 : start + 1;
        if (hasFinal) return start + 1;
        var pair = $"{letters[start].Base}{letters[start + 1].Base}";
        return _settings.ModernTone && pair is "oa" or "oe" or "uy" ? start + 1 : start;
    }

    private string Display()
    {
        var letters = Normalized();
        var tonePos = _tone == 0 ? -1 : TonePosition(letters);
        var sb = new StringBuilder(letters.Length);
        for (var i = 0; i < letters.Length; i++)
        {
            var ch = BaseChar(letters[i]);
            if (i == tonePos)
                foreach (var row in VowelRows)
                    if (row[0] == ch) { ch = row[_tone]; break; }
            sb.Append(Cased(ch, letters[i].Upper));
        }
        return sb.ToString();
    }

    // ---- spell check ----

    private static readonly HashSet<string> Initials =
    [
        "", "b", "c", "ch", "d", "đ", "g", "gh", "gi", "h", "k", "kh", "l", "m", "n", "ng", "ngh", "nh",
        "p", "ph", "qu", "r", "s", "t", "th", "tr", "v", "x",
    ];

    private static readonly HashSet<string> Nuclei =
    [
        "a", "ă", "â", "e", "ê", "i", "o", "ô", "ơ", "u", "ư", "y",
        "ai", "ao", "au", "ay", "âu", "ây", "eo", "êu", "ia", "iê", "iu", "iêu", "oa", "oă", "oe", "oi", "ôi",
        "ơi", "oai", "oay", "oao", "oeo", "oo", "ua", "uâ", "uê", "ui", "uô", "uơ", "uy", "uôi", "uây", "uyê",
        "uya", "uyu", "ưa", "ưi", "ưu", "ươ", "ươi", "ươu", "yê", "yêu",
    ];

    private static readonly HashSet<string> Finals = ["", "c", "ch", "k", "m", "n", "ng", "nh", "p", "t"];

    private bool IsValidSyllable()
    {
        var letters = Normalized();
        var text = new string(letters.Select(BaseChar).ToArray());
        var (start, end) = VowelCluster(letters);
        if (start >= letters.Length) return text.StartsWith('đ');

        var initial = text[..start];
        var nucleus = text[start..end];
        var final = text[end..];
        var initialOk = Initials.Contains(initial) || (_settings.AllowFJWZ && initial is "f" or "j" or "w" or "z");
        // "gì", "gìn": the i of "gi" is also the nucleus.
        if (initial == "g" && nucleus.StartsWith('i')) initialOk = true;
        // After "qu" the nucleus may be "y", "a", "ê", ... which are all in the table.
        if (!initialOk || !Nuclei.Contains(nucleus) || !Finals.Contains(final)) return false;
        return final is not ("c" or "ch" or "k" or "p" or "t") || _tone is 0 or 1 or 5;
    }

    // ---- output charsets ----

    private const string Toned = "àảãáạăằẳẵắặâầẩẫấậđèẻẽéẹêềểễếệìỉĩíịòỏõóọôồổỗốộơờởỡớợùủũúụưừửữứựỳỷỹýỵ";

    private static readonly int[] TcvnCodes =
    [
        0xB5, 0xB6, 0xB7, 0xB8, 0xB9, 0xA8, 0xBB, 0xBC, 0xBD, 0xBE, 0xC6, 0xA9, 0xC7, 0xC8, 0xC9, 0xCA, 0xCB, 0xAE,
        0xCC, 0xCE, 0xCF, 0xD0, 0xD1, 0xAA, 0xD2, 0xD3, 0xD4, 0xD5, 0xD6, 0xD7, 0xD8, 0xDC, 0xDD, 0xDE,
        0xDF, 0xE1, 0xE2, 0xE3, 0xE4, 0xAB, 0xE5, 0xE6, 0xE7, 0xE8, 0xE9, 0xAC, 0xEA, 0xEB, 0xEC, 0xED, 0xEE,
        0xEF, 0xF1, 0xF2, 0xF3, 0xF4, 0xAD, 0xF5, 0xF6, 0xF7, 0xF8, 0xF9, 0xFA, 0xFB, 0xFC, 0xFD, 0xFE,
    ];

    private static readonly string[] VniCodes =
    [
        "aø", "aû", "aõ", "aù", "aï", "aê", "aè", "aú", "aü", "aé", "aë", "aâ", "aà", "aå", "aã", "aá", "aä", "ñ",
        "eø", "eû", "eõ", "eù", "eï", "eâ", "eà", "eå", "eã", "eá", "eä", "ì", "æ", "ó", "í", "ò",
        "oø", "oû", "oõ", "où", "oï", "oâ", "oà", "oå", "oã", "oá", "oä", "ô", "ôø", "ôû", "ôõ", "ôù", "ôï",
        "uø", "uû", "uõ", "uù", "uï", "ö", "öø", "öû", "öõ", "öù", "öï", "yø", "yû", "yõ", "yù", "î",
    ];

    private string Encode(string text) => _settings.Charset switch
    {
        ViCharset.TCVN3 => string.Concat(text.Select(EncodeTcvn)),
        ViCharset.VNIWindows => string.Concat(text.Select(EncodeVni)),
        _ => text,
    };

    private static string EncodeTcvn(char c)
    {
        var upperCode = c switch { 'Ă' => 0xA1, 'Â' => 0xA2, 'Ê' => 0xA3, 'Ô' => 0xA4, 'Ơ' => 0xA5, 'Ư' => 0xA6, 'Đ' => 0xA7, _ => 0 };
        if (upperCode != 0) return ((char)upperCode).ToString();
        var i = Toned.IndexOf(char.ToLowerInvariant(c));
        // Toned capitals share the lowercase code; TCVN3 relies on an uppercase ".VnH" font.
        return i < 0 ? c.ToString() : ((char)TcvnCodes[i]).ToString();
    }

    private static string EncodeVni(char c)
    {
        var i = Toned.IndexOf(char.ToLowerInvariant(c));
        if (i < 0) return c.ToString();
        return char.IsUpper(c) ? VniCodes[i].ToUpperInvariant() : VniCodes[i];
    }
}
