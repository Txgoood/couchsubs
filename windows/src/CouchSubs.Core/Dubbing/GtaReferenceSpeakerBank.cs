// SPDX-License-Identifier: AGPL-3.0-only
using System.Security.Cryptography;
using System.Text.Json;

namespace CouchSubs.Core.Dubbing;

/// <summary>Model-specific reference vectors stored locally, independently of learned game speakers.</summary>
public sealed class GtaReferenceSpeakerBank
{
    private sealed record StoredBank(int Version, string ModelHash, Dictionary<string, Profile> Profiles);
    public sealed record Profile(float[] Anchor, float[] Vector, long Count, float Quality)
    {
        public float[][] References { get; init; } = [];
        public bool IndependentlyVerified { get; init; }
        public float[] PitchObservations { get; init; } = [];
    }
    public const int MaxReferences = 12;
    public const int MaxFileBytes = 12_000_000;
    private readonly Dictionary<string, Profile> profiles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (int Streak, long LastUpdate)> refinement = new(StringComparer.Ordinal);
    public static string DefaultPath => Path.Combine(GameSpeakerMemory.DefaultDirectory, "gta-vi-references.json");
    public int Count => profiles.Count;
    public int Revision { get; private set; }

    public static bool AppliesTo(string? game) => game?.Trim().ToUpperInvariant() is
        "GTA 6" or "GTA VI" or "GRAND THEFT AUTO 6" or "GRAND THEFT AUTO VI";

    public static string ModelHash(string model)
    {
        using var input = File.OpenRead(model);
        return Convert.ToHexString(SHA256.HashData(input));
    }

    public static GtaReferenceSpeakerBank Load(string path, string modelHash, int dimensions, bool upgrade = false)
    {
        var bank = new GtaReferenceSpeakerBank();
        if (!File.Exists(path)) return bank;
        if (new FileInfo(path).Length > MaxFileBytes)
            throw new InvalidDataException("Speaker reference file is too large.");
        var saved = JsonSerializer.Deserialize<StoredBank>(File.ReadAllBytes(path));
        if (saved is not { Version: 2 or 3, Profiles: not null } || saved.ModelHash != modelHash ||
            saved.Profiles.Count > GtaCharacterCatalog.Embedded.Characters.Count)
            throw new InvalidDataException("Speaker references do not match the installed model.");
        foreach (var (name, profile) in saved.Profiles)
        {
            if (GtaCharacterCatalog.MatchSpeaker(name) != name ||
                profile is not { Anchor: not null, Vector: not null, Count: > 0, Quality: >= 0 and <= 1 } ||
                profile.Anchor.Length != dimensions || profile.Vector.Length != dimensions ||
                Normalize(profile.Anchor) is not { } anchor || Normalize(profile.Vector) is not { } vector ||
                Similarity(anchor, vector) < 0.94f)
                throw new InvalidDataException("Invalid speaker reference.");
            var references = saved.Version == 2 ? new[] { anchor } : profile.References;
            if (references is null || references.Length is 0 or > MaxReferences ||
                references.Any(reference => reference is null || reference.Length != dimensions || Normalize(reference) is null ||
                    Similarity(anchor, Normalize(reference)!) < 0.60f))
                throw new InvalidDataException("Invalid speaker reference set.");
            bank.profiles.Add(name, profile with
            {
                Anchor = anchor, Vector = vector,
                References = references.Select(reference => Normalize(reference)!).ToArray(),
                PitchObservations = (profile.PitchObservations ?? []).Where(hz => float.IsFinite(hz) && hz is >= 65 and <= 400).Take(5).ToArray()
            });
        }
        if (upgrade && saved.Version == 2)
        {
            // Preserve an exact copy before the first format migration.
            var original = path + ".build181";
            if (!File.Exists(original)) File.Copy(path, original, overwrite: false);
            bank.Save(path, modelHash);
        }
        return bank;
    }

    public Profile? Get(string name) => GtaCharacterCatalog.MatchSpeaker(name) is { } key
        ? profiles.GetValueOrDefault(key) : null;

