// SPDX-License-Identifier: AGPL-3.0-only
using CouchSubs.Core.Dubbing;

namespace CouchSubs.Core.Tests;

public class AudioDeliveryTests
{
    [Fact]
    public void Pcm16MatchesConvertedRingAcrossWrapAndOverflow()
    {
        var direct = new GameAudioBuffer(31);
        var reference = new GameAudioBuffer(31);
        var random = new Random(224);
        for (int i = 0; i < 1000; ++i)
        {
            var pcm = new short[random.Next(80)];
            random.NextBytes(System.Runtime.InteropServices.MemoryMarshal.AsBytes(pcm.AsSpan()));
            direct.WritePcm16(pcm);
            reference.Write(pcm.Select(s => s / 32768f).ToArray());
            var output = new float[random.Next(40)];
            var expected = new float[output.Length];
            direct.Read(output);
            reference.Read(expected);
            Assert.Equal(expected, output);
            Assert.Equal(reference.Statistics, direct.Statistics);
        }
    }

    [Fact]
    public void OneWritePerFrameAndOnlyAudibleTimelyVoiceChangesStereo()
    {
        var router = new SeparatedAudioFrameRouter();
        var ring = new GameAudioBuffer(32);
        float[] stereo = [.5f, -.3f, .4f, -.2f];
        float[] voice = [.2f, .2f, .2f, .2f];
        Assert.True(router.WriteFrame(ring, 1, stereo, voice, 1, 20, true));
        Assert.False(router.WriteFrame(ring, 1, stereo, voice, 1, 20, true));
        Assert.True(router.WriteFrame(ring, 2, stereo, voice, 1, 91, true));
        Assert.True(router.WriteFrame(ring, 3, stereo, voice, 1, 20, false));
        Assert.Equal(12, ring.BufferedSamples);
        float[] output = new float[12];
        ring.Read(output);
        Assert.True(output[0] < stereo[0]);
        Assert.Equal(stereo[0] - stereo[1], output[0] - output[1], 5);
        Assert.Equal(stereo, output[4..8]);
        Assert.Equal(stereo, output[8..]);
        Assert.Equal(1, router.AcceptedFrames);
        Assert.Equal(2, router.FallbackFrames);
    }

    [Fact]
    public void MutedVoiceDoesNotDuckGame()
    {
        foreach (var mode in Enum.GetValues<AtmosphereMixMode>())
        {
            var mix = new AtmosphereMixEnvelope();
            for (int i = 0; i < 4800; i++)
            {
                var result = mix.Step(.4f, .2f, .3f, .3f, .35f, 0f, mode);
                Assert.Equal(.4f, result.Left, 5);
                Assert.Equal(.2f, result.Right, 5);
            }
        }
    }
}
