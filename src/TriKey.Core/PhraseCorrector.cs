using System.Text;

namespace TriKey.Core;

/// <summary>
/// Corrects common 2-4 word Vietnamese phrase typos (e.g. "sắp sếp" -> "sắp xếp")
/// while preserving original capitalization.
/// </summary>
public sealed class PhraseCorrector
{
    private static readonly (string Wrong, string Right)[] BuiltinPhrases =
    [
        ("sắp sếp", "sắp xếp"),
        ("vô hình chung", "vô hình trung"),
        ("chín mùi", "chín muồi"),
        ("đắc giá", "đắt giá"),
        ("suất sắc", "xuất sắc"),
        ("xuất xắc", "xuất sắc"),
        ("xác xuất", "xác suất"),
        ("chẩn đoán", "chẩn đoán"),
        ("chuẩn đoán", "chẩn đoán"),
        ("đọc giả", "độc giả"),
        ("tựu chung", "tựu trung"),
        ("chỉnh chu", "chỉn chu"),
        ("cọ sát", "cọ xát"),
        ("sát nhập", "sáp nhập"),
        ("sáng lạng", "xán lạn"),
        ("bổ xung", "bổ sung"),
        ("trí mạng", "chí mạng"),
        ("dành giật", "giành giật"),
        ("dư giả", "dư dả"),
        ("sơ xuất", "sơ suất"),
        ("bắt trước", "bắt chước"),
        ("chủ chương", "chủ trương"),
        ("chau chuốt", "trau chuốt"),
        ("câu truyện", "câu chuyện"),
        ("trao dồi", "trau dồi"),
        ("nhậm chức", "nhậm chức"),
        ("cổ súy", "cổ xúy"),
        ("tàn nhẫn", "tàn nhẫn"),
        ("giả thuyết", "giả thuyết"),
        ("ngặt ngèo", "ngặt nghèo"),
        ("lãng mạng", "lãng mạn"),
        ("khuyến mãi", "khuyến mại"),
        ("nhuần nhuyển", "nhuần nhuyễn"),
        ("mâu thuẩn", "mâu thuẫn"),
        ("bàng quan", "bàng quan"),
        ("cơ bản là", "cơ bản là"),
        ("tham quan", "tham quan"),
        ("chính tả", "chính tả"),
        ("hòa quyện", "hòa quyện"),
        ("kết suất", "kết xuất"),
        ("năng xuất", "năng suất"),
        ("sản xuất", "sản xuất"),
        ("xuất xắc", "xuất sắc"),
        ("trung thực", "trung thực"),
        ("hiền hậu", "hiền hậu"),
        ("nghĩa vụ", "nghĩa vụ"),
        ("sử lý", "xử lý"),
        ("xử dụng", "sử dụng"),
        ("chức năng", "chức năng"),
        ("sơ sài", "sơ sài"),
        ("thẳng thắng", "thẳng thắn"),
        ("cập nhập", "cập nhật"),
        ("khắc khe", "khắt khe"),
        ("dãi dầu", "dãi dầu"),
        ("dữ dằn", "dữ dằn"),
        ("giấu diếm", "giấu giếm"),
        ("giao lưu", "giao lưu"),
        ("liên kết", "liên kết"),
        ("nồng nàn", "nồng nàn"),
        ("phản ánh", "phản ánh"),
        ("trân trọng", "trân trọng"),
        ("xúc tích", "súc tích"),
        ("súc xắc", "xúc xắc"),
        ("tỉ mỉ", "tỉ mỉ"),
        ("vất vả", "vất vả"),
        ("bức xúc", "bức xúc"),
        ("bứt rứt", "bứt rứt"),
        ("chặt chẽ", "chặt chẽ"),
        ("đầy đặn", "đầy đặn"),
        ("giãn cách", "giãn cách"),
        ("hỗ trợ", "hỗ trợ"),
        ("kỹ lưỡng", "kỹ lưỡng"),
        ("lỗi thời", "lỗi thời"),
        ("mạnh mẽ", "mạnh mẽ"),
        ("nỗ lực", "nỗ lực"),
        ("phát triển", "phát triển"),
        ("rõ ràng", "rõ ràng"),
        ("sẵn sàng", "sẵn sàng"),
        ("thẩm mỹ", "thẩm mỹ"),
        ("trải nghiệm", "trải nghiệm"),
        ("vững chắc", "vững chắc"),
    ];

    private readonly Dictionary<string, string> _rules = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _customRules = new(StringComparer.OrdinalIgnoreCase);
    private readonly string _customFilePath;
    private readonly List<string> _recentWords = [];
    private int _maxWords = 4;

    public PhraseCorrector(string? customFilePath = null)
    {
        _customFilePath = customFilePath ?? AppDataPaths.GetPath("phrases.txt");
        Reload();
    }

