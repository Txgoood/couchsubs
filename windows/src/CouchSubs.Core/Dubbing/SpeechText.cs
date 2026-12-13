// SPDX-License-Identifier: AGPL-3.0-only

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CouchSubs.Core.Dubbing;

/// <summary>Dublajda seslendirilecek bir cümle (Mac: CouchSubsCore/Dubbing/SpeechScript.swift).</summary>
/// <param name="Speaker">Altyazıdaki konuşmacı etiketi ("KRATOS: " → "KRATOS"); etiket yoksa null.</param>
/// <param name="NewTurn">Diyalog tiresiyle başlayan yeni konuşma: etiketsiz satırlarda konuşan değişti demektir.</param>
public sealed record SpokenLine(string English, string Turkish, string? Speaker = null, bool NewTurn = false)
{
    public bool DirectTurkish { get; init; }
    public bool ForceNarrator { get; init; }
    public bool IdentifiedByAudio { get; init; }
    public int? OriginalTurn { get; init; }
    public long? ObservedMs { get; init; }
    public long TurnId { get; init; }
    public int? DiagnosticId { get; init; }
    public long? PlayBeforeMs { get; init; }
    public long? EstimatedSourceEndMs { get; init; }
}

/// <summary>Conservative OCR-based fallback, not a measured acoustic end time.</summary>
public static class LiveDialogueFit
{
    public const int OutputReserveMs = 60;
    public const int EstimateGraceMs = 650;
    // Estimated OCR end is not an observed acoustic boundary. Only permit a small
    // overrun when there is no known subsequent turn and the original start deadline holds.
    public static bool FitsWithEstimateGrace(double audioMs, long endMs, long nowMs, bool nextTurnKnown) =>
        Fits(audioMs, endMs + (nextTurnKnown ? 0 : EstimateGraceMs), nowMs);
    // Direct Turkish captions are a reading-time estimate, not an acoustic stop.
    // Allow bounded slack for natural Turkish delivery, but never extend the next turn deadline.
    public const int DirectCaptionScanDelayMs = 120;
    public static long? DirectCaptionPlaybackBudget(long? estimate, long? followingDeadline, long now) =>
        PlaybackBudget(estimate is { } end ? end + 400 : null, followingDeadline, now);

    public static bool DirectCaptionFits(double audioMs, long estimate, long now, long? followingDeadline)
    {
        var budget = DirectCaptionPlaybackBudget(estimate, followingDeadline, now);
        return budget is { } available && audioMs <= available;
    }

    public const int MinimumRetryBudgetMs = 650;
    public const double MaximumPlaybackRate = 1.15;

    // A retry is worthwhile only when the existing audio cannot fit even with
    // the allowed grace, and there is enough time for a second synthesis.
    public static bool ShouldRetry(double audioMs, long estimatedEnd, long deadline, long now,
        bool nextTurnKnown, long previousSynthesisMs)
    {
        if (FitsWithEstimateGrace(audioMs / MaximumPlaybackRate, estimatedEnd, now, nextTurnKnown))
            return false;
        var budget = Math.Min(estimatedEnd, deadline) - now;
        return budget >= Math.Max(MinimumRetryBudgetMs, previousSynthesisMs + OutputReserveMs + 100);
    }

    // Turkish suffixes can add several syllables without adding word breaks.
    public static long EstimateTurkishEnd(string text, long observedMs)
    {
        var syllables = text.Count(c => "aeıioöuüAEIİOÖUÜ".Contains(c));
        var pauses = Math.Min(4, text.Count(c => c is ',' or '…'));
        var duration = 650L + syllables * 175L + pauses * 130L;
        return Math.Max(EstimateSourceEnd(text, observedMs), observedMs + Math.Min(8000L, duration));
    }

