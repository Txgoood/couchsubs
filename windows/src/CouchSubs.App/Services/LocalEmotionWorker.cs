// SPDX-License-Identifier: AGPL-3.0-only
using System.IO;
using System.Text.Json;
using System.Diagnostics;
using CouchSubs.Translation;
using CouchSubs.Core.Dubbing;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace CouchSubs.App.Services;

/// <summary>Opt-in local Wav2Vec2 ONNX pilot. No model download, PCM storage or network request.
/// One inference in flight; stale results are discarded rather than delaying speaker recognition.</summary>
internal sealed class LocalEmotionWorker : IDisposable
{
    private readonly InferenceSession session;
    private readonly string[] labels;
    private InferenceSession? gpu;
    private readonly EmotionGpuPolicy policy = new();
    public string Backend { get; private set; } = "CPU";
    public double? CpuWarmupMs { get; private set; }
    public double? GpuWarmupMs { get; private set; }
    public double? CpuMs { get; private set; }
    public double? GpuMs { get; private set; }
    public string GpuStatus { get; private set; } = "unavailable";
    private Task<OriginalEmotionResult?>? running;
    private long epoch;
    private long offeredAt;
    private long offeredEpoch;
    private (string Name, int Turn, long Scope)? offered;
    private bool failed;
    private int attempts;
    private int previousSamples;
    private long firstOfferAt;
    private bool lowConfidence;
    public bool CompletedThisPacket { get; private set; }
    public string? LastOutcome { get; private set; }

    private LocalEmotionWorker(InferenceSession session, string[] labels)
    { this.session = session; this.labels = labels; }

