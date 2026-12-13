// SPDX-License-Identifier: AGPL-3.0-only

using System.Text.Json;
using System.Text.RegularExpressions;
using CouchSubs.Core;
using CouchSubs.Core.Dubbing;

namespace CouchSubs.Shell;

public sealed record TranslationMemoryScope(string Game, string SourceLanguage, string TargetLanguage);
public sealed record TranslationMemoryLine(TranslationMemoryScope Scope, string Source, string Translation)
{
    public DateTimeOffset? AutomaticallySavedAt { get; init; }
    public bool Excluded { get; init; }
}

public interface ITranslationMemory
{
    bool TryGet(TranslationMemoryScope scope, string source, out string translation);
    bool TryGetManual(TranslationMemoryScope scope, string source, out string translation)
    {
        translation = "";
        return false;
    }
    IReadOnlyList<TranslationMemoryLine> Saved(TranslationMemoryScope scope);
    Task SaveAsync(TranslationMemoryLine line);
    Task RemoveAsync(TranslationMemoryScope scope, string source);
    void Record(TranslationMemoryLine line);
    Task FlushAsync();
}

public sealed partial class FileTranslationMemory : ITranslationMemory
{
    private const int AutomaticLimit = 25_000;
    private const int PendingLimit = 512;
    private readonly string path;
    private readonly string? legacyPath;
    internal VisualMenuMemory MenuMemory { get; }
    private readonly SemaphoreSlim writes = new(1);
    private readonly object pendingGate = new();
    private readonly Dictionary<Key, TranslationMemoryLine> pending = [];
    private Snapshot snapshot = new([]);
    private bool writeScheduled;
    private sealed class SourceCounts { public long Manual, Automatic, Fallback, Excluded; }
    private readonly System.Collections.Concurrent.ConcurrentDictionary<TranslationMemoryScope, SourceCounts> sources = new();
    private SourceCounts Counts(TranslationMemoryScope scope) => sources.GetOrAdd(Key.For(scope).Scope, _ => new());
    internal void RecordFallback(TranslationMemoryScope scope) => Interlocked.Increment(ref Counts(scope).Fallback);
    public LibraryStats LibraryStatistics(TranslationMemoryScope scope)
    {
        var stats = LibraryFor(scope).Stats(scope);
        if (!sources.TryGetValue(Key.For(scope).Scope, out var c)) return stats;
        return stats with { ManualHits = Interlocked.Read(ref c.Manual), AutomaticHits = Interlocked.Read(ref c.Automatic),
            FallbackRequests = Interlocked.Read(ref c.Fallback), ExcludedLookups = Interlocked.Read(ref c.Excluded) };
    }
    public IReadOnlyList<TranslationMemoryLine> SearchLibrary(TranslationMemoryScope scope, string query, int offset) => LibraryFor(scope).Search(scope,query,offset);
    private readonly LocalTranslationLibrary legacyLibrary;
    private readonly object libraryGate = new();
    private readonly Dictionary<TranslationMemoryScope, LocalTranslationLibrary> libraries = new();

