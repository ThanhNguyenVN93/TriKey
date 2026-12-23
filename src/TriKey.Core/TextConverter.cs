using System.Globalization;
using System.Reflection;
using System.Text;

namespace TriKey.Core;

/// <summary>Text conversions for Vietnamese charsets (Unicode/TCVN3/VNI), diacritics, letter case, and Chinese S2T/T2S.</summary>
public static class TextConverter
{
    public const int MaxConvertChars = 500_000;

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

    private sealed class OpenCcMaps(
        Dictionary<char, char> s2tChars,
        Dictionary<string, string> s2tPhrases,
        HashSet<char> s2tPhraseStarts,
        int maxS2TPhraseLen,
        Dictionary<char, char> t2sChars,
        Dictionary<string, string> t2sPhrases,
        HashSet<char> t2sPhraseStarts,
        int maxT2SPhraseLen)
    {
        public Dictionary<char, char> S2TChars { get; } = s2tChars;
        public Dictionary<string, string> S2TPhrases { get; } = s2tPhrases;
        public HashSet<char> S2TPhraseStarts { get; } = s2tPhraseStarts;
        public int MaxS2TPhraseLen { get; } = maxS2TPhraseLen;
        public Dictionary<char, char> T2SChars { get; } = t2sChars;
        public Dictionary<string, string> T2SPhrases { get; } = t2sPhrases;
        public HashSet<char> T2SPhraseStarts { get; } = t2sPhraseStarts;
        public int MaxT2SPhraseLen { get; } = maxT2SPhraseLen;
    }

    private static readonly Dictionary<char, char> TcvnToUnicodeMap = BuildTcvnDecodeMap();
    private static readonly Dictionary<string, char> VniTwoCharMap = BuildVniTwoCharMap();
    private static readonly HashSet<char> VniTwoCharStarts = BuildVniTwoCharStarts();
    private static readonly Dictionary<char, char> VniOneCharMap = BuildVniOneCharMap();
    private static readonly Lazy<OpenCcMaps> OpenCc = new(BuildOpenCcMaps);

    private static Dictionary<char, char> BuildTcvnDecodeMap()
    {
        var map = new Dictionary<char, char>
        {
            [(char)0xA1] = 'Ă',
            [(char)0xA2] = 'Â',
            [(char)0xA3] = 'Ê',
            [(char)0xA4] = 'Ô',
            [(char)0xA5] = 'Ơ',
            [(char)0xA6] = 'Ư',
            [(char)0xA7] = 'Đ',
        };
        for (var i = 0; i < TcvnCodes.Length; i++)
            map[(char)TcvnCodes[i]] = Toned[i];
        return map;
    }

    private static Dictionary<string, char> BuildVniTwoCharMap()
    {
        var map = new Dictionary<string, char>(StringComparer.Ordinal);
        for (var i = 0; i < VniCodes.Length; i++)
            if (VniCodes[i].Length == 2) map[VniCodes[i]] = Toned[i];
        return map;
    }

    private static HashSet<char> BuildVniTwoCharStarts()
    {
        var set = new HashSet<char>();
        foreach (var code in VniCodes)
        {
            if (code.Length != 2) continue;
            set.Add(code[0]);
            set.Add(char.ToUpperInvariant(code[0]));
        }
        return set;
    }

    private static Dictionary<char, char> BuildVniOneCharMap()
    {
        var map = new Dictionary<char, char>();
        for (var i = 0; i < VniCodes.Length; i++)
            if (VniCodes[i].Length == 1) map[VniCodes[i][0]] = Toned[i];
        return map;
    }

