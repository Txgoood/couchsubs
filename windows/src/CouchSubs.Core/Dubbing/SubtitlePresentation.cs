// SPDX-License-Identifier: AGPL-3.0-only
namespace CouchSubs.Core.Dubbing;

public sealed record SubtitleTextPart(string Text, string? Color = null);

public sealed record SubtitleDisplayLine(string Text, string? Speaker = null, string? Color = null)
{
    public IReadOnlyList<SubtitleTextPart>? Parts { get; init; }
}

public static class SubtitlePresentation
{
    private static readonly string[] Colors = ["#E6D57F", "#83DCE6", "#FFAFA2", "#C6B4FE", "#A7E6AB", "#F5BE88"];

    public static IReadOnlyList<SubtitleDisplayLine> Lines(string original, string translation, Func<string, bool>? knownSpeaker,
        bool gtaNicknames = false)
    {
        return SubtitleDialogue.Parse(original, translation, knownSpeaker).Select(line =>
        {
            var color = line.Speaker is { } speaker ? ColorFor(
                (gtaNicknames ? GtaCharacterCatalog.MatchDialogueNickname(speaker) : null) ?? speaker) : null;
            return new SubtitleDisplayLine(line.Turkish, line.Speaker, color)
                { Parts = gtaNicknames ? NicknameParts(line.Turkish) : null };
        }).ToArray();
    }

    private static string ColorFor(string name)
    {
        var key = TextMatch.Normalize(name).ToUpperInvariant();
        var hash = 0u;
        foreach (var c in key) hash = unchecked(hash * 31 + c);
        return key switch { "JASON" => Colors[0], "LUCIA" => Colors[1], _ => Colors[hash % Colors.Length] };
    }

    private static IReadOnlyList<SubtitleTextPart>? NicknameParts(string text)
    {
        // Capitalized standalone vocatives only. A mid-word fragment, lowercase
        // pronoun, or unpunctuated single letter is never a character clue.
        var matches = System.Text.RegularExpressions.Regex.Matches(text,
            @"(?<=[,!?\s]|^)Lu(?=[,!?\s]|$)|(?<=[,!?\s]|^)J(?=[,!?])");
        var end = 0;
        List<SubtitleTextPart>? parts = null;
        foreach (System.Text.RegularExpressions.Match match in matches)
        {
            var start = match.Index;
            var next = start + match.Length;
            var before = text.AsSpan(0, start).TrimEnd();
            var after = text.AsSpan(next).TrimStart();
            var startsAddress = before.IsEmpty || before[^1] is ',' or '!' or '?';
            var punctuated = !after.IsEmpty && after[0] is ',' or '!' or '?';
            if (!startsAddress && !punctuated) continue;
            if (GtaCharacterCatalog.MatchDialogueNickname(match.Value) is not { } key) continue;
            parts ??= [];
            if (start > end) parts.Add(new(text[end..start]));
            parts.Add(new(match.Value, ColorFor(key)));
            end = next;
        }
        if (parts is not null && end < text.Length) parts.Add(new(text[end..]));
        return parts;
    }

    public static bool IsReliableBox(TextBox? candidate) => candidate is { } b &&
        b.Left >= 0 && b.Top >= 0 && b.Right <= 1 && b.Bottom <= 1 &&
        b.Right - b.Left is >= .012 and <= .88 && b.Bottom - b.Top is >= .008 and <= .24;
}
