// SPDX-License-Identifier: AGPL-3.0-only

using System.Text.RegularExpressions;
using System.Globalization;
using System.Text;

namespace CouchSubs.Core.Dubbing;

/// <summary>
/// Oyun altyazısındaki açık konuşmacı etiketlerini ve "- konuşma" satırlarını okur.
/// İsim bulunmadığında karakter/cinsiyet uydurmaz. Çeviri çok satırlı eşleşmiyorsa
/// metin atlamamak için tamamını tek anlatıcı cümlesi olarak okur.
/// </summary>
public static partial class SubtitleDialogue
{
    [GeneratedRegex(@"^[\s.•]*(?<name>[\p{L}][\p{L}\p{M}0-9 ._’'-]{0,63})\s*:\s+(?<text>.+)$")]
    private static partial Regex NamePrefix();

    [GeneratedRegex(@"^\s*[-–—]\s*(?<text>.+)$")]
    private static partial Regex DialogueDash();

    [GeneratedRegex(@"(?m)^[ \t]*[-–—]?[ \t]*(?<name>\p{L}[\p{L}\p{M}0-9_’'. -]{0,27}?)[ \t]*[:：][ \t]*(?=\S)")]
    private static partial Regex DirectPrefix();

    internal static string NormalizeDirectLabel(string text) => DirectPrefix().Replace(text, "${name}: ");

    internal static IReadOnlyList<SpokenLine> ParseDirect(string text, Func<string, bool>? known)
    {
        var turns = new List<string>();
        foreach (var line in Lines(text))
        {
            if (turns.Count == 0 || NamePrefix().IsMatch(line) || DialogueDash().IsMatch(line))
                turns.Add(line);
            else
                turns[^1] += " " + line;
        }
        var joined = string.Join('\n', turns);
        return Parse(joined, joined, name => known?.Invoke(name) == true ||
            name.Length is > 1 and <= 28 && !name.Contains(' ') && char.IsUpper(name[0]) && name.All(char.IsLetter));
    }

    public static IReadOnlyList<SpokenLine> Parse(string original, string translated,
        Func<string, bool>? knownSpeaker = null)
    {
        if (string.IsNullOrWhiteSpace(translated)) return [];
        var sourceLines = Lines(original);
        var trLines = Lines(translated);
        if (sourceLines.Length != trLines.Length || trLines.Length == 0)
        {
            // A translation can flatten a wrapped caption. A single labelled
            // turn keeps its speaker even when the sides wrap differently.
            if (sourceLines.Length == 0 || sourceLines.Skip(1).Any(IsTurn) || trLines.Skip(1).Any(IsTurn))
                return [new SpokenLine(original, translated.Trim())];
            sourceLines = [string.Join(' ', sourceLines)];
            trLines = [string.Join(' ', trLines)];
        }

        var output = new List<SpokenLine>(trLines.Length);
        for (var i = 0; i < sourceLines.Length; i++)
        {
            var source = sourceLines[i];
            var tr = trLines[i];
            string? speaker = null;
            var sourceNamed = NamePrefix().Match(source);
            if (sourceNamed.Success && IsLanguageLabel(sourceNamed.Groups["name"].Value))
            {
                source = sourceNamed.Groups["text"].Value;
                var languagePrefix = NamePrefix().Match(tr);
                if (languagePrefix.Success && IsLanguageLabel(languagePrefix.Groups["name"].Value))
                    tr = languagePrefix.Groups["text"].Value;
            }
            else if (sourceNamed.Success && (LooksLikeSpeaker(sourceNamed.Groups["name"].Value) ||
                knownSpeaker?.Invoke(sourceNamed.Groups["name"].Value) == true))
            {
                var originalName = sourceNamed.Groups["name"].Value.Trim();
                speaker = NormalizeGenericLabel(originalName);
                source = sourceNamed.Groups["text"].Value;
                var translationNamed = NamePrefix().Match(tr);
                if (translationNamed.Success && 
                    string.Equals(NormalizeGenericLabel(translationNamed.Groups["name"].Value.Trim()), speaker, StringComparison.OrdinalIgnoreCase))
                    tr = translationNamed.Groups["text"].Value;
            }
            var sourceDash = DialogueDash().Match(source);
            var trDash = DialogueDash().Match(tr);
            if (sourceDash.Success) source = sourceDash.Groups["text"].Value;
            if (trDash.Success) tr = trDash.Groups["text"].Value;

            // Tire her replikte varsa ilkinden itibaren anlatıcı/partner dönüşümlü gider.
            output.Add(new SpokenLine(source.Trim(), tr.Trim(), speaker, speaker is null && sourceDash.Success));
        }
        return output.Where(x => x.Turkish.Length != 0).ToArray();
    }

    public static string? SingleCatalogSpeaker(string text, Func<string, bool>? known = null)
    {
        var lines = Lines(text);
        if (lines.Length == 0 || lines.Skip(1).Any(IsTurn)) return null;
        var match = NamePrefix().Match(lines[0]);
        if (!match.Success) return null;
        var label = match.Groups["name"].Value.Trim();
        if (IsLanguageLabel(label)) return null;
        if (known is null) return GtaCharacterCatalog.MatchSpeaker(label);
        return known(label) ? OriginalEmotionPolicy.CueKey(label) : null;
    }

    private static bool IsLanguageLabel(string label)
    {
        var text = label.Trim();
        if (text.StartsWith("in ", StringComparison.OrdinalIgnoreCase) || text.StartsWith("speaking ", StringComparison.OrdinalIgnoreCase))
            return true;
        return text.ToUpperInvariant() is "ITALIANO" or "İTALYANCA" or "İNGİLİZCE" or "İSPANYOLCA" or "FRANSIZCA" ||
            SupportedLanguageNames.Contains(text);
    }

    private static readonly HashSet<string> SupportedLanguageNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Italian", "English", "Spanish", "French", "German", "Russian", "Portuguese", "Chinese", "Japanese", "Korean", "Arabic"
    };

    private static string NormalizeGenericLabel(string label)
    {
        var folded = string.Concat(label.Normalize(NormalizationForm.FormD).Where(c =>
            CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));
        var compact = string.Concat(folded.Where(char.IsLetter)).ToUpperInvariant();
        if (!label.Any(char.IsDigit))
        {
            if (compact is "LOCAL" or "LDCAL") return "Local";
            if (compact is "STAFFMEMBER" or "STAFFMEMBE" or "STAFFMEMBERS") return "Staff Member";
        }
        return label;
    }

    private static bool LooksLikeSpeaker(string name)
    {
        name = name.Trim();
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (name.Length > 28 || words.Length > 3 || words.Length == 0) return false;
        // Bilinen karakter isimlerini normal yazımla da tanı.
        if (NormalizeGenericLabel(name) == "Local" || NameGender.Guess(name) is not null || VoiceCast.GenericSpeakerGroup(name) is not null) return true;
        // Oyunların etiket biçimi: tamamı büyük harf (örn. "UNKNOWN SOLDIER:").
        return name.Length > 1 && name.Any(char.IsLetter) &&
               name.Where(char.IsLetter).All(char.IsUpper);
    }

    private static bool IsTurn(string text) => NamePrefix().IsMatch(text) || DialogueDash().IsMatch(text);

    private static string[] Lines(string text) =>
        text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
