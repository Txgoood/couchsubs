// SPDX-License-Identifier: AGPL-3.0-only

using CouchSubs.Core.Dubbing;

namespace CouchSubs.Core;

/// <summary>Kare → bölge → yazı tanıma → kararlılık → çeviri → TV.</summary>
public sealed class SubtitlePipeline(ITextReader reader, ITextTranslator translator, ISubtitleSender sender, ReadScheduler? scheduler = null)
{
    private static long nextTurnId;
    private readonly object gate = new();
    private readonly DialogueContext dialogueContext = new();
    public bool UseEnglishDialogueContext { get; init; }
    public event Action<string, string, bool>? PairShownWithContext;
    /// <summary>Varsayılanı her kareyi okur; uygulama gereksiz okumaları atlayan planı verir.</summary>
    private readonly ReadScheduler schedule = scheduler ?? ReadScheduler.Always();
    /// <summary>Kareler saniyede ~20 kez okunur; yaklaşık 0,3 sn boş kalan bölge altyazının kalktığı anlamına gelir.</summary>
    private readonly SubtitleStabilizer stabilizer = new(emptyFramesToClear: 6);
    private readonly Dictionary<int, Task> translations = [];
    // New subtitles replace visual translation requests. PC dialogue can keep
    // a few earlier requests for speech without putting stale text on screen.
    private CancellationTokenSource? latestTranslation;
    private sealed record PendingDialogue(int Number, string Source, long Deadline, long ObservedMs,
        CancellationTokenSource Cancellation, int? OriginalTurn = null)
    {
        public bool Completed { get; set; }
        public string? Translation { get; set; }
    }
    private readonly List<PendingDialogue> pendingDialogue = [];
    private const int DialogueBudgetMilliseconds = 3000;
    private const int DialogueBacklog = 3;
    public bool KeepPendingDialogue { get; init; }
    private int droppedDialogue;
    public int DroppedDialogue => Volatile.Read(ref droppedDialogue);
    /// <summary>
    /// Her çeviri isteği sıra numarası alır. Hızlı konuşmada çeviriler sırasız dönebilir:
    /// daha yeni bir satırın çevirisi gösterilmediyse eski satırınki yine gösterilir.
    /// </summary>
    private int lastRequested;
    private int lastShown;
    private int lastSpeechRequested;
    private string previousSpeechReading = "";
    private readonly SpeakerCueContinuity speakerCue = new();
    private string lastDispatchedSpeech = "";
    private long lastDispatchedSpeechSeen;
    /// <summary>Şu an oyun ekranında duran satırın numarası (bölge boşalınca null).</summary>
    private int? lineOnScreen;
    private long? sourceMissingSince;
    private const int SpeechGraceMilliseconds = 650;
    /// <summary>Okuma durdurulunca artar; önceki oturumdan dönen çeviriler gösterilmez.</summary>
    private int session;
    /// <summary>Son okunan satırlar; kare değişmediyse yeniden okunmaz, bunlar kullanılır.</summary>
    private Reading lastReading = Reading.Empty;
    private TextLine? currentSubtitle;
    private string observedSource = "";
    private int? sentTranslationId;

    private void LogTranslationCleared()
    {
        if (sentTranslationId is not { } id) return;
        LiveDiagnostics.Record("subtitle.tr.clear_sent", line: id);
        sentTranslationId = null;
    }

    private void LogSource(string text, long tick)
    {
        if (string.Equals(observedSource, text, StringComparison.Ordinal)) return;
        if (observedSource.Length > 0)
            LiveDiagnostics.Record("subtitle.en.hidden", line: LiveDiagnostics.LineKey(observedSource), tick: tick);
        observedSource = text;
        if (text.Length > 0)
            LiveDiagnostics.Record("subtitle.en.visible", line: LiveDiagnostics.LineKey(text), tick: tick);
    }

    /// <summary>Read timing setting without rebuilding translator or PS5 stream.</summary>
    public SubtitleTimingMode TimingMode { get; set; } = SubtitleTimingMode.Adaptive;
    public bool SpeakTurkishCaptionsDirectly { get; init; }
    public bool ShowInterfaceFallback { get; init; } = true;
    public Action<string?, int, long>? SpeakerObservation { get; set; }
    public Func<string, bool>? KnownSpeaker { get; set; }
    public bool UseGtaNicknameColors { get; init; }

