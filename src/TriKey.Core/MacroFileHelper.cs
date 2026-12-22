using System.Text;

namespace TriKey.Core;

/// <summary>
/// Parses and formats macro tables compatible with UniKey/EVKey text files (<c>key:value</c>).
/// </summary>
public static class MacroFileHelper
{
    public static Dictionary<string, string> Parse(string content)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(content)) return result;

        using var reader = new StringReader(content);
        while (reader.ReadLine() is { } rawLine)
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line[0] is ';' or '#' or '[') continue;

            var sep = line.IndexOf(':');
            if (sep <= 0) sep = line.IndexOf('=');
            if (sep <= 0) sep = line.IndexOf('\t');
            if (sep <= 0 || sep + 1 >= line.Length) continue;

            var key = line[..sep].Trim();
            var value = line[(sep + 1)..];
            if (key.Length > 0 && value.Length > 0)
                result[key] = value;
        }
        return result;
    }

    public static string Format(IReadOnlyDictionary<string, string> macros)
    {
        var sb = new StringBuilder();
        sb.AppendLine(";DO NOT DELETE THIS LINE*** version=1 ***");
        foreach (var (key, value) in macros.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            sb.Append(key).Append(':').AppendLine(value);
        return sb.ToString();
    }
}
