// SPDX-License-Identifier: AGPL-3.0-only
using System.Buffers.Binary;
using CouchSubs.Core.Dubbing;
using Xunit;

namespace CouchSubs.Core.Tests;

public class SpeechRecoveryTests
{
    [Fact]
    public void PocketStreamSentinelRequiresMatchingRiffAndCompletePcmFrames()
    {
        var wav = new SpeechAudio([0.5f, -0.5f], 24000).ToWav();
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(40), 2_000_000_000);
        Assert.Throws<InvalidDataException>(() => SpeechAudio.FromWav(wav));
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(4), 2_000_000_036);
        var audio = SpeechAudio.FromWav(wav);
        Assert.Equal(24000, audio.SampleRate);
        Assert.Equal(2, audio.Samples.Length);
        Assert.True(audio.Samples[0] > 0 && audio.Samples[1] < 0);
        Assert.Throws<InvalidDataException>(() => SpeechAudio.FromWav(wav[..^1]));
        Assert.Throws<InvalidDataException>(() => SpeechAudio.FromWav(wav[..44]));
        BinaryPrimitives.WriteUInt32LittleEndian(wav.AsSpan(40), 100);
        Assert.Throws<InvalidDataException>(() => SpeechAudio.FromWav(wav));
    }

    [Theory]
    [InlineData(20, 0)]
    [InlineData(22, 0)]
    [InlineData(24, 0)]
    [InlineData(24, -1)]
    [InlineData(16, 8)]
    [InlineData(40, 3)]
    public void RejectsInvalidMetadata(int offset, int value)
    {
        var wav = new SpeechAudio([1, 0], 24000).ToWav();
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(offset), value);
        Assert.Throws<InvalidDataException>(() => SpeechAudio.FromWav(wav));
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void InvalidFloatDoesNotReachPauseDetector(float invalid)
    {
        var wav = new SpeechAudio(new float[2400], 24000).ToWav();
        wav[20] = 3;
        wav[32] = 4;
        wav[34] = 32;
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28), 96000);
        BinaryPrimitives.WriteSingleLittleEndian(wav.AsSpan(44 + 500 * 4), invalid);
        Assert.Throws<InvalidDataException>(() => SpeechAudio.FromWav(wav));
        BinaryPrimitives.WriteSingleLittleEndian(wav.AsSpan(44 + 500 * 4), 0.5f);
        Assert.NotEmpty(SpeechAudio.FromWav(wav).Tightened().Samples);
    }

    [Fact]
    public async Task CancelledWaitDoesNotMakeUnreadyProcessReady()
    {
        if (!OperatingSystem.IsLinux()) return;
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string stub = Path.Combine(folder.FullName, "not-ready");
            await File.WriteAllTextAsync(stub, "#!/bin/sh\nexec sleep 10\n");
            File.SetUnixFileMode(stub, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            await using var server = new PocketTtsServer(stub, "config", "voice");
            for (int i = 0; i < 2; i++)
            {
                using var cancel = new CancellationTokenSource(350);
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => server.StartAsync(cancel.Token));
            }
        }
        finally { folder.Delete(true); }
    }
}
