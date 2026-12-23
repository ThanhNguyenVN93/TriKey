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
    private bool _showingRawByCtrl;
    private bool _latexActive;
    private bool _prevSentencePunctuation;
    private bool _shouldCapitalize;
    private bool _pendingAutoSpace;
    private readonly StringBuilder _latexBuffer = new();
    private (string Raw, string Shown)? _lastSpaceWord;
    private int _lastToneRawLen = -1;
    private int _lastMarkRawLen = -1;

    public VietnameseEngine(ViSettings settings, IReadOnlyDictionary<string, string>? macros = null)
    {
        _settings = settings;
        _macros = macros ?? new Dictionary<string, string>();
    }

    public void Reset() => ResetCore(clearSpaceSlip: true);

    private void ResetCore(bool clearSpaceSlip)
    {
        _letters.Clear();
        _history.Clear();
        _raw.Clear();
        _tone = 0;
        _locked = _transformed = _undone = _standaloneW = _showingRawByCtrl = _latexActive = false;
        _prevSentencePunctuation = _shouldCapitalize = _pendingAutoSpace = false;
        if (clearSpaceSlip) _lastSpaceWord = null;
        _latexBuffer.Clear();
        _lastToneRawLen = _lastMarkRawLen = -1;
    }

    public EngineResult ProcessKey(KeyEvent key) => Process(key, englishOnly: false, allowMacro: true);

    public EngineResult ProcessKey(KeyEvent key, bool allowMacro) => Process(key, englishOnly: false, allowMacro);

    /// <summary>
    /// Locks the current word against further transforms, or toggles between the Vietnamese
    /// composed word and its raw ASCII keys ("Phím chốt chữ").
    /// </summary>
    public EngineResult ToggleRawOrLock()
    {
        if (_letters.Count == 0) return EngineResult.PassThrough;
        _locked = true;
        if (!_transformed) return EngineResult.PassThrough;

        var composed = Encode(Display());
        var raw = _raw.ToString();
        if (composed == raw) return EngineResult.PassThrough;

        _showingRawByCtrl = !_showingRawByCtrl;
        var from = _showingRawByCtrl ? composed : raw;
        var to = _showingRawByCtrl ? raw : composed;
        var common = 0;
        while (common < from.Length && common < to.Length && from[common] == to[common]) common++;
        return new EngineResult
        {
            Handled = true,
            BackspaceCount = from.Length - common,
            CommitText = to[common..],
        };
    }

    /// <summary>EN mode: no Vietnamese transforms, only macro expansion (if enabled).</summary>
    public EngineResult ProcessMacroOnly(KeyEvent key)
    {
        if ((!_settings.MacroEnabled || !_settings.MacroInEnglishMode) && !_settings.LatexSymbols)
        {
            Reset();
            return EngineResult.PassThrough;
        }
        return Process(key, englishOnly: true, allowMacro: _settings.MacroEnabled && _settings.MacroInEnglishMode);
    }

    private EngineResult Process(KeyEvent key, bool englishOnly, bool allowMacro)
    {
        if (key.IsCtrl || key.IsAlt)
        {
            Reset();
            return EngineResult.PassThrough;
        }

        if (key.VkCode == VkBack)
        {
            _prevSentencePunctuation = _shouldCapitalize = _pendingAutoSpace = false;
            if (_latexActive)
            {
                if (_latexBuffer.Length > 0) _latexBuffer.Length--;
                else _latexActive = false;
                return EngineResult.PassThrough;
            }
            Backspace();
            return EngineResult.PassThrough;
        }

        if (_settings.LatexSymbols)
        {
            if (_latexActive)
            {
                var lc = key.Char;
                if ((lc >= 'a' && lc <= 'z') || (lc >= 'A' && lc <= 'Z'))
                {
                    _latexBuffer.Append(lc);
                    return EngineResult.PassThrough;
                }
                var cmd = _latexBuffer.ToString();
                var breakOut = key.VkCode == VkReturn ? "\n" : key.VkCode == VkTab ? "\t" : lc.ToString();
                Reset();
                if (cmd.Length > 0 && LatexSymbols.TryGetValue(cmd, out var sym) && (key.VkCode is VkReturn or VkTab || lc != '\0'))
                {
                    return new EngineResult
                    {
                        Handled = true,
                        BackspaceCount = 1 + cmd.Length,
                        CommitText = sym + breakOut,
                    };
                }
                if (lc == '\\')
                {
                    _latexActive = true;
                    return EngineResult.PassThrough;
                }
            }
            else if (_letters.Count == 0 && key.Char == '\\')
            {
                _prevSentencePunctuation = _shouldCapitalize = _pendingAutoSpace = false;
                _latexActive = true;
                return EngineResult.PassThrough;
            }
        }

        if (key.VkCode is VkReturn or VkTab)
        {
            var res = EndWord(key.VkCode == VkReturn ? "\n" : "\t", englishOnly, allowMacro);
            if (allowMacro && _settings.AutoCapitalize && key.VkCode == VkReturn)
                _shouldCapitalize = true;
            return res;
        }

        var c = key.Char;
        if (c == '\0' || char.IsControl(c))
        {
            // Navigation keys move the caret, so the tracked word is stale. Bare modifiers are ignored.
            if (key.VkCode is not (0x10 or 0x11 or 0x12 or 0x14 or >= 0xA0 and <= 0xA5)) Reset();
            return EngineResult.PassThrough;
        }

        if (!IsWordChar(c, englishOnly))
        {
            var wasSentenceEnd = c is '.' or '!' or '?';
            var wasAutoSpacePunct = c is '.' or ',' or '!' or '?' or ';' or ':';
            var hadWordLetter = _letters.Count > 0 && char.IsLetter(BaseChar(_letters[^1]));
            var prevPunct = _prevSentencePunctuation;

            var res = EndWord(c.ToString(), englishOnly, allowMacro);

            if (allowMacro && !englishOnly)
            {
                if (c == ' ' && prevPunct && _settings.AutoCapitalize)
                    _shouldCapitalize = true;
                else if (wasSentenceEnd && hadWordLetter && _settings.AutoCapitalize)
                    _prevSentencePunctuation = true;

                if (wasAutoSpacePunct && hadWordLetter && _settings.AutoSpaceAfterPunctuation)
                {
                    _pendingAutoSpace = true;
                    if (wasSentenceEnd && _settings.AutoCapitalize) _shouldCapitalize = true;
                }
            }
            return res;
        }

        var originalChar = c;
        var prependSpace = false;
        if (_pendingAutoSpace)
        {
            _pendingAutoSpace = false;
            if (allowMacro && !englishOnly && _settings.AutoSpaceAfterPunctuation && ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')))
                prependSpace = true;
            else
                _shouldCapitalize = false;
        }

        _prevSentencePunctuation = false;
        if (_shouldCapitalize)
        {
            _shouldCapitalize = false;
            if (allowMacro && !englishOnly && _settings.AutoCapitalize && c is >= 'a' and <= 'z')
                c = char.ToUpperInvariant(c);
        }

        var before = Encode(Display());
        _history.Add(new Snapshot([.. _letters], _tone, _raw.ToString(), _locked, _transformed, _undone,
            _lastToneRawLen, _lastMarkRawLen));
        _raw.Append(c);
        if (englishOnly) _letters.Add(Plain(c));
        else Apply(c);

        var diff = Diff(before, Encode(Display()), originalChar.ToString(), originalChar);
        if (!prependSpace) return diff;
        return new EngineResult
        {
            Handled = true,
            BackspaceCount = diff.Handled ? diff.BackspaceCount : 0,
            CommitText = " " + (diff.Handled ? diff.CommitText : c.ToString()),
        };
    }

    private bool IsWordChar(char c, bool englishOnly)
    {
        if (c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z')) return true;
        if (englishOnly) return c is >= '0' and <= '9';
        return _settings.InputMethod switch
        {
            ViInputMethod.VNI => c is >= '0' and <= '9' && _letters.Count > 0,
            // VIQR punctuation only counts as a mark when it can apply to the current word.
            ViInputMethod.VIQR => _letters.Count > 0 && !_locked &&
                ("'`?~.".Contains(c) ? _letters.Any(IsVowel)
                    : c == '^' ? _letters.Any(l => l.Base is 'a' or 'e' or 'o')
                    : c == '(' ? _letters.Any(l => l.Base == 'a')
                    : c == '+' ? _letters.Any(l => l.Base is 'o' or 'u')
                    : c == '0' && _tone != 0),
            ViInputMethod.Custom => _letters.Count > 0 && !_locked && IsCustomKeyChar(c),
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

    private EngineResult EndWord(string breakText, bool englishOnly, bool allowMacro)
    {
        if (_letters.Count == 0)
        {
            Reset();
            return EngineResult.PassThrough;
        }
        if (_showingRawByCtrl)
        {
            Reset();
            return EngineResult.PassThrough;
        }

        var shown = Display();
        var raw = _raw.ToString();
        string? replacement = null;
        var prevSpaceWord = _lastSpaceWord;
        _lastSpaceWord = null;

        if (allowMacro && _settings.MacroEnabled && (_macros.TryGetValue(shown, out var expansion) || _macros.TryGetValue(raw, out expansion)))
            replacement = ExpandMacroTokens(expansion);
        else if (!englishOnly && (_settings.AutoRestore || _settings.ShortTyping || _settings.TypoCorrection || _settings.SpaceSlipCorrection))
        {
            if (_settings.SpaceSlipCorrection && prevSpaceWord is { } prev
                && TrySpaceSlipCorrection(prev.Raw, prev.Shown, raw, shown) is { } slip)
            {
                ResetCore(clearSpaceSlip: false);
                if (breakText == " ") _lastSpaceWord = (slip.NewCurrRaw, slip.NewCurrShown);
                return new EngineResult
                {
                    Handled = true,
                    BackspaceCount = slip.BackspaceCount,
                    CommitText = slip.Replacement + breakText,
                };
            }

            var valid = IsValidSyllable() || (_settings.Teencode && IsValidTeencodeSyllable(raw));
            if (EnglishMarkLookalikes.Contains(raw))
            {
                if (_transformed && _settings.AutoRestore) replacement = raw;
            }
            else
            {
                if (_settings.ShortTyping && (!valid || !VietnameseDict.Contains(shown)) && !EnglishWords.Contains(raw))
                    replacement = TryShortTyping(raw);

                if (replacement is null && !valid)
                {
                    if (_settings.TypoCorrection && !EnglishWords.Contains(raw))
                        replacement = TryTypoCorrection(raw);

                    if (replacement is null && _settings.AutoRestore && _transformed)
                    {
                        if (_settings.SpellCheck && (!_undone || HasAnyMarkOrTone()))
                            replacement = TryElongatedWord(raw) ?? raw;
                        else if (EnglishWords.Contains(raw))
                            replacement = raw;
                    }
                }
                else if (replacement is null && _settings.AutoRestore && _transformed
                    && EnglishWords.Contains(raw) && !VietnameseDict.Contains(shown))
                {
                    replacement = raw;
                }
            }
        }

        var finalShown = replacement ?? shown;
        ResetCore(clearSpaceSlip: false);
        if (!englishOnly && breakText == " ")
            _lastSpaceWord = (raw, finalShown);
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
        if (!_locked && _letters.Count == 0 && _settings.SpellCheck && !_settings.AllowFJWZ && !_settings.Teencode
            && _settings.InputMethod == ViInputMethod.Telex && k is 'f' or 'j' or 'z')
            _locked = true;

        if (_locked) { _letters.Add(Plain(c)); return; }

        var handled = _settings.InputMethod switch
        {
            ViInputMethod.VNI => ApplyVni(c),
            ViInputMethod.VIQR => ApplyViqr(c, k),
            ViInputMethod.Custom => ApplyCustom(c, k),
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

    private char GetCustomKey(string action)
    {
        if (_settings.CustomKeymap is null || !_settings.CustomKeymap.TryGetValue(action, out var val)
            || string.IsNullOrEmpty(val))
            return '\0';
        return char.ToLowerInvariant(val[0]);
    }

    private bool IsCustomKeyChar(char c)
    {
        var k = char.ToLowerInvariant(c);
        if (_settings.CustomKeymap is null) return false;
        foreach (var val in _settings.CustomKeymap.Values)
            if (!string.IsNullOrEmpty(val) && char.ToLowerInvariant(val[0]) == k)
                return true;
        return false;
    }

    private bool ApplyCustom(char c, char k)
    {
        if (k == GetCustomKey("acute")) return SetTone(1, c);
        if (k == GetCustomKey("grave")) return SetTone(2, c);
        if (k == GetCustomKey("hook")) return SetTone(3, c);
        if (k == GetCustomKey("tilde")) return SetTone(4, c);
        if (k == GetCustomKey("dot")) return SetTone(5, c);
        if (k == GetCustomKey("remove")) return SetTone(0, c);

        var hatKey = GetCustomKey("hat");
        if (hatKey == '\0')
        {
            if (k is 'a' or 'e' or 'o') return SetMark(c, Mark.Hat, k.ToString());
        }
        else if (k == hatKey)
        {
            return SetMark(c, Mark.Hat, "aeo");
        }

        var hornKey = GetCustomKey("horn");
        var breveKey = GetCustomKey("breve");
        if (hornKey != '\0' && hornKey == breveKey && k == hornKey)
            return ApplyW(c);
        if (k == hornKey) return SetHorn(c);
        if (k == breveKey) return SetMark(c, Mark.Breve, "a");

        if (k == GetCustomKey("bar")) return SetBar(c);
        return false;
    }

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
            _lastToneRawLen = _lastMarkRawLen = -1;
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

    private string Encode(string text) => _settings.Charset switch
    {
        ViCharset.UnicodeCompound => TextConverter.UnicodeToCompound(text),
        ViCharset.TCVN3 => TextConverter.UnicodeToTcvn(text),
        ViCharset.VNIWindows => TextConverter.UnicodeToVni(text),
        ViCharset.CP1258 => TextConverter.UnicodeToCp1258(text),
        ViCharset.VIQR => TextConverter.UnicodeToViqr(text),
        _ => text,
    };

    // ---- English lookalikes & elongated words ----

    private static string ExpandMacroTokens(string expansion)
    {
        if (!expansion.Contains('$')) return expansion;
        var now = DateTime.Now;
        return expansion
            .Replace("$DATE", now.ToString("dd/MM/yyyy"))
            .Replace("$TIME", now.ToString("HH:mm:ss"));
    }

    private static readonly HashSet<string> TeencodeInitials = new(StringComparer.Ordinal)
    {
        "", "b", "c", "ch", "d", "đ", "g", "gh", "gi", "h", "k", "kh", "l", "m", "n", "ng", "ngh", "nh",
        "p", "ph", "qu", "r", "s", "t", "th", "tr", "v", "x",
        "f", "j", "w", "z", "dz", "ck", "nk", "dh", "bh",
    };

    private static readonly HashSet<string> TeencodeFinals = new(StringComparer.Ordinal)
    {
        "", "c", "ch", "k", "m", "n", "ng", "nh", "p", "t",
        "g", "ck", "nk", "q", "w", "x", "z", "j",
    };

    private static readonly HashSet<string> TeencodeOverEnglish = new(StringComparer.OrdinalIgnoreCase) { "was" };

    private bool IsValidTeencodeSyllable(string raw)
    {
        if (EnglishWords.Contains(raw) && !TeencodeOverEnglish.Contains(raw)) return false;
        var letters = Normalized();
        var text = new string(letters.Select(BaseChar).ToArray());
        var (start, end) = VowelCluster(letters);
        if (start >= letters.Length) return false;

        var initial = text[..start];
        var nucleus = text[start..end];
        var final = text[end..];
        var initialOk = TeencodeInitials.Contains(initial) || (initial == "g" && nucleus.StartsWith('i'));
        return initialOk && Nuclei.Contains(nucleus) && TeencodeFinals.Contains(final);
    }

    private static readonly Dictionary<string, string> LatexSymbols = new(StringComparer.Ordinal)
    {
        ["alpha"] = "α", ["beta"] = "β", ["gamma"] = "γ", ["delta"] = "δ", ["epsilon"] = "ε",
        ["theta"] = "θ", ["lambda"] = "λ", ["mu"] = "μ", ["pi"] = "π", ["sigma"] = "σ",
        ["phi"] = "φ", ["omega"] = "ω", ["Gamma"] = "Γ", ["Delta"] = "Δ", ["Theta"] = "Θ",
        ["Sigma"] = "Σ", ["Omega"] = "Ω",
        ["sum"] = "∑", ["prod"] = "∏", ["int"] = "∫", ["infty"] = "∞", ["sqrt"] = "√",
        ["pm"] = "±", ["times"] = "×", ["div"] = "÷", ["cdot"] = "·",
        ["leq"] = "≤", ["geq"] = "≥", ["neq"] = "≠", ["approx"] = "≈", ["equiv"] = "≡",
        ["to"] = "→", ["rightarrow"] = "→", ["leftarrow"] = "←", ["Rightarrow"] = "⇒", ["Leftrightarrow"] = "⇔",
        ["forall"] = "∀", ["exists"] = "∃", ["in"] = "∈", ["notin"] = "∉",
        ["subset"] = "⊂", ["cup"] = "∪", ["cap"] = "∩", ["emptyset"] = "∅", ["degree"] = "°",
    };

    private static readonly HashSet<string> EnglishMarkLookalikes = new(StringComparer.OrdinalIgnoreCase)
    {
        "diets", "eur", "hues", "liens", "miens", "techs", "tues", "yens",
    };

    private static readonly HashSet<string> EnglishElongateStems = new(StringComparer.OrdinalIgnoreCase)
    {
        "there", "where", "here", "tree", "trees", "free", "agree", "see", "three", "bee", "knee",
    };

    private static readonly Lazy<HashSet<string>> LazyEnglishWords = new(LoadEnglishWords);
    private static readonly Lazy<HashSet<string>> LazyVietnameseDict = new(LoadVietnameseDict);

    private static HashSet<string> EnglishWords => LazyEnglishWords.Value;
    private static HashSet<string> VietnameseDict => LazyVietnameseDict.Value;

    private static HashSet<string> LoadVietnameseDict()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var asm = typeof(VietnameseEngine).Assembly;
        using var stream = asm.GetManifestResourceStream("TriKey.Core.Data.vietnamese_cm.dict");
        if (stream is null) return set;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (reader.ReadLine() is { } line)
        {
            var trimmed = line.Trim();
            if (trimmed.Length > 0) set.Add(trimmed);
        }
        return set;
    }

    private ViSettings CreateProbeSettings() => new()
    {
        InputMethod = _settings.InputMethod,
        Charset = ViCharset.Unicode,
        FreeMarking = _settings.FreeMarking,
        ModernTone = _settings.ModernTone,
        SpellCheck = true,
        AutoRestore = false,
        AllowFJWZ = _settings.AllowFJWZ,
        QuickTelex = _settings.QuickTelex,
        MacroEnabled = false,
    };

    private string? ProbeDictionaryWord(string candidateKeys, ViSettings probeSettings)
    {
        var engine = new VietnameseEngine(probeSettings);
        foreach (var ch in candidateKeys) engine.ProcessKey(new KeyEvent(0, ch));
        if (!engine.IsValidSyllable()) return null;
        var word = engine.Display();
        return VietnameseDict.Contains(word) ? word : null;
    }

    /// <summary>
    /// Expands short onsets (z→đ, f→ph, j→gi, q→qu) and short finals (g→ng, h→nh, k→ch)
    /// when the expanded form produces a known Vietnamese dictionary word.
    /// </summary>
    private string? TryShortTyping(string raw)
    {
        if (raw.Length < 2 || _settings.InputMethod is not (ViInputMethod.Telex or ViInputMethod.VNI)) return null;
        foreach (var ch in raw)
            if (!((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') || (_settings.InputMethod == ViInputMethod.VNI && ch is >= '0' and <= '9')))
                return null;

        var probeSettings = CreateProbeSettings();
        var onsetVariants = new List<string>(2) { raw };
        var first = char.ToLowerInvariant(raw[0]);
        var dExpanded = _settings.InputMethod == ViInputMethod.VNI ? "d9" : "dd";
        var onsetExpansion = first switch
        {
            'z' => char.IsUpper(raw[0]) ? dExpanded.ToUpperInvariant() : dExpanded,
            'f' => char.IsUpper(raw[0]) ? "Ph" : "ph",
            'j' => char.IsUpper(raw[0]) ? "Gi" : "gi",
            'q' when raw.Length > 1 && char.ToLowerInvariant(raw[1]) != 'u' => char.IsUpper(raw[0]) ? "Qu" : "qu",
            _ => null,
        };
        if (onsetExpansion is not null) onsetVariants.Add(onsetExpansion + raw[1..]);

        foreach (var variant in onsetVariants)
        {
            if (variant != raw && ProbeDictionaryWord(variant, probeSettings) is { } onsetWord)
                return onsetWord;

            // Check short final at the very end, or immediately before a trailing tone key.
            var finalPos = variant.Length - 1;
            if (finalPos >= 2 && IsToneKey(variant[^1])) finalPos--;
            if (finalPos < 1) continue;

            var last = char.ToLowerInvariant(variant[finalPos]);
            var finalExpansion = last switch
            {
                'g' => "ng",
                'h' => "nh",
                'k' => "ch",
                _ => null,
            };
            if (finalExpansion is null) continue;
            if (char.IsUpper(variant[finalPos])) finalExpansion = finalExpansion.ToUpperInvariant();

            var expanded = variant[..finalPos] + finalExpansion + variant[(finalPos + 1)..];
            if (ProbeDictionaryWord(expanded, probeSettings) is { } finalWord)
                return finalWord;
        }
        return null;
    }

    /// <summary>
    /// Fixes single adjacent-key transpositions (e.g. "phmis" → "phím") when a unique
    /// transposition yields a valid Vietnamese dictionary word.
    /// </summary>
    private string? TryTypoCorrection(string raw)
    {
        if (raw.Length < 3 || raw.Length > 10) return null;
        foreach (var ch in raw)
            if (!((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z'))) return null;

        var probeSettings = CreateProbeSettings();
        string? match = null;
        var chars = raw.ToCharArray();
        for (var i = 0; i + 1 < chars.Length; i++)
        {
            if (chars[i] == chars[i + 1]) continue;
            (chars[i], chars[i + 1]) = (chars[i + 1], chars[i]);
            var swapped = new string(chars);
            (chars[i], chars[i + 1]) = (chars[i + 1], chars[i]);

            if (EnglishWords.Contains(swapped)) continue;
            if (ProbeDictionaryWord(swapped, probeSettings) is not { } candidate) continue;
            if (match is not null && !string.Equals(match, candidate, StringComparison.OrdinalIgnoreCase))
                return null; // Ambiguous transposition: leave as typed.
            match = candidate;
        }
        return match;
    }

    private (int BackspaceCount, string Replacement, string NewCurrRaw, string NewCurrShown)? TrySpaceSlipCorrection(
        string prevRaw, string prevShown, string currRaw, string currShown)
    {
        if (prevRaw.Length < 2 || currRaw.Length < 2) return null;
        if (EnglishWords.Contains(prevRaw) || EnglishWords.Contains(currRaw)) return null;
        if (VietnameseDict.Contains(currShown)) return null;

        var probeSettings = CreateProbeSettings();
        // Case 1: Space typed 1 key early (e.g. "truowc sddi" -> "trước đi").
        if (!VietnameseDict.Contains(prevShown) || "sfrxjwcmnpt".Contains(char.ToLowerInvariant(currRaw[0])))
        {
            var candPrevRaw = prevRaw + currRaw[0];
            var candCurrRaw = currRaw[1..];
            if (!EnglishWords.Contains(candPrevRaw) && !EnglishWords.Contains(candCurrRaw)
                && ProbeDictionaryWord(candPrevRaw, probeSettings) is { } fixedPrev
                && ProbeDictionaryWord(candCurrRaw, probeSettings) is { } fixedCurr)
            {
                var bs = Encode(prevShown).Length + 1 + Encode(currShown).Length;
                return (bs, Encode(fixedPrev) + " " + Encode(fixedCurr), candCurrRaw, fixedCurr);
            }
        }

        // Case 2: Space typed 1 key late (e.g. "lamfv ieecj" -> "làm việc").
        if (!VietnameseDict.Contains(prevShown))
        {
            var candPrevRaw = prevRaw[..^1];
            var candCurrRaw = prevRaw[^1] + currRaw;
            if (!EnglishWords.Contains(candPrevRaw) && !EnglishWords.Contains(candCurrRaw)
                && ProbeDictionaryWord(candPrevRaw, probeSettings) is { } fixedPrev
                && ProbeDictionaryWord(candCurrRaw, probeSettings) is { } fixedCurr)
            {
                var bs = Encode(prevShown).Length + 1 + Encode(currShown).Length;
                return (bs, Encode(fixedPrev) + " " + Encode(fixedCurr), candCurrRaw, fixedCurr);
            }
        }
        return null;
    }

    private static HashSet<string> LoadEnglishWords()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var asm = typeof(VietnameseEngine).Assembly;
        using var stream = asm.GetManifestResourceStream("TriKey.Core.Data.english_words.txt");
        if (stream is null) return set;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (reader.ReadLine() is { } line)
        {
            var trimmed = line.Trim();
            if (trimmed.Length > 0) set.Add(trimmed);
        }
        return set;
    }

    /// <summary>
    /// Handles words stretched by holding the last letter (e.g. "afaaa" -> "àaaa", "ooiiii" -> "ôiiii")
    /// unless the stem is a known English word.
    /// </summary>
    private string? TryElongatedWord(string raw)
    {
        if (raw.Length < 3) return null;
        foreach (var ch in raw)
            if (!((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z'))) return null;

        return TryHeldRun(raw, toneChar: null)
            ?? (raw.Length >= 4 && IsToneKey(raw[^1]) && char.ToLowerInvariant(raw[^2]) != char.ToLowerInvariant(raw[^1])
                ? TryHeldRun(raw[..^1], raw[^1])
                : null);
    }

    private bool IsToneKey(char ch)
    {
        var k = char.ToLowerInvariant(ch);
        return _settings.InputMethod switch
        {
            ViInputMethod.VNI => ch is >= '1' and <= '5',
            ViInputMethod.VIQR => ch is '\'' or '`' or '?' or '~' or '.',
            ViInputMethod.Custom => k != '\0' && (k == GetCustomKey("acute") || k == GetCustomKey("grave")
                || k == GetCustomKey("hook") || k == GetCustomKey("tilde") || k == GetCustomKey("dot")),
            _ => k is 's' or 'f' or 'r' or 'x' or 'j',
        };
    }

    private string? TryHeldRun(string keys, char? toneChar)
    {
        var held = char.ToLowerInvariant(keys[^1]);
        var run = 0;
        for (var i = keys.Length - 1; i >= 0 && char.ToLowerInvariant(keys[i]) == held; i--) run++;
        if (run < 2) return null;

        for (var end = keys.Length - run + 1; end <= keys.Length; end++)
        {
            var probe = toneChar is { } t ? keys[..end] + t : keys[..end];
            if (EnglishWords.Contains(probe) || EnglishElongateStems.Contains(probe)) return null;
        }

        var probeSettings = new ViSettings
        {
            InputMethod = _settings.InputMethod,
            Charset = ViCharset.Unicode,
            FreeMarking = _settings.FreeMarking,
            ModernTone = _settings.ModernTone,
            SpellCheck = true,
            AutoRestore = false,
            AllowFJWZ = _settings.AllowFJWZ,
            QuickTelex = _settings.QuickTelex,
            MacroEnabled = false,
        };

        var minSplit = Math.Max(1, keys.Length - run);
        for (var n = minSplit; n < keys.Length - 1; n++)
        {
            var wordKeys = toneChar is { } t ? keys[..n] + t : keys[..n];
            var copies = keys[n..];
            var engine = new VietnameseEngine(probeSettings);
            foreach (var ch in wordKeys) engine.ProcessKey(new KeyEvent(0, ch));
            if (!engine._transformed || !engine.IsValidSyllable() || engine._letters.Count == 0) continue;
            var lastBase = engine._letters[^1].Base;
            if (lastBase != held) continue;
            return engine.Display() + copies;
        }
        return null;
    }
}
