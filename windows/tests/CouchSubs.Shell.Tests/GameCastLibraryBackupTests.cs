// SPDX-License-Identifier: AGPL-3.0-only
using CouchSubs.Core.Dubbing;
using CouchSubs.Shell;
using Xunit;

namespace CouchSubs.Shell.Tests;

public sealed class GameCastLibraryBackupTests
{
    [Fact]
    public void FirstGtaCatalogMigrationHidesAndPreservesTheLegacyCast()
    {
        var legacy = new VoiceCast();
        legacy.Assign(DubbingVoice.Female6, "Jason");
        legacy.Assign(DubbingVoice.Male2, "Jasop");
        var settings = new DubbingSettings { GameCasts = new() { ["GTA 6"] = legacy } };
        var selected = GameCastLibrary.Switch(settings, "GTA 6");

        Assert.Equal(202, selected.Cast.Assignments.Count);
        Assert.Equal(DubbingVoice.Male1, selected.Cast.Assignments["JASON"]);
        Assert.DoesNotContain("JASOP", selected.Cast.Assignments.Keys);
        Assert.Equal(DubbingVoice.Female6, selected.GtaCatalogLegacyCasts["GTA 6"].Assignments["JASON"]);
        Assert.Equal(new[] { "Genel", "GTA 6" }, GameCastLibrary.Games(selected));
        Assert.Same(selected, GameCastLibrary.InitializeGtaCatalog(selected));

        var restored = GameCastLibrary.Switch(GameCastLibrary.Switch(selected, "Genel"), "GTA 6");
        Assert.Equal(selected.Cast.Assignments, restored.Cast.Assignments);
    }

    [Fact]
    public void ExportDeleteImportRoundTripRestoresCharacterVoices()
    {
        var settings = GameCastLibrary.Switch(new DubbingSettings(), "GTA 6");
        var cast = settings.Cast.Copy();
        cast.Assign(DubbingVoice.Female2, "Lucia");
        cast.SetGroup("Lucia", CharacterGroup.Female);
        cast.Assign(DubbingVoice.Male3, "Jason");
        settings = GameCastLibrary.SaveCurrent(settings with { Cast = cast });
        var json = GameCastLibrary.ExportJson(settings, "GTA 6");
        Assert.Contains("\"GTA 6\"", json);

        var deleted = GameCastLibrary.Delete(settings, "GTA 6");
        Assert.Equal("Genel", deleted.ActiveGame);
        Assert.DoesNotContain("GTA 6", GameCastLibrary.Games(deleted));

        var restored = GameCastLibrary.ImportJson(deleted, json, overwrite: false);
        Assert.Contains("GTA 6", GameCastLibrary.Games(restored));
        var selected = GameCastLibrary.Switch(restored, "GTA 6");
        Assert.Equal(DubbingVoice.Female2, selected.Cast.Assignments["LUCIA"]);
        Assert.Equal(DubbingVoice.Male3, selected.Cast.Assignments["JASON"]);
        Assert.Equal(CharacterGroup.Female, selected.Cast.GroupFor("Lucia"));
    }

    [Fact]
    public void DeletingOneGameDoesNotDeleteAnother()
    {
        var settings = GameCastLibrary.Switch(new DubbingSettings(), "GTA 6");
        var lucia = settings.Cast.Copy();
        lucia.Assign(DubbingVoice.Female1, "Lucia");
        settings = settings with { Cast = lucia };
        settings = GameCastLibrary.Switch(settings, "GTA 5");
        var michael = settings.Cast.Copy();
        michael.Assign(DubbingVoice.Male3, "Michael");
        settings = settings with { Cast = michael };
        settings = GameCastLibrary.Delete(settings, "GTA 6");
        Assert.Equal("GTA 5", settings.ActiveGame);
        Assert.Equal(DubbingVoice.Male3, settings.Cast.Assignments["MICHAEL"]);
        Assert.DoesNotContain("GTA 6", GameCastLibrary.Games(settings));
    }

    [Fact]
    public void ExistingBackupNeverOverwritesWithoutConfirmation()
    {
        var settings = GameCastLibrary.Switch(new DubbingSettings(), "GTA 6");
        var json = GameCastLibrary.ExportJson(settings, "GTA 6");
        Assert.Throws<InvalidOperationException>(() =>
            GameCastLibrary.ImportJson(settings, json, overwrite: false));
        Assert.NotNull(GameCastLibrary.ImportJson(settings, json, overwrite: true));
    }

    [Fact]
    public void InvalidDataIsRejectedAndGeneralCannotBeDeleted()
    {
        Assert.Throws<InvalidDataException>(() =>
            GameCastLibrary.ImportJson(new DubbingSettings(), "{bad json", false));
        Assert.Throws<InvalidOperationException>(() =>
            GameCastLibrary.Delete(new DubbingSettings(), "Genel"));
    }

    [Theory]
    [InlineData("GTA VI", "GTA 6")]
    [InlineData("Grand Theft Auto VI", "GTA 6")]
    [InlineData("Grand Theft Auto V", "GTA 5")]
    [InlineData("GTA 5", "GTA 5")]
    [InlineData("We should play GTA 6 tomorrow.", null)]
    [InlineData("Lucia: Let's go!", null)]
    [InlineData("Grand Theft Auto VII", null)]
    public void TitleDetectionDoesNotGuessFromDialogue(string seen, string? expected)
    {
        Assert.Equal(expected, GameTitleDetector.Detect(seen));
    }

    [Theory]
    [InlineData("\"AcousticMatchedVoices\":null")]
    [InlineData("\"AcousticMatchedVoices\":[\"UNKNOWN\"]")]
    [InlineData("\"MaleNpcVoice\":99999")]
    [InlineData("\"FemaleNpcVoice\":99999")]
    [InlineData("\"UnknownNpcVoice\":99999")]
    [InlineData("\"SuggestedNames\":{\"Bob\":1,\"BOB\":2}")]
    public void RejectsCorruptMetadataBeforeOverwrite(string field)
    {
        var current = new DubbingSettings();
        current.Cast.Assign(DubbingVoice.Male2, "Bob");
        string json = """{"Schema":1,"Game":"Genel","Cast":{""" + field + "}}";
        Assert.Throws<InvalidDataException>(() => GameCastLibrary.ImportJson(current, json, true));
        Assert.Equal(DubbingVoice.Male2, current.Cast.Assignments["BOB"]);
    }

    [Fact]
    public void ManualRestoreSurvivesBackupWithoutLeakingIntoAnotherGame()
    {
        var current = GameCastLibrary.Switch(new DubbingSettings(), "A");
        current.Cast.Assign(DubbingVoice.Male2, "Bob");
        current.Cast.Rename("Bob", "Robert");
        current.Cast.Remove("Robert");
        current.Cast.Assign(DubbingVoice.Male3, "Robert");
        current.Cast.SetVoiceLocked("Robert", true);
        var json = GameCastLibrary.ExportJson(current, "A");
        var other = GameCastLibrary.Switch(new DubbingSettings(), "B");
        other.Cast.Assign(DubbingVoice.Male1, "Robert");
        var restored = GameCastLibrary.ImportJson(other, json, false);
        Assert.Equal(DubbingVoice.Male1, restored.Cast.Assignments["ROBERT"]);
        var a = GameCastLibrary.Switch(restored, "A").Cast;
        Assert.Equal(DubbingVoice.Male3, a.Assignments[a.SpeakerKey("Bob")]);
        Assert.True(a.IsVoiceLocked("Bob"));
    }
}
