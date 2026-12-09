// SPDX-License-Identifier: AGPL-3.0-only
using CouchSubs.Core.Dubbing;
using Xunit;
namespace CouchSubs.Core.Tests;
public sealed class OriginalEmotionPolicyTests
{
    private static readonly string[] Labels = ["angry", "fear", "happy", "sad", "neutral", "surprise", "disgust"];
    [Theory]
    [InlineData(0,"angry")]
    [InlineData(1,"fear")]
    [InlineData(2,"happy")]
    [InlineData(3,"sad")]
    [InlineData(4,"neutral")]
    public void AcceptsOnlyStrongSupportedModelResults(int index, string name)
    {
        var logits = new float[7]; logits[index] = 6;
        Assert.Equal(name, OriginalEmotionPolicy.Select("JASON", 1, 2, Labels, logits, 100)!.Emotion);
    }
    [Fact]
    public void UncertaintyAndUnsupportedClassAreNotRelabelled()
    {
        Assert.Null(OriginalEmotionPolicy.Select("JASON", 1, 2, Labels, new float[7], 100));
        Assert.Null(OriginalEmotionPolicy.Select("JASON", 1, 2, Labels, [0,0,0,0,0,6,0], 100));
    }
    [Fact]
    public void ResultNeverCrossesCharacterTurnScopeOrExpiry()
    {
        var result = new OriginalEmotionResult("JASON", 1, 2, "angry", .9f, 100);
        Assert.True(OriginalEmotionPolicy.Current(result, 2, "JASON", 1, 200));
        Assert.False(OriginalEmotionPolicy.Current(result, 2, "LUCIA", 1, 200));
        Assert.False(OriginalEmotionPolicy.Current(result, 2, "JASON", 2, 200));
        Assert.False(OriginalEmotionPolicy.Current(result, 3, "JASON", 1, 200));
        Assert.False(OriginalEmotionPolicy.Current(result, 2, "JASON", 1, 1700));
    }
    [Fact]
    public void RetryRequiresUncertainFirstResultAndMoreFreshSamples()
    {
        Assert.True(OriginalEmotionPolicy.CanRetry(1, 16000, 25600, true, 100, 700));
        Assert.False(OriginalEmotionPolicy.CanRetry(1, 16000, 19200, true, 100, 700));
        Assert.False(OriginalEmotionPolicy.CanRetry(2, 16000, 28800, true, 100, 700));
        Assert.False(OriginalEmotionPolicy.CanRetry(1, 16000, 25600, false, 100, 700));
        Assert.False(OriginalEmotionPolicy.CanRetry(1, 16000, 25600, true, 100, 1100));
        Assert.False(OriginalEmotionPolicy.CanRetry(1, 16000, 33000, true, 100, 700));
    }
    [Theory]
    [InlineData(14400, false)]
    [InlineData(16000, true)]
    [InlineData(17600, true)]
    [InlineData(22400, true)]
    [InlineData(32000, true)]
    [InlineData(33600, false)]
    public void OffersAtBoundedAudioIntervals(int samples, bool expected)
    {
        Assert.Equal(expected, OriginalEmotionPolicy.ShouldOffer(samples));
    }
    [Fact]
    public void RejectsSilenceAndShortPcm()
    {
        Assert.Null(OriginalEmotionPolicy.Normalize(new float[32000]));
        Assert.Null(OriginalEmotionPolicy.Normalize(new float[100]));
    }
}
