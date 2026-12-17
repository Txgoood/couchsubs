// SPDX-License-Identifier: AGPL-3.0-only
using CouchSubs.Core.Dubbing;

namespace CouchSubs.Shell;

/// <summary>
/// Deterministic, opt-in latency guard. Only metadata and a short-lived hash
/// are retained. Never pauses the PS5 stream or writes dialogue to disk.
/// </summary>
public sealed class SmartDubbingTimingPolicy
{
    public const long DuplicateWindowMs = 900;
    public const long MaxDialogueAgeMs = 3500;
    private readonly Queue<(int Key, long At)> recent = new();
    private int? lastFingerprint;
    private long lastAcceptedMs = -1;
    public int SuppressedDuplicates { get; private set; }
    public int DiscardedLateLines { get; private set; }

    public bool Accept(IReadOnlyList<SpokenLine> lines, long nowMs)
    {
        if (lines.Count == 0) return false;
        var hash = new HashCode();
        foreach (var line in lines)
        {
            // A confirmed new speaker cue can legitimately repeat the same words.
            hash.Add(line.OriginalTurn);
            hash.Add(line.NewTurn);
            hash.Add(line.DirectTurkish);
            if (line.DirectTurkish)
            {
                var words = string.Join(' ', line.Turkish.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                hash.Add(words.TrimEnd('.', '…', ','), StringComparer.OrdinalIgnoreCase);
                hash.Add(line.Speaker?.Trim(), StringComparer.OrdinalIgnoreCase);
                continue;
            }
            hash.Add(line.English.Trim(), StringComparer.OrdinalIgnoreCase);
            hash.Add(line.Turkish.Trim(), StringComparer.OrdinalIgnoreCase);
            hash.Add(line.Speaker?.Trim(), StringComparer.OrdinalIgnoreCase);
        }
        var fingerprint = hash.ToHashCode();
        if (lines.All(l => l.DirectTurkish))
        {
            while (recent.TryPeek(out var first) && (nowMs < first.At || nowMs - first.At > DuplicateWindowMs))
                recent.Dequeue();
            if (recent.Any(entry => entry.Key == fingerprint))
            {
                SuppressedDuplicates++;
                return false;
            }
            if (recent.Count >= 12) recent.Dequeue();
            recent.Enqueue((fingerprint, nowMs));
            return true;
        }
        if (lastFingerprint == fingerprint && lastAcceptedMs >= 0 &&
            nowMs >= lastAcceptedMs && nowMs - lastAcceptedMs <= DuplicateWindowMs)
        {
            SuppressedDuplicates++;
            return false;
        }
        lastFingerprint = fingerprint;
        lastAcceptedMs = nowMs;
        return true;
    }

    public bool ShouldPlay(long submittedMs, long nowMs)
    {
        if (submittedMs < 0 || nowMs < submittedMs ||
            nowMs - submittedMs > MaxDialogueAgeMs)
        {
            DiscardedLateLines++;
            return false;
        }
        return true;
    }

    public void Reset()
    {
        recent.Clear();
        lastFingerprint = null;
        lastAcceptedMs = -1;
        SuppressedDuplicates = 0;
        DiscardedLateLines = 0;
    }
}