    public (string Source, string Translation)? LastPair { get; private set; }
    /// <summary>Son gösterilen çevirinin oyundaki altyazısının karedeki yeri.</summary>
    public TextBox? LastBox { get; private set; }
    public TextLine? CurrentSubtitle => Volatile.Read(ref currentSubtitle);
    public TranslatorStatus? LastError { get; private set; }

    /// <summary>Yeni çeviri gösterilince çağrılır (kaynak, çeviri).</summary>
    public event Action<string, string>? PairShown;
    /// <summary>Türkçe altyazılardan konuşma olarak değerlendirilen satırlar.</summary>
    public event Action<IReadOnlyList<SpokenLine>, Func<bool>>? SpeechReady;
    public event Action? TranslationStarting;
    public event Action<Exception?>? OcrResult;
    public bool IsTranslating => Volatile.Read(ref latestTranslation) is not null;
    /// <summary>Her çeviri denemesinden sonra çağrılır (başarılıysa null).</summary>
    public event Action<TranslatorStatus?>? TranslationResult;

    /// <summary>Okuma çeviriyi beklemez; böylece çeviri sürerken gelen satırlar da yakalanır.</summary>
    public Task ProcessAsync(Frame frame, CropRegion region) => ProcessFrameAsync(frame, region, cropped: false);

    public Task ProcessAreaAsync(Frame frame, CropRegion region) => ProcessFrameAsync(frame, region, cropped: true);