    public static long EstimateSourceEnd(string english, long observedMs)
    {
        var words = english.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        // OCR does not measure an acoustic boundary. Account for long words and
        // punctuation pauses while retaining a bounded estimate for fast dialogue.
        var letters = english.Count(char.IsLetterOrDigit);
        var pauses = Math.Min(4, english.Count(c => c is ',' or ';' or ':' or '…'));
        var duration = 600L + Math.Max(words * 380L, letters * 75L) + pauses * 120L;
        return observedMs + Math.Clamp(duration, 1500L, 8000L);
    }

    // Use the allowed isolated-turn grace before accelerating speech. A known
    // successor removes grace and its deadline is an independent upper bound.
    public static long? PlaybackBudget(long? estimate, long? followingDeadline, long now)
    {
        long? own = estimate is { } end
            ? end - now - OutputReserveMs + (followingDeadline is null ? EstimateGraceMs : 0)
            : null;
        if (followingDeadline is not { } following) return own;
        var budget = following - now - OutputReserveMs;
        return own is { } value ? Math.Min(value, budget) : budget;
    }

    public static bool Fits(double audioMs, long endMs, long nowMs) =>
        audioMs + OutputReserveMs <= endMs - nowMs;

    // Only shorten explicitly equivalent openings and standalone hesitation.
    // No word-count truncation: keep negations, names, numbers and directions.
    public static string? ShorterTurkish(string original)
    {
        var text = original.Trim();
        foreach (var (prefix, replacement) in new[]
        {
            ("şey, ", ""), ("ee, ", ""), ("şu anda ", "şimdi "),
            ("ne yazık ki ", "maalesef "),
        })
        {
            if (!text.StartsWith(prefix, true, CultureInfo.GetCultureInfo("tr-TR"))) continue;
            var shorter = replacement + text[prefix.Length..].TrimStart();
            if (shorter.Any(char.IsLetterOrDigit)) return shorter;
        }
        return null;
    }
}

/// <summary>Pocket TTS Turkish'in duygu etiketleri; etiketsiz cümle düz okunur.</summary>
public enum SpeechEmotion { Happy, Sad, Angry, Surprised, Calm }

public static class SpeechEmotions
{
    public static string Tag(this SpeechEmotion emotion) => emotion switch
    {
        SpeechEmotion.Happy => "mutlu",
        SpeechEmotion.Sad => "üzgün",
        SpeechEmotion.Angry => "kızgın",
        SpeechEmotion.Surprised => "şaşkın",
        _ => "sakin",
    };

    public static SpeechEmotion? GuessFor(SpokenLine line)
    {
        if (!line.DirectTurkish) return Guess(line.English);
        var text = line.Turkish;
        var words = " " + TextMatch.Normalize(text.Replace('İ', 'i').Replace('I', 'ı')) + " ";
        bool Has(string phrase) => words.Contains(" " + phrase + " ", StringComparison.Ordinal);
        if (Has("çok üzgünüm") || Has("özür dilerim") || Has("beni affet") ||
            Has("onu kaybettik") || Has("çok özledim")) return SpeechEmotion.Sad;
        if (Has("sakin ol") || Has("korkma") || Has("endişelenme") || Has("derin nefes al"))
            return SpeechEmotion.Calm;
        if (!text.Contains('!')) return null;
        if (Has("inanamıyorum") || Has("imkânsız") || Has("imkansız") || text.Contains("?!") || text.Contains("!?"))
            return SpeechEmotion.Surprised;
        if (Has("başardık") || Has("yaşasın") || Has("harikasın") || Has("çok mutluyum")) return SpeechEmotion.Happy;
        if (Has("yeter") || Has("defol") || Has("kes sesini") || Has("lanet olsun")) return SpeechEmotion.Angry;
        return null;
    }