    private string LibraryPath(TranslationMemoryScope scope)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(Key.For(scope).Scope);
        return Path.Combine(path + ".libraries", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)) + ".json");
    }

    private LocalTranslationLibrary LibraryFor(TranslationMemoryScope scope)
    {
        var key = Key.For(scope).Scope;
        lock (libraryGate)
        {
            if (libraries.TryGetValue(key, out var found)) return found;
            var file = LibraryPath(key);
            var library = File.Exists(file) || File.Exists(file + ".bak")
                ? LocalTranslationLibrary.Load(file) : legacyLibrary;
            CacheLibrary(key, library);
            return library;
        }
    }

    private void CacheLibrary(TranslationMemoryScope key, LocalTranslationLibrary library)
    {
        if (libraries.Count >= 3 && !libraries.ContainsKey(key)) libraries.Remove(libraries.Keys.First());
        libraries[key] = library;
    }

    public Task ExportLibraryAsync(TranslationMemoryScope scope, string destination) =>
        Task.Run(() => LibraryFor(scope).Export(scope, destination));

    public async Task<int> RestoreLibraryAsync(TranslationMemoryScope scope, string file)
    {
        await writes.WaitAsync().ConfigureAwait(false);
        try
        {
            var restored = await Task.Run(() => LocalTranslationLibrary.Restore(scope, file, LibraryPath(scope))).ConfigureAwait(false);
            lock (libraryGate) CacheLibrary(Key.For(scope).Scope, restored);
            MenuMemory.Invalidate();
            return restored.Stats(scope).Count;
        }
        finally { writes.Release(); }
    }
    public async Task<LibraryImportReport> ImportLibraryAsync(TranslationMemoryScope scope, string json, string[] tsv, string source) 
    {
        await writes.WaitAsync().ConfigureAwait(false);
        try
        {
            var imported = await Task.Run(() => LocalTranslationLibrary.Import(scope, json, tsv, source, LibraryPath(scope))).ConfigureAwait(false);
            lock (libraryGate) CacheLibrary(Key.For(scope).Scope, imported.Library);
            MenuMemory.Invalidate();
            return imported.Report;
        }
        finally { writes.Release(); }
    }

    public FileTranslationMemory(string path, string? legacyPath = null)
    {
        this.path = Path.GetFullPath(path);
        this.legacyPath = legacyPath;
        MenuMemory = new VisualMenuMemory(this.path + ".menus.json");
        legacyLibrary = LocalTranslationLibrary.Load(this.path + ".library.json");
        try { snapshot = new Snapshot(Read(out _)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            // A damaged or unreadable file must not interrupt translation. Mutations re-read it before writing.
        }
    }

    public bool TryGet(TranslationMemoryScope scope, string source, out string translation) =>
        TryGet(scope, source, out translation, manualOnly: false);

    public bool TryGetManual(TranslationMemoryScope scope, string source, out string translation) =>
        TryGet(scope, source, out translation, manualOnly: true);

    private bool TryGet(TranslationMemoryScope scope, string source, out string translation, bool manualOnly, bool countLookup = true)
    {
        var current = Volatile.Read(ref snapshot);
        var key = Key.For(scope, source);
        var found = current.Lines.TryGetValue(key, out var line) || current.Equivalent.TryGetValue(key.Equivalent(), out line);
        if (found && line is not null)
        {
            if (line.Excluded) { if (!manualOnly && countLookup) Interlocked.Increment(ref Counts(scope).Excluded); translation = ""; return false; }
            if (line.AutomaticallySavedAt is null) { if (countLookup) Interlocked.Increment(ref Counts(scope).Manual); translation = line.Translation; return true; }
        }
        if (!manualOnly && LibraryFor(scope).TryGet(scope, source, out translation, countLookup)) return true;
        if (!manualOnly && found && line is not null && IsSafeAutomatic(line)) { if (countLookup) Interlocked.Increment(ref Counts(scope).Automatic); translation = line.Translation; return true; }
        translation = "";
        return false;
    }

    internal bool Peek(TranslationMemoryScope scope, string source, out string translation) =>
        TryGet(scope, source, out translation, manualOnly: false, countLookup: false);

    public IReadOnlyList<TranslationMemoryLine> Saved(TranslationMemoryScope scope)
    {
        var normalized = Key.For(scope).Scope;
        return Volatile.Read(ref snapshot).Lines.Where(pair => pair.Key.Scope == normalized && !pair.Value.Excluded)
            .Select(pair => pair.Value).OrderBy(line => line.Source, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public Task SaveAsync(TranslationMemoryLine line)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(line.Source);
        ArgumentException.ThrowIfNullOrWhiteSpace(line.Translation);
        var key = Key.For(line.Scope, line.Source);
        MenuMemory.Invalidate();
        return UpdateAsync(stored =>
        {
            stored.RemoveVariants(key);
            stored.Lines[key] = new(line.Scope, line.Source, line.Translation.Trim());
            return true;
        });
    }

    public Task RemoveAsync(TranslationMemoryScope scope, string source) => UpdateAsync(stored =>
    {
        MenuMemory.Invalidate();
        // Keep the exclusion so the next OCR pass does not save the deleted entry again.
        var key = Key.For(scope, source);
        stored.RemoveVariants(key);
        stored.Lines[key] = new(scope, source, "") { Excluded = true };
        return true;
    });

    // Exact observed corrupt menu labels, not a fuzzy dictionary. Preserve legitimate numbers.
    private static bool IsKnownOcrArtifact(TranslationMemoryLine line) =>
        string.Equals(line.Scope.SourceLanguage, "en", StringComparison.OrdinalIgnoreCase) &&
        (line.Source.Trim().ToUpperInvariant() is "20 VIEW" or "CADD MARKER" ||
         line.Source.Contains("Kupa kazan", StringComparison.OrdinalIgnoreCase));

    private static bool IsSafeAutomatic(TranslationMemoryLine line) =>
        !IsKnownOcrArtifact(line) && line.Source.Length <= 4096 && line.Translation.Length <= 4096 &&
        line.Source.Any(char.IsLetter) && line.Translation.Any(char.IsLetter) &&
        TextMatch.Normalize(line.Source) != TextMatch.Normalize(line.Translation) &&
        !line.Source.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Any(word => OcrNoise.Score(word) < 0) &&
        DialogueMeaning.PreservesNumbers(line.Source, line.Translation) &&
        !line.Translation.Contains('\0');

    public void Record(TranslationMemoryLine line)
    {
        if (IsKnownOcrArtifact(line))
        {
            LiveDiagnostics.Record("memory.rejected", source: "known_ocr_artifact");
            return;
        }
        if (!IsSafeAutomatic(line))
        {
            LiveDiagnostics.Record("memory.rejected", source: "quality_gate");
            return;
        }

        var key = Key.For(line.Scope, line.Source).Equivalent();
        lock (pendingGate)
        {
            if (!Volatile.Read(ref snapshot).Equivalent.ContainsKey(key) && pending.Count < PendingLimit && !pending.ContainsKey(key))
                pending.Add(key, line with { AutomaticallySavedAt = DateTimeOffset.UtcNow });
            if (pending.Count == 0 || writeScheduled) return;
            writeScheduled = true;
        }
        _ = WriteAfterDelayAsync();
    }

    private async Task WriteAfterDelayAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        lock (pendingGate) writeScheduled = false;
        try { await FlushAsync().ConfigureAwait(false); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            // The batch stays pending and the next game update or normal exit can retry it.
        }
    }

    public async Task FlushAsync()
    {
        KeyValuePair<Key, TranslationMemoryLine>[] batch = [];
        await UpdateAsync(stored =>
        {
            lock (pendingGate) batch = [.. pending];
            var changed = false;
            foreach (var (key, line) in batch)
            {
                if (!stored.Equivalent.TryAdd(key, line)) continue;
                stored.Lines.Add(Key.For(line.Scope, line.Source), line);
                changed = true;
            }
            if (changed) TrimAutomatic(stored.Lines);
            return changed;
        }, hasWork: () => { lock (pendingGate) return pending.Count > 0; }).ConfigureAwait(false);

        lock (pendingGate)
        {
            foreach (var (key, entry) in batch)
                if (pending.TryGetValue(key, out var current) && ReferenceEquals(current, entry)) pending.Remove(key);
        }
    }

    private static void TrimAutomatic(Dictionary<Key, TranslationMemoryLine> lines)
    {
        var automatic = lines.Where(pair => pair.Value.AutomaticallySavedAt is not null).ToArray();
        if (automatic.Length <= AutomaticLimit) return;
        foreach (var (key, _) in automatic.OrderBy(pair => pair.Value.AutomaticallySavedAt).Take(automatic.Length - AutomaticLimit))
            lines.Remove(key);
    }

    private async Task UpdateAsync(Func<Snapshot, bool> update, Func<bool>? hasWork = null)
    {
        await writes.WaitAsync().ConfigureAwait(false);
        try
        {
            if (hasWork?.Invoke() == false) return;
            await Task.Run(() =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                // Merge with disk while holding the file lock in case two app instances are open.
                using var guard = File.Open(path + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
                var stored = new Snapshot(Read(out var recovered));
                if (update(stored)) Write(stored.Lines.Values, recovered);
                Volatile.Write(ref snapshot, new Snapshot(stored.Lines));
            }).ConfigureAwait(false);
        }
        finally { writes.Release(); }
    }

    private void Write(IEnumerable<TranslationMemoryLine> lines, bool recovered)
    {
        var temporary = path + ".tmp";
        try
        {
            using (var output = File.Create(temporary)) JsonSerializer.Serialize(output, lines);
            if (File.Exists(path))
                File.Replace(temporary, path, recovered ? path + ".damaged-" + Guid.NewGuid().ToString("N") : path + ".bak");
            else File.Move(temporary, path);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private Dictionary<Key, TranslationMemoryLine> Read(out bool recovered)
    {
        recovered = false;
        try { return Read(path) ?? (legacyPath is null ? null : Read(legacyPath)) ?? []; }
        catch (JsonException)
        {
            var backup = Read(path + ".bak");
            if (backup is null) throw;
            recovered = true;
            LiveDiagnostics.Record("memory.backup_recovered");
            return backup;
        }
    }

    private static Dictionary<Key, TranslationMemoryLine>? Read(string file)
    {
        Dictionary<Key, TranslationMemoryLine> result = [];
        try
        {
            using var input = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var entries = JsonSerializer.Deserialize<TranslationMemoryLine[]>(input) ?? throw new JsonException();
            foreach (var entry in entries)
            {
                if (entry?.Scope is not { SourceLanguage.Length: > 0, TargetLanguage.Length: > 0 } ||
                    string.IsNullOrWhiteSpace(entry.Source) || (!entry.Excluded && string.IsNullOrWhiteSpace(entry.Translation)))
                    throw new JsonException();
                result[Key.For(entry.Scope, entry.Source)] = entry;
            }
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        return result;
    }

    private sealed class Snapshot(Dictionary<Key, TranslationMemoryLine> lines)
    {
        public Dictionary<Key, TranslationMemoryLine> Lines { get; } = lines;
        public Dictionary<Key, TranslationMemoryLine> Equivalent { get; } = Index(lines);

        public void RemoveVariants(Key key)
        {
            var normalized = key.Equivalent();
            if (!Equivalent.ContainsKey(normalized)) return;
            foreach (var candidate in Lines.Keys.Where(k => k.Scope == key.Scope && k.Equivalent() == normalized).ToArray())
                Lines.Remove(candidate);
        }

        private static Dictionary<Key, TranslationMemoryLine> Index(Dictionary<Key, TranslationMemoryLine> lines)
        {
            Dictionary<Key, TranslationMemoryLine> index = [];
            foreach (var (key, line) in lines)
            {
                var equivalent = key.Equivalent();
                if (index.TryGetValue(equivalent, out var existing) && Priority(existing) >= Priority(line)) continue;
                index[equivalent] = line;
            }
            return index;
        }

        private static int Priority(TranslationMemoryLine line) => line.Excluded ? 1 : line.AutomaticallySavedAt is null ? 2 : 0;
    }

    [GeneratedRegex(@"[^\S\n]*\n[^\S\n]*|[^\S\n]+")]
    private static partial Regex Whitespace();

    private sealed record Key(TranslationMemoryScope Scope, string Source)
    {
        public static Key For(TranslationMemoryScope scope, string source = "") => new(new TranslationMemoryScope(
            GameCastLibrary.Normalize(scope.Game).ToUpperInvariant(),
            scope.SourceLanguage.ToLowerInvariant(), scope.TargetLanguage.ToLowerInvariant()),
            source.ReplaceLineEndings("\n").Trim());

        // Keep words, punctuation and speaker line breaks. Small OCR formatting changes can share a record.
        public Key Equivalent() => this with
        {
            Source = Whitespace().Replace(Source, match => match.Value.Contains('\n') ? "\n" : " ")
                .Replace('’', '\'').Replace('‘', '\'').Replace('“', '"').Replace('”', '"').Replace("…", "...")
                .ToUpperInvariant()
        };
    }
}

internal sealed class MemoryTranslator(ITextTranslator inner, ITranslationMemory memory, TranslationMemoryScope scope)
    : ITextTranslator
{
    public bool TryGetSavedTranslation(string source, out string translation) => memory.TryGet(scope, source, out translation);
    public bool TryGetManualTranslation(string source, out string translation) => memory.TryGetManual(scope, source, out translation);

    public Task<string> TranslateAsync(string text, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (TryGetSavedTranslation(text, out var saved)) return Task.FromResult(saved);
        if (DialogueMeaning.Local(scope, text) is { } local) return Task.FromResult(local);
        (memory as FileTranslationMemory)?.RecordFallback(scope);
        return inner.TranslateAsync(text, cancellationToken);
    }

    public IReadOnlyList<SpokenLine> SpokenLines(string source, string translation) =>
        (memory is FileTranslationMemory file ? file.Peek(scope, source, out var saved) : memory.TryGet(scope, source, out saved)) && saved == translation ||
        DialogueMeaning.Local(scope, source) == translation
            ? SubtitleDialogue.Parse(source, translation) : inner.SpokenLines(source, translation);
}