    private async Task ProcessFrameAsync(Frame frame, CropRegion region, bool cropped)
    {
        var capturedAt = Environment.TickCount64;
        Frame ocrFrame = frame;
        int readSession;
        lock (gate) readSession = session;
        // Yazı tanıma uzun sürebilir; çağıranı (arayüzü) bekletmemek için iş parçacığı havuzunda yapılır.
        var raw = await Task.Run(() =>
        {
            try
            {
                var area = cropped ? frame : RegionCropper.Crop(frame, region);
                ocrFrame = area;
                var signature = RegionCropper.Signature(area);
                ReadPlan plan;
                lock (gate)
                {
                    if (readSession != session) return Reading.Empty;
                    plan = schedule.Plan(signature);
                    if (plan.Reuse) return lastReading;
                }
                var started = System.Diagnostics.Stopwatch.GetTimestamp();
                var read = reader.ReadLines(area, plan.Deep);
                var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                LiveDiagnostics.Record("subtitle.ocr", elapsed, plan.Deep ? "deep" : "base");
                lock (gate)
                {
                    if (readSession != session) return Reading.Empty;
                    var reduced = schedule.ReducedLoad;
                    schedule.Record(read.Text, elapsed);
                    if (reduced != schedule.ReducedLoad)
                        LiveDiagnostics.Record("subtitle.ocr_load", elapsed, schedule.ReducedLoad ? "reduced" : "normal");
                    lastReading = read;
                }
                OcrResult?.Invoke(null);
                return read;
            }
            catch (Exception error)
            {
                lock (gate)
                {
                    if (readSession != session) return null;
                    schedule.Reset();
                    lastReading = Reading.Empty;
                }
                OcrResult?.Invoke(error);
                return null;
            }
        });
        if (raw is null) return;
        // Kumanda ipuçları ("R2 Swing") altyazı değildir; çevrilmez, yeri de altyazının yerine katılmaz.
        // Yazı tanımanın uydurduğu sözcük çöpleri ("ou$3e") de çevirmene gitmez.
        // Alandaki menü ve köşe göstergeleri de altyazı değildir; yalnız altyazı bloğu çevrilir ve kutusu ona göre olur.
        var area = new TextBox(region.Left, region.Top, region.Right, region.Bottom);
        var cleanRead = raw.WithoutButtonPrompts().WithoutOcrNoise();
        var cleaned = new Reading(cleanRead.Lines
            .Where(line => !DialogueTextFilter.IsNumericLineCode(line.Text))
            .Select(line => line with { Text = SpeakTurkishCaptionsDirectly
                ? SubtitleDialogue.NormalizeDirectLabel(DialogueOcr.CleanLabel(SoundCaption.DialogueOnly(line.Text)))
                : DialogueOcr.CleanLabel(SoundCaption.DialogueOnly(line.Text)) }));
        // Prefer a real subtitle when gameplay instructions share the crop.
        // An isolated instruction may still be shown visually.
        var dialogue = new Reading(cleaned.Lines.Where(line => !DialogueTextFilter.IsInterface(line.Text) &&
            (!SpeakTurkishCaptionsDirectly || (!DialogueTextFilter.IsTurkishInterface(line.Text) &&
                !DialogueTextFilter.IsObjective(line, cleaned, ocrFrame, area))) &&
            ((ShowInterfaceFallback && !SpeakTurkishCaptionsDirectly) || !DialogueTextFilter.IsPositionedInterface(line, area)))).SubtitleBlock(area);

        lock (gate)
        {
            if (readSession != session) return;
            dialogue = stabilizer.RemoveOldLeadIn(dialogue);
            // A HUD-only frame must not replace an in-flight dialogue translation or cancel dubbing.
            var now = Environment.TickCount64;
            var recentSpeech = lastDispatchedSpeech.Length > 0 &&
                now - lastDispatchedSpeechSeen <= ReadingTime(lastDispatchedSpeech);
            var visualFallback = ShowInterfaceFallback && !SpeakTurkishCaptionsDirectly && !IsTranslating;
            var reading = dialogue.Lines.Count > 0 || !visualFallback ? dialogue : cleaned.SubtitleBlock(area);
            var detected = dialogue.Box?.PlacedIn(area);
            Volatile.Write(ref currentSubtitle, detected is { } position
                ? new TextLine(dialogue.Text, position)
                : null);
            var observed = TextMatch.Normalize(dialogue.Text);
            var seenAgain = TextMatch.IsSimilar(observed, previousSpeechReading);
            var speechEligible = DialogueTextFilter.CanSpeak(dialogue.Text, detected, seenAgain, SpeakTurkishCaptionsDirectly);
            LogSource(speechEligible ? dialogue.Text : "", capturedAt);
            previousSpeechReading = observed;
            (string? Name, int Id) cue = default;
            if (SpeakerObservation is { } observe)
            {
                cue = speakerCue.Observe(dialogue.Text, capturedAt, KnownSpeaker);
                observe(cue.Name, cue.Id, capturedAt);
            }
            var alreadyDispatched = speechEligible && recentSpeech &&
                DialogueOcr.IsSameTurn(lastDispatchedSpeech, dialogue.Text);
            if (alreadyDispatched) lastDispatchedSpeechSeen = now;
            if (!ShowInterfaceFallback && recentSpeech && !alreadyDispatched && observed.Length > 0 &&
                DialogueOcr.IsNamedTurn(lastDispatchedSpeech) && !DialogueOcr.IsNamedTurn(dialogue.Text) &&
                (DialogueOcr.IsUnlabelledFragment(dialogue.Text, lastDispatchedSpeech) ||
                 !seenAgain && !SubtitleStabilizer.EndsSentence(dialogue.Text)))
                return;
            sourceMissingSince = speechEligible ? null : sourceMissingSince ?? now;
            var action = stabilizer.Feed(reading.Text, distinguishSpeakers: SpeakTurkishCaptionsDirectly);
            switch (action.Kind)
            {
                case StabilizerKind.Clear:
                    lineOnScreen = null;
                    if (!SpeakTurkishCaptionsDirectly) sender.Clear();
                    LogTranslationCleared();
                    break;
                case StabilizerKind.Translate when SpeakTurkishCaptionsDirectly:
                    // No translator, overlay traffic, translation timer or pending work.
                    if (!speechEligible || alreadyDispatched || SpeechReady is not { } play) break;
                    var directSession = session;
                    var directNumber = ++lastRequested;
                    lastSpeechRequested = directNumber;
                    lastDispatchedSpeech = action.Text!;
                    lastDispatchedSpeechSeen = now;
                    DispatchSpeech(play, action.Text!, action.Text!, () => CanStartSpeech(directSession, directNumber),
                        now + DialogueBudgetMilliseconds, capturedAt, SpeakerObservation is null ? null :
                        speakerCue.PendingId(SubtitleDialogue.SingleCatalogSpeaker(action.Text!, KnownSpeaker)));
                    break;
                case StabilizerKind.Translate:
                    // English switched to a NEW line: remove the previous
                    // translated subtitle before a delayed translation arrives.
                    sender.ClearForNewLine();
                    LogTranslationCleared();
                    if (!pendingDialogue.Any(item => ReferenceEquals(item.Cancellation, latestTranslation)))
                        latestTranslation?.Cancel();
                    var tokenSource = new CancellationTokenSource();
                    latestTranslation = tokenSource;
                    var number = ++lastRequested;
                    var requestSpeech = speechEligible && !alreadyDispatched;
                    int? originalTurn = requestSpeech && SpeakerObservation is not null &&
                        DialogueOcr.IsSameTurn(action.Text!, dialogue.Text)
                        ? speakerCue.PendingId(SubtitleDialogue.SingleCatalogSpeaker(action.Text!, KnownSpeaker))
                        : null;
                    if (requestSpeech)
                    {
                        lastSpeechRequested = number;
                        if (KeepPendingDialogue)
                        {
                            if (pendingDialogue.Count == DialogueBacklog)
                            {
                                var dropped = pendingDialogue[0];
                                pendingDialogue.RemoveAt(0);
                                if (!dropped.Completed) dropped.Cancellation.Cancel();
                                Interlocked.Increment(ref droppedDialogue);
                                LiveDiagnostics.Record("dubbing.translation_dropped", line: LiveDiagnostics.LineKey(dropped.Source));
                            }
                            pendingDialogue.Add(new(number, action.Text!, now + DialogueBudgetMilliseconds, capturedAt, tokenSource,
                                originalTurn));
                            tokenSource.CancelAfter(DialogueBudgetMilliseconds);
                        }
                    }
                    var current = session;
                    lineOnScreen = number;
                    TranslationStarting?.Invoke();
                    // Çevirmen burada, istek sırasıyla çağrılır (ayrı görevle başlatılsa sıra karışabilirdi).
                    // Çeviri hemen bittiyse kendini zaten listeden çıkarmıştır; yeniden eklenmez.
                    var box = reading.Box?.PlacedIn(area).CenteredOnScreen();
                    var source = action.Text!;
                    var input = UseEnglishDialogueContext && requestSpeech ? dialogueContext.Observe(source, now) : source;
                    var task = TranslateAndForget(source, input, box, number, current, requestSpeech, tokenSource, capturedAt, originalTurn);
                    if (!task.IsCompleted) translations[number] = task;
                    break;
            }
        }
    }

