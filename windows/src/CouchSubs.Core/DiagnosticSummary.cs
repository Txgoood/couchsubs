// SPDX-License-Identifier: AGPL-3.0-only
using System.Text.Json;

namespace CouchSubs.Core;

public static class DiagnosticSummary
{
    // Whitelist event names and categorical values. Never export free-form log fields.
    private static readonly HashSet<string> Events =
    [
        "subtitle.ocr", "subtitle.ocr_load", "subtitle.translate", "dubbing.synthesis",
        "dubbing.capture_to_request", "dubbing.playback_queue", "dubbing.translation_dropped",
        "dubbing.pc_queue_drop", "dubbing.pc_shortened", "dubbing.pc_shortening_failed",
        "speaker.assignment", "emotion.warmup", "emotion.inference", "emotion.gpu_status",
        "emotion.outcome", "diagnostics.events_dropped", "speaker.worker_rss_bytes"
    ];
    private static readonly HashSet<string> Sources =
    [
        "CPU", "DirectML", "base", "deep", "normal", "reduced", "ocr", "voice", "generic",
        "Computer", "Tv", "backlog", "expired_before_synthesis", "expired_after_synthesis",
        "approved", "probing", "unavailable", "initialization_failed", "parity_or_latency_failed",
        "low_confidence", "invalid_or_slow_gpu", "inference_failed", "warmup_failed"
    ];

    public static string FromLines(IEnumerable<string> lines, string version)
    {
        var records = new List<LiveDiagnostic>();
        int invalid = 0;
        foreach (var line in lines)
        {
            try
            {
                var item = JsonSerializer.Deserialize<LiveDiagnostic>(line);
                if (item.Event is null) { invalid++; continue; }
                if (Events.Contains(item.Event)) records.Add(item);
            }
            catch (JsonException) { invalid++; }
        }
        var metrics = records.GroupBy(x => new { x.Event, Source = x.Source is { } s && Sources.Contains(s) ? s : null })
            .Select(g =>
            {
                var times = g.Select(x => x.Milliseconds).OfType<double>().Where(v => double.IsFinite(v) && v >= 0).Order().ToArray();
                double? Percentile(double p) => times.Length == 0 ? null : times[(int)Math.Ceiling(p * times.Length) - 1];
                return new { g.Key.Event, g.Key.Source, Count = g.Count(), Timed = times.Length,
                    P50ms = Percentile(.5), P95ms = Percentile(.95), MaxMs = Percentile(1),
                    MeanConfidence = g.Select(x => x.Score).Where(x => x is >= 0 and <= 1).Average(),
                    UniqueCharacters = g.Select(x => x.Character).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().Count(),
                    MaxWorkerRssBytes = g.Key.Event == "speaker.worker_rss_bytes" ? g.Max(x => x.Samples) : null,
                    LostEvents = g.Key.Event == "diagnostics.events_dropped" ? g.Sum(x => (double)(x.Samples ?? 0)) : 0 };
            }).ToArray();
        return JsonSerializer.Serialize(new { Schema = 1, Version = version, InvalidRows = invalid, Metrics = metrics },
            new JsonSerializerOptions { WriteIndented = true });
    }

    public static string Read(string path, string version)
    {
        IEnumerable<string> Lines()
        {
            foreach (var file in new[] { path + ".previous", path })
            {
                if (!File.Exists(file)) continue;
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                while (reader.ReadLine() is { } line) yield return line;
            }
        }
        return FromLines(Lines(), version);
    }
}