    public bool Add(string name, float[] vector, int count, float quality, bool replace = false) =>
        AddReferences(name, [vector], count, quality, replace);

    public bool AddReferences(string name, IReadOnlyList<float[]> samples, int count, float quality, bool replace = false)
    {
        var key = GtaCharacterCatalog.MatchSpeaker(name);
        if (key is null || samples.Count == 0 || count < 1 || quality is not (>= 0 and <= 1)) return false;
        var input = new List<float[]>(samples.Count);
        foreach (var sample in samples)
        {
            if (Normalize(sample) is not { } v || (input.Count > 0 && v.Length != input[0].Length)) return false;
            input.Add(v);
        }

        var centroid = new float[input[0].Length];
        foreach (var sample in input)
            for (var i = 0; i < sample.Length; i++) centroid[i] += sample[i];
        if (Normalize(centroid) is not { } average || input.Any(sample => Similarity(average, sample) < 0.68f))
            return false;

        var existing = !replace ? profiles.GetValueOrDefault(key) : null;
        if (existing is not null)
        {
            var agreement = Similarity(existing.Anchor, average);
            if (agreement < 0.72f || existing.Count > long.MaxValue - count ||
                input.Any(sample => existing.References.All(prior => Similarity(prior, sample) < 0.64f)))
                return false;
            var total = existing.Count + count;
            var weight = Math.Min(0.30f, (float)((double)count / total));
            var combined = Blend(existing.Anchor, average, weight);
            if (Similarity(existing.Anchor, combined) < 0.94f) return false;
            var merged = SelectReferences(existing.References.Concat(input), combined);
            profiles[key] = new Profile(combined, combined, total,
                Math.Min(Math.Min(existing.Count > 1 ? existing.Quality : 1f, count > 1 ? quality : 1f), agreement))
            { References = merged, IndependentlyVerified = existing.IndependentlyVerified, PitchObservations = existing.PitchObservations };
        }
        else profiles[key] = new Profile(average, average, count, quality)
        { References = SelectReferences(input, average) };
        return true;
    }

    private static float[][] SelectReferences(IEnumerable<float[]> samples, float[] center)
    {
        var selected = new List<float[]>(MaxReferences);
        foreach (var sample in samples.Where(sample => Similarity(center, sample) >= 0.60f))
        {
            if (selected.Count == MaxReferences) break;
            if (selected.All(prior => Similarity(prior, sample) < 0.995f)) selected.Add(sample);
        }
        return selected.Count == 0 ? [center] : selected.ToArray();
    }

    // Only an existing automatic bank can be verified, using an independent labelled
    // turn scored against the bank before the turn is enrolled.
    public bool VerifyIndependent(string name, float[] vector, GtaReferenceSpeakerBank baseline)
    {
        if (GtaCharacterCatalog.MatchSpeaker(name) != name ||
            !profiles.TryGetValue(name, out var profile) || profile.IndependentlyVerified ||
            Normalize(vector) is not { } normalized ||
            Match(normalized)?.Name != name ||
            baseline.Match(normalized, supplemental: this)?.Name != name ||
            baseline.Conflicts(name, normalized, 0.82f) || Conflicts(name, normalized, 0.82f))
            return false;
        profiles[name] = profile with { IndependentlyVerified = true };
        return true;
    }

    public bool RecordPitch(string name, float hz)
    {
        if (!profiles.TryGetValue(name, out var profile) || !profile.IndependentlyVerified ||
            !float.IsFinite(hz) || hz is < 65 or > 400 || profile.PitchObservations.Length >= 5) return false;
        profiles[name] = profile with { PitchObservations = [.. profile.PitchObservations, hz] };
        return true;
    }

    public bool Forget(string name) =>
        GtaCharacterCatalog.MatchSpeaker(name) is { } key && profiles.Remove(key);