    /// <summary>Süren bütün çevirilerin bitmesini bekler.</summary>
    public async Task WaitForTranslationsAsync()
    {
        while (true)
        {
            Task[] pending;
            lock (gate) pending = [.. translations.Values];
            if (pending.Length == 0) return;
            await Task.WhenAll(pending);
        }
    }

    /// <summary>Satır ekrandan kalktıktan sonra gelen çevirinin TV'de kalacağı süre (TV uygulamasıyla aynı kural).</summary>
    public static int ReadingTime(string text) => Math.Clamp(2000 + (text.Length * 60), 2500, 8000);
    public static int SubtitleDuration(string text, SubtitleTimingMode mode) => mode switch
    {
        SubtitleTimingMode.MatchEnglish => 15000, // Client waits for English OCR clear.
        SubtitleTimingMode.Extended => Math.Clamp(ReadingTime(text) + 2200, 4000, 10000),
        _ => ReadingTime(text)
    };

    private async Task TranslateAndForget(string source, string input, TextBox? box, int number, int current, bool speechEligible,
        CancellationTokenSource tokenSource, long capturedAt, int? originalTurn)
    {
        string? translated = null;
        try { translated = await Translate(source, input, box, number, current, speechEligible, tokenSource.Token, capturedAt, originalTurn); }
        finally
        {
            lock (gate)
            {
                translations.Remove(number);
                if (ReferenceEquals(latestTranslation, tokenSource)) latestTranslation = null;
                if (KeepPendingDialogue && speechEligible && current == session)
                    CompletePendingDialogue(number, translated, current);
            }
            tokenSource.Dispose();
        }
    }

    private void CompletePendingDialogue(int number, string? translated, int current)
    {
        var completed = pendingDialogue.Find(item => item.Number == number);
        if (completed is null) return;
        completed.Translation = translated;
        completed.Completed = true;
        while (pendingDialogue.Count > 0)
        {
            var next = pendingDialogue[0];
            var now = Environment.TickCount64;
            if (!next.Completed && now <= next.Deadline) break;
            pendingDialogue.RemoveAt(0);
            if (now > next.Deadline)
            {
                if (!next.Completed) next.Cancellation.Cancel();
                Interlocked.Increment(ref droppedDialogue);
                LiveDiagnostics.Record("dubbing.translation_dropped", line: LiveDiagnostics.LineKey(next.Source));
                continue;
            }
            if (string.IsNullOrWhiteSpace(next.Translation) || SpeechReady is not { } play) continue;
            lastDispatchedSpeech = next.Source;
            lastDispatchedSpeechSeen = now;
            DispatchSpeech(play, next.Source, next.Translation, () => CanStartSpeech(current, next.Number),
                next.Deadline, next.ObservedMs, next.OriginalTurn);
        }
    }

