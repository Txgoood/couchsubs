// SPDX-License-Identifier: AGPL-3.0-only
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using CouchSubs.Core.Dubbing;
using CouchSubs.Shell;

namespace CouchSubs.App.Services;

/// <summary>
/// Supervised, optional experimental speaker recognizer. Inference occurs
/// only inside the child CouchSubs.exe --speaker-worker process.
/// Audio callbacks enqueue bounded copies and never wait for inference.
/// </summary>
internal sealed class IsolatedSpeakerService : IAutomaticSpeakerDetector
{
    private string? profileNotice;
    private readonly Dictionary<string, float> acousticMatches = new(StringComparer.Ordinal);
    public (string Name, float Hz)? TakeAcousticMatch()
    {
        lock (gate)
        {
            if (acousticMatches.Count == 0) return null;
            var item = acousticMatches.First();
            acousticMatches.Remove(item.Key);
            return (item.Key, item.Value);
        }
    }
    public string? ProfileNotice => Volatile.Read(ref profileNotice);

    private void ReportProfileIssue(string? issue)
    {
        var message = issue switch
        {
            "profile_access_failed" => "Ses profili okunamadı. Dosya erişimi düzelene kadar bu profil için kayıt devre dışı.",
            "recovered_previous" => "Ses profili önceki yedekten okundu.",
            "quarantined_invalid" => "Bozuk veya uyumsuz ses profili ayrı dosyada saklandı.",
            _ => null
        };
        if (message is null) return;
        Volatile.Write(ref profileNotice, message);
        CouchSubs.Core.LiveDiagnostics.Record("speaker.profile_recovery", source: issue);
    }

    private static bool HasReferenceBank => File.Exists(AppPaths.GtaSpeakerReferences);
    public static bool ExplicitlyEnabled => HasReferenceBank ||
        string.Equals(Environment.GetEnvironmentVariable("COUCHSUBS_ENABLE_ISOLATED_SPEAKER"), "1", StringComparison.Ordinal);
    private readonly object gate = new();
    private Channel<Packet>? queue;
    private CancellationTokenSource? shutdown;
    private Process? process;
    private Task? task;
    private SpeakerIdentityResult latest = new(null, SpeakerIdentitySource.Uncertain, 0);
    private long latestAt;
    private OriginalEmotionResult? originalEmotion;
    public OriginalEmotionResult? OriginalEmotionFor(string character, int turn, long now)
    {
        lock (gate)
            return subtitle.Name == character && subtitle.Utterance == turn &&
                originalEmotion is { } value && OriginalEmotionPolicy.Current(value, scope, character, turn, now) ? value : null;
    }
    private string game = "Genel";
    private long scope;
    private bool external;
    private (string? Name, int Utterance, long At) subtitle;
    private long sequence;
    private long lastCaptureReport;
    private long lastVadReport;
    private int capturedPackets, voicedPackets, labelledPackets;
    public bool BuiltInAvailable => ExplicitlyEnabled;

    public void ConfigureExternalSource(bool enabled)
    {
        lock (gate)
        {
            originalEmotion = null;
            external = enabled;
            subtitle = default;
            lastCaptureReport = Environment.TickCount64;
            capturedPackets = voicedPackets = labelledPackets = 0;
        }
    }

    public void ObserveSubtitle(string? speaker, int utterance, long now)
    {
        lock (gate)
        {
            if (speaker is not null && speaker != subtitle.Name) latestAt = 0;
            if (subtitle.Name != speaker || subtitle.Utterance != utterance) originalEmotion = null;
            subtitle = (speaker, utterance, now);
        }
    }
    private readonly Queue<Packet> edits = new();
    private readonly record struct Packet(byte[]? Pcm, int Channels, int Rate, bool Speech,
        string Game, string? RenameFrom = null, string? RenameTo = null,
        bool ForgetGame = false, string? ForgetSpeaker = null, long Scope = 0,
        string? Label = null, int Utterance = 0, long Sequence = 0);

