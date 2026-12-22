using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace TriKey.Core;

public sealed class UserEntry
{
    public string Word { get; set; } = "";
    public string Pinyin { get; set; } = "";
    public int Count { get; set; }
    public bool Pinned { get; set; }
    public long PinOrder { get; set; }
    public bool Deleted { get; set; }
}

/// <summary>Pinyin engine over the rime-ice lexicon format. Candidate and user-DB words are stored Simplified.</summary>
public sealed class ChineseEngine : IEngine
{
    private readonly record struct Entry(string Word, string Joined, string Initials, double Weight);

    /// <summary>
    /// Entries sorted by Joined (ties broken by Weight descending), plus a permutation of their indices
    /// sorted by Initials. A rime-ice lexicon runs to ~1M entries; storing them as one struct array plus one
    /// int[] permutation (instead of per-key Dictionary&lt;string, List&lt;Entry&gt;&gt; indices, which multiply
    /// per-object/per-list overhead across hundreds of thousands of keys) keeps that at tens of MB instead of
    /// several hundred.
    /// </summary>
    private sealed record Lexicon(Entry[] Entries, int[] ByInitialsOrder)
    {
        public int Count => Entries.Length;
    }

    private const int VkBack = 0x08, VkReturn = 0x0D, VkEscape = 0x1B, VkSpace = 0x20, VkPageUp = 0x21, VkPageDown = 0x22;
    private const int MaxInput = 64, MaxPredictive = 100;

#if NET9_0_OR_GREATER
    private readonly Lock _sync = new();
#else
    private readonly object _sync = new();
#endif
    private readonly ZhSettings _settings;
    private readonly string? _userDbPath;
    private readonly IReadOnlyDictionary<char, char> _s2t;
    private readonly IReadOnlyDictionary<string, string> _s2tPhrases;
    private readonly Dictionary<string, UserEntry> _user = new(StringComparer.Ordinal);
    private Lexicon _lexicon;
    private long _reloadSeq;

    private string _input = "";
    private string _composed = "";   // words already chosen for the current composition
    private List<CandidateItem> _candidates = [];
    private int _page;
    private bool _lastWasDigit;
    private bool _openDouble = true, _openSingle = true;

    /// <param name="userDbPath">Null keeps the user dictionary in memory only.</param>
    public ChineseEngine(ZhSettings settings, string? userDbPath = null)
    {
        _settings = settings;
        _userDbPath = userDbPath;
        (_s2t, _s2tPhrases) = TextConverter.GetS2TMaps();
        _lexicon = BuildLexicon(settings.ExternalDictionaryDir);
        LoadUserDb();
    }

    public int DictionaryCount
    {
        get { lock (_sync) return _lexicon.Count; }
    }

    /// <summary>Reloads the embedded and external lexicons; the user dictionary is kept.</summary>
    public void ReloadDictionaries()
    {
        var seq = Interlocked.Increment(ref _reloadSeq);
        string? extDir;
        lock (_sync) extDir = _settings.ExternalDictionaryDir;
        var lexicon = BuildLexicon(extDir);
        ApplyLexicon(lexicon, seq);
    }

    /// <summary>Builds the embedded and external lexicons off the caller thread, then swaps atomically.</summary>
    public async Task ReloadDictionariesAsync(CancellationToken token = default)
    {
        var seq = Interlocked.Increment(ref _reloadSeq);
        string? extDir;
        lock (_sync) extDir = _settings.ExternalDictionaryDir;
        var lexicon = await Task.Run(() => BuildLexicon(extDir, token), token).ConfigureAwait(true);
        ApplyLexicon(lexicon, seq);
    }

    private void ApplyLexicon(Lexicon lexicon, long seq)
    {
        lock (_sync)
        {
            if (seq != Volatile.Read(ref _reloadSeq)) return;
            Reset();
            _lexicon = lexicon;
        }
    }

