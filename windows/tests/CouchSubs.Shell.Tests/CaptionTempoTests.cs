// SPDX-License-Identifier: AGPL-3.0-only
using CouchSubs.Core.Dubbing;
using Xunit;
namespace CouchSubs.Shell.Tests;

public class CaptionTempoTests
{
    [Fact]
    public void RecoverGraduallyOnlyWhenLateOrBusy()
    {
        Assert.Equal(1, CaptionTempo.Rate(1, 150, false, false));
        Assert.Equal(1.08, CaptionTempo.Rate(1, 700, false, false));
        Assert.Equal(1.20, CaptionTempo.Rate(1, 900, true, false));
        Assert.Equal(1.24, CaptionTempo.Rate(1, 2200, true, true));
    }

    [Theory]
    [InlineData(1.08)]
    [InlineData(1.2)]
    [InlineData(1.24)]
    public void CatchUpPreservesPitchAndSpeechEdges(double rate)
    {
        var samples = Enumerable.Range(0,24000).Select(i=>(float)(.6*Math.Sin(2*Math.PI*200*i/24000))).ToArray();
        var audio = new SpeechAudio(samples,24000);
        Assert.Same(audio, CaptionTempo.Fit(audio,1));
        var output = CaptionTempo.Fit(audio,rate);
        Assert.InRange(Math.Abs(output.Duration-1/rate),0,.001);
        Assert.All(output.Samples, x=>Assert.InRange(x,-.61f,.61f));
        var crossings = Enumerable.Range(1,output.Samples.Length-1)
            .Count(i=>output.Samples[i-1]<=0 && output.Samples[i]>0);
        Assert.InRange(crossings/output.Duration,196,204);
        Assert.True(output.Samples.TakeLast(240).Any(x=>Math.Abs(x)>.2));
    }
}