    private static readonly string[] Sad =
    [
        "i'm sorry", "i am sorry", "forgive me", "i miss", "she's gone", "he's gone", "they're gone", "is dead", "are dead",
        "goodbye", "farewell", "it's my fault", "i failed", "i couldn't save", "rest in peace",
    ];
    private static readonly string[] Surprised = ["what", "whoa", "wow", "huh", "impossible", "no way", "how", "wait", "look out", "what's that"];
    private static readonly string[] Happy =
    [
        "we did it", "yes", "finally", "haha", "ha", "hooray", "great", "amazing", "perfect", "thank you", "thanks",
        "welcome back", "well done", "nice", "awesome",
    ];
    private static readonly string[] Angry =
    [
        "stop", "enough", "get back", "get out", "back off", "shut up", "fool", "idiot", "damn", "die", "kill", "never",
        "how dare", "coward", "leave", "move", "now", "fight", "run",
    ];
    private static readonly string[] Calm =
    [
        "easy", "calm down", "breathe", "take your time", "it's okay", "it's alright", "don't worry", "rest", "slowly",
        "quiet", "shh", "listen to me",
    ];

    /// <summary>Cümlenin İngilizcesine bakarak duygu tahmini; emin olunmayan cümle düz okunur (Mac ile aynı kurallar).</summary>
    public static SpeechEmotion? Guess(string english)
    {
        var text = english.ToLowerInvariant();
        var words = Regex.Split(text, @"[^\p{L}'’]+").Where(word => word.Length > 0).ToHashSet(StringComparer.Ordinal);
        bool Has(string[] phrases) => phrases.Any(phrase => phrase.Contains(' ') ? text.Contains(phrase, StringComparison.Ordinal) : words.Contains(phrase));

        if (text.Contains("?!", StringComparison.Ordinal) || text.Contains("!?", StringComparison.Ordinal)) return SpeechEmotion.Surprised;
        if (Has(Sad)) return SpeechEmotion.Sad;
        if (text.Contains('!'))
        {
            if (Has(Surprised)) return SpeechEmotion.Surprised;
            if (Has(Happy)) return SpeechEmotion.Happy;
            if (Has(Angry)) return SpeechEmotion.Angry;
            return null;
        }
        return Has(Calm) ? SpeechEmotion.Calm : null;
    }
}

/// <summary>Türkçe cümleyi Pocket TTS Turkish'e hazırlar: sayılar yazıyla, her cümle küçük harfle, duygu etiketi başta.</summary>
public static partial class SpeechText
{
    [GeneratedRegex(@"(?<=[0-9] )(?i:km/sa|km/h|km|kg|cm|mm|ms|m)\b", RegexOptions.CultureInvariant)]
    private static partial Regex Measurement();

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    public static string Prepare(string turkish, SpeechEmotion? emotion = null)
    {
        var text = turkish.Replace("…", "...").Replace('“', '"').Replace('”', '"').Replace('’', '\'');
        text = Measurement().Replace(text, match => match.Value.ToLowerInvariant() switch
        {
            "km/h" or "km/sa" => "kilometre bölü saat",
            "km" => "kilometre", "kg" => "kilogram", "cm" => "santimetre",
            "mm" => "milimetre", "ms" => "milisaniye", "m" => "metre",
            _ => match.Value
        });
        text = TurkishNumbers.SpellOut(text);
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        // "?!" ve "!!!" gibi yığılmış işaretler modeli erken susturabiliyor; tek işarete iner.
        text = StackedQuestion().Replace(text, "?");
        text = StackedExclamation().Replace(text, "!");
        text = LowercaseSentenceStarts(text);
        return emotion is { } value ? $"[{value.Tag()}] {text}" : text;
    }

    /// <summary>Her cümlenin ilk harfini Türkçe kurala göre küçültür (I → ı, İ → i); model böyle eğitilmiş.</summary>
    public static string LowercaseSentenceStarts(string text)
    {
        var output = new StringBuilder(text.Length);
        var atStart = true;
        foreach (var character in text)
        {
            if (atStart && char.IsLetter(character))
            {
                output.Append(char.ToLower(character, Turkish));
                atStart = false;
            }
            else
            {
                output.Append(character);
                if (character is '.' or '!' or '?') atStart = true;
            }
        }
        return output.ToString();
    }

