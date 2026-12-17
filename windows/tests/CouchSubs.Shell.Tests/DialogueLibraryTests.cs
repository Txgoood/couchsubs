// SPDX-License-Identifier: AGPL-3.0-only
using CouchSubs.Core.Dubbing;
using Xunit;
namespace CouchSubs.Shell.Tests;

public class DialogueLibraryTests : IDisposable
{
    private readonly DirectoryInfo dir = Directory.CreateTempSubdirectory("dialogue-");
    public void Dispose() => dir.Delete(true);
    private string Data(string name, params string[] lines)
    {
        string path = Path.Combine(dir.FullName, name);
        File.WriteAllLines(path, lines);
        return path;
    }

    [Fact]
    public void DumpWithTrailingTabJoinsByHashAndRejectsConflicts()
    {
        var tr = Data("tr.tsv","aabbcc01\tİçeri gel.", "aabbcc02\tGidiyorum.", "aabbcc03\tGeliyorum.");
        var en = Data("dump_en.tsv","0xAABBCC01\tCome in.\t","aabbcc02\tComing!\t","aabbcc03\tComing!\t");
        var scope = new TranslationMemoryScope("GTA 6","en","tr");
        var (library,report) = LocalTranslationLibrary.Import(scope,en,[tr],"test",Path.Combine(dir.FullName,"data.json"));
        Assert.Equal(1,report.Ready);
        Assert.True(library.TryGet(scope,"Come in.",out var text));
        Assert.Equal("İçeri gel.",text);
        Assert.False(library.TryGet(scope,"Coming!",out _));
        Assert.False(library.TryGet(scope with { Game = "GTA 5" },"Come in.",out _));
    }

    [Fact]
    public void OnlyUniqueMissingDiacriticsAreRepaired()
    {
        var data = GtaDialogue.Build([Data("story.tsv","aabbcc01\tŞimdi geri dön.", "aabbcc02\tBuraya çabuk gel.",
            "aabbcc03\tBuraya cabuk gel.", "aabbcc04\t~INPUT_TEST~")]);
        Assert.Equal("Şimdi geri dön.",GtaDialogue.Check(data,"Simdi geri don."));
        Assert.Equal("Buraya cabuk gel.",GtaDialogue.Check(data,"Buraya cabuk gel."));
        Assert.Equal("Simdi geri donme.",GtaDialogue.Check(data,"Simdi geri donme."));
        Assert.Equal("Simdi geri don 2.",GtaDialogue.Check(data,"Simdi geri don 2."));
        Assert.DoesNotContain(data.Common,t=>t.Contains("INPUT"));
    }

    [Fact]
    public void ClipSurvivesRestartAndDoesNotCrossVoiceOrEmotion()
    {
        var cache = new DialogueClips(dir.FullName);
        cache.Save("merhaba","male_1",new SpeechAudio([.1f,.3f,-.4f],24000));
        var restarted = new DialogueClips(dir.FullName);
        Assert.Equal(3,restarted.Read("merhaba","male_1")!.Samples.Length);
        Assert.Null(restarted.Read("merhaba","female_1"));
        Assert.Null(restarted.Read("[mutlu] merhaba","male_1"));
        var file = Directory.GetFiles(dir.FullName,"*.wav",SearchOption.AllDirectories).Single();
        File.WriteAllBytes(file,new byte[64]);
        Assert.Null(restarted.Read("merhaba","male_1"));
    }

    [Fact]
    public void RealLibraryPilotWhenAvailable()
    {
        if (Environment.GetEnvironmentVariable("COUCHSUBS_DIALOGUE_PILOT") is not { } root) return;
        var data = GtaDialogue.Build(GtaDialogue.Files.Select(f=>Path.Combine(root,Path.GetFileName(f))));
        Assert.Equal(493623,data.Rows);
        Assert.Equal(1000,data.Common.Length);
        var store = new DialogueClips(DialogueClips.DefaultRoot);
        foreach (var text in data.Common)
            Assert.NotNull(store.Read(text,"male_1"));
    }
}