    private static Lexicon BuildLexicon(string? extDir, CancellationToken token = default)
    {
        var all = new List<Entry>();
        var seen = new HashSet<(string, string)>();
        foreach (var line in TextConverter.ReadResourceLines("rime_ice_builtin.tsv")) AddLine(line, all, seen);

        if (string.IsNullOrWhiteSpace(extDir))
        {
            var localRime = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TriKey", "rime-ice");
            var appRime = Path.Combine(AppContext.BaseDirectory, "data", "rime-ice");
            extDir = Directory.Exists(localRime) ? localRime : appRime;
        }
        LoadExternal(extDir, all, seen, token);
        token.ThrowIfCancellationRequested();

        var entries = all.ToArray();
        // Sorted by Joined so an exact or prefix pinyin lookup is a binary-search range; ties break by
        // Weight descending so the first entry of a group is the one Segment() should prefer.
        Array.Sort(entries, (a, b) =>
        {
            var cmp = string.CompareOrdinal(a.Joined, b.Joined);
            return cmp != 0 ? cmp : b.Weight.CompareTo(a.Weight);
        });
        token.ThrowIfCancellationRequested();

        // A permutation of entries (not a copy) so an initials lookup is also a binary-search range.
        var byInitialsOrder = new int[entries.Length];
        for (var i = 0; i < byInitialsOrder.Length; i++) byInitialsOrder[i] = i;
        Array.Sort(byInitialsOrder, (i, j) => string.CompareOrdinal(entries[i].Initials, entries[j].Initials));

        return new Lexicon(entries, byInitialsOrder);
    }

    /// <summary>[start, start+count) within <paramref name="entries"/> (sorted by Joined) whose Joined equals <paramref name="key"/>.</summary>
    private static (int Start, int Count) JoinedRange(Entry[] entries, string key)
    {
        int lo = 0, hi = entries.Length;
        while (lo < hi)
        {
            var mid = lo + ((hi - lo) / 2);
            if (string.CompareOrdinal(entries[mid].Joined, key) < 0) lo = mid + 1; else hi = mid;
        }
        var start = lo;
        hi = entries.Length;
        while (lo < hi)
        {
            var mid = lo + ((hi - lo) / 2);
            if (string.CompareOrdinal(entries[mid].Joined, key) <= 0) lo = mid + 1; else hi = mid;
        }
        return (start, lo - start);
    }

    /// <summary>[start, start+count) within <paramref name="order"/> (a permutation of entries sorted by Initials) whose Initials equals <paramref name="key"/>.</summary>
    private static (int Start, int Count) InitialsRange(Entry[] entries, int[] order, string key)
    {
        int lo = 0, hi = order.Length;
        while (lo < hi)
        {
            var mid = lo + ((hi - lo) / 2);
            if (string.CompareOrdinal(entries[order[mid]].Initials, key) < 0) lo = mid + 1; else hi = mid;
        }
        var start = lo;
        hi = order.Length;
        while (lo < hi)
        {
            var mid = lo + ((hi - lo) / 2);
            if (string.CompareOrdinal(entries[order[mid]].Initials, key) <= 0) lo = mid + 1; else hi = mid;
        }
        return (start, lo - start);
    }

    private int PageSize => _settings.PageSize >= 45 ? 45 : Math.Max(5, Math.Min(9, _settings.PageSize));

    private bool Expanded { get; set; }

    private int EffectivePageSize => Expanded ? 45 : PageSize;

    /// <summary>Switches between the single row and the 9x5 grid.</summary>
    public EngineResult SetExpanded(bool expanded)
    {
        lock (_sync)
        {
            Expanded = expanded;
            _page = 0;
            return State();
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _input = _composed = "";
            _candidates = [];
            _page = 0;
        }
    }

    public EngineResult ProcessKey(KeyEvent key)
    {
        lock (_sync)
        {
            if (key.IsCtrl || key.IsAlt) return EngineResult.PassThrough;
            var c = key.Char;
            var composing = _input.Length > 0;

            if (c is >= 'a' and <= 'z' || (composing && (c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') || c == '\'')))
            {
                _lastWasDigit = false;
                if (_input.Length < MaxInput) _input += char.ToLowerInvariant(c);
                Refresh();
                return State();
            }

            if (composing)
            {
                switch (key.VkCode)
                {
                    case VkBack:
                        _input = _input[..^1];
                        if (_input.Length == 0)
                            return _composed.Length > 0 ? Commit(_composed) : new EngineResult { Handled = true, PageSize = EffectivePageSize };
                        Refresh();
                        return State();
                    case VkEscape:
                        Reset();
                        return new EngineResult { Handled = true, PageSize = EffectivePageSize };
                    case VkReturn:
                        return Commit(_composed + _input);
                    case VkSpace:
                        return _candidates.Count > 0 ? SelectCandidate(_page * EffectivePageSize) : Commit(_composed + _input);
                    case VkPageUp:
                        return ChangePage(-1);
                    case VkPageDown:
                        return ChangePage(1);
                }
                if (c == '-') return ChangePage(-1);
                if (c == '=') return ChangePage(1);
                if (c is >= '1' and <= '9')
                {
                    var index = _page * EffectivePageSize + (c - '1');
                    return index < _candidates.Count && c - '1' < EffectivePageSize ? SelectCandidate(index) : State();
                }
                if (c != '\0' && !char.IsControl(c))
                {
                    // Punctuation: commit the first candidate, then the punctuation.
                    var text = _composed + (_candidates.Count > 0 ? Convert(_candidates[0].Text) : _input);
                    if (_candidates.Count > 0)
                    {
                        Learn(_candidates[0]);
                        text += _input[Math.Min(_candidates[0].Consumed, _input.Length)..];
                    }
                    return Commit(text + (Punctuate(c) ?? c.ToString()));
                }
                return new EngineResult { Handled = true, Preedit = _composed + _input };
            }

            if (c is >= '0' and <= '9')
            {
                _lastWasDigit = true;
                return EngineResult.PassThrough;
            }

            var afterDigit = _lastWasDigit;
            if (c != '\0') _lastWasDigit = false;
            if (afterDigit && c is '.' or ',' or ':') return EngineResult.PassThrough;

            var punct = Punctuate(c);
            return punct is null ? EngineResult.PassThrough : new EngineResult { Handled = true, CommitText = punct };
        }
    }