    private async Task<string?> Translate(string source, string input, TextBox? box, int number, int current, bool speechEligible,
        CancellationToken token, long capturedAt, int? originalTurn)
    {
        string translated;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            var contextual = input != source;
            var translation = contextual && translator.TryGetManualTranslation(source, out var manual)
                ? Task.FromResult(manual) : translator.TranslateAsync(input, token);
            translated = KeepPendingDialogue && speechEligible
                ? await translation.WaitAsync(token)
                : await translation;
            LiveDiagnostics.Record("subtitle.translate", System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                line: LiveDiagnostics.LineKey(source));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Another dialogue line started; cancellation is not a translation error.
            return null;
        }
        catch (Exception error)
        {
            if (token.IsCancellationRequested) return null;
            lock (gate)
            {
                if (current != session || token.IsCancellationRequested) return null;
                // Model eksikse ya da geçici bir hata olduysa satır ekranda kaldıkça yeniden denenir.
                LastError = (error as TranslatorException)?.Status;
                if (number == lineOnScreen) stabilizer.ForgetSent();
            }
            TranslationResult?.Invoke(LastError);
            return null;
        }

        Action<IReadOnlyList<SpokenLine>, Func<bool>>? speech;
        lock (gate)
        {
            if (current != session || token.IsCancellationRequested) return null;
            LastError = null;
        }
        TranslationResult?.Invoke(null);

