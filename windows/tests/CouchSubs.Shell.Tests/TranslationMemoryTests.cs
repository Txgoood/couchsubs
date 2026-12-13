// SPDX-License-Identifier: AGPL-3.0-only

using CouchSubs.Core;
using CouchSubs.Core.LgTv;
using CouchSubs.RemotePlay;

namespace CouchSubs.Shell.Tests;

public sealed class TranslationMemoryTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), $"couchsubs-memory-{Guid.NewGuid():N}");
    private string FilePath => Path.Combine(folder, "memory.json");
    private static readonly TranslationMemoryScope Gta = new("GTA VI", "en", "tr");


    [Fact]
    public async Task BrokenPrimaryFallsBackToLastValidVersionAndPreservesDamagedFile()
    {
        var memory = new FileTranslationMemory(FilePath);
        await memory.SaveAsync(new(Gta, "Wait", "Bekle"));
        await memory.SaveAsync(new(Gta, "Now", "Şimdi"));
        await File.WriteAllTextAsync(FilePath, "{broken");
        var reopened = new FileTranslationMemory(FilePath);
        Assert.True(reopened.TryGet(Gta, "Wait", out var saved));
        Assert.Equal("Bekle", saved);
        await reopened.SaveAsync(new(Gta, "Go", "Git"));
        Assert.Equal("{broken", File.ReadAllText(Assert.Single(Directory.GetFiles(folder, "*.damaged-*"))));
        Assert.Equal(2, new FileTranslationMemory(FilePath).Saved(Gta).Count);
    }

    [Fact]
    public async Task LatestManualVariantWinsAndRemovalAppliesToAllVariants()
    {
        var memory = new FileTranslationMemory(FilePath);
        await memory.SaveAsync(new(Gta, "Let's go", "Gidelim"));
        await memory.SaveAsync(new(Gta, "Let’s go", "Hadi"));
        var reopened = new FileTranslationMemory(FilePath);
        foreach (var text in new[] { "Let's go", "LET’S GO", "Let’s   go" })
        {
            Assert.True(reopened.TryGet(Gta, text, out var translated));
            Assert.Equal("Hadi", translated);
        }
        Assert.Single(reopened.Saved(Gta));
        await reopened.RemoveAsync(Gta, "LET'S GO");
        Assert.False(new FileTranslationMemory(FilePath).TryGet(Gta, "Let’s go", out _));
    }

    [Fact]
    public void InvalidLibraryEntriesCannotCrashOrReturnNull()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(FilePath + ".library.json",
            """{"Scope":{"Game":"GTA VI","SourceLanguage":"en","TargetLanguage":"tr"},"Source":"demo","Lines":{"GO":null,"STOP":"Dur"},"Ambiguous":[null]}""");
        var memory = new FileTranslationMemory(FilePath);
        Assert.False(memory.TryGet(Gta, "Go", out _));
        Assert.True(memory.TryGet(Gta, "Stop", out var stop));
        Assert.Equal("Dur", stop);
    }

    [Fact]
    public async Task ExistingUnsafeAutomaticRecordIsNotReusedAndManualCorrectionWins()
    {
        Directory.CreateDirectory(folder);
        var bad = new TranslationMemoryLine(Gta, "CADD MARKER", "Yanlış") { AutomaticallySavedAt = DateTimeOffset.UtcNow };
        await File.WriteAllTextAsync(FilePath, System.Text.Json.JsonSerializer.Serialize(new[] { bad }));
        var memory = new FileTranslationMemory(FilePath);
        Assert.False(memory.TryGet(Gta, bad.Source, out _));
        await memory.SaveAsync(bad with { Translation = "İşaret ekle" });
        Assert.True(memory.TryGet(Gta, bad.Source, out var corrected));
        Assert.Equal("İşaret ekle", corrected);
    }

    [Fact]
    public async Task KnownCorruptMenuLabelsAreNotAutomaticallyLearnedButManualEditsRemain()
    {
        var memory = new FileTranslationMemory(FilePath);
        memory.Record(new(Gta, "20 VIEW", "Yanlış görünüm"));
        memory.Record(new(Gta, "CADD MARKER", "Yanlış işaret"));
        memory.Record(new(Gta, "2D VIEW", "İki boyutlu görünüm"));
        await memory.FlushAsync();
        Assert.Single(memory.Saved(Gta));
        Assert.False(memory.TryGet(Gta, "20 VIEW", out _));
        await memory.SaveAsync(new(Gta, "20 VIEW", "Elle düzeltildi"));
        Assert.True(memory.TryGet(Gta, "20 VIEW", out var corrected));
        Assert.Equal("Elle düzeltildi", corrected);
    }

    [Fact]
    public async Task SourceCountersSeparateManualAutomaticExcludedAndFallbackByGame()
    {
        var memory = new FileTranslationMemory(FilePath);
        await memory.SaveAsync(new(Gta, "Back", "Geri"));
        memory.Record(new(Gta, "Keep moving.", "İlerle."));
        await memory.FlushAsync();
        await memory.RemoveAsync(Gta, "Skip");
        Assert.True(memory.TryGet(Gta, "Back", out _));
        Assert.True(memory.TryGet(Gta, "Keep moving.", out _));
        Assert.False(memory.TryGet(Gta, "Skip", out _));
        memory.RecordFallback(Gta);
        var stats = memory.LibraryStatistics(Gta);
        Assert.Equal(1L, stats.ManualHits);
        Assert.Equal(1L, stats.AutomaticHits);
        Assert.Equal(1L, stats.ExcludedLookups);
        Assert.Equal(1L, stats.FallbackRequests);
        Assert.Equal(0L, memory.LibraryStatistics(Gta with { Game = "Other" }).ManualHits);
    }

    [Fact]
    public async Task MetadataLookupDoesNotInflateSourceCounters()
    {
        var memory = new FileTranslationMemory(FilePath);
        await memory.SaveAsync(new(Gta, "Back", "Geri"));
        Assert.True(memory.TryGet(Gta, "Back", out _));
        Assert.True(memory.Peek(Gta, "Back", out var translation));
        Assert.Equal("Geri", translation);
        Assert.Equal(1L, memory.LibraryStatistics(Gta).ManualHits);
        Assert.False(memory.Peek(Gta, "Unknown", out _));
        Assert.Equal(0L, memory.LibraryStatistics(Gta).FallbackRequests);
    }

    [Fact]
    public async Task SavedCorrectionsSurviveOpeningTheFileAgainAndStayScoped()
    {
        var memory = new FileTranslationMemory(FilePath);
        await Task.WhenAll(memory.SaveAsync(new(Gta, "Hold here.\r\nRun!", "Burada bekle.\nKoş!")),
            memory.SaveAsync(new(Gta, "Back", "Geri dön")));
        var reopened = new FileTranslationMemory(FilePath);
        Assert.Equal(2, reopened.Saved(Gta).Count);
        Assert.True(reopened.TryGet(Gta with { Game = "gta vi" }, "Hold here.\nRun!", out var text));
        Assert.Equal("Burada bekle.\nKoş!", text);
        Assert.False(reopened.TryGet(Gta with { Game = "Other game" }, "Back", out _));
        Assert.False(reopened.TryGet(Gta with { TargetLanguage = "es" }, "Back", out _));
        Assert.True(reopened.TryGet(Gta, "back", out _));

        await reopened.RemoveAsync(Gta, "Back");
        Assert.False(new FileTranslationMemory(FilePath).TryGet(Gta, "Back", out _));
    }

    [Fact]
    public async Task AutomaticBatchDeduplicatesFormattingAndKeepsDifferentCommands()
    {
        var memory = new FileTranslationMemory(FilePath);
        memory.Record(new(Gta, "Don’t  turn left.", "Sola dönme."));
        memory.Record(new(Gta, "DON'T TURN LEFT.", "Tekrar kaydedilmemeli."));
        memory.Record(new(Gta, "Do turn left.", "Sola dön."));
        memory.Record(new(Gta, "Don’t turn right.", "Sağa dönme."));
        memory.Record(new(Gta, "Jason", "Jason"));
        memory.Record(new(Gta, "Arnold: Do you see the CeSAReiVJütt'h?", "Arnold: Onu görüyor musun?"));
        await memory.FlushAsync();

        var reopened = new FileTranslationMemory(FilePath);
        Assert.Equal(3, reopened.Saved(Gta).Count);
        Assert.True(reopened.TryGet(Gta, "Don't turn left.", out var text));
        Assert.Equal("Sola dönme.", text);
    }

    [Fact]
    public async Task RecordAutomaticallyFlushesWithoutAUserSave()
    {
        var memory = new FileTranslationMemory(FilePath);
        memory.Record(new(Gta, "Keep moving.", "İlerlemeye devam et."));

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        while (!File.Exists(FilePath)) await Task.Delay(75, timeout.Token);
        var reopened = new FileTranslationMemory(FilePath);
        Assert.Equal("İlerlemeye devam et.", Assert.Single(reopened.Saved(Gta)).Translation);
    }

    [Fact]
    public async Task AutomaticBatchPreservesManualEditsAndDeletedEntries()
    {
        var legacy = new FileTranslationMemory(FilePath);
        await legacy.SaveAsync(new(Gta, "Back", "Geri"));
        var currentPath = Path.Combine(folder, "memory-v2.json");
        var memory = new FileTranslationMemory(currentPath, FilePath);
        memory.Record(new(Gta, "Stop.", "Dur."));
        await memory.SaveAsync(new(Gta, "STOP.", "Dur bakalım."));
        memory.Record(new(Gta, "BACK", "Arka"));
        await memory.RemoveAsync(Gta, "Back");
        await memory.FlushAsync();

        var reopened = new FileTranslationMemory(currentPath, FilePath);
        reopened.Record(new(Gta, "BACK", "Arka"));
        await reopened.FlushAsync();
        var line = Assert.Single(reopened.Saved(Gta));
        Assert.Equal("Dur bakalım.", line.Translation);
        Assert.Null(line.AutomaticallySavedAt);
        Assert.False(reopened.TryGet(Gta, "BACK", out _));
        Assert.True(new FileTranslationMemory(FilePath).TryGet(Gta, "Back", out _));
    }

    [Fact]
    public async Task BrokenFileDoesNotBlockTranslationOrOverwriteStoredData()
    {
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(FilePath, "{broken");
        var memory = new FileTranslationMemory(FilePath);
        Assert.False(memory.TryGet(Gta, "Back", out _));
        await Assert.ThrowsAsync<System.Text.Json.JsonException>(() => memory.SaveAsync(new(Gta, "Back", "Geri")));
        Assert.Equal("{broken", await File.ReadAllTextAsync(FilePath));
    }

    [Fact]
    public async Task ScreenHistoryCanOverrideAnExistingMenuLabelWithoutAnyTranslationModel()
    {
        var services = new FakeServices { TranslationMemory = new FileTranslationMemory(FilePath) };
        services.Translation.Installed = false;
        services.ReaderLines = new Reading([new TextLine("Back", new TextBox(.05, .05, .22, .12))]);
        using var controller = MakePaired(services);
        await controller.StartAsync();
        services.Streams[0].Emit(Frame.Blank(64, 64));
        Assert.Equal(ScreenOutcome.Shown, await controller.TranslateScreenAsync());
        var entry = Assert.Single(controller.RecentTranslations(Gta));
        Assert.Equal("Geri", entry.Translation);
        await services.TranslationMemory.FlushAsync();
        Assert.NotNull(Assert.Single(new FileTranslationMemory(FilePath).Saved(Gta)).AutomaticallySavedAt);

        await controller.SaveTranslationAsync(entry with { Translation = "Geri dön" });
        Assert.Equal(ScreenOutcome.Cleared, await controller.TranslateScreenAsync());
        Assert.Equal(ScreenOutcome.Shown, await controller.TranslateScreenAsync());
        Assert.Equal("Geri dön", Assert.Single(controller.RecentTranslations(Gta)).Translation);
    }

    [Fact]
    public async Task SubtitleUsesSavedCorrectionWithNoModelInstalled()
    {
        var memory = new FileTranslationMemory(FilePath);
        await memory.SaveAsync(new(Gta, "Stay here.", "Burada kal."));
        var services = new FakeServices { TranslationMemory = memory };
        services.Translation.Installed = false;
        services.ReaderLines = new Reading([new TextLine("Stay here.", new TextBox(.25, .5, .75, .7))]);
        using var controller = MakePaired(services);
        var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        controller.InspectionSubtitle += (_, translation) => received.TrySetResult(translation);
        await controller.StartAsync();
        services.Streams[0].Emit(Frame.Blank(64, 64));

        Assert.Equal("Burada kal.", await received.Task.WaitAsync(TimeSpan.FromSeconds(3)));
    }


    [Fact]
    public async Task LargeSyntheticLibraryImportPreservesManualCorrectionsAndScope()
    {
        Directory.CreateDirectory(folder);
        var json = Path.Combine(folder, "english.json");
        var tsv = Path.Combine(folder, "turkish.tsv");
        using (var output = File.Create(json))
        using (var writer = new System.Text.Json.Utf8JsonWriter(output))
        {
            writer.WriteStartArray();
            for (int i = 0; i < 303201; i++)
            {
                writer.WriteStartObject();
                writer.WriteString("label", i.ToString("x8"));
                writer.WriteString("text", $"Synthetic source {i}.");
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }
        using (var writer = File.CreateText(tsv))
            for (int i = 0; i < 572462; i++)
                writer.WriteLine($"{i:x8}\tSentetik çeviri {i}.");
        var memory = new FileTranslationMemory(FilePath);
        await memory.SaveAsync(new(Gta, "Synthetic source 0.", "Elle düzeltildi."));
        var report = await memory.ImportLibraryAsync(Gta, json, [tsv], "synthetic test");
        Assert.Equal(303201, report.English);
        Assert.Equal(572462, report.Turkish);
        Assert.Equal(303201, report.Matched);
        Assert.Equal(303201, report.Ready);
        Assert.Equal(0, report.Ambiguous);
        Assert.Equal(303201, memory.LibraryStatistics(Gta).Count);
        Assert.Equal(200, memory.SearchLibrary(Gta, "", 200).Count);
        Assert.Single(memory.SearchLibrary(Gta, "Sentetik çeviri 302000.", 0));
        Assert.Empty(memory.SearchLibrary(Gta with { Game = "Other" }, "", 0));
        Assert.True(memory.TryGet(Gta, "Synthetic source 0.", out var correction));
        Assert.Equal("Elle düzeltildi.", correction);
        Assert.True(memory.TryGet(Gta, "Synthetic source 302000.", out var translated));
        Assert.Equal("Sentetik çeviri 302000.", translated);
        Assert.False(memory.TryGet(Gta with { Game = "Other" }, "Synthetic source 302000.", out _));
        Assert.False(memory.TryGetManual(Gta, "Synthetic source 302000.", out _));
        Assert.True(new FileTranslationMemory(FilePath).TryGet(Gta, "Synthetic source 302000.", out _));
        Assert.True(memory.LibraryStatistics(Gta).Hits > 0);
        Assert.False(memory.TryGet(Gta, "Unknown synthetic.", out _));
        Assert.True(memory.LibraryStatistics(Gta).Misses > 0);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 10000; i++)
            Assert.True(memory.TryGet(Gta, $"Synthetic source {i}.", out _));
        Console.WriteLine($"LOCAL_LIBRARY_BENCH import_ms={report.Milliseconds} lookup_10000_ms={watch.ElapsedMilliseconds}");
    }

    [Fact]
    public async Task ConflictingSourceAndHashAreNotUsedAndFailedImportPreservesLibrary()
    {
        Directory.CreateDirectory(folder);
        var json = Path.Combine(folder, "en.json");
        var tsv = Path.Combine(folder, "tr.tsv");
        await File.WriteAllTextAsync(json, """
        [{"label":"00000001","text":"Same."},{"label":"00000002","text":"Same."},{"label":"00000003","text":"Safe."},{"label":"00000004","text":"Bad."},{"label":"00000004","text":"Different."}]
        """);
        await File.WriteAllTextAsync(tsv, "00000001\tBir.\n00000002\tİki.\n00000003\tGüvenli.\n00000004\tHatalı.");
        var memory = new FileTranslationMemory(FilePath);
        var report = await memory.ImportLibraryAsync(Gta, json, [tsv], "synthetic test");
        Assert.Equal(1, report.Ready);
        Assert.False(memory.TryGet(Gta, "Same.", out _));
        Assert.False(memory.TryGet(Gta, "Bad.", out _));
        Assert.True(memory.TryGet(Gta, "Safe.", out _));
        await File.WriteAllTextAsync(json, "broken");
        await Assert.ThrowsAsync<System.Text.Json.JsonException>(() => memory.ImportLibraryAsync(Gta, json, [tsv], "synthetic test"));
        Assert.True(memory.TryGet(Gta, "Safe.", out _));
    }

    [Fact]
    public async Task LibraryFormattingAliasesPreserveWordsAndRejectConflictsAcrossRestart()
    {
        Directory.CreateDirectory(folder);
        var json = Path.Combine(folder, "format-en.json");
        var tsv = Path.Combine(folder, "format-tr.tsv");
        await File.WriteAllTextAsync(json, """
        [{"label":"00000001","text":"Open the map."},{"label":"00000002","text":"Turn left."},{"label":"00000003","text":"Turn  left."},{"label":"00000004","text":"Wait here."},{"label":"00000005","text":"Wait here."},{"label":"00000006","text":"Wait  here."},{"label":"00000007","text":"Pay 10."}]
        """);
        await File.WriteAllTextAsync(tsv, "00000001\tHaritayı aç.\n00000002\tSola dön.\n00000003\tBaşka yön.\n00000004\tBekle.\n00000005\tDur.\n00000006\tBurada bekle.\n00000007\t10 öde.");
        var memory = new FileTranslationMemory(FilePath);
        await memory.ImportLibraryAsync(Gta, json, [tsv], "synthetic formatting test");
        var reopened = new FileTranslationMemory(FilePath);
        Assert.True(reopened.TryGet(Gta, "Open  the\nmap.", out var translated));
        Assert.Equal("Haritayı aç.", translated);
        Assert.Equal(1L, reopened.LibraryStatistics(Gta).FormattingHits);
        Assert.True(reopened.Peek(Gta, "Open  the\nmap.".Replace("\n", " "), out _));
        Assert.Equal(1L, reopened.LibraryStatistics(Gta).Hits);
        Assert.Equal(1L, reopened.LibraryStatistics(Gta).FormattingHits);
        Assert.False(reopened.TryGet(Gta, "Turn   left.", out _));
        Assert.False(reopened.TryGet(Gta, "Wait   here.", out _));
        Assert.False(reopened.TryGet(Gta, "Do not open the map.", out _));
        Assert.False(reopened.TryGet(Gta, "Pay 100.", out _));
        Assert.False(reopened.TryGet(Gta with { TargetLanguage = "es" }, "Open  the map.", out _));
        await reopened.SaveAsync(new(Gta, "Open  the\nmap.", "Elle düzeltildi."));
        Assert.True(reopened.TryGet(Gta, "Open  the\nmap.", out var manual));
        Assert.Equal("Elle düzeltildi.", manual);
    }

    private static AppController MakePaired(FakeServices services)
    {
        var store = new MemoryStore();
        store.Save(StoreKeys.AccountId, new byte[8]);
        store.Save(StoreKeys.Console, new RegisteredConsole("192.168.1.253", "PS5", new byte[16], new byte[16]));
        store.Save(StoreKeys.Tv, new LgTv("LG TV", "127.0.0.1"));
        var settings = new MemorySettings();
        settings.Save(new UserSettings { Dubbing = new() { ActiveGame = Gta.Game, AutoGameLibrary = false } });
        return AppControllerTests.Make(services, store, settings);
    }

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public async Task LibrariesSurviveSwitchRestartBackupAndCorruptPrimary()
    {
        Directory.CreateDirectory(folder);
        var source = Path.Combine(folder, "en.json");
        var tr = Path.Combine(folder, "tr.tsv");
        var backup = Path.Combine(folder, "backup.json");
        await File.WriteAllTextAsync(source, """[{"label":"00000001","text":"Go."}]""");
        var memory = new FileTranslationMemory(FilePath);
        var other = Gta with { Game = "Other/../Test" };
        await File.WriteAllTextAsync(tr, "00000001\tGit.");
        await memory.ImportLibraryAsync(Gta, source, [tr], "A");
        var primary = Assert.Single(Directory.GetFiles(FilePath + ".libraries"));
        await memory.ExportLibraryAsync(Gta, backup);
        await File.WriteAllTextAsync(tr, "00000001\tİlerle.");
        await memory.ImportLibraryAsync(other, source, [tr], "B");
        memory = new FileTranslationMemory(FilePath);
        Assert.True(memory.TryGet(Gta, "Go.", out var a));
        Assert.Equal("Git.", a);
        Assert.True(memory.TryGet(other, "Go.", out var b));
        Assert.Equal("İlerle.", b);
        await Assert.ThrowsAsync<InvalidDataException>(() => memory.RestoreLibraryAsync(other, backup));
        await Assert.ThrowsAsync<InvalidDataException>(() => memory.RestoreLibraryAsync(Gta with { TargetLanguage = "fr" }, backup));
        await memory.ImportLibraryAsync(Gta, source, [tr], "update");
        await File.WriteAllTextAsync(primary, "{invalid");
        memory = new FileTranslationMemory(FilePath);
        Assert.True(memory.TryGet(Gta, "Go.", out var recovered));
        Assert.Equal("Git.", recovered);
        Assert.Equal(1, await memory.RestoreLibraryAsync(Gta, backup));
        Assert.Single(Directory.GetFiles(FilePath + ".libraries", "*.damaged-*"));
        Assert.True(new FileTranslationMemory(FilePath).TryGet(other, "Go.", out b));
        Assert.Equal("İlerle.", b);
    }
}