    internal static IEnumerable<string> ReadResourceLines(string fileName)
    {
        var assembly = Assembly.GetExecutingAssembly();
        var name = assembly.GetManifestResourceNames().Single(n => n.EndsWith(fileName, StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Missing embedded resource: {fileName}");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (reader.ReadLine() is { } line) yield return line;
    }

    private static OpenCcMaps BuildOpenCcMaps()
    {
        var s2tChars = new Dictionary<char, char>();
        var s2tPhrases = new Dictionary<string, string>(StringComparer.Ordinal);
        var s2tStarts = new HashSet<char>();
        var t2sChars = new Dictionary<char, char>();
        var t2sPhrases = new Dictionary<string, string>(StringComparer.Ordinal);
        var t2sStarts = new HashSet<char>();
        int maxS2T = 0, maxT2S = 0;

        foreach (var line in ReadResourceLines("opencc_s2t.tsv"))
        {
            if (line.Length == 0 || line[0] == '#') continue;
            var parts = line.Split('\t');
            if (parts.Length < 2) continue;
            var s = parts[0];
            var t = parts[1];
            if (s.Length == 1 && t.Length == 1)
            {
                s2tChars[s[0]] = t[0];
                if (!t2sChars.ContainsKey(t[0])) t2sChars[t[0]] = s[0];
            }
            else if (s.Length > 1 && t.Length > 0)
            {
                s2tPhrases[s] = t;
                s2tStarts.Add(s[0]);
                if (s.Length > maxS2T) maxS2T = s.Length;
                if (t.Length > 1 && !t2sPhrases.ContainsKey(t))
                {
                    t2sPhrases[t] = s;
                    t2sStarts.Add(t[0]);
                    if (t.Length > maxT2S) maxT2S = t.Length;
                }
            }
        }
        return new OpenCcMaps(s2tChars, s2tPhrases, s2tStarts, maxS2T, t2sChars, t2sPhrases, t2sStarts, maxT2S);
    }

    internal static (IReadOnlyDictionary<char, char> Chars, IReadOnlyDictionary<string, string> Phrases) GetS2TMaps()
    {
        var maps = OpenCc.Value;
        return (maps.S2TChars, maps.S2TPhrases);
    }

    private static string SafeNormalize(string text, NormalizationForm form)
    {
        try
        {
            return text.Normalize(form);
        }
        catch (ArgumentException)
        {
            // Strip unpaired UTF-16 surrogates from malformed clipboard input before normalizing.
            var sb = new StringBuilder(text.Length);
            for (var i = 0; i < text.Length; i++)
            {
                var c = text[i];
                if (char.IsHighSurrogate(c))
                {
                    if (i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                    {
                        sb.Append(c);
                        sb.Append(text[++i]);
                    }
                    else
                    {
                        sb.Append('\uFFFD');
                    }
                }
                else if (char.IsLowSurrogate(c))
                {
                    sb.Append('\uFFFD');
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString().Normalize(form);
        }
    }

    public static string EncodeTcvnChar(char c)
    {
        var upperCode = c switch { 'Ă' => 0xA1, 'Â' => 0xA2, 'Ê' => 0xA3, 'Ô' => 0xA4, 'Ơ' => 0xA5, 'Ư' => 0xA6, 'Đ' => 0xA7, _ => 0 };
        if (upperCode != 0) return ((char)upperCode).ToString();
        var i = Toned.IndexOf(char.ToLowerInvariant(c));
        // Toned capitals share the lowercase code; TCVN3 relies on an uppercase ".VnH" font.
        return i < 0 ? c.ToString() : ((char)TcvnCodes[i]).ToString();
    }

    public static string EncodeVniChar(char c)
    {
        var i = Toned.IndexOf(char.ToLowerInvariant(c));
        if (i < 0) return c.ToString();
        return char.IsUpper(c) ? VniCodes[i].ToUpperInvariant() : VniCodes[i];
    }

    public static string UnicodeToTcvn(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var nfc = SafeNormalize(text, NormalizationForm.FormC);
        var sb = new StringBuilder(nfc.Length);
        foreach (var c in nfc) sb.Append(EncodeTcvnChar(c));
        return sb.ToString();
    }

    public static string TcvnToUnicode(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var sb = new StringBuilder(text.Length);
        foreach (var c in text) sb.Append(TcvnToUnicodeMap.TryGetValue(c, out var u) ? u : c);
        return sb.ToString();
    }

    public static string UnicodeToVni(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var nfc = SafeNormalize(text, NormalizationForm.FormC);
        var sb = new StringBuilder(nfc.Length * 2);
        foreach (var c in nfc) sb.Append(EncodeVniChar(c));
        return sb.ToString();
    }

    public static string VniToUnicode(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (i + 1 < text.Length && VniTwoCharStarts.Contains(ch))
            {
                var two = string.Concat(char.ToLowerInvariant(ch), char.ToLowerInvariant(text[i + 1]));
                if (VniTwoCharMap.TryGetValue(two, out var mapped2))
                {
                    sb.Append(char.IsUpper(ch) ? char.ToUpperInvariant(mapped2) : mapped2);
                    i++;
                    continue;
                }
            }
            var lower = char.ToLowerInvariant(ch);
            if (VniOneCharMap.TryGetValue(lower, out var mapped1))
                sb.Append(char.IsUpper(ch) ? char.ToUpperInvariant(mapped1) : mapped1);
            else
                sb.Append(ch);
        }
        return sb.ToString();
    }

    public static string StripVietnameseAccents(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var decomposed = SafeNormalize(text.Replace('đ', 'd').Replace('Đ', 'D'), NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                sb.Append(ch);
        return SafeNormalize(sb.ToString(), NormalizationForm.FormC);
    }

    public static string UnicodeToCompound(string text) =>
        string.IsNullOrEmpty(text) ? text : text.Normalize(NormalizationForm.FormD);

    public static string UnicodeToCp1258(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        // CP1258 keeps precomposed base vowels (ă, â, ê, ô, ơ, ư, đ) and separates only the 5 tone marks.
        var nfd = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(nfd.Length);
        var pendingTone = '\0';
        foreach (var ch in nfd)
        {
            if (ch is '\u0300' or '\u0301' or '\u0303' or '\u0309' or '\u0323')
            {
                pendingTone = ch;
                continue;
            }
            if (pendingTone != '\0' && ch is not ('\u0302' or '\u0306' or '\u031B'))
            {
                var composed = sb.ToString().Normalize(NormalizationForm.FormC);
                sb.Clear();
                sb.Append(composed);
                sb.Append(pendingTone);
                pendingTone = '\0';
            }
            sb.Append(ch);
        }
        var result = sb.ToString().Normalize(NormalizationForm.FormC);
        return pendingTone != '\0' ? result + pendingTone : result;
    }

    public static string UnicodeToViqr(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var nfd = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(nfd.Length * 2);
        foreach (var ch in nfd)
        {
            sb.Append(ch switch
            {
                'đ' => "dd",
                'Đ' => "DD",
                '\u0306' => "(",
                '\u0302' => "^",
                '\u031B' => "+",
                '\u0301' => "'",
                '\u0300' => "`",
                '\u0309' => "?",
                '\u0303' => "~",
                '\u0323' => ".",
                _ => ch.ToString(),
            });
        }
        return sb.ToString();
    }

    public static string ToUpperCase(string text) =>
        string.IsNullOrEmpty(text) ? text : text.ToUpper(CultureInfo.CurrentCulture);

    public static string ToLowerCase(string text) =>
        string.IsNullOrEmpty(text) ? text : text.ToLower(CultureInfo.CurrentCulture);

    public static string ToTitleCase(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var sb = new StringBuilder(text.Length);
        var startOfWord = true;
        var culture = CultureInfo.CurrentCulture;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(startOfWord ? char.ToUpper(ch, culture) : char.ToLower(ch, culture));
                startOfWord = false;
            }
            else if (!startOfWord
                && (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark
                    || ((ch == '\'' || ch == '’') && i + 1 < text.Length && char.IsLetterOrDigit(text[i + 1]))))
            {
                sb.Append(ch);
            }
            else
            {
                sb.Append(ch);
                startOfWord = true;
            }
        }
        return sb.ToString();
    }

    public static string ToTraditionalChinese(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var maps = OpenCc.Value;
        return ConvertChinese(text, maps.S2TChars, maps.S2TPhrases, maps.S2TPhraseStarts, maps.MaxS2TPhraseLen);
    }

    public static string ToSimplifiedChinese(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var maps = OpenCc.Value;
        return ConvertChinese(text, maps.T2SChars, maps.T2SPhrases, maps.T2SPhraseStarts, maps.MaxT2SPhraseLen);
    }

    private static string ConvertChinese(
        string text,
        Dictionary<char, char> charMap,
        Dictionary<string, string> phraseMap,
        HashSet<char> phraseStarts,
        int maxPhraseLen)
    {
        var sb = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length;)
        {
            var matched = false;
            var ch = text[i];
            if (maxPhraseLen >= 2 && phraseStarts.Contains(ch))
            {
                var limit = Math.Min(maxPhraseLen, text.Length - i);
                for (var len = limit; len >= 2; len--)
                {
                    var sub = text.Substring(i, len);
                    if (phraseMap.TryGetValue(sub, out var replacement))
                    {
                        sb.Append(replacement);
                        i += len;
                        matched = true;
                        break;
                    }
                }
            }
            if (!matched)
            {
                i++;
                sb.Append(charMap.TryGetValue(ch, out var mapped) ? mapped : ch);
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// Auto-detects legacy Vietnamese encodings (VNI Windows or TCVN3) and converts to NFC Unicode.
    /// </summary>
    public static string ConvertLegacyToUnicode(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        for (var i = 0; i + 1 < text.Length; i++)
        {
            if (VniTwoCharStarts.Contains(char.ToLowerInvariant(text[i]))
                && VniTwoCharMap.ContainsKey(text.Substring(i, 2).ToLowerInvariant()))
                return VniToUnicode(text);
        }
        foreach (var ch in text)
        {
            if (TcvnToUnicodeMap.ContainsKey(ch))
                return TcvnToUnicode(text);
        }
        return SafeNormalize(text, NormalizationForm.FormC);
    }

    private static readonly HashSet<string> RtfIgnoredDestinations = new(StringComparer.Ordinal)
    {
        "fonttbl", "colortbl", "stylesheet", "info", "pict", "object", "datafield",
        "fldinst", "header", "footer", "headerl", "headerr", "headerf",
        "footerl", "footerr", "footerf", "xe", "tc", "rxe", "bkmkstart", "bkmkend",
        "listtable", "listoverridetable", "revtbl", "rsidtbl", "generator", "xmlnstbl",
    };

    /// <summary>
    /// Converts legacy Vietnamese text runs (TCVN3 / VNI Windows) inside an RTF document to Unicode
    /// while preserving all RTF formatting, groups, and control words.
    /// </summary>
    public static string ConvertLegacyRtfToUnicode(string rtf)
    {
        if (string.IsNullOrEmpty(rtf) || !rtf.TrimStart().StartsWith(@"{\rtf", StringComparison.Ordinal))
            return rtf;

        var output = new StringBuilder(rtf.Length);
        var runRaw = new StringBuilder();
        var runText = new StringBuilder();
        var groupStack = new Stack<(int Uc, bool Ignored)>();
        int currentUc = 1;
        bool currentIgnored = false;
        bool anyConverted = false;

        void FlushRun()
        {
            if (runRaw.Length == 0) return;
            var plain = runText.ToString();
            var converted = ConvertLegacyToUnicode(plain);
            if (!string.Equals(converted, plain, StringComparison.Ordinal))
            {
                anyConverted = true;
                var skip = new string('?', Math.Max(currentUc, 0));
                foreach (var ch in converted)
                {
                    if (ch == '\\' || ch == '{' || ch == '}')
                    {
                        output.Append('\\').Append(ch);
                    }
                    else if (ch <= 0x7F)
                    {
                        output.Append(ch);
                    }
                    else
                    {
                        output.Append("\\u").Append((short)ch).Append(skip);
                    }
                }
            }
            else
            {
                output.Append(runRaw);
            }
            runRaw.Clear();
            runText.Clear();
        }

        int i = 0;
        while (i < rtf.Length)
        {
            char c = rtf[i];
            if (c == '{')
            {
                FlushRun();
                groupStack.Push((currentUc, currentIgnored));
                output.Append(c);
                i++;
                // Check for ignorable destination {\* ...}
                if (i + 1 < rtf.Length && rtf[i] == '\\' && rtf[i + 1] == '*')
                {
                    currentIgnored = true;
                }
                continue;
            }
            if (c == '}')
            {
                FlushRun();
                if (groupStack.Count > 0)
                    (currentUc, currentIgnored) = groupStack.Pop();
                output.Append(c);
                i++;
                continue;
            }
            if (c == '\r' || c == '\n')
            {
                if (runRaw.Length > 0) runRaw.Append(c);
                else output.Append(c);
                i++;
                continue;
            }
            if (c == '\\')
            {
                if (i + 1 >= rtf.Length)
                {
                    FlushRun();
                    output.Append(c);
                    i++;
                    continue;
                }
                char next = rtf[i + 1];
                // Hex escape \'xx (part of text run when not in ignored destination)
                if (next == '\'' && i + 3 < rtf.Length && !currentIgnored
                    && Uri.IsHexDigit(rtf[i + 2]) && Uri.IsHexDigit(rtf[i + 3]))
                {
                    var b = (char)Convert.ToByte(rtf.Substring(i + 2, 2), 16);
                    runRaw.Append(rtf, i, 4);
                    runText.Append(b);
                    i += 4;
                    continue;
                }
                // Escaped literal characters \\ \{ \}
                if (next is '\\' or '{' or '}' or '~' or '-' or '_')
                {
                    if (!currentIgnored && next is '\\' or '{' or '}')
                    {
                        runRaw.Append(rtf, i, 2);
                        runText.Append(next);
                    }
                    else
                    {
                        FlushRun();
                        output.Append(rtf, i, 2);
                    }
                    i += 2;
                    continue;
                }
                // Control symbol like \*
                if (!char.IsLetter(next))
                {
                    FlushRun();
                    output.Append(rtf, i, 2);
                    i += 2;
                    continue;
                }

                // Control word: \word[param][space]
                int start = i;
                i++; // skip '\'
                int wordStart = i;
                while (i < rtf.Length && char.IsLetter(rtf[i])) i++;
                string word = rtf.Substring(wordStart, i - wordStart);

                int paramStart = i;
                if (i < rtf.Length && (rtf[i] == '-' || char.IsDigit(rtf[i])))
                {
                    if (rtf[i] == '-') i++;
                    while (i < rtf.Length && char.IsDigit(rtf[i])) i++;
                }
                string paramStr = rtf.Substring(paramStart, i - paramStart);
                if (i < rtf.Length && rtf[i] == ' ') i++;

                if (word == "uc" && int.TryParse(paramStr, out int ucVal) && ucVal >= 0)
                    currentUc = ucVal;
                else if (RtfIgnoredDestinations.Contains(word))
                    currentIgnored = true;

                FlushRun();
                output.Append(rtf, start, i - start);

                // If \uN, skip N fallback characters following it
                if (word == "u" && currentUc > 0)
                {
                    int skipped = 0;
                    while (skipped < currentUc && i < rtf.Length && rtf[i] != '{' && rtf[i] != '}')
                    {
                        if (rtf[i] == '\\' && i + 3 < rtf.Length && rtf[i + 1] == '\'')
                        {
                            output.Append(rtf, i, 4);
                            i += 4;
                        }
                        else
                        {
                            output.Append(rtf[i]);
                            i++;
                        }
                        skipped++;
                    }
                }
                continue;
            }

            // Normal character
            if (!currentIgnored)
            {
                runRaw.Append(c);
                runText.Append(c);
            }
            else
            {
                output.Append(c);
            }
            i++;
        }

        FlushRun();
        if (!anyConverted) return rtf;

        // Replace common legacy Vietnamese font names in \fonttbl so Word renders Unicode cleanly.
        var result = output.ToString();
        result = System.Text.RegularExpressions.Regex.Replace(
            result,
            @"(\{\\f\d+[^}]*?)(?:\.Vn[A-Za-z0-9\- ]*|VNI-[A-Za-z0-9\- ]*)(;)",
            "$1Times New Roman$2",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        return result;
    }

    /// <summary>
    /// Replays raw English-mode keystrokes (e.g. "Tooi ddang gox tieengs Vieejt.") through
    /// <see cref="VietnameseEngine"/> to restore Vietnamese diacritics across a full sentence or selection.
    /// </summary>
    public static string RestoreVietnameseFromRaw(string raw, ViSettings? settings = null)
    {
        if (string.IsNullOrEmpty(raw)) return raw;
        var baseSettings = settings ?? new ViSettings();
        var probe = new ViSettings
        {
            InputMethod = baseSettings.InputMethod == ViInputMethod.VIQR ? ViInputMethod.Telex : baseSettings.InputMethod,
            Charset = ViCharset.Unicode,
            FreeMarking = baseSettings.FreeMarking,
            ModernTone = baseSettings.ModernTone,
            SpellCheck = baseSettings.SpellCheck,
            AutoRestore = baseSettings.AutoRestore,
            AllowFJWZ = baseSettings.AllowFJWZ,
            QuickTelex = baseSettings.QuickTelex,
            Teencode = baseSettings.Teencode,
            CustomKeymap = baseSettings.CustomKeymap,
        };

        var engine = new VietnameseEngine(probe);
        var outBuf = new StringBuilder(raw.Length);
        var wordBuf = new StringBuilder();

        void FlushWord(char? delimiter)
        {
            if (wordBuf.Length == 0)
            {
                if (delimiter.HasValue) outBuf.Append(delimiter.Value);
                return;
            }
            engine.Reset();
            var shown = new StringBuilder();
            for (int k = 0; k < wordBuf.Length; k++)
            {
                char ch = wordBuf[k];
                var res = engine.ProcessKey(new KeyEvent(0, ch));
                ApplyDiffToBuffer(shown, res, ch);
            }
            if (delimiter.HasValue)
            {
                var res = engine.ProcessKey(new KeyEvent(0, delimiter.Value));
                ApplyDiffToBuffer(shown, res, delimiter.Value);
            }
            outBuf.Append(shown);
            wordBuf.Clear();
        }

        bool IsTokenChar(char ch) =>
            (ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z')
            || (probe.InputMethod == ViInputMethod.VNI && ch is >= '0' and <= '9' && wordBuf.Length > 0);

        foreach (char ch in raw)
        {
            if (IsTokenChar(ch))
                wordBuf.Append(ch);
            else
                FlushWord(ch);
        }
        FlushWord(null);
        return outBuf.ToString();
    }

    private static void ApplyDiffToBuffer(StringBuilder buf, EngineResult res, char fallback)
    {
        if (!res.Handled)
        {
            buf.Append(fallback);
            return;
        }
        if (res.BackspaceCount > 0)
        {
            int remove = Math.Min(res.BackspaceCount, buf.Length);
            buf.Remove(buf.Length - remove, remove);
        }
        if (!string.IsNullOrEmpty(res.CommitText))
            buf.Append(res.CommitText);
    }
}
