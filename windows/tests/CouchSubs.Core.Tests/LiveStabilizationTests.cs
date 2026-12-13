// SPDX-License-Identifier: AGPL-3.0-only
using CouchSubs.Core.Dubbing;
using Xunit;
namespace CouchSubs.Core.Tests;
public sealed class LiveStabilizationTests
{
    [Fact]
    public void DirectCaptionSlackIsBoundedByFollowingDeadline()
    {
        Assert.Equal(120, LiveDialogueFit.DirectCaptionScanDelayMs);
        Assert.True(LiveDialogueFit.DirectCaptionFits(1300, 2000, 1000, 2600));
        Assert.False(LiveDialogueFit.DirectCaptionFits(1300, 2000, 1000, 2200));
        Assert.False(LiveDialogueFit.DirectCaptionFits(2100, 2000, 1000, null));
        Assert.Equal(940L, LiveDialogueFit.PlaybackBudget(2000, 2600, 1000));
    }
    [Fact]
    public void EstimatedEndAllowsOnlyBoundedGraceWhenNoFollowingTurn()
    {
        Assert.True(LiveDialogueFit.FitsWithEstimateGrace(1300,2000,1000,false));
        Assert.False(LiveDialogueFit.FitsWithEstimateGrace(1300,2000,1000,true));
        Assert.False(LiveDialogueFit.FitsWithEstimateGrace(1700,2000,1000,false));
        Assert.True(LiveDialogueFit.FitsWithEstimateGrace(900,2000,1000,true));
    }

    [Fact]
    public void EmotionDoesNotRequireSavedSpeakerProfileButStillRequiresExactTurn()
    {
        var result = OriginalEmotionPolicy.Select("JASON",7,2,["angry","happy","sad","fear","neutral"],[8,0,0,0,0],1000);
        Assert.NotNull(result);
        Assert.True(OriginalEmotionPolicy.Current(result!,2,"JASON",7,1200));
        Assert.False(OriginalEmotionPolicy.Current(result!,2,"JASON",8,1200));
        Assert.False(OriginalEmotionPolicy.Current(result!,3,"JASON",7,1200));
    }
}