    [GeneratedRegex(@"[?!]*\?[?!]*")]
    private static partial Regex StackedQuestion();

    [GeneratedRegex(@"!{2,}")]
    private static partial Regex StackedExclamation();
}

/// <summary>Sayıları Türkçe yazıya çevirir: "1250" → "bin iki yüz elli", "3,5" → "üç virgül beş", "%20" → "yüzde yirmi".</summary>
public static partial class TurkishNumbers
{
    private static readonly string[] Ones = ["", "bir", "iki", "üç", "dört", "beş", "altı", "yedi", "sekiz", "dokuz"];
    private static readonly string[] Tens = ["", "on", "yirmi", "otuz", "kırk", "elli", "altmış", "yetmiş", "seksen", "doksan"];
    private static readonly string[] Scales = ["", "bin", "milyon", "milyar", "trilyon", "katrilyon", "kentilyon"];

    public static string Words(long number)
    {
        if (number == 0) return "sıfır";
        // Negating long.MinValue in a signed integer wraps back to itself.
        var magnitude = number < 0 ? (ulong)(-(number + 1)) + 1UL : (ulong)number;
        var groups = new List<int>();
        for (var rest = magnitude; rest > 0; rest /= 1000) groups.Add((int)(rest % 1000));
        if (groups.Count > Scales.Length) return number.ToString(CultureInfo.InvariantCulture);
        var parts = new List<string>();
        if (number < 0) parts.Add("eksi");
        for (var scale = groups.Count - 1; scale >= 0; scale--)
        {
            var group = groups[scale];
            if (group == 0) continue;
            // "bir bin" denmez: 1000 → "bin".
            if (scale == 1 && group == 1) { parts.Add("bin"); continue; }
            parts.Add(Hundreds(group));
            if (scale > 0) parts.Add(Scales[scale]);
        }
        return string.Join(' ', parts);
    }

    private static string Hundreds(int number)
    {
        var parts = new List<string>();
        int hundred = number / 100, ten = number % 100 / 10, one = number % 10;
        if (hundred > 0) parts.Add(hundred == 1 ? "yüz" : Ones[hundred] + " yüz");
        if (ten > 0) parts.Add(Tens[ten]);
        if (one > 0) parts.Add(Ones[one]);
        return string.Join(' ', parts);
    }

    public static string SpellOut(string text) => NumberPattern().Replace(text, match =>
    {
        if (!long.TryParse(match.Groups[2].Value.Replace(".", ""), NumberStyles.None, CultureInfo.InvariantCulture, out var value))
            return match.Value;
        var spoken = Words(value);
        if (match.Groups[4].Success)
        {
            var fraction = match.Groups[4].Value;
            if (fraction.Length > 18 || !long.TryParse(fraction, NumberStyles.None, CultureInfo.InvariantCulture, out var rest))
                return match.Value;
            if (match.Groups[3].Value == ":")
            {
                // Saat: "14:30" → "on dört otuz", "09:05" → "dokuz sıfır beş".
                if (rest > 0) spoken += " " + (fraction.StartsWith('0') ? "sıfır " : "") + Words(rest);
            }
            else
            {
                var zeros = fraction.TakeWhile(c => c == '0').Count();
                spoken += " virgül " + string.Join(' ', Enumerable.Repeat("sıfır", zeros));
                if (rest > 0) spoken += (zeros > 0 ? " " : "") + Words(rest);
                spoken = spoken.TrimEnd();
            }
        }
        if (match.Groups[1].Success || match.Groups[5].Success) spoken = "yüzde " + spoken;
        return match.Groups["minus"].Success ? "eksi " + spoken : spoken;
    });

    [GeneratedRegex(@"(?<minus>(?<![\w-])[-−])?(%)?([0-9]{1,3}(?:\.[0-9]{3})+|[0-9]+)(?:([,:])([0-9]+))?(%)?")]
    private static partial Regex NumberPattern();
}
