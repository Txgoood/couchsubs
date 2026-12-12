// SPDX-License-Identifier: AGPL-3.0-only
namespace CouchSubs.Core.Dubbing;

public sealed class PxPlayProfileLearning(GtaReferenceSpeakerBank baseline, GtaReferenceSpeakerBank learned)
{
    private const int RequiredUtterances = 3;
    private const float Agreement = 0.80f;
    private const int RequiredShortUtterances = 5;
    private const float ShortAgreement = 0.92f;
    private readonly Dictionary<string, List<float[]>> shortPending = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<float[]>> pending = new(StringComparer.Ordinal);
    private readonly HashSet<(string Name, int Utterance)> used = [];

    public void Reset()
    {
        pending.Clear();
        shortPending.Clear();
        used.Clear();
    }

    public void ResetCharacter(string name)
    {
        pending.Remove(name);
        shortPending.Remove(name);
        // Retain used IDs so replaying the same utterance cannot enroll again.
    }

    // Short windows cannot provide reliable independent half embeddings. Require more
    // distinct named turns and stronger cross-turn agreement; never use them for matching
    // before promotion, and never let them update an established profile.
    public bool ObserveShort(string name, int utterance, float[] vector, out string status, out int acceptedSamples)
    {
        acceptedSamples = 0;
        status = "invalid_short_label_or_embedding";
        if (GtaCharacterCatalog.MatchSpeaker(name) != name ||
            GtaReferenceSpeakerBank.Normalize(vector) is not { } normalized)
            return false;
        status = "short_existing_or_conflicting_profile";
        if (baseline.Get(name) is not null || learned.Get(name) is not null ||
            baseline.Conflicts(name, normalized, 0.82f) || learned.Conflicts(name, normalized, 0.82f))
            return false;
        status = "duplicate_utterance";
        if (used.Count >= 16384 || !used.Add((name, utterance))) return false;
        if (!shortPending.TryGetValue(name, out var batch)) shortPending[name] = batch = [];
        if (batch.Any(sample => GtaReferenceSpeakerBank.Similarity(sample, normalized) < ShortAgreement))
        {
            batch.Clear();
            status = "short_pending_reset";
        }
        else status = "short_pending";
        batch.Add(normalized);
        acceptedSamples = batch.Count;
        if (batch.Count < RequiredShortUtterances) return false;
        // Recheck all candidates against profiles that may have appeared since collection.
        if (batch.Any(sample => baseline.Conflicts(name, sample, 0.82f) ||
            learned.Conflicts(name, sample, 0.82f)))
        {
            shortPending.Remove(name);
            status = "short_conflicting_profile";
            return false;
        }
        var added = learned.AddReferences(name, batch, batch.Count, ShortAgreement);
        shortPending.Remove(name);
        pending.Remove(name);
        status = added ? "short_promoted" : "profile_guard";
        return added;
    }

    public bool Observe(string name, int utterance, float[] vector, float[] firstHalf, float[] secondHalf) =>
        Observe(name, utterance, vector, firstHalf, secondHalf, out _, out _);

    public bool Observe(string name, int utterance, float[] vector, float[] firstHalf, float[] secondHalf,
        out string status, out int acceptedSamples)
    {
        acceptedSamples = 0;
        status = "invalid_label_or_embedding";
        if (GtaCharacterCatalog.MatchSpeaker(name) != name ||
            GtaReferenceSpeakerBank.Normalize(vector) is not { } normalized ||
            GtaReferenceSpeakerBank.Normalize(firstHalf) is not { } first ||
            GtaReferenceSpeakerBank.Normalize(secondHalf) is not { } second)
            return false;
        status = "voice_halves_disagree";
        if (GtaReferenceSpeakerBank.Similarity(first, second) < Agreement) return false;
        status = "voice_half_disagrees_with_window";
        if (GtaReferenceSpeakerBank.Similarity(first, normalized) < Agreement ||
            GtaReferenceSpeakerBank.Similarity(second, normalized) < Agreement)
            return false;
        status = "conflicting_profile";
        if (baseline.Conflicts(name, normalized, 0.82f) || learned.Conflicts(name, normalized, 0.82f))
            return false;

        var saved = baseline.Get(name) ?? learned.Get(name);
        if (saved is not null && (GtaReferenceSpeakerBank.Similarity(saved.Anchor, normalized) < 0.90f ||
            baseline.Match(normalized, supplemental: learned)?.Name != name))
            return false;

        status = "duplicate_utterance";
        if (used.Count >= 16384 || !used.Add((name, utterance))) return false;
        if (!pending.TryGetValue(name, out var batch)) pending[name] = batch = [];
        var inconsistentBatch = batch.Any(sample => GtaReferenceSpeakerBank.Similarity(sample, normalized) < Agreement);
        if (inconsistentBatch) batch.Clear();
        batch.Add(normalized);
        acceptedSamples = batch.Count;
        status = inconsistentBatch ? "pending_reset_voice_disagreement" : "pending";
        if (batch.Count < RequiredUtterances) return false;
        // The bank can acquire another character while this batch is pending.
        // Never publish an older sample now known to resemble another character.
        if (batch.Any(sample => baseline.Conflicts(name, sample, 0.82f) ||
            learned.Conflicts(name, sample, 0.82f)))
        {
            pending.Remove(name);
            acceptedSamples = 0;
            status = "profile_guard";
            return false;
        }
        var added = learned.AddReferences(name, batch, batch.Count, Agreement);
        pending.Remove(name);
        if (added) shortPending.Remove(name);
        status = added ? "promoted" : "profile_guard";
        return added;
    }
}
