// SPDX-License-Identifier: AGPL-3.0-only
using CouchSubs.Core.Dubbing;
using Xunit;
namespace CouchSubs.Core.Tests;
public sealed class AcousticPitchMatchingTests
{
    [Theory]
    [InlineData(110)]
    [InlineData(220)]
    public void MeasuresStableTone(int hz)
    {
        var pcm = Enumerable.Range(0, 16000).Select(i => (float)(.2 * Math.Sin(2 * Math.PI * hz * i / 16000))).ToArray();
        var estimate = AcousticPitch.Measure(pcm, 16000);
        Assert.NotNull(estimate);
        Assert.InRange(estimate!.Value, hz * .97f, hz * 1.03f);
    }
    [Fact]
    public void RejectsSilenceAndInconsistentTurns()
    {
        Assert.Null(AcousticPitch.Measure(new float[16000], 16000));
        Assert.Null(AcousticPitch.StableMedian(new float[] { 80, 90, 180, 280, 350 }));
    }
    [Fact]
    public void ChoosesMeasuredReferenceAndRejectsAmbiguity()
    {
        var voices = new Dictionary<DubbingVoice, float> { [DubbingVoice.Male2] = 120, [DubbingVoice.Male3] = 160 };
        Assert.Equal(DubbingVoice.Male2, AcousticPitch.Choose(122, voices));
        Assert.Null(AcousticPitch.Choose(138, voices));
    }
    [Fact]
    public void LockedAndLeadVoicesArePreserved()
    {
        var cast = VoiceCast.CreateGtaCatalogCast();
        Assert.False(cast.TryApplyAcousticVoice("JASON", DubbingVoice.Male2));
        cast.Assign(DubbingVoice.Male3, "ANDREW");
        cast.SetVoiceLocked("ANDREW", true);
        Assert.False(cast.TryApplyAcousticVoice("ANDREW", DubbingVoice.Male2));
        cast.SetVoiceLocked("ANDREW", false);
        Assert.True(cast.TryApplyAcousticVoice("ANDREW", DubbingVoice.Male2));
        Assert.False(cast.Copy().TryApplyAcousticVoice("ANDREW", DubbingVoice.Male3));
    }
}
