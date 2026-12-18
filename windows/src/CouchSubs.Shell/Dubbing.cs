// SPDX-License-Identifier: AGPL-3.0-only

using System.Diagnostics;
using System.Text.Json.Serialization;
using CouchSubs.Core;
using CouchSubs.Core.Dubbing;

namespace CouchSubs.Shell;

/// <summary>Dublajın nereden çalınacağı.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DubbingOutput>))]
public enum DubbingOutput
{
    /// <summary>TV uygulaması çalar; ses oyunun sesiyle aynı hoparlörden gelir.</summary>
    Tv,
    /// <summary>Bilgisayarın hoparlörü ya da kulaklığı.</summary>
    Computer,
    /// <summary>PS5 Agon ekranında; Türkçe ses bilgisayarın Windows ses çıkışından verilir.
    /// Monitörde duyulması için bilgisayarın ses çıkışı monitöre/hoparlöre fiziksel olarak yönlendirilmelidir.</summary>
    Agon,
    /// <summary>PS5 kablosuz kulaklık: PC sesi ancak kulaklık bilgisayardan ikinci ses akışı alabiliyorsa duyulur.</summary>
    Headset,
}

/// <summary>Seslendirme motoru.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DubbingEngine>))]
public enum DubbingEngine
{
    /// <summary>pocket-tts: doğal sesler, bir kez indirilir; işlemciye yük, cümle başına bir iki saniye.</summary>
    Natural,
    /// <summary>Windows'un kendi Türkçe sesi: indirme yok, anında konuşur, daha mekanik.</summary>
    Fast,
}

public enum DubbingEmotionMode { Off, Balanced, Cinematic, Acoustic, Neural }

/// <summary>Optional game audio speech activity engine; legacy/installed defaults preserved.</summary>
public enum SpeechDetectionEngine { Automatic, SileroOnnx, TextOnly }

public sealed record DubbingSettings
{
    public DubbingSettings WithBalancedTiming() => this with
    {
        SmartTiming = true, MultiSpeakerSafety = true,
        EmotionMode = DubbingEmotionMode.Balanced, ExpressiveSafety = true
    };

