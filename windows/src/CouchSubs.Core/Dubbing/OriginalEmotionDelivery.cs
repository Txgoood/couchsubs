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
        OriginalDelivery? target = source.Emotion switch
        {
            "angry" => new(SpeechEmotion.Angry, 1.10f, 1.22f),
            "happy" => new(SpeechEmotion.Happy, 1.04f, 1.12f),
            "sad" => new(SpeechEmotion.Sad, .88f, .88f),
            "fear" => new(null, .96f, 1.24f),
            "neutral" => new(null, 1f, 1f),
            _ => null
        };
        if (target is not { } style) return null;
        // Confidence scales only the PCM envelope, not speaker identity or timing.
        var strength = Math.Clamp(.5f + (source.Score - .75f) * 2f, .5f, 1f);
        return new OriginalDelivery(style.Tag, 1f + (style.Gain - 1f) * strength,
            1f + (style.Dynamics - 1f) * strength);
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
            if (!float.IsFinite(value)) { samples[i] = 0; continue; }
            var magnitude = MathF.Abs(value);
            var gain = Math.Clamp(delivery.Gain * (1 + (delivery.Dynamics - 1) * magnitude), .85f, 1.18f);
            // Compress the remaining headroom instead of hard-clipping boosted peaks.
            var output = magnitude * gain;
            if (gain > 1f && magnitude <= 1f)
                output = magnitude + (1f - magnitude) * (1f - MathF.Exp(-magnitude * (gain - 1f)));
            samples[i] = MathF.CopySign(Math.Clamp(output, 0f, 1f), value);
        }
        return new SpeechAudio(samples, audio.SampleRate);
    }
}
