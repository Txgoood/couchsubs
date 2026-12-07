// SPDX-License-Identifier: AGPL-3.0-only
using CouchSubs.Core.Dubbing;
using Xunit;

namespace CouchSubs.Core.Tests;

public sealed class CharacterLearningSnapshotTests
{
    [Fact]
    public void ManualReferenceAloneDoesNotCountAsAutomaticLearning()
    {
        var info = new CharacterLearningInfo(0, 12, 0, 5, .95f, null);
        Assert.Equal(0, info.Progress);
        Assert.Equal("Bekliyor", info.Status);
    }

    [Fact]
    public void PendingShortTurnsShowOrangeAndNeverReachCompletion()
    {
        Assert.Equal(40, new CharacterLearningInfo(0, 0, 2, 5, null, null).Progress);
        Assert.Equal(99, new CharacterLearningInfo(0, 0, 5, 5, null, null).Progress);
    }

    [Fact]
    public void PersistedProfileIsNotIndependentVerification()
    {
        var info = new CharacterLearningInfo(5, 0, 0, 5, .92f, "short_promoted");
        Assert.Equal(100, info.Progress);
        Assert.Contains("doğrulanmadı", info.Status);
        Assert.Equal("#FF60A5FA", info.Color);
    }

    [Fact]
    public void ReadsSeparateBanksAndIgnoresMissingFiles()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "bank.json");
            File.WriteAllText(path, "{\"Profiles\":{\"JASON\":{\"Count\":1,\"Quality\":0}}}");
            File.WriteAllText(path + ".pxplay", "{\"Profiles\":{\"LUCIA\":{\"Count\":5,\"Quality\":0.92}}}");
            var snapshot = CharacterLearningSnapshot.Read(path, Path.Combine(directory, "missing.jsonl"));
            Assert.Equal(1L, snapshot.For("JASON").ManualCount);
            Assert.Equal(0, snapshot.For("JASON").Progress);
            Assert.Equal(5L, snapshot.For("LUCIA").AutomaticCount);
            Assert.Equal(100, snapshot.For("LUCIA").Progress);
            Assert.False(snapshot.ReadError);
        }
        finally { Directory.Delete(directory, true); }
    }
}
