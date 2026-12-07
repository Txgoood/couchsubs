// SPDX-License-Identifier: AGPL-3.0-only
using CouchSubs.Core.Dubbing;
using Xunit;
namespace CouchSubs.Core.Tests;
public sealed class ExpandedVoicePoolTests
{
    [Fact]
    public void AllOptionsHaveDistinctReferenceRatePairsAndExistingFiles()
    {
        Assert.Equal(24, DubbingVoices.All.Length);
        Assert.Equal(12, DubbingVoices.All.Count(v => v.Gender() == VoiceGender.Male));
        Assert.Equal(12, DubbingVoices.All.Count(v => v.Gender() == VoiceGender.Female));
        Assert.Equal(24, DubbingVoices.All.Select(v => (v.Reference(), v.PlaybackRate())).Distinct().Count());
        foreach (var voice in DubbingVoices.All)
        {
            Assert.Contains(voice.Reference(), DubbingVoices.References);
            Assert.InRange(voice.PlaybackRate(), .85, 1.15);
            Assert.Contains(DubbingModel.Files, f => f.Name == $"voices/{voice.FileName()}.wav");
        }
    }
    [Fact]
    public void NewSpeakersUseAllUnreservedOptionsBeforeReusingAnExactVoice()
    {
        var cast = new VoiceCast { ReserveGtaLeadVoices = true };
        var selected = Enumerable.Range(1, 8).Select(i =>
            cast.VoiceFor(new SpokenLine("", "", "Man " + i), out _)).ToArray();
        Assert.Equal(8, selected.Distinct().Count());
        Assert.All(selected, voice => Assert.NotEqual(DubbingVoice.Male1, voice.Reference()));
        Assert.NotEqual(selected[0].Reference(), selected[1].Reference());
    }
    [Fact]
    public void ExistingVoiceAndLockAreNotMigrated()
    {
        var cast = VoiceCast.CreateGtaCatalogCast();
        cast.Assign(DubbingVoice.Male5, "JASON");
        cast.SetVoiceLocked("JASON", true);
        Assert.Equal(DubbingVoice.Male5, cast.Copy().Assignments["JASON"]);
        Assert.True(cast.Copy().IsVoiceLocked("JASON"));
    }
}
