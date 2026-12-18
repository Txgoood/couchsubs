// SPDX-License-Identifier: AGPL-3.0-only

using CouchSubs.Core;
using CouchSubs.Core.Dubbing;
using Xunit;

namespace CouchSubs.Shell.Tests;

public class DubberTests
{
    [Fact]
    public async Task LateEmotionReusesSynthesisAndOnlyChangesEnvelope()
    {
        bool started = false;
        var synth = new FakeSynth { SynthesisStarted = _ => started = true };
        var audio = new FakeAudio();
        using var server = new SubtitleServer(0);
        await using var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787,
            action => action()) { Output = DubbingOutput.Computer, EmotionMode = DubbingEmotionMode.Acoustic };
        int calls = 0;
        dubber.OriginalEmotionFor = (name, turn, at) =>
        {
            calls++;
            return started ? new(name, turn, 1, "sad", .99f, at) : null;
        };
        dubber.Speak([new("I see.", "Anlıyorum.", "Elyndra") { OriginalTurn = 34 }]);
        await WaitUntil(() => audio.Played == 1);
        Assert.Equal(2, calls);
        Assert.Contains("altyazı etiketi", dubber.LastPlaybackSummary);
        Assert.Contains("orijinal ses duygusu", dubber.LastPlaybackSummary);
        Assert.Single(synth.Calls);
        Assert.NotEmpty(audio.LastWav);
    }

    [Fact]
    public void DirectDuplicateWindowDistinguishesSpeakersAndResets()
    {
        var policy = new SmartDubbingTimingPolicy();
        var a = new SpokenLine("a", "Bekle.", "Ali") { DirectTurkish = true };
        Assert.True(policy.Accept([a], 100));
        Assert.True(policy.Accept([a with { Turkish = "Nereye?" }], 150));
        Assert.False(policy.Accept([a with { Turkish = "bekle…", TurnId = 9 }], 225));
        Assert.True(policy.Accept([a with { Speaker = "Ece" }], 240));
        Assert.True(policy.Accept([a with { OriginalTurn = 2 }], 250));
        Assert.True(policy.Accept([a], 1001));
        policy.Reset();
        Assert.True(policy.Accept([a], 1002));
    }

    [Fact]
    public void RecoveryPreservesFollowingDeadlineAndCapsDrift()
    {
        Assert.True(Dubber.CanRecover(1650, 1500, 1000, 2800));
        Assert.False(Dubber.CanRecover(1650, 1500, 1000, 2700));
        Assert.False(Dubber.CanRecover(2500, 1500, 1000, null));
        Assert.Equal(-1, Dubber.ClauseBoundary(new string('a', 80)));
    }

    [Fact]
    public async Task DirectClauseStartsBeforeTailAndKeepsVoice()
    {
        var audio = new FakeAudio();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var synth = new FakeSynth { SynthesisStarted = text =>
        {
            if (text.Contains("kapıya") && audio.Played == 1) started.TrySetResult();
        }};
        using var server = new SubtitleServer(0);
        await using var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787,
            a => a()) { FinishCurrentLine = true, Output = DubbingOutput.Computer };
        int turns = 0;
        dubber.PlaybackStarted += _ => turns++;
        dubber.Speak([new SpokenLine("", "Beni biraz burada bekle, sonra hep birlikte arka kapıya doğru yürüyelim.", "Ali")
            { DirectTurkish = true }]);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(4));
        await WaitUntil(() => audio.Played == 2);
        Assert.Equal(1, turns);
        Assert.Equal(2, synth.Calls.Count);
        Assert.Equal(synth.Calls[0].Voice, synth.Calls[1].Voice);
        Assert.DoesNotContain("kapıya", synth.Calls[0].Text);
    }

    [Fact]
    public async Task DirectCacheReusesAudioAndClearsOnStop()
    {
        var audio = new FakeAudio();
        var synth = new FakeSynth();
        using var server = new SubtitleServer(0);
        await using var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787,
            a => a()) { FinishCurrentLine = true, Output = DubbingOutput.Computer, EmotionMode = DubbingEmotionMode.Off };
        var line = new SpokenLine("", "Gidelim.", "Ali") { DirectTurkish = true };
        dubber.Speak([line]);
        await WaitUntil(() => audio.Played == 1);
        dubber.Speak([line with { OriginalTurn = 3 }]);
        await WaitUntil(() => audio.Played == 2);
        Assert.Single(synth.Calls);
        dubber.Stop();
        dubber.Speak([line]);
        await WaitUntil(() => audio.Played == 3);
        Assert.Equal(2, synth.Calls.Count);
    }

    [Fact]
    public async Task PreparedDirectLineBypassesSynthesisAndUnknownFallsBack()
    {
        using var dir = new TemporaryDialogueFolder();
        var library = new GtaDialogue(dir.Path);
        library.Clips.Save(SpeechText.Prepare("Buraya gel."),"male_1",new SpeechAudio([.1f,.2f,.3f],24000));
        var audio = new FakeAudio();
        var synth = new FakeSynth();
        using var server = new SubtitleServer(0);
        await using var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787, a=>a())
        { Dialogue = library, FinishCurrentLine = true, Output = DubbingOutput.Computer, EmotionMode = DubbingEmotionMode.Off };
        var line = new SpokenLine("", "Buraya gel.") { DirectTurkish = true, ForceNarrator = true };
        dubber.Speak([line]);
        await WaitUntil(()=>audio.Played == 1);
        Assert.Empty(synth.Calls);
        dubber.Speak([line with { Turkish = "Neredesin?" }]);
        await WaitUntil(()=>audio.Played == 2);
        Assert.Single(synth.Calls);
    }

    [Theory]
    [InlineData(0.6, 120, false, 1.0)]
    [InlineData(3.0, 954, false, 1.16)]
    [InlineData(1.1, 2453, false, 1.22)]
    [InlineData(1.0, 516, true, 1.24)]
    public void DirectPacingLeavesRoomForFollowingTurns(double seconds, long age, bool following, double expected)
    {
        Assert.Equal(expected, CaptionTempo.DialogueRate(1, seconds, age, following, false));
        Assert.Equal(1.24, CaptionTempo.DialogueRate(2, seconds, age, following, false));
    }

    [Fact]
    public async Task DirectBurstPreparesBothRepliesBeforeFirstTurnEnds()
    {
        var audio = new FakeAudio();
        var thirdStarted = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var synth = new FakeSynth
        {
            SampleCountForText = t => t.Contains("bekle") ? 36000 : 1200,
            SynthesisStarted = t => { if (t.Contains("sonra")) thirdStarted.TrySetResult(audio.Played); }
        };
        using var server = new SubtitleServer(0);
        await using var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787, a => a())
        { FinishCurrentLine = true, Output = DubbingOutput.Computer, EmotionMode = DubbingEmotionMode.Off };
        var turns = new List<string>();
        dubber.PlaybackStarted += line => turns.Add(line.Turkish);
        static SpokenLine Reply(string words) => new SpokenLine(words, words) { DirectTurkish = true };
        audio.OnPlay = () =>
        {
            if (audio.Played != 1) return;
            dubber.Speak([Reply("Buraya gel.")]);
            dubber.Speak([Reply("Daha sonra.")]);
        };
        dubber.Speak([Reply("Beni bekle.")]);
        Assert.Equal(1, await thirdStarted.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        await WaitUntil(() => audio.Played == 3);
        Assert.Equal(new[] { "Beni bekle.", "Buraya gel.", "Daha sonra." }, turns);
        Assert.Equal(0, audio.Stopped);
    }

    [Fact]
    public async Task DirectLongClipUsesExactLibraryEntryBeforeSplitting()
    {
        const string words = "Beni biraz burada bekle, sonra hep birlikte arka kapıya doğru yürüyelim.";
        using var dir = new TemporaryDialogueFolder();
        var library = new GtaDialogue(dir.Path);
        library.Clips.Save(SpeechText.Prepare(words), "male_1", new SpeechAudio([.1f,.2f,.3f],24000));
        var audio = new FakeAudio();
        var synth = new FakeSynth();
        using var server = new SubtitleServer(0);
        await using var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787, a => a())
        { Dialogue = library, FinishCurrentLine = true, Output = DubbingOutput.Computer, EmotionMode = DubbingEmotionMode.Off };
        dubber.Speak([new SpokenLine("", words) { DirectTurkish = true, ForceNarrator = true }]);
        await WaitUntil(() => audio.Played == 1);
        Assert.Empty(synth.Calls);
    }

    private sealed class TemporaryDialogueFolder : IDisposable
    {
        private readonly DirectoryInfo dir = Directory.CreateTempSubdirectory("dub-");
        public string Path => dir.FullName;
        public void Dispose() { try { dir.Delete(true); } catch (IOException) { } }
    }

    private sealed class FakeSynth : ISpeechSynthesizer
    {
        public List<(string Text, Uri Voice)> Calls { get; } = [];
        public TimeSpan Delay { get; init; }
        public int SampleCount { get; init; } = 1200;
        public Func<string, int>? SampleCountForText { get; init; }
        public Action<string>? SynthesisStarted { get; init; }
        /// <summary>Verilirse her seslendirme bu açılana kadar bekler: testler süreye değil sıraya dayanır.</summary>
        public TaskCompletionSource? Gate { get; set; }
        public Task StartAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public async Task<SpeechAudio> SynthesizeAsync(string text, Uri voice, CancellationToken cancellationToken = default)
        {
            lock (Calls) Calls.Add((text, voice));
            SynthesisStarted?.Invoke(text);
            if (Gate is { } gate) await gate.Task;
            if (Delay > TimeSpan.Zero) await Task.Delay(Delay, cancellationToken);
            // 0,05 sn ses: testler hızlı biter.
            return new SpeechAudio([.. Enumerable.Range(0, SampleCountForText?.Invoke(text) ?? SampleCount)
                .Select(i => MathF.Sin(i * 0.1f) * 0.5f)], 24000);
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeModel(FakeSynth synth) : IDubbingModel
    {
        public bool IsInstalled => true;
        public long DownloadBytes => 0;
        public Task DownloadAsync(IProgress<double> progress, CancellationToken cancellationToken) => Task.CompletedTask;
        public byte[] VoiceFile(DubbingVoice voice) => [1, 2, 3];
        public ISpeechSynthesizer CreateSynthesizer() => synth;
    }

    private sealed class FakeAudio : IAudioOutput
    {
        public int Played;
        public int Stopped;
        public Action? OnPlay;
        public byte[] LastWav = [];
        public void Play(byte[] wav)
        {
            LastWav = wav;
            Interlocked.Increment(ref Played);
            OnPlay?.Invoke();
        }
        public void Stop() => Interlocked.Increment(ref Stopped);
    }

    [Fact]
    public async Task ExpressivePlaybackFinishesAndKeepsOnlyNewestSubtitle()
    {
        var synth = new FakeSynth();
        var audio = new FakeAudio();
        using var server = new SubtitleServer(0);
        await using var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787,
            action => action()) { Output = DubbingOutput.Computer, ExpressiveSafety = true };
        audio.OnPlay = () =>
        {
            if (audio.Played != 1) return;
            var firstReplyVisible = true;
            dubber.Speak([new SpokenLine("Old.", "Eski.")], () => firstReplyVisible);
            firstReplyVisible = false;
            dubber.Speak([new SpokenLine("Latest.", "Son.")]);
        };

        dubber.Speak([new SpokenLine("First.", "İlk.")]);
        await WaitUntil(() => audio.Played == 2);

        Assert.Equal(0, audio.Stopped);
        Assert.Equal(["ilk.", "son."], synth.Calls.Select(call => call.Text));
    }

    [Fact]
    public async Task PcPlaybackFinishesTheWholeTurnAndKeepsTwoShortRepliesInOrder()
    {
        var synth = new FakeSynth();
        var audio = new FakeAudio();
        using var server = new SubtitleServer(0);
        await using var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787,
            action => action()) { Output = DubbingOutput.Computer, FinishCurrentLine = true };
        var played = new List<string>();
        dubber.PlaybackStarted += line => played.Add(line.English);
        audio.OnPlay = () =>
        {
            if (audio.Played != 1) return;
            dubber.Speak([new SpokenLine("Old.", "Eski.")]);
            dubber.Speak([new SpokenLine("Latest.", "Son.")]);
        };

        dubber.Speak([
            new SpokenLine("Hey, soldier.", "Selam, asker.", "Andrew"),
            new SpokenLine("I still have it.", "Hâlâ bende.", "Andrew"),
        ]);
        await WaitUntil(() => audio.Played == 3);

        Assert.Equal(0, audio.Stopped);
        Assert.Equal(["Hey, soldier. I still have it.", "Old.", "Latest."], played);
    }

    [Fact]
    public async Task PcPreparesLatestTurnWhileAudioIsStillPlaying()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var synth = new FakeSynth { SampleCount = 24000, SynthesisStarted = text =>
        {
            if (text == "ikinci.") started.TrySetResult();
        } };
        var audio = new FakeAudio();
        using var server = new SubtitleServer(0);
        await using var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787,
            action => action()) { Output = DubbingOutput.Computer, FinishCurrentLine = true };
        audio.OnPlay = () =>
        {
            if (audio.Played == 1) dubber.Speak([new SpokenLine("Second.", "İkinci.")]);
        };

        dubber.Speak([new SpokenLine("First.", "İlk.")]);

        await started.Task.WaitAsync(TimeSpan.FromMilliseconds(850));
        Assert.Equal(1, audio.Played);
        await WaitUntil(() => audio.Played == 2);
        Assert.Equal(0, audio.Stopped);
    }

    [Fact]
    public async Task DirectTimeoutReleasesQueueAndStopResetsDuplicateGuard()
    {
        var synth = new FakeSynth { Delay = TimeSpan.FromMilliseconds(350) };
        var audio = new FakeAudio();
        using var server = new SubtitleServer(0);
        await using var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787,
            action => action()) { Output = DubbingOutput.Computer, FinishCurrentLine = true };
        var reply = new SpokenLine("Son.", "Son.") { DirectTurkish = true };
        dubber.Speak([new SpokenLine("Eski.", "Eski.") {
            DirectTurkish = true, PlayBeforeMs = Environment.TickCount64 + 150 }]);
        dubber.Speak([reply]);
        dubber.Speak([reply]);
        await WaitUntil(() => audio.Played == 1);
        Assert.Equal(1, dubber.SuppressedDuplicates);
        Assert.Equal("son.", synth.Calls.Last().Text);
        dubber.Stop();
        dubber.Speak([reply]);
        await WaitUntil(() => audio.Played == 2);
        Assert.Equal(0, dubber.SuppressedDuplicates);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Koşul zamanında sağlanmadı");
            await Task.Delay(20);
        }
    }

    private sealed class StreetCaptionReader(params string[] captions) : ITextReader
    {
        private readonly Queue<string> frames = new(captions);
        public string Read(Frame image) => frames.TryDequeue(out var next) ? next : "";
    }

    private sealed class StreetTranslator : ITextTranslator
    {
        public int Calls { get; private set; }
        public Task<string> TranslateAsync(string source, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(source.Replace("Did you see who ran past the store?", "Dükkânın önünden kimin koştuğunu gördün mü?")
                .Replace("No, but I heard someone shout.", "Hayır, ama birinin bağırdığını duydum."));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StreetNpcCaptionsKeepTwoSpeakersAndDoNotInterrupt(bool sameCaption)
    {
        const string a = "MIRA: Did you see who ran past the store?";
        const string b = "OSCAR: No, but I heard someone shout.";
        var frames = sameCaption ? new[] { a + "\n" + b, a + "\n" + b } : new[] { a, a, b, b };
        var synth = new FakeSynth { SampleCount = 6000 };
        var audio = new FakeAudio();
        using var server = new SubtitleServer(0);
        await using var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787,
            action => action()) { Output = DubbingOutput.Computer, FinishCurrentLine = true };
        var pipeline = new SubtitlePipeline(new StreetCaptionReader(frames), new StreetTranslator(), server)
            { KeepPendingDialogue = true };
        var submitted = new List<SpokenLine>();
        var played = new System.Collections.Concurrent.ConcurrentQueue<string?>();
        pipeline.SpeechReady += (lines, current) => { submitted.AddRange(lines); dubber.Speak(lines, current); };
        dubber.PlaybackStarted += line => played.Enqueue(line.Speaker);
        foreach (var _ in frames)
        {
            await pipeline.ProcessAsync(Frame.Blank(64, 64), new CropRegion());
            await pipeline.WaitForTranslationsAsync();
        }
        await WaitUntil(() => audio.Played == 2);
        Assert.Equal(["MIRA", "OSCAR"], played);
        Assert.Equal(0, audio.Stopped);
        Assert.Equal(2, submitted.Count);
        Assert.All(submitted, line => Assert.True(line.EstimatedSourceEndMs.HasValue));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PcPlaybackFinishesEvenWhenSubtitleExpiresAndReplacementIsReady(bool replaces)
    {
        var synth = new FakeSynth { SampleCount = 48000 };
        var audio = new FakeAudio();
        using var server = new SubtitleServer(0);
        await using var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787,
            action => action()) { Output = DubbingOutput.Computer, FinishCurrentLine = true };
        var current = true;
        audio.OnPlay = () =>
        {
            if (audio.Played != 1) return;
            if (replaces) Volatile.Write(ref current, false);
            dubber.Speak([new SpokenLine("Second.", "İkinci.")], () => true);
        };
        dubber.Speak([new SpokenLine("First.", "İlk.")], () => Volatile.Read(ref current));
        await WaitUntil(() => audio.Played == 2);
        Assert.Equal(0, audio.Stopped);
    }

    [Fact]
    public async Task PcPlaybackSpeedsUpALongTurnWhenTheNextDeadlineIsNear()
    {
        var synth = new FakeSynth { SampleCount = 48000 };
        var audio = new FakeAudio();
        using var server = new SubtitleServer(0);
        await using var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787,
            action => action()) { Output = DubbingOutput.Computer, FinishCurrentLine = true };
        var now = Environment.TickCount64;
        dubber.Speak([
            new("Opening.", "Başlangıç.", "Jason"),
            new("Urgent.", "Acele.", "Mattia", NewTurn: true) { PlayBeforeMs = now + 1200 },
        ]);
        await WaitUntil(() => audio.Played == 1);

        var normal = new SpeechAudio(
            [.. Enumerable.Range(0, synth.SampleCount).Select(i => MathF.Sin(i * 0.1f) * 0.5f)], 24000)
            .Tightened().WithVoiceRate(dubber.Cast.Assignments["JASON"].PlaybackRate());
        var playedAudio = SpeechAudio.FromWav(audio.LastWav);
        Assert.Equal(normal.WithVoiceRate(1.15).Samples.Length, playedAudio.Samples.Length);
        Assert.Equal(24000, playedAudio.SampleRate);
        Assert.All(playedAudio.Samples, sample => Assert.True(float.IsFinite(sample) && Math.Abs(sample) <= 1f));
        Assert.InRange(playedAudio.Samples.Max(sample => Math.Abs(sample)), 0.1f, 0.6f);
        Assert.True(playedAudio.Duration < normal.Duration);
        await WaitUntil(() => dubber.LateLines == 1);
        Assert.Equal(1, audio.Played);
        Assert.Equal(0, audio.Stopped);
    }

    [Fact]
    public async Task RapidCharacterTurnsKeepTheirOrderAndDiscardOverloadBeforePlayback()
    {
        // Keep the opening long enough to expire the prepared turn. Short replies leave
        // scheduling headroom within the production three-second queue budget.
        var synth = new FakeSynth { SampleCountForText = text => text.Contains("Başlangıç") ? 19000 : 7200 };
        var audio = new FakeAudio();
        using var server = new SubtitleServer(0);
        await using var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787,
            action => action()) { Output = DubbingOutput.Computer, FinishCurrentLine = true };
        var played = new System.Collections.Concurrent.ConcurrentQueue<string>();
        dubber.PlaybackStarted += line => played.Enqueue(line.English);
        audio.OnPlay = () =>
        {
            if (audio.Played != 1) return;
            var now = Environment.TickCount64;
            dubber.Speak([new("Expired.", "Süresi geçti.", "Jason") { PlayBeforeMs = now + 80 }]);
            dubber.Speak([new("Low priority.", "Eskimiş.")]);
            dubber.Speak([new("Next.", "Sıradaki.", "Mattia", NewTurn: true)]);
            dubber.Speak([new("Latest.", "En yeni.", "Kat", NewTurn: true)]);
            dubber.Speak([new("Answer.", "Cevap.", "Lucia", NewTurn: true)]);
        };

        dubber.Speak([new("Opening.", "Başlangıç.", "Jason")]);
        await WaitUntil(() => audio.Played == 4);

        Assert.Equal(["Opening.", "Next.", "Latest.", "Answer."], played);
        Assert.Equal(0, audio.Stopped);
        Assert.True(dubber.LateLines >= 1);
        Assert.True(dubber.Timing.DroppedLines >= 1);
    }

    [Fact]
    public async Task StopBeforePlaybackClearsTheQueueAndPreventsOldAudio()
    {
        var synth = new FakeSynth();
        var audio = new FakeAudio();
        using var server = new SubtitleServer(0);
        await using var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787,
            action => action()) { Output = DubbingOutput.Computer, FinishCurrentLine = true };
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        dubber.PlaybackStarted += line =>
        {
            if (line.English != "First.") return;
            dubber.Stop();
            stopped.TrySetResult();
        };

        dubber.Speak([new("First.", "İlk."), new("Queued.", "Sırada.", NewTurn: true)]);
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5));
        dubber.Speak([new("Fresh.", "Yeni.")]);
        await WaitUntil(() => audio.Played > 0);

        Assert.Equal(1, audio.Played);
        Assert.Equal(1, audio.Stopped);
    }

    [Fact]
    public async Task ExpiredPcLineDoesNotReachSynthesis()
    {
        var synth = new FakeSynth();
        var audio = new FakeAudio();
        using var server = new SubtitleServer(0);
        await using var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787,
            action => action()) { Output = DubbingOutput.Computer, FinishCurrentLine = true };
        dubber.Speak([new("Too late.", "Çok geç.") { PlayBeforeMs = Environment.TickCount64 - 1 }]);
        await WaitUntil(() => dubber.LateLines == 1);
        Assert.Empty(synth.Calls);
        Assert.Equal(0, audio.Played);
    }

    [Fact]
    public void SourceDurationAccountsForLongWordsAndPausesWithoutUnboundedGrowth()
    {
        Assert.Equal(1500L, LiveDialogueFit.EstimateSourceEnd("Go!", 0));
        Assert.True(LiveDialogueFit.EstimateSourceEnd("Unbelievable, extraordinary circumstances.", 0) >
                    LiveDialogueFit.EstimateSourceEnd("We can go.", 0));
        Assert.Equal(8000L, LiveDialogueFit.EstimateSourceEnd(new string('a', 500), 0));
    }

    [Fact]
    public void PlaybackBudgetUsesGraceOnlyWithoutKnownSuccessor()
    {
        Assert.Equal(1590L, LiveDialogueFit.PlaybackBudget(2000, null, 1000));
        Assert.Equal(940L, LiveDialogueFit.PlaybackBudget(2000, 2500, 1000));
        Assert.Equal(440L, LiveDialogueFit.PlaybackBudget(2000, 1500, 1000));
        Assert.Null(LiveDialogueFit.PlaybackBudget(null, null, 1000));
    }

    [Fact]
    public void RetryBudgetRespectsGraceAndMeasuredSynthesisCost()
    {
        Assert.False(LiveDialogueFit.ShouldRetry(1400, 2000, 3000, 1000, false, 200));
        Assert.True(LiveDialogueFit.ShouldRetry(2400, 2000, 3000, 1000, true, 200));
        Assert.False(LiveDialogueFit.ShouldRetry(2400, 2000, 3000, 1000, true, 900));
        Assert.False(LiveDialogueFit.ShouldRetry(2400, 2000, 1500, 1000, true, 200));
    }

    [Fact]
    public async Task PcRetriesOnceWithEquivalentShorterSpeechAndKeepsTheOriginalTranslation()
    {
        var synth = new FakeSynth { SampleCountForText = text => text.Contains("şu anda") ? 72000 : 6000 };
        var audio = new FakeAudio();
        using var server = new SubtitleServer(0);
        await using var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787,
            action => action()) { Output = DubbingOutput.Computer, FinishCurrentLine = true };
        var original = "Şu anda kuzey kapısını açma, Jason.";
        string? reported = null;
        dubber.PlaybackStarted += line => reported = line.Turkish;
        dubber.Speak([new("Don't open the north gate now, Jason.", original, "Jason")
            { EstimatedSourceEndMs = Environment.TickCount64 + 1600 }]);
        await WaitUntil(() => audio.Played == 1);

        Assert.Equal(["şu anda kuzey kapısını açma, Jason.", "şimdi kuzey kapısını açma, Jason."],
            synth.Calls.Select(call => call.Text));
        Assert.Equal(original, reported);
        Assert.Equal(0, audio.Stopped);
    }

    [Fact]
    public async Task ExpiredPreparedSuccessorDoesNotDropAnOtherwisePlayablePcTurn()
    {
        var synth = new FakeSynth { SampleCount = 19000 };
        var audio = new FakeAudio();
        using var server = new SubtitleServer(0);
        await using var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787,
            action => action()) { Output = DubbingOutput.Computer, FinishCurrentLine = true };
        var started = new System.Collections.Concurrent.ConcurrentQueue<string>();
        dubber.PlaybackStarted += line => started.Enqueue(line.English);
        var now = Environment.TickCount64;
        dubber.Speak([
            new("Keep going.", "Devam et.", "Jason") { EstimatedSourceEndMs = now + 515 },
            new("Expired.", "Süresi geçti.", "Lucia", NewTurn: true) { PlayBeforeMs = now - 1 }
        ]);
        await WaitUntil(() => audio.Played == 1);

        Assert.Equal(["Keep going."], started);
        Assert.Equal(1, dubber.LateLines);
        Assert.Equal(0, audio.Stopped);
        Assert.Single(synth.Calls);
    }

    [Fact]
    public async Task PcSkipsUnfittableAudioBeforePlaybackAndContinuesWithTheNextTurn()
    {
        var synth = new FakeSynth { SampleCountForText = text => text.Contains("bekleme") ? 72000 : 6000 };
        var audio = new FakeAudio();
        using var server = new SubtitleServer(0);
        await using var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787,
            action => action()) { Output = DubbingOutput.Computer, FinishCurrentLine = true };
        var started = new System.Collections.Concurrent.ConcurrentQueue<string>();
        dubber.PlaybackStarted += line => started.Enqueue(line.English);
        dubber.Speak([
            new("Do not wait for me at gate 12.", "12 numaralı kapıda beni bekleme.", "Jason")
                { EstimatedSourceEndMs = Environment.TickCount64 + 1000 },
            new("Okay.", "Tamam.", "Lucia", NewTurn: true)
        ]);
        await WaitUntil(() => audio.Played == 1);

        Assert.Equal(["Okay."], started);
        Assert.Equal(1, dubber.LateLines);
        Assert.Equal(0, audio.Stopped);
        Assert.Equal(2, synth.Calls.Count);
    }

    [Fact]
    public async Task DialogueThatEndsDuringSynthesisNeverStartsPlaying()
    {
        var synthesis = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var synth = new FakeSynth { Gate = synthesis };
        var audio = new FakeAudio();
        using var server = new SubtitleServer(0);
        await using var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787,
            action => action()) { Output = DubbingOutput.Computer };
        var current = 1;
        dubber.Speak([new SpokenLine("Old line.", "Eski replik.")], () => Volatile.Read(ref current) != 0);
        try
        {
            await WaitUntil(() => { lock (synth.Calls) return synth.Calls.Count > 0; });
            Volatile.Write(ref current, 0);
        }
        finally { synthesis.TrySetResult(); }
        await WaitUntil(() => dubber.LateLines == 1);
        Assert.Equal(0, audio.Played);
    }

    [Fact]
    public async Task LinesAreVoicedInOrderWithEmotionAndTheCharactersVoice()
    {
        var synth = new FakeSynth();
        var audio = new FakeAudio();
        using var server = new SubtitleServer(0);
        var saved = new System.Collections.Concurrent.ConcurrentDictionary<string, DubbingVoice>();
        var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787, action => action())
        {
            Output = DubbingOutput.Computer,
        };
        dubber.VoiceAssigned += (name, voice) => saved[name] = voice;
        dubber.Speak([new SpokenLine("Get back!", "Geri çekil!", "KRATOS"), new SpokenLine("Okay.", "Tamam.", "Freya")]);
        await WaitUntil(() => audio.Played == 2);

        Assert.Equal("[kızgın] geri çekil!", synth.Calls[0].Text);
        Assert.Equal("tamam.", synth.Calls[1].Text);
        Assert.StartsWith("http://127.0.0.1:8787/voices/male_", synth.Calls[0].Voice.AbsoluteUri);
        Assert.StartsWith("http://127.0.0.1:8787/voices/female_", synth.Calls[1].Voice.AbsoluteUri);
        Assert.Equal(2, saved.Count);
        await dubber.DisposeAsync();
    }

    [Fact]
    public async Task QueuedAutomaticVoiceCannotReplaceAManualChoice()
    {
        var synth = new FakeSynth();
        using var server = new SubtitleServer(0);
        var queued = new System.Collections.Concurrent.ConcurrentQueue<Action>();
        await using var dubber = new Dubber(new FakeModel(synth), new FakeAudio(),
            () => server, () => 8787, queued.Enqueue) { Output = DubbingOutput.Computer };
        var notifications = 0;
        dubber.VoiceAssigned += (name, voice) =>
        {
            if (dubber.Cast.TryApplyAutomaticVoice(name, voice, DateTimeOffset.UtcNow)) notifications++;
        };
        dubber.Speak([new SpokenLine("Hello.", "Merhaba.", "Mandy")]);
        await WaitUntil(() => !queued.IsEmpty);

        var edited = dubber.Cast.Copy();
        edited.Assign(DubbingVoice.Female6, "Mandy");
        dubber.Cast = edited;
        while (queued.TryDequeue(out var action)) action();

        Assert.Equal(0, notifications);
        Assert.Equal(DubbingVoice.Female6, dubber.Cast.Assignments["MANDY"]);
    }

    [Fact]
    public async Task SwitchingGameDropsOldVoiceNotificationsAndWaitingLines()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var synth = new FakeSynth { Gate = release };
        using var server = new SubtitleServer(0);
        var queued = new System.Collections.Concurrent.ConcurrentQueue<Action>();
        await using var dubber = new Dubber(new FakeModel(synth), new FakeAudio(),
            () => server, () => 8787, queued.Enqueue) { Output = DubbingOutput.Computer };
        var notifications = 0;
        dubber.VoiceAssigned += (_, _) => notifications++;
        dubber.Speak([new SpokenLine("First.", "Birinci.", "Old game"), new SpokenLine("Second.", "İkinci.", "Old NPC")]);
        try
        {
            await WaitUntil(() => !queued.IsEmpty);
            dubber.SwitchCast(new VoiceCast());
            while (queued.TryDequeue(out var action)) action();
            Assert.Equal(0, notifications);
            Assert.Equal(0, dubber.Timing.PendingLines);
            Assert.Empty(dubber.Cast.Assignments);
        }
        finally { release.TrySetResult(); }
    }

    [Fact]
    public async Task OldLinesAreDroppedWhenSpeechFallsBehind()
    {
        var synth = new FakeSynth();
        var audio = new FakeAudio();
        using var server = new SubtitleServer(0);
        var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787, action => action()) { Output = DubbingOutput.Computer };
        dubber.Speak([.. Enumerable.Range(1, 6).Select(i => new SpokenLine($"Line {i}.", $"Satır {i}."))]);
        await WaitUntil(() => audio.Played == Dubber.Backlog);
        await Task.Delay(200);
        Assert.Equal(Dubber.Backlog, audio.Played);
        Assert.Equal("satır dört.", synth.Calls[0].Text);
        await dubber.DisposeAsync();
    }

    /// Yeni altyazı geldiğinde eski altyazının bekleyen cümleleri seslendirilmez; dublaj geride kalmaz.
    [Fact]
    public async Task NewSubtitleDropsPendingLinesOfOlderOnes()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var synth = new FakeSynth { Gate = gate };
        var audio = new FakeAudio();
        using var server = new SubtitleServer(0);
        var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787, action => action()) { Output = DubbingOutput.Computer };
        dubber.Speak([new SpokenLine("One.", "Bir."), new SpokenLine("Two.", "İki."), new SpokenLine("Three.", "Üç.")]);
        await WaitUntil(() => { lock (synth.Calls) return synth.Calls.Count == 1; });
        dubber.Speak([new SpokenLine("Next.", "Sonraki.")]);
        gate.SetResult();
        await WaitUntil(() => synth.Calls.Any(call => call.Text == "sonraki."));
        lock (synth.Calls) Assert.DoesNotContain(synth.Calls, call => call.Text is "iki." or "üç.");
        await dubber.DisposeAsync();
    }

    /// <summary>Dublaj yazının gerisinde kalmaz: yeni altyazı gelince çalan eski cümle kesilir.</summary>
    [Fact]
    public async Task NewSubtitleCutsTheLineStillPlaying()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var synth = new FakeSynth { Gate = gate };
        var audio = new FakeAudio();
        using var server = new SubtitleServer(0);
        var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787, action => action()) { Output = DubbingOutput.Computer };
        dubber.Speak([new SpokenLine("One.", "Bir.")]);
        await WaitUntil(() => { lock (synth.Calls) return synth.Calls.Count == 1; });
        dubber.Speak([new SpokenLine("Next.", "Sonraki.")]);
        Assert.Equal(1, audio.Stopped);
        gate.SetResult();
        await WaitUntil(() => audio.Played == 1);
        await Task.Delay(300);
        Assert.Equal(1, audio.Played);
        lock (synth.Calls) Assert.Contains(synth.Calls, call => call.Text == "sonraki.");
        await dubber.DisposeAsync();
    }

    [Fact]
    public async Task TimingTracksDroppedLinesWithoutSavingDialogueText()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var synth = new FakeSynth { Gate = gate };
        var audio = new FakeAudio();
        using var server = new SubtitleServer(0);
        var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787, action => action())
            { Output = DubbingOutput.Computer };
        dubber.Speak([.. Enumerable.Range(1, 6).Select(i => new SpokenLine($"English {i}.", $"Türkçe {i}."))]);
        await WaitUntil(() => { lock (synth.Calls) return synth.Calls.Count == 1; });
        Assert.Equal(3, dubber.Timing.DroppedLines);
        dubber.Speak([new SpokenLine("New.", "Yeni.")]);
        Assert.True(dubber.Timing.InterruptedGenerations >= 1);
        gate.SetResult();
        await WaitUntil(() => audio.Played == 1);
        Assert.Equal(0, dubber.Timing.PendingLines);
        await dubber.DisposeAsync();
    }

    [Fact]
    public async Task CheckboxCanPauseAndResumeWithSameWarmSpeechEngine()
    {
        var synth = new FakeSynth();
        var audio = new FakeAudio();
        using var server = new SubtitleServer(0);
        var dubber = new Dubber(new FakeModel(synth), audio,
            () => server, () => 8787, action => action()) { Output = DubbingOutput.Headset };
        dubber.Prepare();
        dubber.Speak([new SpokenLine("One.", "Bir.")]);
        await WaitUntil(() => audio.Played == 1);
        // Mirrors the live checkbox path: Stop Turkish speech, not the
        // hundreds-of-MB Pocket TTS model or the game PCM mixer.
        dubber.Stop();
        dubber.Prepare();
        dubber.Speak([new SpokenLine("Two.", "İki.")]);
        await WaitUntil(() => audio.Played == 2);
        Assert.Equal(2, synth.Calls.Count);
        await dubber.DisposeAsync();
    }

    [Fact]
    public async Task DisableThenEnableCreatesNewDubberWithoutStoppingSubtitleCapture()
    {
        var audio = new FakeAudio();
        using var server = new SubtitleServer(0);
        var first = new Dubber(new FakeModel(new FakeSynth()), audio,
            () => server, () => 8787, action => action()) { Output = DubbingOutput.Headset };
        first.Prepare();
        first.Speak([new SpokenLine("Stop.", "Dur.")]);
        await WaitUntil(() => audio.Played == 1);
        await first.DisposeAsync();
        var stopped = audio.Stopped;
        var second = new Dubber(new FakeModel(new FakeSynth()), audio,
            () => server, () => 8787, action => action()) { Output = DubbingOutput.Headset };
        second.Prepare();
        second.Speak([new SpokenLine("Go.", "Git.")]);
        await WaitUntil(() => audio.Played == 2);
        Assert.True(audio.Stopped >= stopped);
        await second.DisposeAsync();
    }

    [Fact]
    public async Task AgonProfilePlaysThroughWindowsAudioOutput()
    {
        var audio = new FakeAudio();
        using var server = new SubtitleServer(0);
        var dubber = new Dubber(new FakeModel(new FakeSynth()), audio, () => server, () => 8787, action => action())
        {
            Output = DubbingOutput.Agon,
        };
        dubber.Speak([new SpokenLine("Hello.", "Merhaba.")]);
        await WaitUntil(() => audio.Played == 1);
        await dubber.DisposeAsync();
    }

    [Fact]
    public async Task HeadsetProfileUsesWindowsOutputWithoutClaimingPs5UsbRouting()
    {
        var audio = new FakeAudio();
        using var server = new SubtitleServer(0);
        var dubber = new Dubber(new FakeModel(new FakeSynth()), audio, () => server, () => 8787, action => action())
        {
            Output = DubbingOutput.Headset,
        };
        dubber.Speak([new SpokenLine("Hello.", "Merhaba.")]);
        await WaitUntil(() => audio.Played == 1);
        await dubber.DisposeAsync();
    }

    [Fact]
    public async Task PreviewAlwaysPlaysOnTheComputer()
    {
        var synth = new FakeSynth();
        var audio = new FakeAudio();
        using var server = new SubtitleServer(0);
        var dubber = new Dubber(new FakeModel(synth), audio, () => server, () => 8787, action => action()) { Output = DubbingOutput.Tv };
        dubber.Preview(DubbingVoice.Female2);
        await WaitUntil(() => audio.Played == 1);
        Assert.EndsWith("/voices/female_2.wav", synth.Calls[0].Voice.AbsoluteUri);
        await dubber.DisposeAsync();
    }
}

public class AppVersionTests
{
    [Theory]
    [InlineData("0.1.0-beta.10", "0.1.0-beta.9", true)]
    [InlineData("0.1.0", "0.1.0-beta.12", true)]
    [InlineData("0.2.0-beta.1", "0.1.0", true)]
    [InlineData("v0.1.0-beta.9", "0.1.0-beta.9", false)]
    [InlineData("0.1.0-beta.9", "0.1.0-beta.10", false)]
    [InlineData("0.1.0-beta.9", "0.1.0", false)]
    public void PreReleaseNumbersCompareAsNumbers(string candidate, string current, bool newer) =>
        Assert.Equal(newer, AppVersion.IsNewer(candidate, current));
}
