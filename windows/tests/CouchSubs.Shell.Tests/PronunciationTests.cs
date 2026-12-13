// SPDX-License-Identifier: AGPL-3.0-only
using CouchSubs.Core.Dubbing;
namespace CouchSubs.Shell.Tests;

public class PronunciationTests
{
    [Fact]
    public void AppliesLongestOnceWithWordBoundariesAndTurkishSuffixes()
    {
        var words = Pronunciation.Parse("Jason = Ceyson\nJason Fox = Ceyson Foks\nCeyson = Yine")!;
        Assert.Equal("Ceyson Foks, Ceyson'ın Jasonville notu.", Pronunciation.Apply("Jason Fox, JASON'ın Jasonville notu.", words));
    }

    [Theory]
    [InlineData("Jason = [angry]")]
    [InlineData("Jason = ")]
    [InlineData("Jason = Ceyson\nJASON = İkinci")]
    [InlineData("A=B=C")]
    [InlineData("5 = altı")]
    public void RejectsInvalidOrConflictingEntries(string text) => Assert.Null(Pronunciation.Parse(text));

    [Fact]
    public void GameBackupKeepsVoiceOnlyTermsIndependent()
    {
        var a = GameCastLibrary.Switch(new DubbingSettings(), "Game A");
        a.Cast.Pronunciations.Add("Alice", "Elis");
        var backup = GameCastLibrary.ExportJson(a, "Game A");
        var b = GameCastLibrary.Switch(a, "Game B");
        Assert.Empty(b.Cast.Pronunciations);
        var restored = GameCastLibrary.ImportJson(new DubbingSettings(), backup, false);
        var loaded = GameCastLibrary.Switch(restored, "Game A");
        Assert.Equal("Elis", loaded.Cast.Pronunciations["alice"]);
        Assert.Throws<InvalidDataException>(() => GameCastLibrary.ImportJson(b, backup.Replace("Elis", "[tag]"), true));
    }
}