    public void Reload()
    {
        _rules.Clear();
        _customRules.Clear();
        _maxWords = 4;
        foreach (var (wrong, right) in BuiltinPhrases)
        {
            if (!string.Equals(wrong, right, StringComparison.OrdinalIgnoreCase))
                AddRuleInternal(wrong, right, isCustom: false);
        }

        if (File.Exists(_customFilePath))
        {
            try { LoadFile(_customFilePath); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public int RuleCount => _rules.Count;
    public IReadOnlyDictionary<string, string> CustomRules => _customRules;
    public IReadOnlyDictionary<string, string> AllRules => _rules;

    public void AddRule(string wrong, string right) => AddRuleInternal(wrong, right, isCustom: true);

    public bool RemoveCustomRule(string wrong)
    {
        var w = NormalizeSpaces(wrong);
        if (!_customRules.Remove(w)) return false;
        ReloadRulesAfterCustomChange();
        return true;
    }

    public void SaveCustomRules()
    {
        var dir = Path.GetDirectoryName(_customFilePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var lines = _customRules
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => $"{kv.Key} => {kv.Value}");
        File.WriteAllLines(_customFilePath, lines, Encoding.UTF8);
    }

    private void ReloadRulesAfterCustomChange()
    {
        var savedCustom = new Dictionary<string, string>(_customRules, StringComparer.OrdinalIgnoreCase);
        _rules.Clear();
        _maxWords = 4;
        foreach (var (wrong, right) in BuiltinPhrases)
            if (!string.Equals(wrong, right, StringComparison.OrdinalIgnoreCase))
                AddRuleInternal(wrong, right, isCustom: false);
        foreach (var (w, r) in savedCustom)
            AddRuleInternal(w, r, isCustom: true);
    }

    private void AddRuleInternal(string wrong, string right, bool isCustom)
    {
        var w = NormalizeSpaces(wrong);
        var r = NormalizeSpaces(right);
        if (string.IsNullOrEmpty(w) || string.IsNullOrEmpty(r) || string.Equals(w, r, StringComparison.Ordinal))
            return;
        _rules[w] = r;
        if (isCustom) _customRules[w] = r;
        int count = w.Split(' ').Length;
        if (count > _maxWords) _maxWords = count;
    }

    public void LoadFile(string path)
    {
        foreach (var raw in File.ReadAllLines(path, Encoding.UTF8))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';')) continue;
            string[] parts = line.Contains("=>")
                ? line.Split(["=>"], 2, StringSplitOptions.None)
                : line.Contains("->")
                    ? line.Split(["->"], 2, StringSplitOptions.None)
                    : line.Split('\t', 2);
            if (parts.Length == 2) AddRule(parts[0], parts[1]);
        }
    }

    public void Reset() => _recentWords.Clear();

    /// <summary>
    /// Feeds a completed word (just before a Space is committed). Returns (BackspaceCount, Replacement)
    /// when the trailing 2..N words match a phrase rule, including the trailing space in Replacement.
    /// </summary>
    public (int BackspaceCount, string Replacement)? OnWordCommitted(string word, char delimiter = ' ')
    {
        if (string.IsNullOrWhiteSpace(word) || delimiter != ' ')
        {
            _recentWords.Clear();
            return null;
        }

        _recentWords.Add(word);
        if (_recentWords.Count > _maxWords)
            _recentWords.RemoveAt(0);

        for (int n = Math.Min(_recentWords.Count, _maxWords); n >= 2; n--)
        {
            var slice = _recentWords.GetRange(_recentWords.Count - n, n);
            var candidate = string.Join(" ", slice);
            if (_rules.TryGetValue(candidate, out var target))
            {
                var cased = MatchCase(candidate, target);
                int backspaces = candidate.Length; // cursor is right after the last word, before delimiter
                var replacementWords = cased.Split(' ');
                _recentWords.RemoveRange(_recentWords.Count - n, n);
                _recentWords.AddRange(replacementWords);
                return (backspaces, cased);
            }
        }
        return null;
    }

    private static string NormalizeSpaces(string text) =>
        string.Join(" ", text.Trim().Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries));

    private static string MatchCase(string source, string target)
    {
        bool allUpper = true, anyLetter = false;
        foreach (var ch in source)
        {
            if (!char.IsLetter(ch)) continue;
            anyLetter = true;
            if (!char.IsUpper(ch)) { allUpper = false; break; }
        }
        if (anyLetter && allUpper) return target.ToUpperInvariant();
        if (source.Length > 0 && char.IsUpper(source[0]))
            return char.ToUpperInvariant(target[0]) + target.Substring(1);
        return target;
    }
}
