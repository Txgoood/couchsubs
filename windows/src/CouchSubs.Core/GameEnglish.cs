// SPDX-License-Identifier: AGPL-3.0-only

using System.Text.RegularExpressions;

namespace CouchSubs.Core;

/// <summary>
/// Oyunlarda sık geçen, cihaz üstü çeviri modelinin kelime kelime çevirdiği ifadeler ("I've got your six" →
/// "Altını aldım") çeviriden önce aynı anlamdaki düz İngilizceye çevrilir. Liste OPUS-MT ile tek tek denendi:
/// yalnız çeviriyi düzelten ifadeler var, modelin zaten doğru çevirdikleri ("Copy that", "Stand down") yok.
/// </summary>
public static partial class GameEnglish
{
    private static readonly (Regex Pattern, string Plain)[] Phrases =
    [
        (Phrase("friendlies"), "allies"),
        (Phrase("actively looking for you"), "actively searching for you"),
        (Phrase("get her off our ass"), "make her leave us alone"),
        (Phrase("(?:I've|I) got your six"), "I've got your back"),
        (Phrase("check your six"), "watch behind you"),
        (Phrase("heads up"), "watch out"),
        (Phrase("took you long enough"), "you're late"),
        (Phrase("we've got company"), "enemies are coming"),
        (Phrase("lock and load"), "get ready"),
        (Phrase("sitting ducks"), "easy targets"),
        (Phrase("moving in"), "going in"),
        (Phrase("do me a solid"), "do me a favor"),
        (Phrase("we need him alive"), "we must keep him alive"),
        (Phrase("let the money go to your head"), "let the money make you arrogant"),
    ];

    private static Regex Phrase(string words) =>
        new($@"\b{words}\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>Bilinen ifadeler düz İngilizceye çevrilir; cümle başındaki büyük harf korunur.</summary>
    public static string Plain(string sentence)
    {
        // Disambiguate only explicit local context; never infer an injection from "shot" alone.
        sentence = Regex.Replace(sentence, @"\bshots? of (?:medicine|insulin|antibiotics)\b", match => Regex.Replace(match.Value, @"^shots?", match.Value.StartsWith("shots", StringComparison.OrdinalIgnoreCase) ? "injections" : "injection", RegexOptions.IgnoreCase), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        foreach (var (pattern, plain) in Phrases)
            sentence = pattern.Replace(sentence, match => char.IsUpper(match.Value[0]) ? char.ToUpperInvariant(plain[0]) + plain[1..] : plain);
        return sentence;
    }
}
