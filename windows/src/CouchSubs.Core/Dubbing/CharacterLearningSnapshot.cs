// SPDX-License-Identifier: AGPL-3.0-only
using System.Text.Json;

namespace CouchSubs.Core.Dubbing;

public sealed record CharacterLearningInfo(long AutomaticCount, long ManualCount, int PendingCount, int Target, float? Quality, string? LastStatus, bool Verified = false)
{
    public int Progress => AutomaticCount > 0 ? 100 : Math.Clamp(PendingCount * 100 / Math.Max(1, Target), 0, 99);
    public string Status => AutomaticCount > 0 ? (Verified ? "Doğrulandı" : "Profil hazır · doğrulanmadı") : PendingCount > 0 ? $"Öğreniyor · %{Progress}" : "Bekliyor";
    public string Color => AutomaticCount > 0 ? (Verified ? "#FF22C55E" : "#FF60A5FA") : PendingCount > 0 ? "#FFF59E0B" : "#FF94A3B8";
}

public sealed class CharacterLearningSnapshot
{
    private readonly Dictionary<string, (long Count, float? Quality)> manual = new(StringComparer.Ordinal);
    private readonly HashSet<string> verified = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (long Count, float? Quality)> automatic = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (int Count, int Target, string Status)> pending = new(StringComparer.Ordinal);
    public List<LiveDiagnostic> Events { get; } = [];
    public Dictionary<string, LiveDiagnostic> OriginalEmotions { get; } = new(StringComparer.Ordinal);
    public bool ReadError { get; private set; }
    public CharacterLearningInfo For(string? key)
    {
        if (key is null) return new(0, 0, 0, 5, null, null);
        var a = automatic.GetValueOrDefault(key);
        var m = manual.GetValueOrDefault(key);
        var p = pending.GetValueOrDefault(key);
        return new(a.Count, m.Count, p.Count, p.Target == 0 ? 5 : p.Target, a.Count > 0 ? a.Quality : m.Quality, p.Status, a.Count > 0 && verified.Contains(key));
    }

    public static CharacterLearningSnapshot Read(string referencePath, string logPath)
    {
        var snapshot = new CharacterLearningSnapshot();
        snapshot.ReadBank(referencePath, snapshot.manual);
        snapshot.ReadBank(referencePath + ".pxplay", snapshot.automatic);
        // Log counters are recent observations, not persisted profiles or proof of recognition.
        snapshot.ReadLog(logPath + ".previous");
        snapshot.ReadLog(logPath);
        snapshot.Events.Reverse();
        return snapshot;
    }

    private void ReadBank(string path, Dictionary<string, (long Count, float? Quality)> target)
    {
        try
        {
            if (!File.Exists(path)) return;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > GtaReferenceSpeakerBank.MaxFileBytes) { ReadError = true; return; }
            using var json = JsonDocument.Parse(stream);
            foreach (var item in json.RootElement.GetProperty("Profiles").EnumerateObject())
            {
                if (GtaCharacterCatalog.MatchSpeaker(item.Name) != item.Name ||
                    !item.Value.TryGetProperty("Count", out var count) || !count.TryGetInt64(out var n) || n <= 0) continue;
                float? quality = n > 1 && item.Value.TryGetProperty("Quality", out var q) && q.TryGetSingle(out var v) && v is >= 0 and <= 1 ? v : null;
                target[item.Name] = (n, quality);
                if (ReferenceEquals(target, automatic) && item.Value.TryGetProperty("IndependentlyVerified", out var confirmed) && confirmed.ValueKind == JsonValueKind.True) verified.Add(item.Name);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException)
        { ReadError = true; }
    }

    private void ReadLog(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > 4_000_000) { ReadError = true; return; }
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line)
            {
                LiveDiagnostic item;
                try { item = JsonSerializer.Deserialize<LiveDiagnostic>(line); }
                catch (JsonException) { continue; }
                if (item.Event == "speaker.original_emotion" && item.Character is { } emotionKey &&
                    GtaCharacterCatalog.MatchSpeaker(emotionKey) == emotionKey)
                    OriginalEmotions[emotionKey] = item;
                if (item.Event != "speaker.enrollment" || item.Character is not { } key ||
                    GtaCharacterCatalog.MatchSpeaker(key) != key || item.Source is not { } status) continue;
                var old = pending.GetValueOrDefault(key);
                var count = old.Count;
                var target = old.Target;
                if (status is "pending" or "pending_reset_voice_disagreement" or "short_pending" or "short_pending_reset")
                {
                    target = status.StartsWith("short_", StringComparison.Ordinal) ? 5 : 3;
                    count = (int)Math.Clamp(item.Samples ?? 0, 0, target);
                }
                else if (status is "promoted" or "short_promoted" or "profile_guard" or "profile_write_failed" or "automatic_reset") count = 0;
                pending[key] = (count, target, status);
                Events.Add(item);
                if (Events.Count > 500) Events.RemoveAt(0);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { ReadError = true; }
    }
}
