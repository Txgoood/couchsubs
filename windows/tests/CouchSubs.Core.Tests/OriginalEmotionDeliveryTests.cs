// SPDX-License-Identifier: AGPL-3.0-only
using CouchSubs.Core.Dubbing;
using Xunit;
namespace CouchSubs.Core.Tests;
public sealed class OriginalEmotionDeliveryTests
{
    private static SpokenLine Line => new("Hello", "Merhaba", "JASON") { OriginalTurn = 7 };
    private static OriginalEmotionResult Result(string mood) => new("JASON", 7, 2, mood, .9f, 1000);
    [Theory]
    [InlineData("angry", SpeechEmotion.Angry)]
    [InlineData("happy", SpeechEmotion.Happy)]
    [InlineData("sad", SpeechEmotion.Sad)]
    [InlineData("neutral", null)]
    [InlineData("fear", null)]
    public void MapsOnlySupportedTags(string mood, SpeechEmotion? tag)
    {
        var style = OriginalEmotionDelivery.Resolve(Line, Result(mood), 1200);
        Assert.NotNull(style);
        Assert.Equal(tag, style!.Value.Tag);
        Assert.DoesNotContain("[kork", SpeechText.Prepare(Line.Turkish, style.Value.Tag));
    }
    [Fact]
    public void RejectsWrongSpeakerTurnExpiredAndLowConfidence()
    {
        var r = Result("angry");
        Assert.Null(OriginalEmotionDelivery.Resolve(Line with { Speaker = "LUCIA" }, r, 1200));
        Assert.Null(OriginalEmotionDelivery.Resolve(Line with { OriginalTurn = 8 }, r, 1200));
        Assert.Null(OriginalEmotionDelivery.Resolve(Line with { OriginalTurn = null }, r, 1200));
        Assert.Null(OriginalEmotionDelivery.Resolve(Line, r, 2600));
        Assert.Null(OriginalEmotionDelivery.Resolve(Line, r with { Score = .5f }, 1200));
        Assert.Null(OriginalEmotionDelivery.Resolve(Line with { IdentifiedByAudio = true }, r, 1200));
    }
    [Fact]
    public void EnvelopePreservesTimingAndDoesNotClipOrMutateInput()
    {
        var input = new SpeechAudio([0f, .3f, -.8f, 1f, 0f], 24000);
        var style = OriginalEmotionDelivery.Resolve(Line, Result("fear"), 1200)!.Value;
        var output = OriginalEmotionDelivery.ApplyEnvelope(input, style);
        Assert.Equal(input.Duration, output.Duration);
        Assert.Equal(input.SampleRate, output.SampleRate);
        Assert.Equal(.3f, input.Samples[1]);
        Assert.All(output.Samples, v => Assert.InRange(v, -1f, 1f));
        Assert.Equal(0f, output.Samples[0]);
        Assert.Equal(0f, output.Samples[^1]);
    }
    [Fact]
    public void HigherConfidenceProducesStrongerEnvelopeWithoutChangingTag()
    {
        var low = OriginalEmotionDelivery.Resolve(Line, Result("angry") with { Score = .75f }, 1200)!.Value;
        var high = OriginalEmotionDelivery.Resolve(Line, Result("angry") with { Score = .99f }, 1200)!.Value;
        Assert.Equal(low.Tag, high.Tag);
        Assert.True(high.Gain > low.Gain);
        Assert.True(high.Dynamics > low.Dynamics);
    }
    [Fact]
    public void BoostPreservesPeakDifferencesAndRemovesInvalidSamples()
    {
        var input = new SpeechAudio([.85f, .95f, float.NaN, float.PositiveInfinity, -.95f], 24000);
        var output = OriginalEmotionDelivery.ApplyEnvelope(input, new OriginalDelivery(SpeechEmotion.Angry, 1.1f, 1.22f));
        Assert.True(output.Samples[0] > .85f);
        Assert.True(output.Samples[1] > output.Samples[0]);
        Assert.True(output.Samples[1] < 1f);
        Assert.Equal(0f, output.Samples[2]);
        Assert.Equal(0f, output.Samples[3]);
        Assert.Equal(-output.Samples[1], output.Samples[4]);
    }
    [Fact]
    public void NeutralDeliveryPreservesOriginalAudio()
    {
        var input = new SpeechAudio([.2f, -.5f], 24000);
        var style = OriginalEmotionDelivery.Resolve(Line, Result("neutral"), 1200)!.Value;
        Assert.Same(input, OriginalEmotionDelivery.ApplyEnvelope(input, style));
    }
}
