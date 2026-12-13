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
    [GeneratedRegex(@"(?:^| )(?:takip et|git|konus|bul|bekle|teslim et|bin|ayril|ulas|gir|cik|don|topla|kac|yok et|al|birak|kurtar|bulus|ara|sur|park et|kaybet|saklan)$")]
    private static partial Regex TurkishAction();

    // Run before SubtitleBlock chooses its anchor. Never let a HUD row become
    // the stabilizer candidate or a continuation of a named turn.
    internal static bool IsObjective(TextLine line, Reading reading, Frame frame, TextBox area)
    {
        var raw = line.Text.Trim();
        if (raw.Length == 0 || raw[0] is '-' or '–' or '—' || SpeakerPrefix().IsMatch(raw)) return false;
        var key = TurkishKey(raw);
        if (key.Length > 85 || !TurkishAction().IsMatch(key) ||
            raw.IndexOfAny([',', '?', '!', '…']) >= 0 || key.StartsWith("lutfen ")) return false;

        var continuation = false;
        var otherDialogue = false;
        var separate = false;
        for (int index = 0; index < reading.Lines.Count; index++)
        {
            var other = reading.Lines[index];
            if (other == line || !(SpeakerPrefix().IsMatch(other.Text) || SubtitleStabilizer.EndsSentence(other.Text))) continue;
            otherDialogue = true;
            if (!SubtitleStabilizer.EndsSentence(other.Text) &&
                index + 1 < reading.Lines.Count && reading.Lines[index + 1] == line)
                continuation = true;
            if (line.Box is { } b && other.Box is { } o)
            {
                var height = o.Bottom - o.Top;
                separate |= b.Top - o.Bottom > height * .7 || o.Top - b.Bottom > height * .7 ||
                    b.Bottom - b.Top < height * .8;
            }
        }
        if (line.Box is { } box)
        {
            var screen = box.PlacedIn(area);
            if (separate || screen.Top > .92 || HasHighlight(frame, box)) return true;
        }
        // A bare "Git!" or centered "Bekle" is also ordinary speech.
        if (key.EndsWith(" takip et") && (raw.Contains('\'') || raw.Contains('’'))) return true;
        if (continuation) return false;
        if (SubtitleStabilizer.EndsSentence(raw)) return false;
        return otherDialogue || key.Contains(' ') && (raw.Contains('\'') || raw.Contains('’') ||
            key.EndsWith("takip et") || key.EndsWith("teslim et") ||
            key is "araca bin" or "arabaya bin" or "bolgeden ayril" ||
            key.EndsWith(" git") || key.EndsWith(" konus") || key.EndsWith(" bul") || key.EndsWith(" bekle"));
    }

    // Sample a bounded grid in the original BGRA crop, only for ambiguous commands.
    private static bool HasHighlight(Frame frame, TextBox box)
    {
        var left = Math.Clamp((int)(box.Left * frame.Width), 0, frame.Width);
        var right = Math.Clamp((int)(box.Right * frame.Width), 0, frame.Width);
        var top = Math.Clamp((int)(box.Top * frame.Height), 0, frame.Height);
        var bottom = Math.Clamp((int)(box.Bottom * frame.Height), 0, frame.Height);
        int colored = 0, white = 0;
        for (int y = top; y < bottom; y += Math.Max(1, (bottom - top) / 12))
        for (int x = left; x < right; x += Math.Max(1, (right - left) / 64))
        {
            var i = y * frame.Stride + x * 4;
            int b = frame.Pixels[i], g = frame.Pixels[i + 1], r = frame.Pixels[i + 2];
            var min = Math.Min(r, Math.Min(g, b));
            if (min > 190) white++;
            else if (Math.Max(r, Math.Max(g, b)) >= 210 && min < 110) colored++;
        }
        return colored >= 6 && colored > white;
    }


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
