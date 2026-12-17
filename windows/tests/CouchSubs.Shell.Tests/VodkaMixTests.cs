// SPDX-License-Identifier: AGPL-3.0-only
using Xunit;

namespace CouchSubs.Shell.Tests;

public class VodkaMixTests
{
    [Theory]
    [InlineData(10, .08f)]
    [InlineData(20, .16f)]
    [InlineData(35, .28f)]
    [InlineData(100, .8f)]
    [InlineData(-1, .16f)]
    public void RelativeLevel(int percent, float target) =>
        Assert.Equal(target, VodkaMix.Target(.8f, percent), 5);

    [Fact]
    public void RestoreUnlessManuallyChanged()
    {
        Assert.True(VodkaMix.Unchanged(.16f, .16f));
        Assert.False(VodkaMix.Unchanged(.26f, .16f));
    }

    [Fact]
    public void GainLeavesSilenceAndLoudPeaksAlone()
    {
        Assert.Equal(1, VodkaMix.Gain([0,0]));
        Assert.Equal(1, VodkaMix.Gain([.98f,0]));
        Assert.Equal(1.5, VodkaMix.Gain([.05f,-.05f]));
        var samples = new float[1000];
        samples[0] = -.8f;
        Assert.InRange(VodkaMix.Gain(samples) * .8, .889, .891);
    }
}