    private string? Punctuate(char c)
    {
        if (!_settings.ZhPunctuation) return null;
        switch (c)
        {
            case ',': return "，";
            case '.': return "。";
            case '?': return "？";
            case '!': return "！";
            case ':': return "：";
            case ';': return "；";
            case '(': return "（";
            case ')': return "）";
            case '[': return "【";
            case ']': return "】";
            case '<': return "《";
            case '>': return "》";
            case '\\': return "、";
            case '^': return "……";
            case '_': return "——";
            case '$': return "￥";
            case '"':
                var d = _openDouble ? "“" : "”";
                _openDouble = !_openDouble;
                return d;
            case '\'':
                var s = _openSingle ? "‘" : "’";
                _openSingle = !_openSingle;
                return s;
            default: return null;
        }
    }

    /// <summary>Selects a candidate by its absolute index in the full list.</summary>
    public EngineResult SelectCandidate(int index)
    {
        lock (_sync)
        {
            if (index < 0 || index >= _candidates.Count) return State();
            var item = _candidates[index];
            Learn(item);
            _composed += Convert(item.Text);
            _input = _input[Math.Min(item.Consumed, _input.Length)..].TrimStart('\'');
            if (_input.Length == 0) return Commit(_composed);
            Refresh();
            return State();
        }
    }

    private EngineResult Commit(string text)
    {
        Reset();
        return new EngineResult { Handled = true, CommitText = text, PageSize = EffectivePageSize };
    }

    private EngineResult ChangePage(int delta)
    {
        var pages = Math.Max(1, (_candidates.Count + EffectivePageSize - 1) / EffectivePageSize);
        _page = Math.Max(0, Math.Min(pages - 1, _page + delta));
        return State();
    }

    private EngineResult State() => new()
    {
        Handled = _input.Length > 0,
        Preedit = _composed + _input,
        Candidates = _candidates.Skip(_page * EffectivePageSize).Take(EffectivePageSize)
            .Select(x => x with { Text = Convert(x.Text) }).ToList(),
        TotalCandidates = _candidates.Count,
        PageIndex = _page,
        PageSize = EffectivePageSize,
    };

    private string Convert(string word)
    {
        if (!_settings.Traditional) return word;
        if (_s2tPhrases.TryGetValue(word, out var exact)) return exact;
        return new string(word.Select(ch => _s2t.GetValueOrDefault(ch, ch)).ToArray());
    }

    // ---- candidate generation ----

