// SPDX-License-Identifier: AGPL-3.0-only
using System.Text.RegularExpressions;

namespace CouchSubs.Core.Dubbing;

/// <summary>Per-game TTS substitutions. Never modify the displayed translation or speaker key.</summary>
public static class Pronunciation
{
    public static bool Valid(Dictionary<string, string>? words) =>
        words is { Count: <= 128 } &&
        words.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() == words.Count &&
        words.All(pair => ValidPhrase(pair.Key) && ValidPhrase(pair.Value));

    private static bool ValidPhrase(string? text) =>
        text is { Length: > 0 and <= 64 } && text == text.Trim() && text.Any(char.IsLetter) &&
        text.All(c => char.IsLetter(c) || c is ' ' or '-' or '.' or '’' or (char)39);

    public static Dictionary<string, string>? Parse(string text)
    {
        var words = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split('=', StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || !words.TryAdd(parts[0], parts[1])) return null;
        }
        return Valid(words) ? words : null;
    }

    public static string Apply(string text, Dictionary<string, string> words)
    {
        if (words.Count == 0 || !Valid(words) || text.Length > 4096) return text;
        var map = new Dictionary<string, string>(words, StringComparer.OrdinalIgnoreCase);
        var alternatives = string.Join('|', words.Keys.OrderByDescending(x => x.Length).Select(Regex.Escape));
        try
        {
            var output = Regex.Replace(text, @"(?<![\p{L}\p{N}_])(?:" + alternatives + @")(?![\p{L}\p{N}_])",
                m => map.GetValueOrDefault(m.Value, m.Value), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                TimeSpan.FromMilliseconds(30));
            return output.Length <= Math.Max(256, text.Length * 3) ? output : text;
        }
        catch (RegexMatchTimeoutException) { return text; }
    }
}
