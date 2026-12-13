// SPDX-License-Identifier: AGPL-3.0-only
using System.Text.RegularExpressions;

namespace CouchSubs.Core.Dubbing;

internal static partial class DialogueTextFilter
{
    [GeneratedRegex(@"^\s*[-–—•]?\s*[\p{L}][\p{L}\p{M}\d ._'’-]{0,27}:\s*\S")]
    private static partial Regex SpeakerPrefix();

    [GeneratedRegex(@"^(?:(?:pres{0,2}|hol[d]?|ho d|tap|use)\b.*\b(?:talk|interact with(?: .+)?|(?:browse|open) (?:the )?shop menu)|interact with(?: .+)?|browse (?:the )?shop menu|purchase (?:a|an|the)\b.*)$")]
    private static partial Regex InterfaceCommand();

    [GeneratedRegex(@"^Return to(?: [\p{Lu}][\p{L}'’-]*(?: [\p{Lu}][\p{L}'’-]*){0,2})?[.。]?$")]
    private static partial Regex ReturnObjective();

    [GeneratedRegex(@"^Collect for [\p{Lu}][\p{L}'’-]*(?: [\p{Lu}][\p{L}'’-]*)?$")]
    private static partial Regex CollectObjective();

    [GeneratedRegex(@"^\s*(?:Press|Hold|Tap)\s+(?:[A-Z0-9]|Esc|Enter|Space|Tab|F\d{1,2}|@|[○×△□])\s+to\s+\S")]
    private static partial Regex InputCommand();

    [GeneratedRegex(@"^(?:enter (?:the )?(?:store|shop)|(?:talk|speak) to (?:the )?(?:clerk|shopkeeper)|(?:collect|find|get|pick up) brian s rent|(?:collect|get|pick up) (?:the )?acid|stash (?:the )?acid (?:in|at) brian s (?:lockup|locked room)|select brian s lockup|(?:use (?:the )?)?phone to (?:view|see|show) nearby locations|(?:go|drive|head) to (?:the )?(?:liquor store|radar station)|(?:clothing|outfit|dress) style(?: \d+)?)$")]
    private static partial Regex GameplayObjective();

    [GeneratedRegex(@"^(?:(?:get|climb|step|hop|jump) (?:in|into|on|onto|out of|off)|(?:go|drive|walk|run|head|fly|swim|ride) (?:to|toward|towards|through|back to)|(?:enter|board|exit|leave|follow|reach|visit|inspect|open|close|equip|select|collect|deliver|pick up|check|search|meet|take|use)) (?:the|a|an|your|this|that) [\p{L}\p{M}\d][\p{L}\p{M}\d ]{1,56}$")]
    private static partial Regex HudObjective();

    [GeneratedRegex(@"^(?:mission objectives?|current objectives?|objective updated|new objective|inventory|map|pause menu|settings|phone|messages|contacts|notifications|controls)(?:\s*[:–—].*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InterfaceHeading();

    // OCR can read short alphanumeric screen markings as complete subtitle lines.
    [GeneratedRegex(@"^\s*LN\s*[:#]?\s*\d{3,}(?:[\s.,:/'’\-]+\d+)*[\s.!?\x27’]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NumericLineCode();

    public static bool IsNumericLineCode(string text) => NumericLineCode().IsMatch(text);

    public static bool IsInterface(string raw)
    {
        if (ButtonPrompts.IsPrompt(raw) || InputCommand().IsMatch(raw) || InterfaceHeading().IsMatch(raw.Trim())) return true;
        var text = TextMatch.Normalize(raw);
        if (text.StartsWith("objective ") || text.StartsWith("mission objective ") ||
            ReturnObjective().IsMatch(raw.Trim()) || CollectObjective().IsMatch(raw.Trim()) ||
            ScreenTranslation.IsGameInterfaceText(raw) || GameplayObjective().IsMatch(text)) return true;
        // Prose dialogue can start with an imperative or carry a speaker label.
        if (SubtitleStabilizer.EndsSentence(raw) || SpeakerPrefix().IsMatch(raw)) return false;
        // The icon can disappear or become letters. Recognize the action text as well.
        return InterfaceCommand().IsMatch(text) || HudObjective().IsMatch(text);
    }

    private static string TurkishKey(string text) => TextMatch.Normalize(text.Replace('İ', 'i'))
        .Replace('ı', 'i').Replace('ş', 's').Replace('ç', 'c').Replace('ö', 'o')
        .Replace('ü', 'u').Replace('ğ', 'g').Replace('â', 'a');

    [GeneratedRegex(@"^(?:(?:ana |yeni |yan |mevcut )?(?:gorev|hedef)(?:ler|i)?(?: tamamlandi| basarisiz| guncellendi)?|harita|envanter|ayarlar|ipucu|bilgi|kontroller|egitim|bildirim|odul|kalan sure)$")]
    private static partial Regex TurkishHeading();

    public static bool IsTurkishInterface(string raw)
    {
        var separator = raw.IndexOfAny([':', '•', '–', '—', '|']);
        if (separator > 0)
        {
            if (TurkishHeading().IsMatch(TurkishKey(raw[..separator]))) return true;
            if (SpeakerPrefix().IsMatch(raw)) return false;
        }
        var text = TurkishKey(raw);
        return TurkishHeading().IsMatch(text) ||
            text is "ana menu" or "cevrimici" or "erisilebilirlik" or "altyazilar" or "ses ayarlari"
                or "grafik ayarlari" or "oyuna devam et" or "oyundan cik" or "oyunu kaydet"
                or "oyunu yukle" or "hikaye modu" or "haritayi ac" or "hizli seyahat" or "yeni oyun"
                or "oyun duraklatildi" or "kaydediliyor" or "yukleniyor" or "muzik" or "alkis"
                or "oyuna don" or "ayarlar menusu" or "ana menuye don" or "oyunu duraklat" ||
            text.Contains("tusuna bas") || text.Contains("tusunu basili tut") ||
            text.StartsWith("gorev tamamlandi ") || text.StartsWith("gorev basarisiz ");
    }

    public static bool IsPositionedInterface(TextLine line, TextBox area)
    {
        if (line.Box is not { } relative || SpeakerPrefix().IsMatch(line.Text) || DialogueOcr.IsNamedTurn(line.Text))
            return false;
        var box = relative.PlacedIn(area);
        return box.Right < .36 || box.Left > .64;
    }

    public static bool CanSpeak(string text, TextBox? box, bool seenAgain, bool direct = false)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Split('\n').Any(IsInterface)) return false;
        if (SpeakerPrefix().IsMatch(text)) return true;
        if (box is { } position && Math.Abs((position.Left + position.Right) / 2 - 0.5) > 0.13)
            return false;
        if (direct && seenAgain && TurkishKey(text) is "dur" or "tamam" or "hayir" or "evet" or "bekle" or "kos" or "git" or "gel" or "yeter") return true;
        return SubtitleStabilizer.EndsSentence(text) ||
            seenAgain && TextMatch.Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 2;
    }
}