    private void Refresh()
    {
        _page = 0;
        var code = _input.Replace("'", "");
        var list = new List<CandidateItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void AddItem(string word, string pinyin, double weight, int consumedLetters)
        {
            var user = _user.GetValueOrDefault(UserKey(pinyin, word));
            if (user?.Deleted == true || !seen.Add(word)) return;
            list.Add(new CandidateItem(word, pinyin, weight + (user?.Count ?? 0) * 1000, user?.Pinned == true,
                ConsumedInput(consumedLetters)));
        }

        if (code.Length > 0)
        {
            var entries = _lexicon.Entries;
            var (pStart, pCount) = JoinedRange(entries, code);
            for (var i = 0; i < pCount; i++) AddItem(entries[pStart + i].Word, code, entries[pStart + i].Weight, code.Length);
            var (iStart, iCount) = InitialsRange(entries, _lexicon.ByInitialsOrder, code);
            for (var i = 0; i < iCount; i++)
            {
                var e = entries[_lexicon.ByInitialsOrder[iStart + i]];
                AddItem(e.Word, code, e.Weight, code.Length);
            }
            // Words the user taught for this input (e.g. composed sentences).
            foreach (var taught in _user.Values.Where(u => u.Pinyin == code)) AddItem(taught.Word, code, 0, code.Length);

            list = [.. list.OrderByDescending(x => x.Weight)];

            if (pCount == 0 && Segment(code) is { } sentence)
            {
                var sentenceUser = _user.GetValueOrDefault(UserKey(code, sentence));
                if (sentenceUser?.Deleted != true && seen.Add(sentence))
                    list.Insert(0, new CandidateItem(sentence, code, (sentenceUser?.Count ?? 0) * 1000,
                        sentenceUser?.Pinned == true, _input.Length));
            }

            var exactCount = list.Count;
            foreach (var longer in FindPredictive(code))
                AddItem(longer.Word, code, longer.Weight, code.Length);

            for (var len = code.Length - 1; len > 0; len--)
            {
                var prefix = code[..len];
                var (mStart, mCount) = JoinedRange(entries, prefix);
                for (var i = 0; i < mCount; i++) AddItem(entries[mStart + i].Word, prefix, entries[mStart + i].Weight, len);
            }

            // Nothing matched whole: still offer the first letter's abbreviation words.
            if (list.Count == exactCount && exactCount == 0)
            {
                var (fStart, fCount) = InitialsRange(entries, _lexicon.ByInitialsOrder, code[..1]);
                for (var i = 0; i < fCount; i++)
                {
                    var e = entries[_lexicon.ByInitialsOrder[fStart + i]];
                    AddItem(e.Word, code[..1], e.Weight, 1);
                }
            }
        }

        _candidates = [.. list.OrderByDescending(x => x.IsPinned)
            .ThenByDescending(x => x.IsPinned && _user.TryGetValue(UserKey(x.Pinyin, x.Text), out var u) ? u.PinOrder : 0)];
    }

    private IEnumerable<Entry> FindPredictive(string code)
    {
        var entries = _lexicon.Entries;
        var (start, count) = JoinedRange(entries, code);
        var lo = start + count; // past the exact matches, at the first entry longer than code
        const int scanCap = 2000;
        var matches = new List<Entry>();
        for (var i = lo; i < entries.Length && matches.Count < scanCap; i++)
        {
            var e = entries[i];
            if (!e.Joined.StartsWith(code, StringComparison.Ordinal)) break;
            matches.Add(e);
        }
        return matches.OrderByDescending(x => x.Weight).Take(MaxPredictive);
    }

    /// <summary>Maps a count of pinyin letters to a count of input characters (apostrophes included).</summary>
    private int ConsumedInput(int letters)
    {
        var i = 0;
        for (var n = 0; i < _input.Length && n < letters; i++)
            if (_input[i] != '\'') n++;
        return i;
    }

    /// <summary>DP segmentation: fewest words first, then highest total log weight.</summary>
    private string? Segment(string code)
    {
        var best = new (double Score, int From, string Word)?[code.Length + 1];
        best[0] = (0, 0, "");
        for (var end = 1; end <= code.Length; end++)
            for (var start = 0; start < end; start++)
            {
                if (best[start] is not { } previous) continue;
                var (mStart, mCount) = JoinedRange(_lexicon.Entries, code[start..end]);
                if (mCount == 0) continue;
                var entry = _lexicon.Entries[mStart]; // highest weight within the group (sort order)
                var score = previous.Score + Math.Log(entry.Weight + 1) - 100;
                if (best[end] is not { } current || score > current.Score) best[end] = (score, start, entry.Word);
            }
        if (best[code.Length] is null) return null;
        var words = new Stack<string>();
        for (var at = code.Length; at > 0; at = best[at]!.Value.From) words.Push(best[at]!.Value.Word);
        return string.Concat(words);
    }

    // ---- user dictionary ----

    private static string UserKey(string pinyin, string word) => pinyin + "|" + word;

    private UserEntry GetOrCreate(string word, string pinyin)
    {
        var key = UserKey(pinyin, word);
        if (!_user.TryGetValue(key, out var entry)) _user[key] = entry = new UserEntry { Word = word, Pinyin = pinyin };
        return entry;
    }

    private void Learn(CandidateItem item)
    {
        if (!_settings.AutoLearn) return;
        GetOrCreate(item.Text, item.Pinyin).Count++;
        SaveUserDb();
    }

