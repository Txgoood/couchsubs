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

    private static readonly HashSet<string> TurkishMenuLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        "ana menü", "ayarlar", "harita", "çevrimiçi", "erişilebilirlik", "altyazılar", "ses ayarları",
        "grafik ayarları", "oyuna devam et", "oyundan çık", "oyunu kaydet", "oyunu yükle", "kontroller",
        "hikâye modu", "hikaye modu", "görevler", "görev başarısız", "görev tamamlandı", "haritayı aç"
    };

    public static bool IsTurkishInterface(string raw)
    {
        var text = raw.Trim();
        return TurkishMenuLabels.Contains(text) ||
            (text.StartsWith("Görev:", StringComparison.OrdinalIgnoreCase) ||
             text.StartsWith("Hedef:", StringComparison.OrdinalIgnoreCase)) ||
            text.EndsWith("tuşuna bas", StringComparison.OrdinalIgnoreCase) ||
            text.EndsWith("tuşunu basılı tut", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsPositionedInterface(TextLine line, TextBox area)
    {
        if (line.Box is not { } relative || SpeakerPrefix().IsMatch(line.Text) || DialogueOcr.IsNamedTurn(line.Text))
            return false;
        var box = relative.PlacedIn(area);
        return box.Right < .36 || box.Left > .64;
    }

    public static bool CanSpeak(string text, TextBox? box, bool seenAgain)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Split('\n').Any(IsInterface)) return false;
        if (SpeakerPrefix().IsMatch(text)) return true;
        if (box is { } position && Math.Abs((position.Left + position.Right) / 2 - 0.5) > 0.13)
            return false;
        return SubtitleStabilizer.EndsSentence(text) ||
            seenAgain && TextMatch.Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 2;
    }
}