    public void Save(string path, string modelHash, bool preservePrevious = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(new StoredBank(3, modelHash, profiles)));
            SpeakerProfileRecovery.Commit(temporary, path, preservePrevious);
        }
        finally { File.Delete(temporary); }
    }

    public SpeakerIdentityResult? Match(float[] input, bool allowRefinement = false, long nowMs = 0,
        GtaReferenceSpeakerBank? supplemental = null, Action<string, float?, float?>? observe = null)
    {
        if (Normalize(input) is not { } vector)
        {
            observe?.Invoke("invalid_embedding", null, null);
            return null;
        }
        string? name = null;
        float first = -1, second = -1;
        var candidates = supplemental is null ? profiles.Keys.AsEnumerable() : profiles.Keys.Union(supplemental.profiles.Keys);
        foreach (var candidate in candidates)
        {
            var score = Math.Max(Score(profiles.GetValueOrDefault(candidate), vector),
                Score(supplemental?.profiles.GetValueOrDefault(candidate), vector));
            if (score > first)
            {
                second = first;
                first = score;
                name = candidate;
            }
            else second = Math.Max(second, score);
        }
        var outcome = name is null ? "no_profile" : first < 0.90f ? "low_score" :
            first - second < 0.08f ? "close_candidate" : "matched";
        observe?.Invoke(outcome, name is null ? null : first, second < -0.99f ? null : second);
        if (outcome != "matched" || name is null)
        {
            if (allowRefinement) ResetContinuity();
            return null;
        }
        if (allowRefinement && profiles.ContainsKey(name)) Refine(name, vector, first, second, nowMs);
        return new SpeakerIdentityResult(name, SpeakerIdentitySource.VoiceEmbedding, first, FromReferenceBank: true);
    }

    private static float Score(Profile? profile, float[] vector)
    {
        if (profile is null || vector.Length != profile.Vector.Length) return -1f;
        var score = Similarity(vector, profile.Vector);
        foreach (var reference in profile.References)
            score = Math.Max(score, Similarity(vector, reference));
        return score;
    }

    internal bool Conflicts(string name, float[] vector, float cutoff) =>
        profiles.Any(pair => pair.Key != name && Score(pair.Value, vector) >= cutoff);

    private string? lastConfirmed;

    public void ResetContinuity()
    {
        if (lastConfirmed is { } key && refinement.TryGetValue(key, out var state))
            refinement[key] = (0, state.LastUpdate);
        lastConfirmed = null;
    }

    private void Refine(string name, float[] vector, float first, float second, long nowMs)
    {
        var profile = profiles[name];
        if (lastConfirmed != name) ResetContinuity();
        if (profile.Count < 3 || first < 0.97f || first - second < 0.13f ||
            Similarity(profile.Anchor, vector) < 0.97f)
        {
            ResetContinuity();
            return;
        }
        lastConfirmed = name;
        var (streak, lastUpdate) = refinement.GetValueOrDefault(name);
        streak++;
        if (streak < 3 || nowMs - lastUpdate < 60_000)
        {
            refinement[name] = (Math.Min(streak, 3), lastUpdate);
            return;
        }
        var updated = Blend(profile.Vector, vector, 0.03f);
        if (Similarity(profile.Anchor, updated) >= 0.98f)
        {
            profiles[name] = profile with { Vector = updated };
            Revision++;
        }
        refinement[name] = (0, nowMs);
    }

    private static float[] Blend(float[] left, float[] right, float weight)
    {
        var averaged = new float[left.Length];
        for (var i = 0; i < left.Length; i++) averaged[i] = (1 - weight) * left[i] + weight * right[i];
        return Normalize(averaged)!;
    }

    public static float Similarity(float[] left, float[] right)
    {
        if (left.Length != right.Length) return -1;
        var score = 0f;
        for (var i = 0; i < left.Length; i++) score += left[i] * right[i];
        return Math.Clamp(score, -1f, 1f);
    }

    public static float[]? Normalize(float[] vector)
    {
        if (vector.Length is < 16 or > 4096 || vector.Any(value => !float.IsFinite(value))) return null;
        var norm = Math.Sqrt(vector.Sum(value => (double)value * value));
        return norm > 1e-8 ? vector.Select(value => (float)(value / norm)).ToArray() : null;
    }
}