    public static LocalEmotionWorker? TryOpen(bool allowGpu = false, int device = 0)
    {
        var path = Environment.GetEnvironmentVariable("COUCHSUBS_EMOTION_ONNX");
        if (string.IsNullOrWhiteSpace(path)) path = Path.Combine(AppContext.BaseDirectory, "emotion", "model.onnx");
        if (!File.Exists(path)) return null;
        InferenceSession? session = null;
        try
        {
            var configPath = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, "config.json");
            using var config = JsonDocument.Parse(File.ReadAllText(configPath));
            var map = config.RootElement.GetProperty("id2label");
            var labels = Enumerable.Range(0, map.EnumerateObject().Count())
                .Select(i => map.GetProperty(i.ToString()).GetString() ?? "").ToArray();
            if (labels.Length is < 5 or > 32) return null;
            using var options = new SessionOptions { IntraOpNumThreads = 1, InterOpNumThreads = 1 };
            session = new InferenceSession(path, options);
            if (session.InputMetadata.Count != 1 || !session.InputMetadata.ContainsKey("input_values") ||
                !session.OutputMetadata.ContainsKey("logits"))
            { session.Dispose(); return null; }
            var worker = new LocalEmotionWorker(session, labels);
            if (allowGpu && Environment.GetEnvironmentVariable("COUCHSUBS_DISABLE_EMOTION_DIRECTML") != "1")
            {
                try
                {
                    var (candidate, active, _) = OptionalGpuSessionFactory.Open(path, true, device);
                    if (active) { worker.gpu = candidate; worker.GpuStatus = "probing"; }
                    else candidate.Dispose();
                }
                catch (Exception) { worker.GpuStatus = "initialization_failed"; }
            }
            // Warm the same live input shape before announcing worker readiness.
            // Synthetic PCM is never used to approve provider parity or infer user emotion.
            try
            {
                var warm = Enumerable.Range(0, OriginalEmotionPolicy.MinimumSamples)
                    .Select(i => (float)(Math.Sin(i * .071) + .2 * Math.Sin(i * .13))).ToArray();
                Run(worker.session, warm, out var cpuWarm);
                worker.CpuWarmupMs = cpuWarm;
                if (worker.gpu is not null)
                    try
                    {
                        Run(worker.gpu, warm, out var gpuWarm);
                        worker.GpuWarmupMs = gpuWarm;
                    }
                    catch (Exception) { worker.DisableGpu("warmup_failed"); }
            }
            catch (Exception) { /* Real input retains the existing failure/fallback policy. */ }
            return worker;
        }
        catch (Exception) { session?.Dispose(); return null; }
    }

    public string Offer(ReadOnlySpan<float> pcm, string name, int turn, long scope)
    {
        if (failed) return "inference_disabled";
        if (running is not null) return "busy";
        var same = offered == (name, turn, scope);
        var now = Environment.TickCount64;
        if (same && !OriginalEmotionPolicy.CanRetry(attempts, previousSamples, pcm.Length,
                lowConfidence, firstOfferAt, now)) return "duplicate_turn";
        var input = OriginalEmotionPolicy.Normalize(pcm);
        if (input is null) return "invalid_pcm";
        if (!same) { attempts = 0; firstOfferAt = now; }
        attempts++;
        previousSamples = pcm.Length;
        lowConfidence = false;
        offered = (name, turn, scope);
        offeredAt = now;
        offeredEpoch = epoch;
        var capturedAt = offeredAt;
        running = Task.Run(() =>
        {
            var logits = Infer(input, name, turn, scope, capturedAt);
            return OriginalEmotionPolicy.Select(name, turn, scope, labels, logits, capturedAt);
        });
        return same ? "retry_submitted" : "submitted";
    }

    private static float[] Run(InferenceSession target, float[] input, out double ms)
    {
        var started = Stopwatch.GetTimestamp();
        using var output = target.Run([NamedOnnxValue.CreateFromTensor("input_values",
            new DenseTensor<float>(input, new[] { 1, input.Length }))]);
        var logits = output.First(item => item.Name == "logits").AsTensor<float>().ToArray();
        ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        return logits;
    }

    private void DisableGpu(string reason)
    {
        gpu?.Dispose(); gpu = null; GpuStatus = reason; Backend = "CPU";
    }

    private float[] Infer(float[] input, string name, int turn, long scope, long at)
    {
        CpuMs = GpuMs = null;
        if (gpu is not null)
        {
            try
            {
                var candidate = Run(gpu, input, out var gpuMs);
                GpuMs = gpuMs;
                if (policy.NeedsComparison)
                {
                    var baseline = Run(session, input, out var cpuMs);
                    CpuMs = cpuMs;
                    var a = OriginalEmotionPolicy.Select(name, turn, scope, labels, baseline, at);
                    var b = OriginalEmotionPolicy.Select(name, turn, scope, labels, candidate, at);
                    if (!policy.Compare(baseline, candidate, a, b, cpuMs, gpuMs))
                        DisableGpu("parity_or_latency_failed");
                    else GpuStatus = policy.Approved ? "approved" : "probing";
                    Backend = "CPU";
                    return baseline;
                }
                if (candidate.Length != labels.Length || candidate.Any(v => !float.IsFinite(v)) ||
                    !policy.ObserveGpu(gpuMs))
                    DisableGpu("invalid_or_slow_gpu");
                else { Backend = "DirectML"; return candidate; }
            }
            catch (Exception) { DisableGpu("inference_failed"); }
        }
        Backend = "CPU";
        var result = Run(session, input, out var duration);
        CpuMs = duration;
        return result;
    }

    public OriginalEmotionResult? Take(long scope, string? character, int turn)
    {
        CompletedThisPacket = false;
        LastOutcome = null;
        if (running is not { IsCompleted: true } task) return null;
        running = null;
        CompletedThisPacket = true;
        if (!task.IsCompletedSuccessfully) { _ = task.Exception; failed = true; LastOutcome = "inference_failed"; return null; }
        var result = task.Result;
        var now = Environment.TickCount64;
        if (offeredEpoch != epoch || offered != (character, turn, scope) ||
            now < offeredAt || now - offeredAt > 1500)
        { LastOutcome = "stale_turn"; return null; }
        if (result is null) { lowConfidence = true; LastOutcome = "low_confidence"; return null; }
        if (offeredEpoch != epoch || !OriginalEmotionPolicy.Current(result, scope, character, turn, Environment.TickCount64))
        { LastOutcome = "stale_turn"; return null; }
        LastOutcome = "accepted";
        return result;
    }

    public void Reset() { epoch++; offered = null; attempts = 0; lowConfidence = false; }
    public void Dispose()
    {
        if (running is { } task) _ = task.ContinueWith(t => { _ = t.Exception; gpu?.Dispose(); session.Dispose(); }, TaskScheduler.Default);
        else { gpu?.Dispose(); session.Dispose(); }
    }
}
