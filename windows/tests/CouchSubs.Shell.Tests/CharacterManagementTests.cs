// SPDX-License-Identifier: AGPL-3.0-only
using System.Text.Json;
using CouchSubs.Core.Dubbing;
using CouchSubs.Shell;
using Xunit;

namespace CouchSubs.Shell.Tests;

public sealed class CharacterManagementTests
{
    [Fact]
    public void FullLibraryAndSearchIncludeRowsPastOldPageBoundary()
    {
        var cast = new VoiceCast();
        foreach (var i in Enumerable.Range(1, 6000))
            cast.Assign(DubbingVoice.Male2, $"NPC {i:D4}");
        cast.Assign(DubbingVoice.Female4, "Jefemy");
        cast.Rename("Jefemy", "Jeremy");
        var settings = new DubbingSettings { Cast = cast };

        var backup = GameCastLibrary.ExportJson(settings, "Genel");
        var imported = GameCastLibrary.ImportJson(new DubbingSettings(), backup, overwrite: true);
        Assert.Equal(6001, imported.Cast.SearchNames("").Count());
        Assert.Equal("JEREMY", Assert.Single(imported.Cast.SearchNames("jefemy")));
        Assert.Equal("NPC 6000", Assert.Single(imported.Cast.SearchNames("6000")));
    }

    [Fact]
    public void MergeKeepsTargetVoiceAndGroupAndFlattensAliasesAfterRename()
    {
        var cast = new VoiceCast();
        cast.SetGroup("Jasdn", CharacterGroup.Female);
        cast.SetGroup("Jason", CharacterGroup.Male);
        cast.Assign(DubbingVoice.Male6, "Jason");
        cast.Rename("Jasdn", "Jasop");
        cast.Merge("Jasop", "Jason");
        cast.Rename("Jason", "Jason Duval");

        cast = JsonSerializer.Deserialize<VoiceCast>(JsonSerializer.Serialize(cast))!;
        Assert.Single(cast.Assignments);
        Assert.Equal(CharacterGroup.Male, cast.GroupFor("Jasop"));
        Assert.Equal(DubbingVoice.Male6, cast.VoiceFor(new SpokenLine("", "", "Jasdn"), out var assigned));
        Assert.False(assigned);

        cast.Remove("Jason Duval");
        cast.VoiceFor(new SpokenLine("", "", "Jasdn"), out assigned);
        Assert.False(assigned);
        Assert.False(cast.TryApplyAutomaticVoice("Jasop", DubbingVoice.Female1, DateTimeOffset.UtcNow));
        Assert.Empty(cast.Assignments);

        cast.SetGroup("Jason Duval", CharacterGroup.Male);
        Assert.Single(cast.Assignments);
        Assert.Equal("JASON DUVAL", cast.SpeakerKey("Jasdn"));
    }

    [Theory]
    [InlineData("Jason", "Jasdn")]
    [InlineData("Jason", "Jasop")]
    [InlineData("Brian", "Briap")]
    [InlineData("Brian", "Brián")]
    [InlineData("Dorean", "Doréan")]
    [InlineData("Dobbs", "Döbbs")]
    public void SimilarNamesAndVoiceEvidenceAreAdvisoryOnly(string original, string variant)
    {
        var cast = new VoiceCast();
        cast.Assign(DubbingVoice.Male6, original);
        Assert.True(VoiceCast.IsSimilarName(original, variant));
        Assert.Null(cast.VoiceSupportedCandidate(variant, new(original, SpeakerIdentitySource.VoiceEmbedding, 0.89f)));
        Assert.Null(cast.VoiceSupportedCandidate(variant, new(original, SpeakerIdentitySource.SubtitleName, 1f)));
        Assert.Equal(VoiceCast.Key(original),
            cast.VoiceSupportedCandidate(variant, new(original, SpeakerIdentitySource.VoiceEmbedding, 0.95f)));
        cast.ObserveSpeaker(variant, DateTimeOffset.UtcNow);
        Assert.Equal(2, cast.Assignments.Count);
        Assert.Empty(cast.Aliases);
    }

    [Fact]
    public void LegacyJsonKeepsAssignmentsAndSupportsIndependentGameAliases()
    {
        var legacy = JsonSerializer.Deserialize<VoiceCast>("""{"Assignments":{"BRIAN":"Male6"},"Groups":{"BRIAN":"Male"}}""")!;
        legacy.Rename("Brian", "Brian Smith");
        var settings = new DubbingSettings { Cast = legacy };
        var other = GameCastLibrary.Switch(settings, "Another game");
        Assert.Empty(other.Cast.Aliases);
        Assert.Empty(other.Cast.Assignments);
        var restored = GameCastLibrary.Switch(other, "Genel");
        Assert.Equal(DubbingVoice.Male6, restored.Cast.VoiceFor(new SpokenLine("", "", "Brian"), out var assigned));
        Assert.False(assigned);

        var deleted = GameCastLibrary.Delete(restored, "Another game");
        var reopened = JsonSerializer.Deserialize<DubbingSettings>(JsonSerializer.Serialize(deleted))!;
        Assert.Contains("Another game", reopened.DeletedGameLibraries);
    }

    [Fact]
    public void DeserializedArchiveRequiresOverwriteConsentRegardlessOfGameTitleCase()
    {
        var settings = GameCastLibrary.Switch(new DubbingSettings(), "Example Game");
        settings.Cast.Assign(DubbingVoice.Female6, "Mandy");
        settings = GameCastLibrary.Switch(settings, "Genel");
        settings = JsonSerializer.Deserialize<DubbingSettings>(JsonSerializer.Serialize(settings))!;
        var exported = GameCastLibrary.ExportJson(settings, "example game");
        Assert.Throws<InvalidOperationException>(() => GameCastLibrary.ImportJson(settings, exported, overwrite: false));

        settings = settings with { DirectTurkishCaptionGames = ["Example Game", "Other"] };
        var deleted = GameCastLibrary.Delete(settings, "EXAMPLE GAME");
        Assert.Equal(["Other"], deleted.DirectTurkishCaptionGames);
        Assert.DoesNotContain(GameCastLibrary.Games(deleted), name => name.Equals("Example Game", StringComparison.OrdinalIgnoreCase));
    }
}
