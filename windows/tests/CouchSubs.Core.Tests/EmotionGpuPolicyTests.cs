// SPDX-License-Identifier: AGPL-3.0-only
using CouchSubs.Core.Dubbing;
using Xunit;
namespace CouchSubs.Core.Tests;
public sealed class EmotionGpuPolicyTests
{
    private static readonly float[] Cpu = [5,0,0,0,0];
    private static readonly float[] Gpu = [5.01f,0,0,0,0];
    [Fact]
    public void RequiresThreeComparisonsAndPeriodicallyRechecks()
    {
        var p = new EmotionGpuPolicy();
        Assert.True(p.Compare(Cpu,Gpu,null,null,370,800));
        Assert.False(p.Approved);
        Assert.True(p.Compare(Cpu,Gpu,null,null,370,100));
        Assert.True(p.Compare(Cpu,Gpu,null,null,370,100));
        Assert.True(p.Approved);
        for (int i=0;i<12;i++) Assert.True(p.ObserveGpu(100));
        Assert.True(p.NeedsComparison);
    }
    [Fact]
    public void RejectsDifferentClassAndInvalidNumbers()
    {
        Assert.False(new EmotionGpuPolicy().Compare(Cpu,[0,5,0,0,0],null,null,370,100));
        Assert.False(new EmotionGpuPolicy().Compare(Cpu,[float.NaN,0,0,0,0],null,null,370,100));
        var a = new OriginalEmotionResult("JASON",1,1,"angry",.9f,100);
        Assert.False(new EmotionGpuPolicy().Compare(Cpu,Gpu,a,null,370,100));
    }
    [Fact]
    public void RejectsSlowGpuAfterWarmupAndNeverReenables()
    {
        var p = new EmotionGpuPolicy();
        Assert.True(p.Compare(Cpu,Gpu,null,null,370,800));
        Assert.False(p.Compare(Cpu,Gpu,null,null,370,350));
        Assert.False(p.Compare(Cpu,Gpu,null,null,370,100));
        Assert.True(p.Failed);
    }

    [Fact]
    public void RelativeSpeedAloneCannotApproveAnUnusableProvider()
    {
        var policy = new EmotionGpuPolicy();
        Assert.True(policy.Compare(Cpu, Gpu, null, null, 1200, 1500));
        Assert.False(policy.Compare(Cpu, Gpu, null, null, 1200, 600));
        Assert.False(new EmotionGpuPolicy().Compare(Cpu, Gpu, null, null, 300, 0));
    }

    [Fact]
    public void SustainedLatencyFallsBackUntilRestart()
    {
        var policy = new EmotionGpuPolicy();
        for (int i = 0; i < 3; i++) Assert.True(policy.Compare(Cpu, Gpu, null, null, 300, 100));
        Assert.True(policy.ObserveGpu(500));
        Assert.True(policy.ObserveGpu(120));
        Assert.True(policy.ObserveGpu(480));
        Assert.False(policy.ObserveGpu(470));
        Assert.False(policy.Approved);
        Assert.False(policy.Compare(Cpu, Gpu, null, null, 300, 50));
    }
}