        lock (gate)
        {
            // A newer English line already exists: never display an older
            // translation over it (old versions briefly showed stale text).
            if (token.IsCancellationRequested) return null;
            if (number < lastRequested && number != lineOnScreen) return translated;
            if (number <= lastShown || !stabilizer.ShouldSend(source, translated)) return translated;
            lastShown = number;
            // Satır hâlâ ekrandaysa kalkınca silinir; kalktıysa okunacak kadar gösterilir.
            var duration = SubtitleDuration(translated, TimingMode);
            if (speechEligible)
                sender.SendDialogueSubtitle(translated, duration, SubtitlePresentation.IsReliableBox(box) ? box : null,
                    SubtitlePresentation.Lines(source, translated, KnownSpeaker, UseGtaNicknameColors));
            else sender.SendSubtitle(translated, duration, box);
            sentTranslationId = LiveDiagnostics.LineKey(translated);
            LiveDiagnostics.Record("subtitle.tr.sent", source: LiveDiagnostics.LineKey(source).ToString(System.Globalization.CultureInfo.InvariantCulture),
                line: sentTranslationId);
            LastPair = (source, translated);
            LastBox = box;
            speech = !KeepPendingDialogue && speechEligible && number == lastSpeechRequested ? SpeechReady : null;
            if (speech is not null)
            {
                lastDispatchedSpeech = source;
                lastDispatchedSpeechSeen = Environment.TickCount64;
            }
        }
        PairShown?.Invoke(source, translated);
        PairShownWithContext?.Invoke(source, translated, input != source);
        if (speech is not null)
            DispatchSpeech(speech, source, translated, () => CanStartSpeech(current, number), observedMs: capturedAt, originalTurn: originalTurn);
        return translated;
    }

    private void DispatchSpeech(Action<IReadOnlyList<SpokenLine>, Func<bool>> speech, string source,
        string translated, Func<bool> canStart, long? deadline = null, long? observedMs = null, int? originalTurn = null)
    {
        var lines = SpeakTurkishCaptionsDirectly ? SubtitleDialogue.ParseDirect(source, KnownSpeaker) :
            translator.SpokenLines(source, translated);
        if (!SpeakTurkishCaptionsDirectly && KnownSpeaker is { } known)
        {
            var catalogLines = SubtitleDialogue.Parse(source, translated, known);
            if (catalogLines.Any(line => line.Speaker is { } name && known(name)) &&
                (lines is not { Count: > 0 } || catalogLines.Count == lines.Count &&
                    catalogLines.Where((line, index) => line.Speaker is not null && lines[index].Speaker is null).Any()))
                lines = catalogLines;
        }
        var spoken = lines is { Count: > 0 } ? lines : SubtitleDialogue.Parse(source, translated);
        var lineId = LiveDiagnostics.LineKey(translated);
        var estimatedEnds = observedMs is { } observed
            ? EstimateCaptionTurnEnds(source, spoken, observed) : null;
        speech(spoken.Select((line, index) => line with
        {
            DirectTurkish = SpeakTurkishCaptionsDirectly,
            ForceNarrator = SpeakTurkishCaptionsDirectly && line.Speaker is null,
            TurnId = Interlocked.Increment(ref nextTurnId), ObservedMs = observedMs,
            DiagnosticId = lineId, PlayBeforeMs = deadline, EstimatedSourceEndMs = estimatedEnds?[index],
            OriginalTurn = spoken.Count == 1 && line.Speaker is not null ? originalTurn : null
        }).ToArray(), canStart);
    }

    private long EstimateEnd(string text, long observed) => SpeakTurkishCaptionsDirectly
        ? LiveDialogueFit.EstimateTurkishEnd(text, observed)
        : LiveDialogueFit.EstimateSourceEnd(text, observed);

    private long[]? EstimateCaptionTurnEnds(string source, IReadOnlyList<SpokenLine> spoken, long observed)
    {
        if (spoken.Count == 1)
            return [EstimateEnd(spoken[0].English, observed)];
        if (spoken.Count is < 2 or > DialogueBacklog) return null;

        // Require one explicitly labelled source line per translated turn. Lines
        // inferred only from the translation, missing labels, or continuations of
        // the same speaker retain the existing queue-only behavior.
        var captions = SubtitleDialogue.ParseDirect(source, KnownSpeaker);
        if (captions.Count != spoken.Count) return null;
        var durations = new long[spoken.Count];
        for (var i = 0; i < captions.Count; i++)
        {
            var speaker = TimingSpeakerKey(captions[i].Speaker);
            if (speaker is null || !string.Equals(speaker, TimingSpeakerKey(spoken[i].Speaker), StringComparison.OrdinalIgnoreCase) ||
                (i > 0 && string.Equals(speaker, TimingSpeakerKey(captions[i - 1].Speaker), StringComparison.OrdinalIgnoreCase)))
                return null;
            durations[i] = EstimateEnd(captions[i].English, 0);
        }

        // Estimate separate consecutive slots, not acoustic boundaries. A single
        // screenful gets at most the same 8s window as a single caption.
        var total = durations.Sum();
        var window = Math.Min(total, 8000);
        long elapsed = 0;
        var ends = new long[spoken.Count];
        for (var i = 0; i < ends.Length; i++)
        {
            elapsed += durations[i];
            ends[i] = observed + elapsed * window / total;
        }
        return ends;
    }

    private string? TimingSpeakerKey(string? name) => name is not null && UseGtaNicknameColors
        ? GtaCharacterCatalog.MatchDialogueNickname(name) ?? name : name;

    private bool CanStartSpeech(int current, int number)
    {
        lock (gate)
            return current == session && number == lastSpeechRequested &&
                (sourceMissingSince is not { } missing || Environment.TickCount64 - missing <= SpeechGraceMilliseconds);
    }

    /// <summary>Okuma durunca TV'deki son altyazıyı kaldırır.</summary>
    public void Reset()
    {
        lock (gate)
        {
            session++;
            latestTranslation?.Cancel();
            latestTranslation = null;
            foreach (var pending in pendingDialogue)
                if (!pending.Completed) pending.Cancellation.Cancel();
            pendingDialogue.Clear();
            lineOnScreen = null;
            sourceMissingSince = null;
            previousSpeechReading = "";
            speakerCue.Reset();
            dialogueContext.Reset();
            lastDispatchedSpeech = "";
            lastDispatchedSpeechSeen = 0;
            lastReading = Reading.Empty;
            LogSource("", Environment.TickCount64);
            Volatile.Write(ref currentSubtitle, null);
            schedule.Reset();
            if (stabilizer.Reset() == StabilizerAction.Clear && !SpeakTurkishCaptionsDirectly) sender.Clear();
            LogTranslationCleared();
        }
    }
}