    public bool Enabled { get; init; }
    public string[] DirectTurkishCaptionGames { get; init; } = [];
    [JsonIgnore]
    public bool UsesDirectTurkishCaptions => (DirectTurkishCaptionGames ?? []).Contains(
        GameCastLibrary.Normalize(ActiveGame), StringComparer.OrdinalIgnoreCase);
    /// <summary>Experimental speaker embeddings for PS5 audio without subtitle names.</summary>
    public bool AutoSpeakerTracking { get; init; } = true;
    /// <summary>Protect against wrong anonymous speaker attribution during rapid interruptions.</summary>
    public bool InterruptionGuard { get; init; } = false;
    /// <summary>Opt-in conservative tracking for 3+ sequential anonymous speakers.
    /// Does not separate simultaneous voices.</summary>
    public bool MultiSpeakerSafety { get; init; } = false;
    /// <summary>Opt-in: ignore repeated OCR frames and discard too-late TTS.</summary>
    public bool SmartTiming { get; init; } = false;
    /// <summary>Opt-in conservative emotional continuity; defaults off to preserve old tags.</summary>
    public bool ExpressiveSafety { get; init; } = false;
    public SpeechDetectionEngine SpeechDetection { get; init; } = SpeechDetectionEngine.Automatic;
    /// <summary>Auto-create/select library only when a recognizable game title is observed.</summary>
    public bool AutoGameLibrary { get; init; } = true;
    /// <summary>Opt-in emotional speech. Never affects subtitle OCR or translation.</summary>
    public DubbingEmotionMode EmotionMode { get; init; } = DubbingEmotionMode.Balanced;
    public DubbingEngine Engine { get; init; } = DubbingEngine.Natural;
    public DubbingOutput Output { get; init; } = DubbingOutput.Tv;
    public string? PcAudioDeviceId { get; init; }
    public bool PcDuckPxPlay { get; init; }
    public int VodkaMixPercent { get; init; } = 20;
    /// <summary>Keep at least this percentage of PS5 game ambience while speaking (PULSE 3D mixer only).</summary>
    public int GameAtmospherePercent { get; init; } = 82;
    /// <summary>Turkish voice level on shared PULSE 3D output; other outputs are unaffected.</summary>
    public int TurkishVoicePercent { get; init; } = 85;
    /// <summary>Legacy by default: previous user audio settings are never reinterpreted.</summary>
    public AtmosphereMixMode AtmosphereMode { get; init; } = AtmosphereMixMode.Legacy;
    /// <summary>Geçerli oyunun sesleri; önceki sürümlerin Cast ayarıyla uyumludur.</summary>
    public VoiceCast Cast { get; init; } = new();
    /// <summary>Karakterler oyun adına göre ayrılır, oyun başına sınırsız giriş saklanabilir.</summary>
    public string ActiveGame { get; init; } = "Genel";
    public Dictionary<string, VoiceCast> GtaCatalogLegacyCasts { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public string[] DeletedGameLibraries { get; init; } = [];
    public Dictionary<string, VoiceCast> GameCasts { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Seslendirme motoru (gerçekte uygulamayla gelen pocket-tts, bkz. <see cref="PocketTtsServer"/>).</summary>
public interface ISpeechSynthesizer : IAsyncDisposable
{
    Task StartAsync(CancellationToken cancellationToken = default);
    Task<SpeechAudio> SynthesizeAsync(string text, Uri voice, CancellationToken cancellationToken = default);
}

/// <summary>Bilgisayardan ses çalar.</summary>
public interface IAudioOutput
{
    void Play(byte[] wav);
    void Stop();
}

/// <summary>İsteğe bağlı oyun+dublaj miks çıkışı; sıradan TV/PC modları bu arayüzü kullanmaz.</summary>
public readonly record struct DubbingAudioDevice(string Id, string Name);

public interface IPlaybackCompletion
{
    bool Finished { get; }
}

public interface IPcDubbingAudio : IAudioOutput
{
    IReadOnlyList<DubbingAudioDevice> Devices();
    void ConfigurePcOutput(string? deviceId, bool duckPxPlay, int vodkaPercent);
}

public readonly record struct SpeechObservation(bool Voiced, float? Score, float? Rms);

public interface INeuralSpeechDetector
{
    AiPerformanceSnapshot Statistics => default;
    bool Ready { get; }
    bool RecentSpeech { get; }
    void Start();
    void Push(short[] pcm, int channels, int rate);
    void Analyze(short[] pcm, int channels, int rate, Action<SpeechObservation> receive)
    {
        Push(pcm, channels, rate);
        receive(new(RecentSpeech, null, null));
    }
    void Stop();
}

/// <summary>Optional local speaker-embedding inference. Must never block the game-audio callback.</summary>
public interface IAutomaticSpeakerDetector
{
    bool BuiltInAvailable => true;
    string? ProfileNotice => null;
    (string Name, float Hz)? TakeAcousticMatch() => null;
    void ConfigureExternalSource(bool enabled) { }
    void ObserveSubtitle(string? speaker, int utterance, long now) { }
    OriginalEmotionResult? OriginalEmotionFor(string character, int turn, long now) => null;
    AiPerformanceSnapshot Statistics => default;
    SpeakerIdentityResult Latest { get; }
    void Start();
    void Push(short[] pcm, int channels, int rate, bool speechConfirmed);
    Action<SpeechObservation> CapturePacket(short[] pcm, int channels, int rate) =>
        observation => Push(pcm, channels, rate, observation.Voiced);
    void Stop();
    // Optional hooks; prior detectors and fake test services remain compatible.
    void ConfigureGame(string name) { }
    void RenameSpeaker(string oldName, string newName) { }
    void ForgetSpeaker(string name) { }
    void ForgetGame(string name) { }
}

public interface IGameAudioOutput : IAudioOutput, IDisposable
{
    void Start();
    void PushGameAudio(short[] pcm, int channels, int sampleRate);
    /// <summary>Optional bounded-buffer diagnostics; no PCM is exposed.</summary>
    GameAudioBufferStats AudioBufferStatistics => default;
    /// <summary>Optional pre-aligned 48kHz stereo frame + model dialogue stem; legacy outputs ignore stems.</summary>
    void PushSeparatedGameAudio(long frameId, float[] gamePcm, float[]? dialogueStem,
        float confidence, int ageMilliseconds, bool turkishDubActive) { }
    /// <summary>Optional mixer settings; existing implementations remain compatible.</summary>
    void SetAtmosphereMix(int keepGamePercent, int voicePercent) { }
    /// <summary>Optional spatial profile, ignored by legacy audio outputs.</summary>
    void SetAtmosphereMode(AtmosphereMixMode mode) { }
    /// <summary>Optional trusted speaker-location metadata, center fallback.</summary>
    void SetNextSpeechPosition(float pan, float confidence) { }
}

/// <summary>Dublaj modeli: kurulu mu, indir, seslerin dosyaları, motor oluştur.</summary>
public interface IDubbingModel
{
    bool IsInstalled { get; }
    long DownloadBytes { get; }
    Task DownloadAsync(IProgress<double> progress, CancellationToken cancellationToken);
    byte[] VoiceFile(DubbingVoice voice);
    ISpeechSynthesizer CreateSynthesizer();
}

/// <summary>
/// Çevrilen cümleleri sırayla seslendirir (Mac: Dubber.swift). Bir cümle çalarken sonraki hazırlanır; oyun konuşması
/// hızlıysa geride kalan eski cümleler atlanır ki ses altyazının çok gerisinde kalmasın.
/// </summary>
/// <summary>Yalnız sayaçlar ve süreler; ham oyun sesi veya diyalog metni tutulmaz.</summary>
public readonly record struct DubberTimingSnapshot(int DroppedLines, int InterruptedGenerations, int LastSynthesisMilliseconds, int PendingLines);

public sealed class Dubber(IDubbingModel model, IAudioOutput audio, Func<SubtitleServer> server, Func<int> serverPort, Action<Action> post)
    : IAsyncDisposable
{
    /// <summary>Bekleyen en çok cümle: fazlası eskiden başlayarak atlanır.</summary>
    public const int Backlog = 3;
    internal const int PcQueueBudgetMilliseconds = 3000;
    private const string PreviewText = "Merhaba, oyundaki karakterleri Türkçe seslendireceğim.";

    private readonly object gate = new();
    private readonly List<PendingSpeech> queue = [];
    private sealed record PendingSpeech(SpokenLine Line, DubbingVoice? Preview, long SubmittedMs, Func<bool>? CanStart);
    private sealed record ReadySpeech(SpeechAudio Audio, bool Preview, long SubmittedMs, long SynthesizedMs,
        SpokenLine Line, Func<bool>? CanStart, byte[]? PreparedWav, string? PreparedPath,
        DubbingVoice Voice, bool SourceEmotion, string? Tail, OriginalDelivery? Delivery);
    private bool preparingTail;
    private readonly Dictionary<(string Text, Uri Voice), (string Text, Uri Voice)> transitions = new();
    private (string Text, Uri Voice)? previousClip;
    private long previousClipTime;

    // Never play a prediction. Warm one exact cache key after a repeated sequence.
    private void ObserveClip(string text, Uri voice, int number, DialogueClips library)
    {
        lock (gate)
        {
            if (number != generation || disposed) return;
            var current = (text, voice);
            var now = Environment.TickCount64;
            if (previousClip is { } last && last != current && now - previousClipTime <= 12000)
            {
                if (transitions.Count >= 512) transitions.Clear();
                transitions[last] = current;
            }
            previousClip = current;
            previousClipTime = now;
            if (!transitions.TryGetValue(current, out var next) || clips.ContainsKey(next)) return;
            _ = Task.Run(() =>
            {
                var saved = library.Read(next.Text, Path.GetFileNameWithoutExtension(next.Voice.AbsolutePath));
                if (saved is null || saved.Samples.Length > 96000) return;
                lock (gate)
                    if (number == generation && !disposed && clips.Count < 32) clips.TryAdd(next, saved);
            });
        }
    }
    // Short clips only, scoped to the current session and exact engine input.
    private readonly Dictionary<(string Text, Uri Voice), SpeechAudio> clips = new();

    private async Task<SpeechAudio> GenerateAsync(ISpeechSynthesizer engine, string text, Uri voice,
        CancellationToken token, int number, bool direct)
    {
        token.ThrowIfCancellationRequested();
        if (direct && Engine == DubbingEngine.Natural && Dialogue is { } gta)
            ObserveClip(text, voice, number, gta.Clips);
        if (direct)
        {
            lock (gate)
                if (clips.TryGetValue((text, voice), out var cached))
                {
                    LiveDiagnostics.Record("dubbing.pc_cache_hit");
                    return cached;
                }
        }
        var library = Engine == DubbingEngine.Natural ? Dialogue?.Clips : null;
        var reference = Path.GetFileNameWithoutExtension(voice.AbsolutePath);
        if (library?.Read(text, reference) is { } saved)
        {
            LiveDiagnostics.Record("dubbing.pc_library_hit");
            return saved;
        }
        var raw = await engine.SynthesizeAsync(text, voice, token);
        if (library is not null && !token.IsCancellationRequested && number == Generation)
            _ = Task.Run(() => library.Save(text, reference, raw));
        if (direct && raw.Samples.Length is > 0 and <= 96000)
        {
            lock (gate)
                if (number == generation && !disposed)
                {
                    if (clips.Count >= 32) clips.Remove(clips.Keys.First());
                    clips[(text, voice)] = raw;
                }
        }
        return raw;
    }

    internal static int ClauseBoundary(string text)
    {
        if (text.Length < 50) return -1;
        for (int i = 19; i < Math.Min(52, text.Length - 20); i++)
            if (text[i] is ',' or '!' or '?' or ';' or ':' && text[i + 1] == ' ')
                return i + 1;
        return -1;
    }
    public string? LastPlaybackSummary { get { lock (gate) return lastPlaybackSummary; } }
    private string? lastPlaybackSummary;
    private readonly SmartDubbingTimingPolicy timingPolicy = new();
    private int lateLines;
    public GtaDialogue? Dialogue { get; init; }
    public bool SmartTiming { get; set; }
    public int LateLines => Volatile.Read(ref lateLines);
    public event Action<SpokenLine>? PlaybackStarted;
    public int SuppressedDuplicates { get { lock (gate) return timingPolicy.SuppressedDuplicates; } }
    private ISpeechSynthesizer? synthesizer;
    // Ses motorunun HTTP isteği bitmeden dispose edilmesini önler.
    // Prepare ve Next tarafından başlatılan TÜM ses işlemleri takip edilir.
    private int activeSynthOperations;
    private TaskCompletionSource? synthIdle;
    private CancellationTokenSource? activeLineCancellation;
    private sealed record PreparedSpeech(Task<ReadySpeech?> Task, long Deadline);
    private readonly Queue<PreparedSpeech> preparedDuringPlayback = new(2);
    private bool disposed;
    private bool working;
    private bool pcDialogueWorking;
    private int generation;
    private int droppedLines;
    private int interruptedGenerations;
    private bool finishingExpressiveLine;
    private int lastSynthesisMilliseconds;
    private readonly DubbingLatencyTracker latencyTracker = new();
    public (long Calls, double AverageMs, long PeakMs, long SlowCalls) SynthesisLatency =>
        latencyTracker.Snapshot();
    public DubberTimingSnapshot Timing
    {
        get
        {
            lock (gate)
                return new DubberTimingSnapshot(droppedLines, interruptedGenerations,
                    lastSynthesisMilliseconds, queue.Count);
        }
    }
    private int Generation { get { lock (gate) return generation; } }
    private SubtitleServer? publishedOn;

    private readonly EmotionContinuity emotions = new();
    private readonly ExpressiveDeliveryGuard expressiveGuard = new();
    private readonly ExpressiveTurnPlanner expressivePlanner = new();
    public GameProsodyMeter? Prosody { get; set; }
    public Func<string, int, long, OriginalEmotionResult?>? OriginalEmotionFor { get; set; }
    public INeuralSpeechDetector? NeuralSpeech { get; set; }
    public DubbingEmotionMode EmotionMode { get; set; } = DubbingEmotionMode.Balanced;
    public bool ExpressiveSafety { get; set; } = false;
    public bool FinishCurrentLine { get; init; }
    public DubbingEngine Engine { get; set; } = DubbingEngine.Natural;
    private VoiceCast cast = new();
    private int castScope;
    public VoiceCast Cast
    {
        get { lock (gate) return cast; }
        set { lock (gate) cast = value; }
    }
    public void SwitchCast(VoiceCast next)
    {
        Stop();
        lock (gate)
        {
            castScope++;
            cast = next;
        }
    }

    public DubbingOutput Output { get; set; } = DubbingOutput.Tv;
    /// <summary>Yeni bir karaktere ses verildi; ayarlara kaydedilir (arayüz iş parçacığında).</summary>
    public event Action<string, DubbingVoice>? VoiceAssigned;
    public event Action<string>? Failed;

    /// <summary>Model yüklenir, ilk cümle beklemesin.</summary>
    public void Prepare()
    {
        PublishVoices();
        _ = TrackSynth(async engine =>
        {
            try { await engine.StartAsync(); }
            catch (Exception error) { ReportFailure(error); }
        });
    }

    public void Speak(IReadOnlyList<SpokenLine> lines, Func<bool>? canStart = null)
    {
        if (lines.Count == 0) return;
        if (Dialogue is { } dialogue && lines[0].DirectTurkish)
            lines = lines.Select(l => l with { Turkish = dialogue.Correct(l.Turkish) }).ToArray();
        if ((FinishCurrentLine || SmartTiming) && lines.Count > 1) lines = JoinSameSpeaker(lines);
        if (lines[0].PlayBeforeMs is null && canStart?.Invoke() == false)
        {
            Interlocked.Add(ref lateLines, lines.Count);
            return;
        }
        lock (gate) if (disposed) return;
        PublishVoices();
        int number;
        lock (gate)
        {
            if (disposed) return;
            var submittedMs = Environment.TickCount64;
            if ((SmartTiming || FinishCurrentLine && lines[0].DirectTurkish) && !timingPolicy.Accept(lines, submittedMs))
                return;
            if (!FinishCurrentLine || !pcDialogueWorking)
            {
                droppedLines += queue.Count;
                queue.Clear();
            }
            if (FinishCurrentLine) PruneExpiredDirect(submittedMs);
            foreach (var line in lines) queue.Add(new(line, null, submittedMs, canStart));
            // Two extra slots only for a fresh burst of short direct replies.
            var limit = FinishCurrentLine && Output == DubbingOutput.Computer &&
                queue.All(p => p.Line.DirectTurkish && p.Line.Turkish.Length <= 32 &&
                    submittedMs - p.SubmittedMs <= 900) ? Backlog + 2 : Backlog;
            while (queue.Count > limit)
            {
                // Preserve the newest turn and keep playback in chronological order.
                var discard = FinishCurrentLine
                    ? queue.FindIndex(0, queue.Count - 1, pending =>
                        !IsQueuedLineCurrent(pending.Line, pending.SubmittedMs, pending.CanStart))
                    : 0;
                if (discard < 0)
                    discard = queue.FindIndex(0, queue.Count - 1, pending =>
                        pending.Line.Speaker is null && !pending.Line.NewTurn);
                if (discard < 0) discard = 0;
                if (FinishCurrentLine)
                    RecordPcDrop(queue[discard].Line, submittedMs - queue[discard].SubmittedMs, "backlog");
                queue.RemoveAt(discard);
                droppedLines++;
            }
            if (FinishCurrentLine && pcDialogueWorking)
            {
                if (finishingExpressiveLine) PrepareNext(generation);
                return;
            }
            if (finishingExpressiveLine) return;
            activeLineCancellation?.Cancel();
            if (working)
            {
                interruptedGenerations++;
                audio.Stop();
                server().StopSpeech();
            }
            working = true;
            pcDialogueWorking = FinishCurrentLine;
            // Sıra ile kuşak aynı kilit altında değişir; eski döngü yeni cümleyi alamaz.
            number = ++generation;
        }
        _ = Task.Run(() => RunAsync(number));
    }

    private static IReadOnlyList<SpokenLine> JoinSameSpeaker(IReadOnlyList<SpokenLine> lines)
    {
        var turns = new List<SpokenLine> { lines[0] };
        for (var i = 1; i < lines.Count; i++)
        {
            var line = lines[i];
            var current = turns[^1];
            if (line.NewTurn || !string.Equals(line.Speaker, current.Speaker, StringComparison.OrdinalIgnoreCase))
                turns.Add(line);
            else
                turns[^1] = current with
                {
                    English = $"{current.English} {line.English}",
                    Turkish = $"{current.Turkish} {line.Turkish}",
                    EstimatedSourceEndMs = line.EstimatedSourceEndMs ?? current.EstimatedSourceEndMs,
                    OriginalTurn = null,
                };
        }
        return turns;
    }

    /// <summary>Ayarlardaki "Dinle": deneme her zaman bilgisayardan çalar, kullanıcı o an bilgisayarın başında.</summary>
    public void Preview(DubbingVoice voice)
    {
        lock (gate) if (disposed) return;
        PublishVoices();
        int number;
        lock (gate)
        {
            if (disposed) return;
            Stop();
            queue.Add(new(new SpokenLine("Listen.", PreviewText), voice, Environment.TickCount64, null));
            working = true;
            number = ++generation;
        }
        _ = Task.Run(() => RunAsync(number));
    }

    public void Stop()
    {
        lock (gate)
        {
            activeLineCancellation?.Cancel();
            droppedLines += queue.Count;
            queue.Clear();
            preparedDuringPlayback.Clear();
            lastPlaybackSummary = null;
            working = false;
            pcDialogueWorking = false;
            finishingExpressiveLine = false;
            generation++;
            preparingTail = false;
            clips.Clear();
            previousClip = null;
            timingPolicy.Reset();
            expressiveGuard.Reset();
            expressivePlanner.Reset();
            emotions.Reset();
            audio.Stop();
            server().StopSpeech();
        }
    }

    public async ValueTask DisposeAsync()
    {
        Task waitForSynthesis;
        ISpeechSynthesizer? engine;
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            waitForSynthesis = activeSynthOperations == 0
                ? Task.CompletedTask
                : (synthIdle ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
            engine = synthesizer;
            synthesizer = null;
        }
        Stop();
        // Model hazırlama ve HTTP /tts istekleri bitmeden HttpClient kapatılamaz.
        await waitForSynthesis.ConfigureAwait(false);
        if (engine is not null) await engine.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Ses motoru oluşturma ve işlem sayma aynı kilit altında. Kapanırken yeni iş açılmaz.</summary>
    private Task<T> TrackSynth<T>(Func<ISpeechSynthesizer, Task<T>> work)
    {
        ISpeechSynthesizer engine;
        lock (gate)
        {
            if (disposed) return Task.FromResult(default(T)!);
            engine = synthesizer ??= model.CreateSynthesizer();
            activeSynthOperations++;
        }
        return Task.Run(async () =>
        {
            try { return await work(engine).ConfigureAwait(false); }
            finally { SynthesisFinished(); }
        });
    }

    private Task TrackSynth(Func<ISpeechSynthesizer, Task> work)
    {
        ISpeechSynthesizer engine;
        lock (gate)
        {
            if (disposed) return Task.CompletedTask;
            engine = synthesizer ??= model.CreateSynthesizer();
            activeSynthOperations++;
        }
        return Task.Run(async () =>
        {
            try { await work(engine).ConfigureAwait(false); }
            finally { SynthesisFinished(); }
        });
    }

    private void SynthesisFinished()
    {
        TaskCompletionSource? idle = null;
        lock (gate)
        {
            if (--activeSynthOperations == 0)
            {
                idle = synthIdle;
                synthIdle = null;
            }
        }
        idle?.TrySetResult();
    }

    private void ReportFailure(Exception error)
    {
        lock (gate) if (disposed) return;
        post(() =>
        {
            lock (gate) if (disposed) return;
            Failed?.Invoke(error.Message);
        });
    }

    private async Task RunAsync(int number)
    {
        var next = Next(number);
        while (next is not null)
        {
            var result = await next;
            // Bu arada yeni altyazı geldiyse eski cümle hiç çalınmaz.
            if (number != Generation) return;
            if (result is not { } ready) break;
            bool tooLate;
            lock (gate)
                tooLate = SmartTiming && !ready.Preview && !timingPolicy.ShouldPlay(
                    ready.Line.ObservedMs ?? ready.SubmittedMs, Environment.TickCount64);
            if (tooLate || !IsQueuedLineCurrent(ready.Line, ready.SubmittedMs, ready.CanStart))
            {
                Interlocked.Increment(ref lateLines);
                if (FinishCurrentLine && !ready.Preview)
                    RecordPcDrop(ready.Line, Environment.TickCount64 - ready.SubmittedMs, "expired_after_synthesis");
                lock (gate)
                {
                    if (number != generation) return;
                    next = TakePrepared() ?? Next(number);
                }
                continue;
            }
            var finishCurrent = !ready.Preview && (FinishCurrentLine ||
                ExpressiveSafety && Engine != DubbingEngine.Fast && EmotionMode != DubbingEmotionMode.Off);
            lock (gate)
            {
                if (number != generation) return;
                finishingExpressiveLine = finishCurrent;
                preparingTail = ready.Tail is not null;
                if (finishCurrent && FinishCurrentLine && !preparingTail)
                    PrepareNext(number);
            }
            // The ordinary path still prepares the next line during playback.
            next = finishCurrent ? null : Next(number);
            try
            {
                await PlayAsync(ready, ready.Preview ? DubbingOutput.Computer : Output, number);
            }
            catch (Exception error)
            {
                if (number == Generation) ReportFailure(error);
            }
            finally
            {
                lock (gate)
                {
                    if (number == generation)
                    {
                        preparingTail = false;
                        finishingExpressiveLine = false;
                        if (finishCurrent) next = TakePrepared();
                    }
                }
            }
            if (number != Generation) return;
            if (finishCurrent) next ??= Next(number);
        }
        lock (gate)
        {
            if (number != generation) return;
            if (queue.Count == 0) { working = pcDialogueWorking = false; return; }
        }
        // Bir cümle seslendirilemediyse sıradakilerle sürer.
        await RunAsync(number);
    }

    private static long PcDeadline(SpokenLine line, long submittedMs) =>
        Math.Min(line.PlayBeforeMs ?? long.MaxValue, submittedMs + PcQueueBudgetMilliseconds);

    private bool IsQueuedLineCurrent(SpokenLine line, long submittedMs, Func<bool>? canStart) =>
        FinishCurrentLine
            ? Environment.TickCount64 <= PcDeadline(line, submittedMs)
            : canStart?.Invoke() != false;

    private static void RecordPcDrop(SpokenLine line, long age, string reason) =>
        LiveDiagnostics.Record("dubbing.pc_queue_drop", age, reason,
            line: line.DiagnosticId ?? LiveDiagnostics.LineKey(line.Turkish));

    private static double PlaybackRateForBudget(double durationMs, long? nextTurnBudgetMs)
    {
        if (nextTurnBudgetMs is not { } budget || durationMs < 250 || budget >= durationMs)
            return 1;
        // A modest rate change can recover some time without removing spoken words.
        return Math.Clamp(durationMs / Math.Max(1, budget), 1, LiveDialogueFit.MaximumPlaybackRate);
    }

    // Called under gate. Expired or failed preparation is not a following turn:
    // it must not shorten the current line or take away its existing estimate grace.
    private long? FollowingPcDeadline(long now)
    {
        foreach (var prepared in preparedDuringPlayback)
            if (prepared.Deadline >= now && (!prepared.Task.IsCompleted ||
                prepared.Task.IsCompletedSuccessfully && prepared.Task.Result is not null))
                return prepared.Deadline;
        foreach (var pending in queue)
        {
            var deadline = PcDeadline(pending.Line, pending.SubmittedMs);
            if (deadline >= now) return deadline;
        }
        return null;
    }

    private void PruneExpiredDirect(long now)
    {
        for (var i = queue.Count - 1; i >= 0; i--)
        {
            var item = queue[i];
            if (!item.Line.DirectTurkish || now <= PcDeadline(item.Line, item.SubmittedMs)) continue;
            queue.RemoveAt(i);
            Interlocked.Increment(ref lateLines);
            RecordPcDrop(item.Line, now - item.SubmittedMs, "expired_before_synthesis");
        }
    }

    // Called with gate held, so the deadline belongs to the exact turn being dequeued.
    private void PrepareNext(int number)
    {
        if (preparingTail || preparedDuringPlayback.Count >= 2 || queue.Count == 0 ||
            disposed || generation != number || !finishingExpressiveLine) return;
        PruneExpiredDirect(Environment.TickCount64);
        if (queue.Count == 0) return;
        var pending = queue[0];
        var direct = Output == DubbingOutput.Computer && FinishCurrentLine && pending.Line.DirectTurkish;
        // A second slot may run only after the first synthesis has succeeded.
        // Never overlap two model calls or reorder a prepared reply.
        if (preparedDuringPlayback.TryPeek(out var first))
        {
            if (!direct || !first.Task.IsCompletedSuccessfully ||
                first.Task.Result is not { Line.DirectTurkish: true, Tail: null }) return;
            LiveDiagnostics.Record("dubbing.pc_second_slot");
        }
        if (Next(number) is not { } task) return;
        preparedDuringPlayback.Enqueue(new(task, PcDeadline(pending.Line, pending.SubmittedMs)));
        if (direct) _ = RefillAfterAsync(task, number);
    }

    private Task<ReadySpeech?>? TakePrepared() =>
        preparedDuringPlayback.TryDequeue(out var head) ? head.Task : null;

    private async Task RefillAfterAsync(Task<ReadySpeech?> completed, int number)
    {
        try
        {
            if (await completed.ConfigureAwait(false) is null) return;
            lock (gate)
                if (preparedDuringPlayback.TryPeek(out var head) && ReferenceEquals(head.Task, completed))
                    PrepareNext(number);
        }
        catch (Exception error)
        {
            if (number == Generation) ReportFailure(error);
        }
    }

    private Task<ReadySpeech?>? Next(int number)
    {
        SpokenLine line;
        DubbingVoice? preview;
        long submittedMs;
        Func<bool>? canStart;
        CancellationTokenSource operationCancellation;
        DubbingVoice voice;
        Dictionary<string, string> pronunciations;
        bool assigned = false;
        int scope;
        lock (gate)
        {
            // Keep dequeue and voice selection in the same profile and generation.
            if (disposed || queue.Count == 0 || number != generation) return null;
            (line, preview, submittedMs, canStart) = queue[0];
            queue.RemoveAt(0);
            operationCancellation = new CancellationTokenSource();
            activeLineCancellation = operationCancellation;
            scope = castScope;
            pronunciations = cast.Pronunciations;
            voice = preview ?? cast.VoiceFor(line, out assigned);
        }
        if (!IsQueuedLineCurrent(line, submittedMs, canStart))
        {
            lock (gate)
                if (ReferenceEquals(activeLineCancellation, operationCancellation)) activeLineCancellation = null;
            operationCancellation.Dispose();
            Interlocked.Increment(ref lateLines);
            if (FinishCurrentLine && preview is null)
                RecordPcDrop(line, Environment.TickCount64 - submittedMs, "expired_before_synthesis");
            return Task.FromResult<ReadySpeech?>(null);
        }
        if (assigned && line.Speaker is { } speaker) post(() =>
        {
            lock (gate)
                if (disposed || scope != castScope) return;
            VoiceAssigned?.Invoke(speaker, voice);
        });
        // Windows' built-in synthesizer cannot interpret pocket-tts [emotion] tags.
        // Text-only analysis is intentionally inexpensive and never blocks OCR or audio capture.
        // Mixed game audio must never invent anger from loud explosions or music.
        // Acoustic mode only allows a recent known emotion to carry into an
        // otherwise ambiguous line when sustained voice-like activity is present.
        // Explicit English text cues remain available even without a PS5 audio stream.
        var allowCarry = EmotionMode switch
        {
            DubbingEmotionMode.Acoustic => Prosody?.RecentSpeechCandidate() == true,
            DubbingEmotionMode.Neural => NeuralSpeech?.RecentSpeech == true,
            _ => true
        };
        SpeechEmotion? emotion;
        lock (gate)
        {
            if (disposed || number != generation || scope != castScope)
            {
                if (ReferenceEquals(activeLineCancellation, operationCancellation)) activeLineCancellation = null;
                operationCancellation.Dispose();
                return Task.FromResult<ReadySpeech?>(null);
            }
            emotion = EmotionMode == DubbingEmotionMode.Off || Engine == DubbingEngine.Fast
                ? null : emotions.Resolve(line, EmotionMode, allowCarry);
            if (ExpressiveSafety && Engine != DubbingEngine.Fast)
                emotion = expressivePlanner.Resolve(line, emotion, EmotionMode, Environment.TickCount64, allowCarry);
        }
        // Never wait for inference: only use a fresh result for this exact named OCR turn.
        OriginalEmotionResult? original = null;
        if (preview is null && Engine != DubbingEngine.Fast && EmotionMode is DubbingEmotionMode.Acoustic or DubbingEmotionMode.Neural &&
            line.OriginalTurn is int turn && line.Speaker is { } named &&
            OriginalEmotionPolicy.CueKey(named) is { } canonical)
            original = OriginalEmotionFor?.Invoke(canonical, turn, Environment.TickCount64);
        var delivery = OriginalEmotionDelivery.Resolve(line, original, Environment.TickCount64);
        if (delivery is { } selected)
        {
            emotion = selected.Tag;
            LiveDiagnostics.Record("dubbing.original_emotion_applied", source: original!.Emotion, score: original.Score,
                character: original.Character, line: line.DiagnosticId ?? LiveDiagnostics.LineKey(line.Turkish));
        }
        var text = SpeechText.Prepare(preview is null ? Pronunciation.Apply(line.Turkish, pronunciations) : line.Turkish, emotion);
        var direct = preview is null && FinishCurrentLine && Output == DubbingOutput.Computer && line.DirectTurkish;
        var wholeText = text;
        string? tail = null;
        // Split only an idle, long turn. Keep one speaker, one event and one generation.
        if (direct && ClauseBoundary(text) is var cut && cut > 0)
        {
            lock (gate)
                if (!finishingExpressiveLine && queue.Count == 0 &&
                    PcDeadline(line, submittedMs) - Environment.TickCount64 >= 1500)
                {
                    var tag = emotion is { } mood ? $"[{mood.Tag()}] " : "";
                    tail = tag + text[cut..].TrimStart();
                    text = text[..cut];
                }
        }
        var url = new Uri($"http://127.0.0.1:{serverPort()}/voices/{voice.FileName()}.wav");
        return TrackSynth<ReadySpeech?>(async engine =>
        {
            try
            {
                if (FinishCurrentLine && line.DirectTurkish && preview is null)
                    operationCancellation.CancelAfter((int)Math.Clamp(
                        PcDeadline(line, submittedMs) - Environment.TickCount64, 0, PcQueueBudgetMilliseconds));
                var token = operationCancellation.Token;
                var timer = Stopwatch.StartNew();
                if (direct)
                    LiveDiagnostics.Record("dubbing.pc_before_synthesis", Environment.TickCount64 - submittedMs,
                        line: line.DiagnosticId ?? LiveDiagnostics.LineKey(line.Turkish));
                // Check the exact whole utterance before synthesizing two fragments.
                SpeechAudio? whole = null;
                if (tail is not null)
                {
                    token.ThrowIfCancellationRequested();
                    lock (gate) clips.TryGetValue((wholeText, url), out whole);
                    if (whole is null && Engine == DubbingEngine.Natural)
                        whole = Dialogue?.Clips.Read(wholeText, Path.GetFileNameWithoutExtension(url.AbsolutePath));
                    if (whole is not null)
                    {
                        tail = null;
                        LiveDiagnostics.Record("dubbing.pc_whole_hit");
                    }
                }
                var raw = whole ?? await GenerateAsync(engine, text, url, token, number, direct);
                var result = (direct ? raw.Tightened(.14, .015, .04) : raw.Tightened())
                    .WithVoiceRate(voice.PlaybackRate()).SoftEdges();
                // The classifier can finish while TTS runs. Use only a matching envelope
                // at this point, without re-synthesizing or delaying the pending line.
                if (delivery is null && number == Generation && preview is null && !line.IdentifiedByAudio &&
                    Engine != DubbingEngine.Fast && EmotionMode is DubbingEmotionMode.Acoustic or DubbingEmotionMode.Neural &&
                    line.OriginalTurn is int lateTurn && OriginalEmotionPolicy.CueKey(line.Speaker) is { } lateName)
                {
                    var at = Environment.TickCount64;
                    var latest = OriginalEmotionFor?.Invoke(lateName, lateTurn, at);
                    delivery = OriginalEmotionDelivery.Resolve(line, latest, at);
                    if (delivery is not null)
                        LiveDiagnostics.Record("dubbing.late_emotion_envelope", source: latest!.Emotion,
                            score: latest.Score, character: latest.Character, line: line.DiagnosticId);
                }
                if (delivery is { } style) result = OriginalEmotionDelivery.ApplyEnvelope(result, style);
                if (preview is null && !line.DirectTurkish && FinishCurrentLine && Output == DubbingOutput.Computer &&
                    line.EstimatedSourceEndMs is { } sourceEnd && number == Generation)
                {
                    var now = Environment.TickCount64;
                    bool nextTurnKnown;
                    lock (gate) nextTurnKnown = FollowingPcDeadline(now) is not null;
                    if (LiveDialogueFit.ShouldRetry(result.Duration * 1000, sourceEnd,
                            PcDeadline(line, submittedMs), now, nextTurnKnown, timer.ElapsedMilliseconds) &&
                        LiveDialogueFit.ShorterTurkish(line.Turkish) is { } shorter)
                    {
                        try
                        {
                            var candidate = (await engine.SynthesizeAsync(SpeechText.Prepare(Pronunciation.Apply(shorter, pronunciations), emotion), url, token))
                                .Tightened().WithVoiceRate(voice.PlaybackRate()).SoftEdges();
                            if (delivery is { } retryStyle) candidate = OriginalEmotionDelivery.ApplyEnvelope(candidate, retryStyle);
                            if (candidate.Samples.Length > 0 && candidate.Duration < result.Duration &&
                                Environment.TickCount64 <= PcDeadline(line, submittedMs))
                            {
                                result = candidate;
                                LiveDiagnostics.Record("dubbing.pc_shortened", line: line.DiagnosticId ?? LiveDiagnostics.LineKey(line.Turkish));
                            }
                        }
                        catch (Exception) when (!token.IsCancellationRequested)
                        {
                            LiveDiagnostics.Record("dubbing.pc_shortening_failed", line: line.DiagnosticId ?? LiveDiagnostics.LineKey(line.Turkish));
                        }
                    }
                }
                timer.Stop();
                lock (gate)
                {
                    if (number == generation)
                    {
                        lastSynthesisMilliseconds = (int)Math.Min(int.MaxValue, timer.ElapsedMilliseconds);
                        latencyTracker.Record(lastSynthesisMilliseconds);
                    }
                }
                if (preview is null)
                    LiveDiagnostics.Record("dubbing.synthesis", timer.Elapsed.TotalMilliseconds, line: line.DiagnosticId ?? LiveDiagnostics.LineKey(line.Turkish));
                byte[]? preparedWav = null;
                string? preparedPath = null;
                if (preview is null && Output == DubbingOutput.Tv && !SmartTiming)
                {
                    preparedWav = result.ToWav();
                    lock (gate)
                        if (!disposed && number == generation) preparedPath = server().PrepareSpeech(preparedWav);
                }
                return new ReadySpeech(result, preview is not null, submittedMs, Environment.TickCount64,
                    line, canStart, preparedWav, preparedPath, voice, delivery is not null, tail, delivery);
            }
            catch (OperationCanceledException) when (operationCancellation.IsCancellationRequested)
            {
                if (line.DirectTurkish && number == Generation && FinishCurrentLine)
                {
                    Interlocked.Increment(ref lateLines);
                    RecordPcDrop(line, Environment.TickCount64 - submittedMs, "synthesis_timeout");
                }
                return null;
            }
            // Motor ne olursa olsun (pocket-tts, Windows sesi) bir cümlenin hatası dublajı durdurmaz.
            catch (Exception error)
            {
                ReportFailure(error);
                return null;
            }
            finally
            {
                lock (gate)
                {
                    if (ReferenceEquals(activeLineCancellation, operationCancellation))
                        activeLineCancellation = null;
                }
                operationCancellation.Dispose();
            }
        });
    }

    internal static bool CanRecover(double duration, long end, long now, long? following)
    {
        // A reading-time estimate is soft. The next turn's start deadline stays hard.
        var latest = Math.Min(end + (following is null ? 1800 : 1450), following ?? long.MaxValue);
        return LiveDialogueFit.Fits(duration, latest, now);
    }

    private Task<SpeechAudio?> PrepareTail(ReadySpeech ready, int number)
    {
        lock (gate)
        {
            if (number != generation || disposed) return Task.FromResult<SpeechAudio?>(null);
            var stop = new CancellationTokenSource(PcQueueBudgetMilliseconds);
            activeLineCancellation = stop;
            return TrackSynth<SpeechAudio?>(async engine =>
            {
                try
                {
                    var uri = new Uri($"http://127.0.0.1:{serverPort()}/voices/{ready.Voice.FileName()}.wav");
                    var clip = (await GenerateAsync(engine, ready.Tail!, uri, stop.Token, number, true))
                        .Tightened().WithVoiceRate(ready.Voice.PlaybackRate()).SoftEdges();
                    return ready.Delivery is { } style ? OriginalEmotionDelivery.ApplyEnvelope(clip, style) : clip;
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested)
                {
                    if (number == Generation) LiveDiagnostics.Record("dubbing.pc_tail_timeout");
                    return null;
                }
                catch (Exception error)
                {
                    if (number == Generation) ReportFailure(error);
                    return null;
                }
                finally
                {
                    lock (gate)
                    {
                        if (ReferenceEquals(activeLineCancellation, stop)) activeLineCancellation = null;
                        if (number == generation && !disposed)
                        {
                            preparingTail = false;
                            PrepareNext(number);
                        }
                    }
                    stop.Dispose();
                }
            });
        }
    }

    private async Task PlayAsync(ReadySpeech ready, DubbingOutput output, int number)
    {
        var pcDialogue = output == DubbingOutput.Computer && FinishCurrentLine && !ready.Preview;
        var speech = ready.Audio;
        var now = Environment.TickCount64;
        if (pcDialogue || (SmartTiming && !ready.Preview && ready.Line.EstimatedSourceEndMs.HasValue))
        {
            long? nextBudget;
            lock (gate)
            {
                if (number != generation) return;
                nextBudget = pcDialogue && ready.Line.DirectTurkish
                    ? LiveDialogueFit.DirectCaptionPlaybackBudget(ready.Line.EstimatedSourceEndMs, FollowingPcDeadline(now), now)
                    : LiveDialogueFit.PlaybackBudget(ready.Line.EstimatedSourceEndMs, pcDialogue ? FollowingPcDeadline(now) : null, now);
            }
            var rate = PlaybackRateForBudget(speech.Duration * 1000, nextBudget);
            if (pcDialogue && ready.Line.DirectTurkish && speech.Duration >= .35)
            {
                lock (gate)
                    rate = CaptionTempo.DialogueRate(rate, speech.Duration, now - (ready.Line.ObservedMs ?? ready.SubmittedMs),
                        FollowingPcDeadline(now) is not null, preparedDuringPlayback.Count + queue.Count > 1);
                if (rate > 1.1) speech = speech.Tightened(.09, .015, .035);
            }
            if (rate > 1)
            {
                speech = pcDialogue && ready.Line.DirectTurkish
                    ? CaptionTempo.Fit(speech, rate) : speech.WithVoiceRate(rate);
                LiveDiagnostics.Record(pcDialogue ? "dubbing.pc_playback_rate" : "dubbing.playback_rate", score: (float)rate,
                    line: ready.Line.DiagnosticId ?? LiveDiagnostics.LineKey(ready.Line.Turkish));
            }
        }
        var wav = ReferenceEquals(speech, ready.Audio) && ready.PreparedWav is { } prepared ? prepared : speech.ToWav();
        TvSpeechReceipt? tv = null;
        var milliseconds = (int)Math.Ceiling(speech.Duration * 1000);
        lock (gate)
        {
            if (disposed || number != generation) return;
            now = Environment.TickCount64;
            var deadline = pcDialogue ? PcDeadline(ready.Line, ready.SubmittedMs) : ready.Line.PlayBeforeMs;
            if (now > deadline)
            {
                Interlocked.Increment(ref lateLines);
                if (pcDialogue) RecordPcDrop(ready.Line, now - ready.SubmittedMs, "expired_before_playback");
                return;
            }
            var followingDeadline = pcDialogue ? FollowingPcDeadline(now) : null;
            var followingTurnKnown = followingDeadline is not null;
            if (pcDialogue && ready.Line.EstimatedSourceEndMs is { } sourceEnd &&
                !(ready.Line.DirectTurkish
                    ? LiveDialogueFit.DirectCaptionFits(milliseconds, sourceEnd, now, followingDeadline) ||
                      CanRecover(milliseconds, sourceEnd, now, followingDeadline)
                    : LiveDialogueFit.FitsWithEstimateGrace(milliseconds, sourceEnd, now, followingTurnKnown)))
            {
                // The original translation remains available as subtitles. Do not start
                // audio that would already be out of sync, and never cut a playing turn.
                Interlocked.Increment(ref lateLines);
                LiveDiagnostics.Record("dubbing.pc_fit_deficit",
                    milliseconds + LiveDialogueFit.OutputReserveMs + now - sourceEnd,
                    source: followingTurnKnown ? "following_turn" : "isolated_turn",
                    line: ready.Line.DiagnosticId ?? LiveDiagnostics.LineKey(ready.Line.Turkish));
                RecordPcDrop(ready.Line, now - ready.SubmittedMs, "does_not_fit_estimate");
                return;
            }
            if (pcDialogue && ready.Line.EstimatedSourceEndMs is { } estimate &&
                !LiveDialogueFit.Fits(milliseconds, estimate, now))
                LiveDiagnostics.Record("dubbing.pc_estimate_grace", milliseconds + LiveDialogueFit.OutputReserveMs + now - estimate,
                    line: ready.Line.DiagnosticId ?? LiveDiagnostics.LineKey(ready.Line.Turkish));
            if (!ready.Preview)
            {
                var source = ready.Line.IdentifiedByAudio ? "ses eşleşmesi" :
                    string.IsNullOrWhiteSpace(ready.Line.Speaker) ? "varsayılan" : "altyazı etiketi";
                var style = ready.SourceEmotion ? "orijinal ses duygusu" : "standart ses ayarı";
                lastPlaybackSummary = $"Son replik · {ready.Line.Speaker ?? "Anlatıcı"} · {source} · {ready.Voice} · {style}";
                PlaybackStarted?.Invoke(ready.Line);
                if (disposed || number != generation) return;
                var line = ready.Line.DiagnosticId ?? LiveDiagnostics.LineKey(ready.Line.Turkish);
                if (ready.Line.ObservedMs is { } captured)
                    LiveDiagnostics.Record("dubbing.capture_to_request", now - captured, output.ToString(),
                        line: line, boundary: ready.Line.TurnId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                LiveDiagnostics.Record("dubbing.playback_queue", now - ready.SynthesizedMs, output.ToString(), line: line);
                LiveDiagnostics.Record("dubbing.playback_request", now - ready.SubmittedMs, output.ToString(), line: line);
                if (pcDialogue && ready.Line.EstimatedSourceEndMs is { } end)
                    LiveDiagnostics.Record("dubbing.pc_estimated_finish_margin", end - now - milliseconds, line: line);
            }
            if (output == DubbingOutput.Tv) tv = server().SendSpeech(wav, milliseconds, ready.PreparedPath);
            else audio.Play(wav);
        }

        // Normal subtitle changes never stop a turn that already started.
        // Explicit Stop, source changes and shutdown still invalidate the generation.
        var timer = Stopwatch.StartNew();
        var tail = ready.Tail is null ? null : PrepareTail(ready, number);
        var completion = pcDialogue && ready.Line.DirectTurkish ? audio as IPlaybackCompletion : null;
        while (number == Generation)
        {
            var elapsed = timer.ElapsedMilliseconds;
            if (completion?.Finished == true) break;
            if (tv is not null ? !tv.Waiting(elapsed, milliseconds) : elapsed >= milliseconds + 60L) break;
            await Task.Delay(completion is null ? 25 : 8).ConfigureAwait(false);
        }
        if (tail is not null && await tail is { } continuation)
        {
            lock (gate)
            {
                if (disposed || number != generation) return;
                var at = Environment.TickCount64;
                var budget = LiveDialogueFit.DirectCaptionPlaybackBudget(ready.Line.EstimatedSourceEndMs,
                    FollowingPcDeadline(at), at);
                var tailRate = CaptionTempo.Rate(PlaybackRateForBudget(continuation.Duration * 1000, budget),
                    at - ready.SubmittedMs, FollowingPcDeadline(at) is not null, preparedDuringPlayback.Count + queue.Count > 1);
                continuation = CaptionTempo.Fit(continuation, tailRate);
                audio.Play(continuation.ToWav());
                LiveDiagnostics.Record("dubbing.pc_clause_gap", timer.ElapsedMilliseconds - milliseconds,
                    line: ready.Line.DiagnosticId);
            }
            var remaining = (int)Math.Ceiling(continuation.Duration * 1000);
            milliseconds += remaining;
            timer.Restart();
            while (number == Generation && timer.ElapsedMilliseconds < remaining + 60L && completion?.Finished != true)
                await Task.Delay(completion is null ? 25 : 8).ConfigureAwait(false);
        }
        if (number == Generation && tv?.Outcome is "error" or "blocked" or "timeout")
            ReportFailure(new InvalidOperationException($"TV ses oynatma sorunu ({tv.Outcome})."));
        if (pcDialogue && number == Generation)
            LiveDiagnostics.Record("dubbing.pc_turn_elapsed", milliseconds,
                line: ready.Line.DiagnosticId ?? LiveDiagnostics.LineKey(ready.Line.Turkish));
    }

    /// <summary>pocket-tts sesleri altyazı sunucusundan alır (<c>/voices/&lt;ad&gt;.wav</c>).</summary>
    private void PublishVoices()
    {
        var current = server();
        if (ReferenceEquals(publishedOn, current) || !model.IsInstalled) return;
        foreach (var voice in DubbingVoices.References)
        {
            // Windows sesinin örnek dosyası yok; ses türü adresin adından anlaşılır.
            var file = model.VoiceFile(voice);
            if (file.Length > 0) current.Publish(file, $"/voices/{voice.FileName()}.wav");
        }
        publishedOn = current;
    }
}
