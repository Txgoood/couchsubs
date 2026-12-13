// SPDX-License-Identifier: AGPL-3.0-only
namespace CouchSubs.Core.Dubbing;

public sealed record OriginalEmotionResult(string Character, int Utterance, long Scope, string Emotion, float Score, long At);

public static class OriginalEmotionPolicy
{
    // The label identifies one OCR turn only. It never enrolls a voice.
    public static string? CueKey(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 64 || VoiceCast.IsAnonymousSpeaker(name)) return null;
        if (GtaCharacterCatalog.MatchSpeaker(name) is { } catalog) return catalog;
        var trimmed = name.Trim();
        return trimmed.Any(char.IsLetter) && trimmed.All(c => char.IsLetterOrDigit(c) || " ._’-'".Contains(c))
            ? trimmed.ToUpperInvariant() : null;
    }

    public const int MinimumSamples = 16000;
    public static string Admission(bool external, bool modelReady, bool gameSupported, string? label,
        int utterance, bool voiced, int samples)
    {
        if (!external) return "external_disabled";
        if (!modelReady) return "model_unavailable";
        if (!gameSupported) return "unsupported_game";
        if (label is null || utterance <= 0 || CueKey(label) != label)
            return "no_confirmed_cue";
        if (!voiced) return "waiting_voice";
        return samples < MinimumSamples ? "collecting_pcm" : "eligible";
    }
    public const int RetryAdditionalSamples = 6400;
    public const int MaximumAttempts = 2;
    // Check every 100 ms of voiced audio, including the final full window.
    public static bool ShouldOffer(int samples) =>
        samples >= MinimumSamples && samples <= 32000 && samples % 1600 == 0;
    public static bool CanRetry(int attempts, int previousSamples, int samples, bool lowConfidence,
        long firstOfferAt, long now) =>
        attempts == 1 && lowConfidence && previousSamples >= MinimumSamples &&
        samples <= 32000 && samples - previousSamples >= RetryAdditionalSamples &&
        now >= firstOfferAt && now - firstOfferAt <= 900;
    public static string Label(string? value) => value switch
    {
        "angry" => "Öfke", "fear" => "Korku", "happy" => "Sevinç",
        "sad" => "Üzüntü", "neutral" => "Nötr", _ => "Belirsiz"
    };

    public static OriginalEmotionResult? Select(string character, int utterance, long scope,
        IReadOnlyList<string> labels, float[] logits, long now)
    {
        if (string.IsNullOrEmpty(character) || CueKey(character) != character || logits.Length != labels.Count ||
            logits.Length < 5 || logits.Length > 32 || logits.Any(v => !float.IsFinite(v))) return null;
        var peak = logits.Max();
        var total = logits.Sum(v => Math.Exp(v - peak));
        var ranked = logits.Select((v, i) => (Name: labels[i], Score: Math.Exp(v - peak) / total))
            .OrderByDescending(v => v.Score).ToArray();
        var best = ranked[0];
        if (best.Score < .75 || best.Score - ranked[1].Score < .25) return null;
        var name = best.Name.ToLowerInvariant() switch
        {
            "angry" or "anger" => "angry", "fear" or "fearful" => "fear",
            "happy" or "happiness" => "happy", "sad" or "sadness" => "sad",
            "neutral" or "calm" => "neutral", _ => null
        };
        return name is null ? null : new(character, utterance, scope, name, (float)best.Score, now);
    }

    public static bool Current(OriginalEmotionResult result, long scope, string? character, int utterance, long now) =>
        result.Scope == scope && result.Character == character && result.Utterance == utterance &&
        now >= result.At && now - result.At <= 1500;

    public static float[]? Normalize(ReadOnlySpan<float> pcm)
    {
        if (pcm.Length is < MinimumSamples or > 32000) return null;
        double mean = 0, energy = 0;
        foreach (var v in pcm) { if (!float.IsFinite(v)) return null; mean += v; }
        mean /= pcm.Length;
        foreach (var v in pcm) energy += (v - mean) * (v - mean);
        var variance = energy / pcm.Length;
        if (variance < .0001) return null;
        var scale = Math.Sqrt(variance + 1e-7);
        var normalized = new float[pcm.Length];
        for (int i = 0; i < pcm.Length; i++) normalized[i] = (float)((pcm[i] - mean) / scale);
        return normalized;
    }
}
