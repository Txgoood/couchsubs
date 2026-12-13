// SPDX-License-Identifier: AGPL-3.0-only
namespace CouchSubs.Core.Dubbing;

internal sealed class SpeakerCueContinuity
{
    private const int CueGraceMs = 380;
    private string? name;
    private string caption = "";
    private long confirmedAt;
    private int cueId;
    private bool confirmed;
    private string? candidate;

    // A fast translation may dispatch before the second confirming OCR frame.
    // Reserve the turn number without exposing an unconfirmed name to the worker.
    internal int? PendingId(string? label) =>
        label is not null && label == name && candidate is null && cueId > 0 ? cueId : null;

    public (string? Name, int Id) Observe(string text, long now, Func<string, bool>? known = null)
    {
        var speaker = SubtitleDialogue.SingleCatalogSpeaker(text, known);
        if (speaker is null)
        {
            if (confirmed && now - confirmedAt <= CueGraceMs &&
                (string.IsNullOrWhiteSpace(text) || DialogueOcr.IsUnlabelledFragment(text, caption) || IsDamagedNameOnSameTurn(text, caption)))
                return (name, cueId);
            Reset();
            return default;
        }

        if (!string.Equals(name, speaker, StringComparison.Ordinal) || now - confirmedAt > 850)
        {
            name = speaker;
            caption = text;
            confirmedAt = now;
            confirmed = false;
            candidate = null;
            cueId++;
            return default;
        }

        if (!confirmed && !DialogueOcr.IsSameTurn(caption, text))
        {
            caption = text;
            confirmedAt = now;
            candidate = null;
            cueId++;
            return default;
        }
        if (!confirmed || DialogueOcr.IsSameTurn(caption, text) ||
            DialogueOcr.IsUnlabelledFragment(text[(text.IndexOf(':') + 1)..], caption))
        {
            candidate = null;
        }
        else if (candidate is not null && DialogueOcr.IsSameTurn(candidate, text))
        {
            caption = text;
            candidate = null;
            cueId++;
        }
        else
        {
            candidate = text;
            confirmedAt = now;
            return default; // Do not attach a new line to the prior utterance while it is unconfirmed.
        }
        confirmedAt = now;
        confirmed = true;
        return (name, cueId);
    }

    private static bool IsDamagedNameOnSameTurn(string text, string previous)
    {
        var colon = text.IndexOf(':');
        var previousColon = previous.IndexOf(':');
        if (colon is < 1 or > 28 || previousColon < 1 || text.Contains('\n')) return false;
        static string Fold(string value) => string.Concat(value.Normalize(System.Text.NormalizationForm.FormD)
            .Where(char.IsLetterOrDigit)).ToUpperInvariant();
        var currentName = Fold(text[..colon]);
        var previousName = Fold(previous[..previousColon]);
        var currentBody = TextMatch.Normalize(text[(colon + 1)..]);
        var previousBody = TextMatch.Normalize(previous[(previousColon + 1)..]);
        return currentName.Length >= 4 && currentName == previousName &&
            (currentBody == previousBody || currentBody.Length >= 12 && TextMatch.IsSimilar(currentBody, previousBody, .88));
    }

    public void Reset()
    {
        name = null;
        caption = "";
        confirmed = false;
        candidate = null;
    }
}