    public void ConfigureGame(string name)
    {
        var selected = GameSpeakerMemory.NormalizeGame(name);
        lock (gate)
        {
            originalEmotion = null;
            game = selected;
            acousticMatches.Clear();
            subtitle = default;
            scope++;
            latest = new(null, SpeakerIdentitySource.Uncertain, 0);
            latestAt = 0;
        }
    }

    public void RenameSpeaker(string oldName, string newName)
    {
        if (oldName.Length is < 1 or > 64 || newName.Length is < 1 or > 64) return;
        lock (gate)
            QueueEdit(new Packet(null, 0, 0, false, game, oldName, newName));
    }

    public void ForgetSpeaker(string name)
    {
        if (name.Length is < 1 or > 64) return;
        lock (gate)
            QueueEdit(new Packet(null, 0, 0, false, game, ForgetSpeaker: name));
    }

    public void ForgetGame(string name)
    {
        lock (gate)
            QueueEdit(new Packet(null, 0, 0, false,
                GameSpeakerMemory.NormalizeGame(name), ForgetGame: true));
    }
    // Control messages are never evicted by the bounded realtime PCM queue.
    private void QueueEdit(Packet edit)
    {
        edits.Enqueue(edit);
        scope++;
        latestAt = 0;
        queue?.Writer.TryWrite(default);
    }

    public SpeakerIdentityResult Latest
    {
        get
        {
            lock (gate)
                return Environment.TickCount64 - latestAt < 1200
                    ? latest : new SpeakerIdentityResult(null, SpeakerIdentitySource.Uncertain, 0);
        }
    }

    public void Start()
    {
        lock (gate)
        {
            if ((!external && !ExplicitlyEnabled) || !SherpaSpeakerService.IsBundled) return;
            if (shutdown is not null) return;
            latest = new(null, SpeakerIdentitySource.Uncertain, 0);
            latestAt = 0;
            shutdown = new CancellationTokenSource();
            queue = Channel.CreateBounded<Packet>(new BoundedChannelOptions(4)
            {
                SingleReader = true, SingleWriter = false, FullMode = BoundedChannelFullMode.DropOldest
            });
            if (edits.Count != 0) queue.Writer.TryWrite(default);
            var token = shutdown.Token;
            var reader = queue.Reader;
            var isExternal = external;
            task = Task.Run(() => RunAsync(reader, isExternal, token));
        }
    }

    public Action<SpeechObservation> CapturePacket(short[] pcm, int channels, int rate)
    {
        var capturedAt = Environment.TickCount64;
        lock (gate)
        {
            var capturedScope = scope;
            var capturedSequence = ++sequence;
            var cue = capturedAt >= subtitle.At && capturedAt - subtitle.At <= 650 ? subtitle : default;
            return observation => Enqueue(pcm, channels, rate, observation, capturedAt, capturedScope,
                capturedSequence, cue.Name, cue.Utterance);
        }
    }

    public void Push(short[] pcm, int channels, int rate, bool speechConfirmed) =>
        Enqueue(pcm, channels, rate, new(speechConfirmed, null, null), Environment.TickCount64);

    private void Enqueue(short[] pcm, int channels, int rate, SpeechObservation observation, long capturedAt,
        long? expectedScope = null, long? capturedSequence = null, string? label = null, int utterance = 0)
    {
        if (channels is < 1 or > 2 ||
            (rate != 16000 && rate != 48000) || pcm.Length is < 1 or > 48000)
            return;
        var bytes = new byte[pcm.Length * sizeof(short)];
        Buffer.BlockCopy(pcm, 0, bytes, 0, bytes.Length);
        lock (gate)
        {
            if (expectedScope.HasValue && expectedScope.Value != scope || queue is null) return;
            if (!external && capturedAt >= subtitle.At && capturedAt - subtitle.At <= 650)
                (label, utterance) = (subtitle.Name, subtitle.Utterance);
            var speechConfirmed = observation.Voiced;
            if (external)
            {
                capturedPackets++;
                if (speechConfirmed) voicedPackets++;
                if (label is not null) labelledPackets++;
                var now = Environment.TickCount64;
                if (capturedAt - lastVadReport >= 200 && (label is not null || observation.Voiced))
                {
                    CouchSubs.Core.LiveDiagnostics.Record("speaker.vad", source: observation.Voiced ? "voice" : "no_voice",
                        score: observation.Score, rms: observation.Rms, tick: capturedAt, character: label, line: utterance);
                    lastVadReport = capturedAt;
                }
                if (now - lastCaptureReport >= 5000)
                {
                    CouchSubs.Core.LiveDiagnostics.Record("speaker.pxplay_capture", source: $"packets={capturedPackets};voiced={voicedPackets};labelled={labelledPackets}");
                    lastCaptureReport = now;
                    capturedPackets = voicedPackets = labelledPackets = 0;
                }
            }
            queue?.Writer.TryWrite(new Packet(bytes, channels, rate, speechConfirmed, game, Scope: scope,
                Label: label, Utterance: utterance, Sequence: capturedSequence ?? ++sequence));
        }
    }