    // Callers may pass the displayed (possibly Traditional) text; resolve it to the stored candidate.
    private (string Word, string Pinyin) Resolve(string word, string pinyin)
    {
        var match = _candidates.FirstOrDefault(x => x.Pinyin == pinyin && (x.Text == word || Convert(x.Text) == word));
        return (match?.Text ?? word, pinyin);
    }

    public void PinCandidate(string word, string pinyin) => Edit(word, pinyin, e =>
    {
        e.Pinned = true;
        e.Deleted = false;
        e.PinOrder = _user.Values.Select(x => x.PinOrder).DefaultIfEmpty().Max() + 1;
    });

    public void UnpinCandidate(string word, string pinyin) => Edit(word, pinyin, e => e.Pinned = false);

    public void DeleteCandidate(string word, string pinyin) => Edit(word, pinyin, e =>
    {
        e.Deleted = true;
        e.Pinned = false;
        e.Count = 0;
    });

    private void Edit(string word, string pinyin, Action<UserEntry> change)
    {
        lock (_sync)
        {
            var (w, p) = Resolve(word, pinyin);
            change(GetOrCreate(w, p));
            SaveUserDb();
            if (_input.Length > 0) Refresh();
        }
    }

    public IReadOnlyList<UserEntry> GetUserEntries()
    {
        lock (_sync)
            return _user.Values.Where(e => !e.Deleted).OrderByDescending(e => e.Pinned).ThenByDescending(e => e.Count).ToList();
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private void LoadUserDb()
    {
        if (_userDbPath is null || !File.Exists(_userDbPath)) return;
        try
        {
            var entries = JsonSerializer.Deserialize<List<UserEntry>>(File.ReadAllText(_userDbPath), Json) ?? [];
            foreach (var e in entries)
                if (e is not null && !string.IsNullOrEmpty(e.Word) && !string.IsNullOrEmpty(e.Pinyin))
                    _user[UserKey(e.Pinyin, e.Word)] = e;
        }
        catch (JsonException)
        {
            // Keep the unreadable file for recovery before it gets overwritten.
            try { File.Copy(_userDbPath, _userDbPath + ".bak", overwrite: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private void SaveUserDb()
    {
        if (_userDbPath is null) return;
        try
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(_userDbPath));
            if (dir is not null) Directory.CreateDirectory(dir);
            var temp = _userDbPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(_user.Values.ToList(), Json));
#if NETFRAMEWORK
            if (File.Exists(_userDbPath)) File.Delete(_userDbPath);
            File.Move(temp, _userDbPath);
#else
            File.Move(temp, _userDbPath, overwrite: true);
#endif
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Typing must not fail because the user DB is locked; the next save retries.
        }
    }

    // ---- loading ----

    private static void LoadExternal(string? dir, List<Entry> all, HashSet<(string, string)> seen, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return;
        string[] files;
        try { files = Directory.GetFiles(dir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        foreach (var path in files)
        {
            token.ThrowIfCancellationRequested();
            var isYaml = path.EndsWith(".dict.yaml", StringComparison.OrdinalIgnoreCase);
            if (!isYaml && !path.EndsWith(".tsv", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                var inHeader = isYaml;
                var lineNo = 0;
                foreach (var line in File.ReadLines(path))
                {
                    if ((++lineNo & 0x3FF) == 0) token.ThrowIfCancellationRequested();
                    if (inHeader) { inHeader = line.Trim() != "..."; continue; }
                    AddLine(line, all, seen);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Ignore unreadable external dictionary files so IME startup cannot be blocked.
            }
        }
    }

    private static void AddLine(string line, List<Entry> all, HashSet<(string, string)> seen)
    {
        if (line.Length == 0 || line.StartsWith('#')) return;
        var parts = line.Split('\t');
        if (parts.Length < 2 || string.IsNullOrWhiteSpace(parts[0])) return;
        var syllables = parts[1].ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // Some lexicons omit pinyin ("word<TAB>weight"); a number is not a reading.
        if (syllables.Length == 0 || syllables.Any(s => !char.IsLetter(s[0]))) return;
        var weight = parts.Length > 2 && double.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var w)
            && !double.IsNaN(w) && !double.IsInfinity(w)
            ? Math.Max(0, w) : 1;
        var joined = string.Concat(syllables);
        if (!seen.Add((parts[0], joined))) return;
        all.Add(new Entry(parts[0], joined, string.Concat(syllables.Select(s => s[0])), weight));
    }
}
