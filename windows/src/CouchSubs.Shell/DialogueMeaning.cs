// SPDX-License-Identifier: AGPL-3.0-only
using System.Text.RegularExpressions;

namespace CouchSubs.Shell;

// Only complete utterances. A substring replacement could reverse a negation.
internal static partial class DialogueMeaning
{
    private static readonly Dictionary<string, string> Phrases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Don't move"] = "Kıpırdama", ["Do not move"] = "Kıpırdama",
        ["Don't let me down"] = "Beni hayal kırıklığına uğratma",
        ["Don't get me wrong"] = "Beni yanlış anlama",
        ["Don't be late"] = "Geç kalma", ["Don't follow me"] = "Peşimden gelme",
        ["I owe you one"] = "Sana bir iyilik borçluyum",
        ["Long time no see"] = "Görüşmeyeli uzun zaman oldu",
        ["Yes, sir"] = "Evet, efendim", ["No, sir"] = "Hayır, efendim",
        ["Yes, ma'am"] = "Evet, hanımefendi", ["No, ma'am"] = "Hayır, hanımefendi"
    };

    public static string? Local(TranslationMemoryScope scope, string source)
    {
        if (!scope.SourceLanguage.Equals("en", StringComparison.OrdinalIgnoreCase) ||
            !scope.TargetLanguage.Equals("tr", StringComparison.OrdinalIgnoreCase) ||
            source.Length > 128 || source.Contains('\n') || source.Contains('\r')) return null;
        var text = source.Trim();
        var prefix = "";
        if (text.Contains(':'))
        {
            // Keep a plausible proper-name prefix verbatim without assigning a new voice.
            var colon = text.IndexOf(':');
            if (colon is < 1 or > 28 || !char.IsUpper(text[0]) ||
                !text[..colon].All(c => char.IsLetter(c) || c is ' ' or '-')) return null;
            prefix = text[..(colon + 1)] + " ";
            text = text[(colon + 1)..].Trim();
        }
        var punctuation = text.Length > 0 && text[^1] is '.' or '!' ? text[^1].ToString() : "";
        var phrase = text[..(text.Length - punctuation.Length)].Replace('’', (char)39);
        return Phrases.TryGetValue(phrase, out var translated) ? prefix + translated + punctuation : null;
    }

    [GeneratedRegex(@"(?<![\p{L}0-9])[0-9]+(?![\p{L}0-9])")]
    private static partial Regex Digits();

    // Ambiguous conversions (including numbers written in words) may be displayed,
    // but do not promote them to reusable automatic memory without review.
    public static bool PreservesNumbers(string source, string target) =>
        Digits().Matches(source).Select(m => m.Value).Order(StringComparer.Ordinal)
            .SequenceEqual(Digits().Matches(target).Select(m => m.Value).Order(StringComparer.Ordinal));
}
