// SPDX-License-Identifier: AGPL-3.0-only
using CouchSubs.Core.Dubbing;
using Xunit;

namespace CouchSubs.Core.Tests;

public sealed class GtaCharacterCatalogTests
{
    [Fact]
    public void EmbeddedCatalogContainsUniqueCreditedEntriesAndSeparatesAndyFromAndrew()
    {
        var catalog = GtaCharacterCatalog.Embedded;
        Assert.Equal(1, catalog.SchemaVersion);
        Assert.Equal("GTA VI", catalog.Game);
        Assert.True(catalog.Characters.Count >= 200);
        Assert.Equal(catalog.Characters.Count, catalog.Characters.Select(character => character.Id).Distinct().Count());
        Assert.All(catalog.Characters, character =>
        {
            Assert.False(string.IsNullOrWhiteSpace(character.Name));
            Assert.NotEmpty(character.Performers);
            Assert.All(character.Performers, performer => Assert.False(string.IsNullOrWhiteSpace(performer)));
        });

        var jason = Assert.Single(catalog.Characters, character => character.Id == "jason-duval");
        Assert.Contains("Dylan Rourke", jason.Performers);
        Assert.True(jason.Matches("jason"));
        var shirley = Assert.Single(catalog.Characters, character => character.Id == "shirley-baker");
        Assert.True(shirley.Matches("carolee"));
        var andrew = Assert.Single(catalog.Characters, character => character.Id == "andrew-from-chuck-s");
        var andy = Assert.Single(catalog.Characters, character => character.Id == "andy");
        Assert.True(andrew.Matches("Andrew"));
        Assert.False(andy.Matches("Andrew"));
        Assert.False(jason.Matches("Jasop"));
    }

    [Theory]
    [InlineData("Jason Duval", "JASOP")]
    [InlineData("Jason", "JASDN")]
    [InlineData("Brian Heder", "BRİAN")]
    [InlineData("Brian", "BRIAP")]
    [InlineData("Shirley Baker", "SHINLEY")]
    [InlineData("Shirley", "SHIILEY")]
    [InlineData("Andrew from Chuck's", "AHDREW")]
    [InlineData("Andrew", "ANAREW")]
    public void CatalogAliasesAndUniqueOcrCorrectionsUseOnePersistentVoice(string canonical, string observed)
    {
        var cast = VoiceCast.CreateGtaCatalogCast();
        var first = cast.VoiceFor(new SpokenLine("Hello.", "Merhaba.", canonical), out var assignedOriginal);
        var later = cast.VoiceFor(new SpokenLine("Hello again.", "Tekrar merhaba.", observed), out var assignedVariant);
        Assert.Equal(first, later);
        Assert.False(assignedOriginal);
        Assert.False(assignedVariant);
        Assert.Equal(202, cast.Assignments.Count);
    }

    [Fact]
    public void AmbiguityAndNonSpeakerMentionsNeverEnrollAnotherCharacter()
    {
        Assert.Null(GtaCharacterCatalog.MatchSpeaker("BRIAA", allowOcrCorrection: true));
        Assert.Null(GtaCharacterCatalog.MatchSpeaker("SHIFLE", allowOcrCorrection: true));
        Assert.Equal("BRIANA", GtaCharacterCatalog.MatchSpeaker("BRIANA", allowOcrCorrection: true));
        var lines = SubtitleDialogue.Parse("Hey Jason, wait!", "Hey Jason, bekle!",
            label => GtaCharacterCatalog.MatchSpeaker(label) is not null);
        Assert.Null(Assert.Single(lines).Speaker);
        var cast = VoiceCast.CreateGtaCatalogCast();
        cast.VoiceFor(new SpokenLine("Hello.", "Merhaba.", "Unknown Stranger"), out var assigned);
        Assert.False(assigned);
        Assert.Equal(202, cast.Assignments.Count);
    }

    [Theory]
    [InlineData("Staff Mem ber: Ready?", "Staff Member: Hazır mısın?", "Staff Member")]
    [InlineData("Staff Membe: Ready?", "Staff Member: Hazır mısın?", "Staff Member")]
    [InlineData("Member: Ready?", "Member: Hazır mısın?", "Member")]
    public void GenericOcrLabelsDoNotCreateNamedCharacterProfiles(string source, string target, string expected)
    {
        var line = Assert.Single(SubtitleDialogue.Parse(source, target));
        Assert.Equal(expected, line.Speaker);
        Assert.Equal("Hazır mısın?", line.Turkish);
        var cast = VoiceCast.CreateGtaCatalogCast();
        cast.VoiceFor(line, out var assigned);
        Assert.False(assigned);
        Assert.Equal(202, cast.Assignments.Count);
        Assert.Null(SubtitleDialogue.SingleCatalogSpeaker(source));
    }

    [Fact]
    public void CatalogReadsAnExactMixedCaseSpeakerLabelAndKeepsTheSpokenText()
    {
        var line = Assert.Single(SubtitleDialogue.Parse(
            "Andrew from Chuck's: Ready?", "Andrew from Chuck's: Hazır mısın?",
            label => GtaCharacterCatalog.MatchSpeaker(label) is not null));
        Assert.Equal("Andrew from Chuck's", line.Speaker);
        Assert.Equal("Hazır mısın?", line.Turkish);
    }
}
