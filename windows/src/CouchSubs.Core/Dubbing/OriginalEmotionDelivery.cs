// SPDX-License-Identifier: AGPL-3.0-only
namespace CouchSubs.Core.Dubbing;

public readonly record struct OriginalDelivery(SpeechEmotion? Tag, float Gain, float Dynamics);

/// <summary>Translate trusted source emotion into existing supported TTS tags and bounded
/// output dynamics. Fear uses no undocumented model tag. Never changes voice, pitch or duration.</summary>
public static class OriginalEmotionDelivery
{
    public static OriginalDelivery? Resolve(SpokenLine line, OriginalEmotionResult? source, long now)
    {
        if (source is null || line.OriginalTurn is not int turn || line.IdentifiedByAudio ||
            line.Speaker is not { } speaker || GtaCharacterCatalog.MatchSpeaker(speaker) != source.Character ||
            turn != source.Utterance || now < source.At || now - source.At > 1500 ||
            !float.IsFinite(source.Score) || source.Score is < .75f or > 1f) return null;
        return source.Emotion switch
        {
            "angry" => new(SpeechEmotion.Angry, 1.06f, 1.12f),
            "happy" => new(SpeechEmotion.Happy, 1.02f, 1.06f),
            "sad" => new(SpeechEmotion.Sad, .93f, .93f),
            "fear" => new(null, .98f, 1.15f),
            "neutral" => new(null, 1f, 1f),
            _ => null
        };
    }

    public static SpeechAudio ApplyEnvelope(SpeechAudio audio, OriginalDelivery delivery)
    {
        if (audio.Samples.Length == 0 || audio.SampleRate <= 0 ||
            (delivery.Gain == 1 && delivery.Dynamics == 1)) return audio;
        var samples = new float[audio.Samples.Length];
        // Preserve timing, sample format and zero crossings; gently expand or compress peaks.
        for (var i = 0; i < samples.Length; i++)
        {
            var value = audio.Samples[i];
            var magnitude = MathF.Abs(value);
            var gain = Math.Clamp(delivery.Gain * (1 + (delivery.Dynamics - 1) * magnitude), .85f, 1.18f);
            samples[i] = Math.Clamp(value * gain, -1f, 1f);
        }
        return new SpeechAudio(samples, audio.SampleRate);
    }
}