    public void Stop()
    {
        CancellationTokenSource? cancel;
        Task? pending;
        Task cancellation;
        Process? child;
        lock (gate)
        {
            queue?.Writer.TryComplete();
            queue = null;
            cancel = shutdown;
            shutdown = null;
            pending = task;
            task = null;
            scope++;
            acousticMatches.Clear();
            originalEmotion = null;
            cancellation = cancel?.CancelAsync() ?? Task.CompletedTask;
            child = process;
            process = null;
            external = false;
            subtitle = default;
            latest = new(null, SpeakerIdentitySource.Uncertain, 0);
            latestAt = 0;
        }
        Kill(child);
        // Do not block UI or PS5 callback while the background worker ends.
        if (cancel is not null)
        {
            _ = Task.Run(async () =>
            {
                try { await Task.WhenAll(cancellation, pending ?? Task.CompletedTask).ConfigureAwait(false); }
                catch (Exception) { }
                cancel.Dispose();
            });
        }
    }

    private async Task RunAsync(ChannelReader<Packet> reader, bool external, CancellationToken token)
    {
        // A worker finishing after a restart must never trip the new session's breaker.
        var breaker = new SpeakerWorkerCircuitBreaker();
        var tryGpu = external || HasReferenceBank;
        await RunWorkerAsync(reader, token, external, breaker, allowGpu: tryGpu).ConfigureAwait(false);
        if (tryGpu && !token.IsCancellationRequested && breaker.CanSend)
        {
            lock (gate) latestAt = 0;
            await RunWorkerAsync(reader, token, external, breaker, allowGpu: false).ConfigureAwait(false);
        }
    }

