// SPDX-License-Identifier: AGPL-3.0-only
using System.IO;
using System.Text.Json;
using CouchSubs.Core.Dubbing;
using SherpaOnnx;

namespace CouchSubs.App.Services;

/// <summary>
/// Runs ONLY in a dedicated child process launched with --speaker-worker.
/// All native Sherpa calls are isolated from the WPF/PS5/audio parent.
/// Input is bounded line-delimited JSON. Learned profiles are local; raw PCM is never persisted.
/// </summary>
internal static class IsolatedSpeakerWorker
{
    private sealed record Packet(string? Pcm, int Channels, int Rate, bool Speech,
        string? Game, string? RenameFrom, string? RenameTo, bool ForgetGame, string? ForgetSpeaker,
        string? Label, int Utterance, long Sequence, long Scope);
    private static void Reply(object value)
    {
        Console.Out.WriteLine(JsonSerializer.Serialize(value));
        Console.Out.Flush();
    }

    public static int Run()
    {
        // Never allow app startup paths, Velopack or WPF in the inference child.
        try
        {
            var model = SherpaSpeakerService.ModelPath;
            if (!File.Exists(model))
            {
                Reply(new { protocol = 1, ready = false, modelLoaded = false });
                return 2;
            }
            var external = Environment.GetEnvironmentVariable("COUCHSUBS_PXPLAY_SPEAKER") == "1";
            using var extractor = new GtaSpeakerEncoder(model, requestGpu: (external || File.Exists(AppPaths.GtaSpeakerReferences)) &&
                Environment.GetEnvironmentVariable("COUCHSUBS_DISABLE_SPEAKER_DIRECTML") != "1");
            if (extractor.Dimensions <= 0)
            {
                Reply(new { protocol = 1, ready = false, modelLoaded = false });
                return 3;
            }
            using var emotion = LocalEmotionWorker.TryOpen(extractor.DirectMlRuntimeReady, extractor.DirectMlDeviceIndex ?? 0);
            var registry = new HybridSpeakerRegistry();
            var memory = new GameSpeakerMemory(AppPaths.SpeakerMemory);
            List<string> profileIssues = [];
            var memoryWritable = true;
            var references = new GtaReferenceSpeakerBank();
            string? refinementId = null;
            DateTime? baseWriteTime = null;
            var refinementPath = AppPaths.GtaSpeakerReferences + ".refined";
            if (File.Exists(AppPaths.GtaSpeakerReferences))
            {
                try
                {
                    var referenceModelHash = GtaReferenceSpeakerBank.ModelHash(model);
                    references = GtaReferenceSpeakerBank.Load(AppPaths.GtaSpeakerReferences, referenceModelHash, extractor.Dimensions, upgrade: true);
                    baseWriteTime = File.GetLastWriteTimeUtc(AppPaths.GtaSpeakerReferences);
                    refinementId = referenceModelHash + ":" + GtaReferenceSpeakerBank.ModelHash(AppPaths.GtaSpeakerReferences);
                    if (File.Exists(refinementPath))
                        references = GtaReferenceSpeakerBank.Load(refinementPath, refinementId, extractor.Dimensions);
                }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
                { /* An invalid local reference file must not disable game learning. */ }
            }
            var learned = new GtaReferenceSpeakerBank();
            var learnedPath = AppPaths.GtaSpeakerReferences + ".pxplay";
            string? learnedModel = null;
            if (external)
            {
                try
                {
                    var hash = GtaReferenceSpeakerBank.ModelHash(model);
                    learned = SpeakerProfileRecovery.Load(learnedPath,
                        path => GtaReferenceSpeakerBank.Load(path, hash, extractor.Dimensions),
                        profileIssues.Add) ?? new GtaReferenceSpeakerBank();
                    learnedModel = hash;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    profileIssues.Add("profile_access_failed");
                }
            }
            var learning = new PxPlayProfileLearning(references, learned);
            bool SaveLearned(bool forget = false)
            {
                if (learnedModel is null) return false;
                try
                {
                    learned.Save(learnedPath, learnedModel, preservePrevious: !forget);
                    return true;
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
            }
            string? activeGame = null;
            var samples = new float[32000];
            var count = 0;
            var quietSamples = 0;
            string? windowLabel = null;
            var windowUtterance = 0;
            long lastSequence = 0, lastScope = 0;
            var attempted = new HashSet<(string Name, int Utterance)>();
            var profiles = GtaCharacterCatalog.Embedded.Characters.Select(character => GtaCharacterCatalog.VoiceKey(character))
                .Distinct(StringComparer.Ordinal).Select(name => new
                {
                    name, count = (references.Get(name)?.Count ?? 0) + (learned.Get(name)?.Count ?? 0)
                }).Where(profile => profile.count > 0).ToArray();
            Reply(new { protocol = 1, ready = true, modelLoaded = true, profiles, profileIssues,
                cpuWarmupMs = emotion?.CpuWarmupMs, gpuWarmupMs = emotion?.GpuWarmupMs,
                workerRssBytes = Environment.WorkingSet,
                directMlAdapter = extractor.DirectMlAdapter, directMlDeviceIndex = extractor.DirectMlDeviceIndex });
            profileIssues.Clear();
            string? input;
            while ((input = Console.In.ReadLine()) is not null)
            {
                if (input.Length is 0 or > 150000) return 4;
                Packet? packet;
                try { packet = JsonSerializer.Deserialize<Packet>(input, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }); }
                catch (JsonException) { return 5; }
                if (packet is null) return 6;
                var droppedLabel = windowLabel;
                var droppedSamples = count;
                string? droppedReason = null;
                var requestedGame = GameSpeakerMemory.NormalizeGame(packet.Game);
                if (!string.Equals(activeGame, requestedGame, StringComparison.OrdinalIgnoreCase))
                {
                    droppedReason = "game_changed";
                    activeGame = requestedGame;
                    registry.Reset();
                    memoryWritable = true;
                    try { memory.Load(activeGame, registry, profileIssues.Add); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                    {
                        memoryWritable = false;
                        profileIssues.Add("profile_access_failed");
                    }
                    count = 0;
                    references.ResetContinuity();
                    learning.Reset();
                    emotion?.Reset();
                    quietSamples = 0;
                    attempted.Clear();
                }
                if (packet.Scope != lastScope || packet.Sequence != lastSequence + 1)
                {
                    droppedReason ??= packet.Scope != lastScope ? "scope_changed" : "packet_gap";
                    quietSamples = 0;
                    count = 0;
                    emotion?.Reset();
                    references.ResetContinuity();
                }
                lastScope = packet.Scope;
                lastSequence = packet.Sequence;
                if (packet.ForgetGame)
                {
                    count = 0;
                    registry.Reset();
                    if (memoryWritable) memory.Delete(activeGame);
                    if (external && GtaReferenceSpeakerBank.AppliesTo(activeGame))
                    {
                        learning.Reset();
                        foreach (var character in GtaCharacterCatalog.Embedded.Characters)
                            learned.Forget(character.Name);
                        SaveLearned(forget: true);
                    }
                    Reply(new { protocol = 1, ready = true, modelLoaded = true });
                    continue;
                }
                if (packet.RenameFrom is not null && packet.RenameTo is not null)
                {
                    count = 0;
                    if (registry.Rename(packet.RenameFrom, packet.RenameTo) && memoryWritable)
                        memory.Save(activeGame, registry);
                    Reply(new { protocol = 1, ready = true, modelLoaded = true });
                    continue;
                }
                if (packet.ForgetSpeaker is not null)
                {
                    count = 0;
                    if (external && GtaReferenceSpeakerBank.AppliesTo(activeGame))
                    {
                        var key = GtaCharacterCatalog.MatchSpeaker(packet.ForgetSpeaker);
                        if (key is not null)
                        {
                            learning.ResetCharacter(key);
                            var removed = learned.Forget(key);
                            var savedReset = !removed || SaveLearned(forget: true);
                            if (!savedReset) profileIssues.Add("profile_write_failed");
                            Reply(new { protocol = 1, ready = true, modelLoaded = true,
                                resetCharacter = key, resetSaved = savedReset, profileIssues });
                            profileIssues.Clear();
                            continue;
                        }
                    }
                    if (registry.Forget(packet.ForgetSpeaker) && memoryWritable)
                        memory.Save(activeGame, registry, preservePrevious: false);
                    Reply(new { protocol = 1, ready = true, modelLoaded = true });
                    continue;
                }
                if (packet.Channels is < 1 or > 2 ||
                    (packet.Rate != 16000 && packet.Rate != 48000) ||
                    packet.Pcm is null || packet.Pcm.Length > 130000) return 6;
                byte[] bytes;
                try { bytes = Convert.FromBase64String(packet.Pcm); }
                catch (FormatException) { return 7; }
                if (bytes.Length is < 2 or > 192000 || bytes.Length % (2 * packet.Channels) != 0) return 8;

                var data = new short[bytes.Length / 2];
                Buffer.BlockCopy(bytes, 0, data, 0, bytes.Length);
                var frames = data.Length / packet.Channels;
                var stride = packet.Rate / 16000;
                SpeakerIdentityResult? identity = null;
                double? inferenceMs = null;
                long? learnedSamples = null;
                float? characterPitch = null;
                string? pitchCharacter = null;
                string? learnedCharacter = null, matchStatus = null, enrollmentStatus = null;
                float? best = null, runnerUp = null;
                int? pendingSamples = null;
                string? windowEnd = droppedReason;
                double windowMs = droppedSamples / 16d;
                if (external && droppedReason is not null && droppedSamples > 0 && droppedLabel is not null)
                {
                    enrollmentStatus = "discarded";
                    learnedCharacter = droppedLabel;
                }
                var labelChanged = count > 0 && (!string.Equals(packet.Label, windowLabel, StringComparison.Ordinal) || packet.Utterance != windowUtterance);
                if (external && count > 0 && windowLabel is not null && !packet.Speech && !labelChanged)
                    quietSamples += frames / stride;
                var bridge = external && count > 0 && !packet.Speech && !labelChanged && windowLabel is not null && quietSamples <= 4000;
                var ended = labelChanged || !packet.Speech && !bridge;
                if (ended)
                {
                    var boundary = labelChanged ? packet.Label is null ? "cue_lost" : "speaker_changed" : "vad_gap";
                    if (external && (PxPlayEnrollmentWindow.CanMatchShortLine(count) ||
                        PxPlayEnrollmentWindow.CanCollectShort(count, windowLabel)))
                        Evaluate(complete: false, boundary);
                    else if (external && windowLabel is not null && count > 0)
                    {
                        enrollmentStatus = "short_window";
                        learnedCharacter = windowLabel;
                        windowEnd = boundary;
                        windowMs = count / 16d;
                    }
                    count = 0;
                    quietSamples = 0;
                    references.ResetContinuity();
                }
                // Collect completed inference before offering more audio, so a ready result
                // cannot block the next retry opportunity in this packet.
                var emotionResult = emotion?.Take(packet.Scope, packet.Label, packet.Utterance);
                string? emotionOffer = null;
                int emotionSamples = count;
                for (var frame = 0; packet.Speech && frame < frames; frame += stride)
                {
                    var sum = 0f;
                    var taps = 0;
                    for (var tap = 0; tap < stride && frame + tap < frames; tap++)
                    {
                        var position = (frame + tap) * packet.Channels;
                        sum += packet.Channels == 2
                            ? (data[position] + data[position + 1]) / 65536f
                            : data[position] / 32768f;
                        taps++;
                    }
                    if (count == 0)
                    {
                        windowLabel = packet.Label;
                        windowUtterance = packet.Utterance;
                    }
                    samples[count++] = sum / taps;
                    emotionSamples = Math.Max(emotionSamples, count);
                    // Affect classification is not identity enrollment. A confirmed, single
                    // named OCR cue with contiguous voiced PCM suffices; never persist identity here.
                    if (OriginalEmotionPolicy.ShouldOffer(count) && packet.Utterance > 0 && windowLabel is { } cue &&
                        cue == packet.Label && windowUtterance == packet.Utterance &&
                        OriginalEmotionPolicy.CueKey(cue) == cue)
                        emotionOffer = emotion?.Offer(samples.AsSpan(0, count), cue, windowUtterance, packet.Scope) ?? "model_unavailable";
                    if (count < samples.Length) continue;
                    Evaluate(complete: true, "window_full");
                    count = 0;
                    quietSamples = 0;
                }
                if (emotionResult is null && emotion?.CompletedThisPacket != true)
                    emotionResult = emotion?.Take(packet.Scope, packet.Label, packet.Utterance);
                var emotionAdmission = OriginalEmotionPolicy.Admission(true, emotion is not null,
                    !string.IsNullOrWhiteSpace(activeGame), packet.Label, packet.Utterance, packet.Speech, emotionSamples);
                Reply(new { protocol = 1, ready = true, modelLoaded = true, emotionAdmission, emotionSamples,
                    emotionResult, emotionOffer, emotionOutcome = emotion?.LastOutcome, emotionBackend = emotion?.Backend,
                    emotionCpuMs = emotion?.CompletedThisPacket == true ? emotion.CpuMs : null, emotionGpuMs = emotion?.CompletedThisPacket == true ? emotion.GpuMs : null,
                    emotionGpuStatus = emotion?.CompletedThisPacket == true ? emotion.GpuStatus : null, speaker = identity?.Name, confidence = identity?.Confidence,
                    reference = identity?.FromReferenceBank == true, backend = extractor.Backend, inferenceMs,
                    referenceSamples = identity?.ReferenceSamples, learnedSamples, learnedCharacter, matchStatus, best, runnerUp,
                    enrollmentStatus, pendingSamples, windowMs, windowEnd, profileIssues, characterPitch, pitchCharacter });
                profileIssues.Clear();

                void Evaluate(bool complete, string boundary)
                {
                    var started = System.Diagnostics.Stopwatch.GetTimestamp();
                    var vector = extractor.Extract(complete ? samples : PxPlayEnrollmentWindow.Repeat(samples.AsSpan(0, count), samples.Length));
                    if (external && windowLabel is { } evaluated)
                    {
                        learnedCharacter = evaluated;
                        windowMs = count / 16d;
                        windowEnd = boundary;
                        enrollmentStatus = vector.Length == 0 ? "invalid_embedding" : "duplicate_or_unavailable";
                    }
                    if (vector.Length > 0)
                    {
                        var before = registry.Count;
                        var revision = references.Revision;
                        var gta = GtaReferenceSpeakerBank.AppliesTo(activeGame);
                        var shortEnrollment = external && PxPlayEnrollmentWindow.CanCollectShort(count, windowLabel);
                        var result = gta && !shortEnrollment ? references.Match(vector, allowRefinement: !external,
                            Environment.TickCount64, supplemental: external ? learned : null,
                            observe: (status, first, second) => (matchStatus, best, runnerUp) = (status, first, second)) : null;

                        if (external && gta && learnedModel is not null && windowLabel is { } label &&
                            attempted.Count < 16384 && attempted.Add((label, windowUtterance)))
                        {
                            if (!shortEnrollment && learned.Get(label) is { IndependentlyVerified: true } existing &&
                                result?.Name == label && learned.Match(vector)?.Name == label)
                            {
                                if (existing.PitchObservations.Length < 5 &&
                                    AcousticPitch.Measure(samples.AsSpan(0, count), 16000) is float hz &&
                                    learned.RecordPitch(label, hz))
                                    SaveLearned();
                                characterPitch = AcousticPitch.StableMedian(learned.Get(label)!.PitchObservations);
                                if (characterPitch is not null) pitchCharacter = label;
                            }
                            // A separate long labelled turn must match the already saved automatic bank.
                            // Do not enroll this verification turn or verify on a short repeated window.
                            if (!shortEnrollment && learned.Get(label) is { IndependentlyVerified: false } &&
                                learned.VerifyIndependent(label, vector, references))
                            {
                                if (!SaveLearned()) profileIssues.Add("profile_write_failed");
                            }
                            else
                            {
                            // Compare actual halves independently using the warmed fixed-size graph.
                            var half = count / 2;
                            float[] EmbedHalf(int offset) => extractor.Extract(
                                PxPlayEnrollmentWindow.Repeat(samples.AsSpan(offset, half), samples.Length));
                            string decision;
                            int acceptedSamples;
                            var accepted = shortEnrollment
                                ? learning.ObserveShort(label, windowUtterance, vector, out decision, out acceptedSamples)
                                : learning.Observe(label, windowUtterance, vector, EmbedHalf(0), EmbedHalf(half),
                                    out decision, out acceptedSamples);
                            enrollmentStatus = decision;
                            pendingSamples = acceptedSamples;
                            learnedCharacter = label;
                            if (accepted)
                            {
                                if (SaveLearned()) learnedSamples = learned.Get(label)?.Count;
                                else enrollmentStatus = "profile_write_failed";
                            }
                            }
                        }
                        if (external && windowLabel is not null && result?.Name != windowLabel)
                            result = null;
                        if (!external) result ??= registry.Resolve(new SpeakerEvidence(null, vector, 0.95f, true, true));
                        identity = result is { Name: { } named, FromReferenceBank: true } ? result with
                        {
                            ReferenceSamples = (references.Get(named)?.Count ?? 0) + (external ? learned.Get(named)?.Count ?? 0 : 0)
                        } : result;
                        if (refinementId is not null && revision != references.Revision &&
                            baseWriteTime == File.GetLastWriteTimeUtc(AppPaths.GtaSpeakerReferences))
                        {
                            try { references.Save(refinementPath, refinementId); }
                            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
                        }
                        if (memoryWritable && registry.Count != before)
                            memory.Save(activeGame, registry);
                    }
                    inferenceMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                }
            }
            return 0;
        }
        catch (Exception)
        {
            // Native faults can terminate this process; never affect the parent.
            try { Reply(new { protocol = 1, ready = false, modelLoaded = false }); }
            catch { }
            return 9;
        }
    }
}
