// SPDX-License-Identifier: AGPL-3.0-only

using CouchSubs.Core;
using CouchSubs.Core.LgTv;
using CouchSubs.RemotePlay;
using Xunit.Abstractions;

namespace CouchSubs.Shell.Tests;

public sealed class TranslationMemoryTests(ITestOutputHelper outputHelper) : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), $"couchsubs-memory-{Guid.NewGuid():N}");
    private string FilePath => Path.Combine(folder, "memory.json");
    private static readonly TranslationMemoryScope Gta = new("GTA VI", "en", "tr");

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
        Assert.True(memory.TryGet(Gta, "Synthetic source 0.", out var correction));
        Assert.Equal("Elle düzeltildi.", correction);
        Assert.True(memory.TryGet(Gta, "Synthetic source 302000.", out var translated));
        Assert.Equal("Sentetik çeviri 302000.", translated);
        Assert.False(memory.TryGet(Gta with { Game = "Other" }, "Synthetic source 302000.", out _));
        Assert.False(memory.TryGetManual(Gta, "Synthetic source 302000.", out _));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var reopened = new FileTranslationMemory(FilePath);
        var reopenedHit = reopened.TryGet(Gta, "Synthetic source 302000.", out var reopenedText);
        var coldOpenMs = watch.Elapsed.TotalMilliseconds;
        Assert.True(reopenedHit);
        Assert.Equal("Sentetik çeviri 302000.", reopenedText);

        string[] queries = Enumerable.Range(0, 10000).Select(i => $"Synthetic source {i}.").ToArray();
        foreach (var query in queries) memory.TryGet(Gta, query, out _);
        var samples = new double[7];
        for (int sample = 0; sample < samples.Length; sample++)
        {
            int hits = 0;
            watch.Restart();
            foreach (var query in queries)
                if (memory.TryGet(Gta, query, out _)) hits++;
            samples[sample] = watch.Elapsed.TotalMilliseconds;
            Assert.Equal(queries.Length, hits);
        }
        Array.Sort(samples);
        outputHelper.WriteLine(FormattableString.Invariant(
            $"LOCAL_LIBRARY_BENCH entries={report.Ready} import_and_write_ms={report.Milliseconds} cold_open_and_lookup_ms={coldOpenMs:F3} warm_lookup_10000_p50_ms={samples[3]:F3} warm_lookup_10000_min_ms={samples[0]:F3} warm_lookup_10000_max_ms={samples[^1]:F3}"));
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
    public async Task AllSourceAliasesOfAConflictingHashAreExcluded()
    {
        Directory.CreateDirectory(folder);
        var json = Path.Combine(folder, "en.json");
        var tsv = Path.Combine(folder, "tr.tsv");
        await File.WriteAllTextAsync(json, """
        [{"label":"00000001","text":"First."},{"label":"00000001","text":"Wait."},{"label":"00000002","text":"Wait."},{"label":"00000003","text":"Safe."}]
        """);
        await File.WriteAllTextAsync(tsv, "00000001\tDur.\n00000002\tBekle.\n00000003\tGüvenli.");
        var memory = new FileTranslationMemory(FilePath);
        var report = await memory.ImportLibraryAsync(Gta, json, [tsv], "synthetic test");
        Assert.Equal(2, report.Ambiguous);
        Assert.Equal(1, report.Ready);
        Assert.False(memory.TryGet(Gta, "First.", out _));
        Assert.False(memory.TryGet(Gta, "Wait.", out _));
        Assert.True(new FileTranslationMemory(FilePath).TryGet(Gta, "Safe.", out _));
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
}