    private async Task RunWorkerAsync(ChannelReader<Packet> reader, CancellationToken token, bool external, SpeakerWorkerCircuitBreaker breaker, bool allowGpu)
    {
        Process? child = null;
        try
        {
            if (token.IsCancellationRequested || !breaker.CanSend) return;
            var exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe)) return;
            child = new Process
            {
                StartInfo = new ProcessStartInfo(exe, "--speaker-worker")
                {
                    UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardInput = true, RedirectStandardOutput = true,
                    RedirectStandardError = false
                }
            };
            if (external) child.StartInfo.Environment["COUCHSUBS_PXPLAY_SPEAKER"] = "1";
            if (!allowGpu) child.StartInfo.Environment["COUCHSUBS_DISABLE_SPEAKER_DIRECTML"] = "1";
            if (!child.Start()) { breaker.ReportFailure(); return; }
            lock (gate)
            {
                if (token.IsCancellationRequested) return;
                process = child;
            }
            using (var startup = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                startup.CancelAfter(SpeakerWorkerProtocol.StartupTimeout);
                var hello = await child.StandardOutput.ReadLineAsync(startup.Token).ConfigureAwait(false);
                if (hello is null || !SpeakerWorkerProtocol.TryReadStatus(Encoding.UTF8.GetBytes(hello), out var health, startupInventory: true) ||
                    !health.Ready) { breaker.ReportFailure(); return; }
                ReportProfileIssue(health.ProfileIssue);
                using var details = JsonDocument.Parse(hello);
                foreach (var (field, provider) in new[] { ("cpuWarmupMs", "CPU"), ("gpuWarmupMs", "DirectML") })
                    if (details.RootElement.TryGetProperty(field, out var warm) && warm.ValueKind == JsonValueKind.Number &&
                        warm.TryGetDouble(out var ms) && double.IsFinite(ms) && ms >= 0)
                        CouchSubs.Core.LiveDiagnostics.Record("emotion.warmup", ms, provider);
                if (details.RootElement.TryGetProperty("workerRssBytes", out var rss) && rss.ValueKind == JsonValueKind.Number &&
                    rss.TryGetInt64(out var bytes) && bytes > 0)
                    CouchSubs.Core.LiveDiagnostics.Record("speaker.worker_rss_bytes", samples: bytes);
                if (details.RootElement.TryGetProperty("directMlDeviceIndex", out var gpuIndex) &&
                    gpuIndex.ValueKind == JsonValueKind.Number && gpuIndex.TryGetInt32(out var index))
                {
                    var adapter = details.RootElement.TryGetProperty("directMlAdapter", out var gpuName) &&
                        gpuName.ValueKind == JsonValueKind.String ? gpuName.GetString() : null;
                    CouchSubs.Core.LiveDiagnostics.Record("speaker.directml_adapter_selected", source: adapter, samples: index);
                }
                if (external)
                {
                    if (details.RootElement.TryGetProperty("profiles", out var profiles))
                    {
                        CouchSubs.Core.LiveDiagnostics.Record("speaker.profile_inventory", samples: profiles.GetArrayLength());
                        foreach (var entry in profiles.EnumerateArray())
                            CouchSubs.Core.LiveDiagnostics.Record("speaker.profile_count", character: entry.GetProperty("name").GetString(),
                                samples: entry.GetProperty("count").GetInt64());
                    }
                }
            }
            while (!token.IsCancellationRequested && breaker.CanSend &&
                   await reader.WaitToReadAsync(token).ConfigureAwait(false))
            {
                Packet frame;
                bool edit;
                lock (gate)
                {
                    if (token.IsCancellationRequested) break;
                    edit = edits.TryPeek(out frame);
                    if (!edit && (!reader.TryRead(out frame) || frame.Scope != scope || frame.Pcm is null))
                        continue;
                }
                try
                {
                    var line = JsonSerializer.Serialize(new
                    {
                        pcm = frame.Pcm is null ? null : Convert.ToBase64String(frame.Pcm),
                        game = frame.Game,
                        renameFrom = frame.RenameFrom,
                        renameTo = frame.RenameTo,
                        forgetGame = frame.ForgetGame,
                        forgetSpeaker = frame.ForgetSpeaker,
                        channels = frame.Channels,
                        rate = frame.Rate,
                        speech = frame.Speech,
                        label = frame.Label,
                        utterance = frame.Utterance,
                        sequence = frame.Sequence,
                        scope = frame.Scope
                    });
                    await child.StandardInput.WriteLineAsync(line.AsMemory(), token).ConfigureAwait(false);
                    await child.StandardInput.FlushAsync(token).ConfigureAwait(false);
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                    timeout.CancelAfter(SpeakerWorkerProtocol.ResponseTimeout);
                    var response = await child.StandardOutput.ReadLineAsync(timeout.Token).ConfigureAwait(false);
                    if (response is null || !SpeakerWorkerProtocol.TryReadStatus(Encoding.UTF8.GetBytes(response), out var state) ||
                        !state.Ready) { breaker.ReportFailure(); break; }
                    ReportProfileIssue(state.ProfileIssue);
                    if (edit)
                    {
                        using var editReply = JsonDocument.Parse(response);
                        if (editReply.RootElement.TryGetProperty("resetCharacter", out var resetName) &&
                            editReply.RootElement.TryGetProperty("resetSaved", out var resetSaved))
                            CouchSubs.Core.LiveDiagnostics.Record("speaker.enrollment",
                                source: resetSaved.ValueKind == JsonValueKind.True ? "automatic_reset" : "profile_write_failed",
                                character: resetName.GetString(), samples: 0);
                        lock (gate)
                        {
                            if (token.IsCancellationRequested) break;
                            edits.Dequeue();
                        }
                        breaker.ReportSuccess();
                        continue;
                    }
                    using var document = JsonDocument.Parse(response);
                    var reply = document.RootElement;
                    if (reply.TryGetProperty("emotionAdmission", out var admission) && admission.ValueKind == JsonValueKind.String &&
                        reply.TryGetProperty("emotionSamples", out var samples) && samples.TryGetInt32(out var sampleCount))
                        CouchSubs.Core.LiveDiagnostics.Record("emotion.admission", sampleCount / 16d, admission.GetString());
                    // Report every attempt and completion, including rejected or stale inference.
                    if (reply.TryGetProperty("emotionOffer", out var offer) && offer.ValueKind == JsonValueKind.String)
                        CouchSubs.Core.LiveDiagnostics.Record("emotion.offer", source: offer.GetString());
                    if (reply.TryGetProperty("emotionOutcome", out var outcome) && outcome.ValueKind == JsonValueKind.String)
                        CouchSubs.Core.LiveDiagnostics.Record("emotion.outcome", source: outcome.GetString());
                    if (reply.TryGetProperty("emotionCpuMs", out var cpuTime) && cpuTime.ValueKind == JsonValueKind.Number && cpuTime.TryGetDouble(out var cpuMs))
                        CouchSubs.Core.LiveDiagnostics.Record("emotion.inference", cpuMs, "CPU");
                    if (reply.TryGetProperty("emotionGpuMs", out var gpuTime) && gpuTime.ValueKind == JsonValueKind.Number && gpuTime.TryGetDouble(out var gpuMs))
                        CouchSubs.Core.LiveDiagnostics.Record("emotion.inference", gpuMs, "DirectML");
                    if (reply.TryGetProperty("emotionGpuStatus", out var gpuStatus) && gpuStatus.ValueKind == JsonValueKind.String)
                        CouchSubs.Core.LiveDiagnostics.Record("emotion.gpu_status", source: gpuStatus.GetString());
                    if (reply.TryGetProperty("emotionResult", out var emotion) && emotion.ValueKind == JsonValueKind.Object &&
                        emotion.TryGetProperty("Character", out var ec) && ec.ValueKind == JsonValueKind.String &&
                        emotion.TryGetProperty("Emotion", out var ee) && ee.ValueKind == JsonValueKind.String &&
                        emotion.TryGetProperty("Score", out var es) && es.TryGetSingle(out var confidenceScore) &&
                        emotion.TryGetProperty("Utterance", out var eu) && eu.TryGetInt32(out var emotionTurn))
                    {
                        lock (gate)
                            if (frame.Scope == scope && !token.IsCancellationRequested &&
                                subtitle.Name == ec.GetString() && subtitle.Utterance == emotionTurn)
                            {
                                if (emotion.TryGetProperty("At", out var at) && at.TryGetInt64(out var capturedAt) &&
                                    emotion.TryGetProperty("Scope", out var sc) && sc.TryGetInt64(out var resultScope) &&
                                    ec.GetString() is { } character && ee.GetString() is { } mood)
                                {
                                    var value = new OriginalEmotionResult(character, emotionTurn, resultScope, mood, confidenceScore, capturedAt);
                                    if (OriginalEmotionPolicy.Current(value, scope, character, emotionTurn, Environment.TickCount64))
                                        originalEmotion = value;
                                }
                                CouchSubs.Core.LiveDiagnostics.Record("speaker.original_emotion", source: ee.GetString(), score: confidenceScore, character: ec.GetString());

                            }
                    }
                    if (reply.TryGetProperty("pitchCharacter", out var pc) && pc.ValueKind == JsonValueKind.String &&
                        reply.TryGetProperty("characterPitch", out var hz) && hz.ValueKind == JsonValueKind.Number && hz.TryGetSingle(out var pitch) &&
                        GtaCharacterCatalog.MatchSpeaker(pc.GetString() ?? "") is { } key)
                    {
                        lock (gate) if (frame.Scope == scope && !token.IsCancellationRequested) acousticMatches[key] = pitch;
                    }
                    if (reply.TryGetProperty("matchStatus", out var reason) && reason.ValueKind == JsonValueKind.String)
                    {
                        float? ReadScore(string key) => reply.TryGetProperty(key, out var field) &&
                            field.ValueKind == JsonValueKind.Number && field.TryGetSingle(out var value) ? value : null;
                        CouchSubs.Core.LiveDiagnostics.Record("speaker.match", source: reason.GetString(), score: ReadScore("best"),
                            runnerUp: ReadScore("runnerUp"));
                    }
                    if (reply.TryGetProperty("enrollmentStatus", out var enrollment) && enrollment.ValueKind == JsonValueKind.String)
                    {
                        var pendingSamples = reply.TryGetProperty("pendingSamples", out var pending) &&
                            pending.ValueKind == JsonValueKind.Number && pending.TryGetInt32(out var number) ? (long?)number : null;
                        CouchSubs.Core.LiveDiagnostics.Record("speaker.enrollment", source: enrollment.GetString(), samples: pendingSamples,
                            character: reply.GetProperty("learnedCharacter").GetString(),
                            milliseconds: reply.GetProperty("windowMs").GetDouble(),
                            boundary: reply.GetProperty("windowEnd").GetString());
                    }
                    var referenceSamples = reply.TryGetProperty("referenceSamples", out var count) && count.ValueKind == JsonValueKind.Number && count.TryGetInt64(out var total)
                        ? (long?)total : null;
                    var backend = reply.TryGetProperty("backend", out var provider) && provider.ValueKind == JsonValueKind.String && provider.GetString() == "DirectML" ? "DirectML" : "CPU";
                    if (reply.TryGetProperty("inferenceMs", out var elapsed) && elapsed.ValueKind == JsonValueKind.Number && elapsed.TryGetDouble(out var duration))
                        CouchSubs.Core.LiveDiagnostics.Record("speaker.inference", duration, backend, samples: referenceSamples);
                    if (reply.TryGetProperty("learnedSamples", out var learned) && learned.ValueKind == JsonValueKind.Number && learned.TryGetInt64(out var added))
                        CouchSubs.Core.LiveDiagnostics.Record("speaker.learned", source: "ocr+voice", samples: added,
                            character: reply.GetProperty("learnedCharacter").GetString());
                    if (document.RootElement.TryGetProperty("speaker", out var speaker) &&
                        speaker.ValueKind == JsonValueKind.String &&
                        document.RootElement.TryGetProperty("confidence", out var score) &&
                        score.TryGetSingle(out var confidence) && confidence is >= 0.83f and <= 1f)
                    {
                        var name = speaker.GetString();
                        if (name is { Length: > 0 and <= 64 })
                        {
                            lock (gate)
                            {
                                if (frame.Scope == scope && !token.IsCancellationRequested)
                                {
                                    var reference = document.RootElement.TryGetProperty("reference", out var flag) &&
                                        flag.ValueKind == JsonValueKind.True;
                                    latest = new SpeakerIdentityResult(name, SpeakerIdentitySource.VoiceEmbedding, confidence, reference, backend, referenceSamples);
                                    latestAt = Environment.TickCount64;
                                }
                            }
                        }
                    }
                    if (document.RootElement.TryGetProperty("confidence", out var observation) &&
                        observation.ValueKind == JsonValueKind.Number &&
                        speaker.ValueKind != JsonValueKind.String)
                    {
                        lock (gate)
                            if (frame.Scope == scope) latestAt = 0;
                    }
                    breaker.ReportSuccess();
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    breaker.ReportFailure();
                    break; // Nonresponsive child is never reused.
                }
                catch (Exception) { breaker.ReportFailure(); break; }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception) { breaker.ReportFailure(); }
        finally
        {
            Kill(child);
            lock (gate)
            {
                if (ReferenceEquals(process, child)) process = null;
            }
        }
    }

    private static void Kill(Process? child)
    {
        if (child is null) return;
        try { if (!child.HasExited) child.Kill(entireProcessTree: true); }
        catch (Exception) { }
        try { child.Dispose(); }
        catch (Exception) { }
    }
}
