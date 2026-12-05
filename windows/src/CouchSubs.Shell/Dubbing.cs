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
    public bool Enabled { get; init; }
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

public interface IPcDubbingAudio : IAudioOutput
{
    IReadOnlyList<DubbingAudioDevice> Devices();
    void ConfigurePcOutput(string? deviceId, bool duckPxPlay);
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
    void ConfigureExternalSource(bool enabled) { }
    void ObserveSubtitle(string? speaker, int utterance, long now) { }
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
    private readonly Queue<(SpokenLine Line, DubbingVoice? Preview, long SubmittedMs, Func<bool>? CanStart)> queue = new();
    private sealed record ReadySpeech(SpeechAudio Audio, bool Preview, long SubmittedMs, long SynthesizedMs,
        SpokenLine Line, Func<bool>? CanStart);
    private readonly SmartDubbingTimingPolicy timingPolicy = new();
    private int lateLines;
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
    private Task<ReadySpeech?>? preparedDuringPlayback;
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
        if (FinishCurrentLine && lines.Count > 1) lines = JoinSameSpeaker(lines);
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
            if (SmartTiming && !timingPolicy.Accept(lines, submittedMs))
                return;
            if (!FinishCurrentLine || !pcDialogueWorking)
            {
                droppedLines += queue.Count;
                queue.Clear();
            }
            foreach (var line in lines) queue.Enqueue((line, null, submittedMs, canStart));
            while (queue.Count > Backlog) { queue.Dequeue(); droppedLines++; }
            if (FinishCurrentLine && pcDialogueWorking)
            {
                if (finishingExpressiveLine) preparedDuringPlayback ??= Next(generation);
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
            queue.Enqueue((new SpokenLine("Listen.", PreviewText), voice, Environment.TickCount64, null));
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
            preparedDuringPlayback = null;
            working = false;
            pcDialogueWorking = false;
            finishingExpressiveLine = false;
            generation++;
            timingPolicy.Reset();
            expressiveGuard.Reset();
            expressivePlanner.Reset();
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
                tooLate = SmartTiming && !timingPolicy.ShouldPlay(ready.SubmittedMs, Environment.TickCount64);
            if (tooLate || !IsQueuedLineCurrent(ready.Line, ready.SubmittedMs, ready.CanStart))
            {
                Interlocked.Increment(ref lateLines);
                next = Next(number);
                continue;
            }
            var finishCurrent = !ready.Preview && (FinishCurrentLine ||
                ExpressiveSafety && Engine != DubbingEngine.Fast && EmotionMode != DubbingEmotionMode.Off);
            lock (gate)
            {
                if (number != generation) return;
                finishingExpressiveLine = finishCurrent;
                if (finishCurrent && FinishCurrentLine)
                    preparedDuringPlayback ??= Next(number);
            }
            // The ordinary path still prepares the next line during playback.
            next = finishCurrent ? null : Next(number);
            try
            {
                if (!ready.Preview) PlaybackStarted?.Invoke(ready.Line);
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
                        finishingExpressiveLine = false;
                        if (finishCurrent) next = preparedDuringPlayback;
                        preparedDuringPlayback = null;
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

    private bool IsQueuedLineCurrent(SpokenLine line, long submittedMs, Func<bool>? canStart) =>
        FinishCurrentLine
            ? Environment.TickCount64 <= (line.PlayBeforeMs ?? submittedMs + PcQueueBudgetMilliseconds)
            : canStart?.Invoke() != false;

    private Task<ReadySpeech?>? Next(int number)
    {
        SpokenLine line;
        DubbingVoice? preview;
        long submittedMs;
        Func<bool>? canStart;
        CancellationTokenSource operationCancellation;
        DubbingVoice voice;
        bool assigned = false;
        int scope;
        lock (gate)
        {
            // Keep dequeue and voice selection in the same profile and generation.
            if (disposed || queue.Count == 0 || number != generation) return null;
            (line, preview, submittedMs, canStart) = queue.Dequeue();
            operationCancellation = new CancellationTokenSource();
            activeLineCancellation = operationCancellation;
            scope = castScope;
            voice = preview ?? cast.VoiceFor(line, out assigned);
        }
        if (!IsQueuedLineCurrent(line, submittedMs, canStart))
        {
            lock (gate)
                if (ReferenceEquals(activeLineCancellation, operationCancellation)) activeLineCancellation = null;
            operationCancellation.Dispose();
            Interlocked.Increment(ref lateLines);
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
            emotion = EmotionMode == DubbingEmotionMode.Off || Engine == DubbingEngine.Fast
                ? null : emotions.Resolve(line, EmotionMode, allowCarry);
            if (ExpressiveSafety && Engine != DubbingEngine.Fast)
                emotion = expressivePlanner.Resolve(line, emotion, EmotionMode, Environment.TickCount64, allowCarry);
        }
        var text = SpeechText.Prepare(line.Turkish, emotion);
        var url = new Uri($"http://127.0.0.1:{serverPort()}/voices/{voice.FileName()}.wav");
        return TrackSynth<ReadySpeech?>(async engine =>
        {
            try
            {
                var token = operationCancellation.Token;
                var timer = Stopwatch.StartNew();
                var result = (await engine.SynthesizeAsync(text, url, token)).Tightened()
                    .WithVoiceRate(voice.PlaybackRate()).SoftEdges();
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
                return new ReadySpeech(result, preview is not null, submittedMs, Environment.TickCount64, line, canStart);
            }
            catch (OperationCanceledException) when (operationCancellation.IsCancellationRequested)
            {
                // Outdated dialogue cancelled by a newer subtitle: not a user error.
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

    private async Task PlayAsync(ReadySpeech ready, DubbingOutput output, int number)
    {
        var speech = ready.Audio;
        var wav = speech.ToWav();
        if (!ready.Preview)
        {
            var now = Environment.TickCount64;
            var line = ready.Line.DiagnosticId ?? LiveDiagnostics.LineKey(ready.Line.Turkish);
            LiveDiagnostics.Record("dubbing.playback_queue", now - ready.SynthesizedMs, output.ToString(), line: line);
            LiveDiagnostics.Record("dubbing.playback_request", now - ready.SubmittedMs, output.ToString(), line: line);
        }
        var milliseconds = (int)(speech.Duration * 1000);
        lock (gate)
        {
            if (disposed || number != generation) return;
            if (ready.Line.PlayBeforeMs is { } deadline && Environment.TickCount64 > deadline)
            {
                Interlocked.Increment(ref lateLines);
                return;
            }
            if (output == DubbingOutput.Tv) server().SendSpeech(wav, milliseconds);
            else audio.Play(wav);
        }

        // TV sesi ağdan alıp çalmaya biraz geç başlar; sıradaki cümle bunu kesmesin.
        await WaitWhileCurrentAsync(milliseconds + (output == DubbingOutput.Tv ? 250 : 60), number,
            output != DubbingOutput.Tv && FinishCurrentLine && !ready.Preview ? ready : null);
    }

    /// <summary>Eski konuşma nesli iptal edilince tüm ses süresini beklemeden döner.</summary>
    private async Task WaitWhileCurrentAsync(int milliseconds, int number, ReadySpeech? playing = null)
    {
        var timer = Stopwatch.StartNew();
        while (number == Generation && timer.ElapsedMilliseconds < milliseconds)
        {
            var elapsed = timer.ElapsedMilliseconds;
            var remaining = milliseconds - elapsed;
            if (playing?.CanStart is { } current && elapsed >= 700 && remaining > 450)
            {
                Task<ReadySpeech?>? replacement;
                lock (gate) replacement = preparedDuringPlayback;
                if (replacement is { IsCompletedSuccessfully: true } && replacement.Result is { } next &&
                    Environment.TickCount64 - next.SubmittedMs >= 350 && IsQueuedLineCurrent(next.Line, next.SubmittedMs, next.CanStart) && !current())
                {
                    lock (gate)
                    {
                        if (number != generation) return;
                        if (ReferenceEquals(replacement, preparedDuringPlayback))
                        {
                            audio.Stop();
                            LiveDiagnostics.Record("dubbing.superseded_tail", elapsed,
                                line: playing.Line.DiagnosticId ?? LiveDiagnostics.LineKey(playing.Line.Turkish));
                            return;
                        }
                    }
                }
            }
            await Task.Delay((int)Math.Min(50, Math.Max(1, remaining))).ConfigureAwait(false);
        }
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
