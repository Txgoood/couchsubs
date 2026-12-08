// SPDX-License-Identifier: AGPL-3.0-only
using System.IO;
using System.Text.Json;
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
    private Task<OriginalEmotionResult?>? running;
    private long epoch;
    private long offeredAt;
    private long offeredEpoch;
    private (string Name, int Turn, long Scope)? offered;
    private bool failed;

    private LocalEmotionWorker(InferenceSession session, string[] labels)
    { this.session = session; this.labels = labels; }

    public static LocalEmotionWorker? TryOpen()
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
            return new LocalEmotionWorker(session, labels);
        }
        catch (Exception) { session?.Dispose(); return null; }
    }

    public void Offer(ReadOnlySpan<float> pcm, string name, int turn, long scope)
    {
        if (failed || running is not null || offered == (name, turn, scope)) return;
        var input = OriginalEmotionPolicy.Normalize(pcm);
        if (input is null) return;
        offered = (name, turn, scope);
        offeredAt = Environment.TickCount64;
        offeredEpoch = epoch;
        var capturedAt = offeredAt;
        running = Task.Run(() =>
        {
            using var output = session.Run([NamedOnnxValue.CreateFromTensor("input_values",
                new DenseTensor<float>(input, new[] { 1, input.Length }))]);
            var logits = output.First(item => item.Name == "logits").AsTensor<float>().ToArray();
            return OriginalEmotionPolicy.Select(name, turn, scope, labels, logits, capturedAt);
        });
    }

    public OriginalEmotionResult? Take(long scope, string? character, int turn)
    {
        if (running is not { IsCompleted: true } task) return null;
        running = null;
        if (!task.IsCompletedSuccessfully) { _ = task.Exception; failed = true; return null; }
        var result = task.Result;
        return offeredEpoch == epoch && result is not null &&
            OriginalEmotionPolicy.Current(result, scope, character, turn, Environment.TickCount64) ? result : null;
    }

    public void Reset() { epoch++; offered = null; }
    public void Dispose()
    {
        if (running is { } task) _ = task.ContinueWith(t => { _ = t.Exception; session.Dispose(); }, TaskScheduler.Default);
        else session.Dispose();
    }
}
