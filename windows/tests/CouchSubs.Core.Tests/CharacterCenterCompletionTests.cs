// SPDX-License-Identifier: AGPL-3.0-only
using System.Text.Json;
using CouchSubs.Core.Dubbing;
using Xunit;

namespace CouchSubs.Core.Tests;

public sealed class CharacterCenterCompletionTests
{
    private static float[] Voice(int index)
    {
        var vector = new float[16];
        vector[index] = 1;
        return vector;
    }

    [Fact]
    public void VerificationAndSelectiveResetSurviveReload()
    {
        var directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var path = Path.Combine(directory, "bank");
            var manual = new GtaReferenceSpeakerBank();
            var auto = new GtaReferenceSpeakerBank();
            Assert.True(manual.Add("JASON", Voice(0), 1, 1));
            Assert.True(auto.Add("JASON", Voice(0), 5, .92f));
            Assert.True(auto.Add("LUCIA", Voice(3), 5, .92f));
            Assert.False(auto.VerifyIndependent("JASON", Voice(3), manual));
            Assert.True(auto.VerifyIndependent("JASON", Voice(0), manual));
            manual.Save(path, "model");
            auto.Save(path + ".pxplay", "model");
            var reloaded = GtaReferenceSpeakerBank.Load(path + ".pxplay", "model", 16);
            Assert.True(reloaded.Get("JASON")!.IndependentlyVerified);
            Assert.True(CharacterLearningSnapshot.Read(path, path + ".log").For("JASON").Verified);
            Assert.True(reloaded.Forget("JASON"));
            reloaded.Save(path + ".pxplay", "model", preservePrevious: false);
            var snapshot = CharacterLearningSnapshot.Read(path, path + ".log");
            Assert.False(snapshot.For("JASON").Verified);
            Assert.Equal(0L, snapshot.For("JASON").AutomaticCount);
            Assert.Equal(1L, snapshot.For("JASON").ManualCount);
            Assert.Equal(5L, snapshot.For("LUCIA").AutomaticCount);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public void VoiceLockSurvivesCopyAndJsonAndBlocksAutomaticReassignment()
    {
        var cast = VoiceCast.CreateGtaCatalogCast();
        cast.Assign(DubbingVoice.Male5, "JASON");
        cast.SetVoiceLocked("JASON", true);
        var restored = JsonSerializer.Deserialize<VoiceCast>(JsonSerializer.Serialize(cast.Copy()))!;
        Assert.True(restored.IsVoiceLocked("JASON"));
        restored.ReassignAutomatically("JASON");
        Assert.Equal(DubbingVoice.Male5, restored.Assignments["JASON"]);
        restored.SetVoiceLocked("JASON", false);
        Assert.False(restored.IsVoiceLocked("JASON"));
    }
}
