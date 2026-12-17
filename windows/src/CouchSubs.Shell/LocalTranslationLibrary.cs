// SPDX-License-Identifier: AGPL-3.0-only
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using CouchSubs.Core.Dubbing;

namespace CouchSubs.Shell;

public sealed record LibraryImportReport(int English, int Turkish, int Matched, int Ambiguous, int Ready, long Milliseconds);
public sealed record LibraryStats(int Count, long Hits, long Misses, long Ambiguous)
{
    public long FormattingHits { get; init; }
    public long ManualHits { get; init; }
    public long AutomaticHits { get; init; }
    public long FallbackRequests { get; init; }
    public long ExcludedLookups { get; init; }
}
internal sealed class LocalTranslationLibrary
{
    private sealed record Entry(string Label, string Text);
    private sealed record Stored(TranslationMemoryScope Scope, string Source, Dictionary<string,string> Lines, HashSet<string>? Ambiguous = null);
    private long hits, misses, rejected;
    private bool InScope(TranslationMemoryScope scope) => stored is not null &&
        ScopeGame(stored.Scope.Game) == ScopeGame(scope.Game) &&
        string.Equals(stored.Scope.SourceLanguage, scope.SourceLanguage, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(stored.Scope.TargetLanguage, scope.TargetLanguage, StringComparison.OrdinalIgnoreCase);
    public LibraryStats Stats(TranslationMemoryScope scope) => InScope(scope)
        ? new LibraryStats(stored!.Lines.Count, Interlocked.Read(ref hits), Interlocked.Read(ref misses), Interlocked.Read(ref rejected)) { FormattingHits = Interlocked.Read(ref formattingHits) }
        : new(0,0,0,0);
    public IReadOnlyList<TranslationMemoryLine> Search(TranslationMemoryScope scope, string query, int offset)
    {
        if (!InScope(scope)) return [];
        return stored!.Lines.Where(p => p.Key.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            p.Value.Contains(query, StringComparison.OrdinalIgnoreCase)).Skip(Math.Max(0,offset)).Take(200)
            .Select(p => new TranslationMemoryLine(scope,p.Key,p.Value)).ToArray();
    }
    private readonly Stored? stored;
    private readonly Dictionary<string, string> formattingAliases = new(StringComparer.Ordinal);
    private readonly HashSet<string> blockedAliases = new(StringComparer.Ordinal);
    private long formattingHits;
    private static string FormattingKey(string text) => Regex.Replace(Normalize(text), @"\s+", " ");
    private LocalTranslationLibrary(Stored? stored)
    {
        this.stored = stored;
        if (stored is null) return;
        foreach (var key in stored.Ambiguous ?? []) blockedAliases.Add(FormattingKey(key));
        foreach (var (source, target) in stored.Lines)
        {
            var key = FormattingKey(source);
            if (blockedAliases.Contains(key)) continue;
            if (formattingAliases.TryGetValue(key, out var old) && old != target)
            {
                blockedAliases.Add(key);
                formattingAliases.Remove(key);
            }
            else formattingAliases.TryAdd(key, target);
        }
    }
    public static LocalTranslationLibrary Empty { get; } = new(null);
    private static string ScopeGame(string game) => GameCastLibrary.Normalize(game).ToUpperInvariant();
    private static string Normalize(string text) => text.ReplaceLineEndings("\n").Trim().Replace('’', '\'').Replace('‘', '\'').Replace('“', '"').Replace('”', '"').Replace("…", "...").ToUpperInvariant();
    private static string? Hash(string? s)
    {
        if (s is null) return null;
        s = s.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) s = s[2..];
        return s.Length == 8 && s.All(Uri.IsHexDigit) ? s.ToLowerInvariant() : null;
    }
    private static string Unescape(string s) => Regex.Replace(s, @"\\(t|n|\\)", m => m.Groups[1].Value switch { "t" => "\t", "n" => "\n", _ => "\\" });
    private static bool Safe(string s) => !string.IsNullOrWhiteSpace(s) && s.Length <= 4096 && !s.Contains('\0') && !s.Contains('~') && s.Any(char.IsLetter);
    public bool TryGet(TranslationMemoryScope scope, string source, out string translation, bool countLookup = true)
    {
        translation = "";
        if (stored is null || ScopeGame(stored.Scope.Game) != ScopeGame(scope.Game) ||
            !string.Equals(stored.Scope.SourceLanguage, scope.SourceLanguage, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(stored.Scope.TargetLanguage, scope.TargetLanguage, StringComparison.OrdinalIgnoreCase)) return false;
        var key = Normalize(source);
        if (!stored.Lines.TryGetValue(key, out var value))
        {
            var alias = FormattingKey(key);
            if (stored.Ambiguous?.Contains(key) == true || blockedAliases.Contains(alias))
            {
                if (countLookup) Interlocked.Increment(ref misses);
                if (countLookup) Interlocked.Increment(ref rejected);
                return false;
            }
            if (!formattingAliases.TryGetValue(alias, out value))
            {
                if (countLookup) Interlocked.Increment(ref misses);
                return false;
            }
            if (countLookup) Interlocked.Increment(ref formattingHits);
        }
        if (countLookup) Interlocked.Increment(ref hits);
        translation = value;
        return true;
    }
    public static LocalTranslationLibrary Load(string path)
    {
        var primary = Read(path);
        return primary == Empty ? Read(path + ".bak") : primary;
    }

    private static LocalTranslationLibrary Read(string path, bool strict = false)
    {
        try
        {
            using var f = File.OpenRead(path);
            var value = JsonSerializer.Deserialize<Stored>(f);
            if (value?.Scope is not { Game.Length: > 0, SourceLanguage.Length: > 0, TargetLanguage.Length: > 0 } ||
                value.Lines is null) return Empty;
            if (strict && (value.Lines.Count == 0 ||
                value.Lines.Any(pair => !Safe(pair.Key) || !Safe(pair.Value) || pair.Key != Normalize(pair.Key) ||
                    value.Ambiguous?.Contains(pair.Key) == true))) return Empty;
            value.Ambiguous?.RemoveWhere(string.IsNullOrWhiteSpace);
            foreach (var (key, target) in value.Lines)
                if (!Safe(key) || !Safe(target)) value.Lines.Remove(key);
            return new(value);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return Empty; }
    }
    private static IEnumerable<Entry> ReadEnglish(string path)
    {
        if (!Path.GetExtension(path).Equals(".tsv", StringComparison.OrdinalIgnoreCase))
        {
            using var input = File.OpenRead(path);
            return JsonSerializer.Deserialize<Entry[]>(input, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? throw new JsonException();
        }
        // dump_en.tsv writes a trailing empty translation column.
        return File.ReadLines(path).Select(line => line.Split('\t'))
            .Where(c => c.Length is 2 or 3 && c[1].Length <= 4096)
            .Select(c => new Entry(c[0], Unescape(c[1])));
    }

    public static (LocalTranslationLibrary Library, LibraryImportReport Report) Import(TranslationMemoryScope scope, string json, string[] files, string source, string destination)
    {
        var watch = Stopwatch.StartNew();
        var tr = new Dictionary<string,string>(StringComparer.Ordinal);
        var badTr = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in files)
        foreach (var line in File.ReadLines(file))
        {
            var cols = line.Split('\t');
            if (cols.Length is not (2 or 3) || Hash(cols[0]) is not {} h) continue;
            var value = Unescape(cols[^1]);
            if (string.IsNullOrWhiteSpace(value)) continue;
            if (tr.TryGetValue(h, out var old) && old != value) badTr.Add(h);
            else tr.TryAdd(h,value);
        }
        var en = new Dictionary<string,string>(StringComparer.Ordinal);
        var badEn = new HashSet<string>(StringComparer.Ordinal);
        {
            foreach (var e in ReadEnglish(json))
            {
                if (e is null || Hash(e.Label) is not {} h || string.IsNullOrWhiteSpace(e.Text)) continue;
                if (en.TryGetValue(h, out var old) && old != e.Text) badEn.Add(h);
                else en.TryAdd(h,e.Text);
            }
        }
        var lines = new Dictionary<string,string>(StringComparer.Ordinal);
        var ambiguous = new HashSet<string>(StringComparer.Ordinal);
        int matched = 0;
        foreach (var (h,english) in en)
        {
            if (!tr.TryGetValue(h, out var turkish)) continue;
            matched++;
            if (!Safe(english)) continue;
            var key = Normalize(english);
            if (badEn.Contains(h) || badTr.Contains(h) || !Safe(turkish)) { ambiguous.Add(key); continue; }
            if (lines.TryGetValue(key, out var old) && old != turkish) ambiguous.Add(key);
            else lines.TryAdd(key,turkish);
        }
        foreach (var key in ambiguous) lines.Remove(key);
        if (lines.Count == 0) throw new InvalidOperationException("No usable translations");
        var stored = new Stored(scope, source, lines, ambiguous);
        Write(stored, destination, true);
        return (new(stored),new(en.Count,tr.Count,matched,ambiguous.Count,lines.Count,watch.ElapsedMilliseconds));
    }

    public void Export(TranslationMemoryScope scope, string destination)
    {
        if (!InScope(scope) || stored!.Lines.Count == 0) throw new InvalidOperationException("Hazır kütüphane boş.");
        Write(stored with { Source = "CouchSubs library v1" }, destination, false);
    }

    public static LocalTranslationLibrary Restore(TranslationMemoryScope scope, string path, string destination)
    {
        var loaded = Read(path, strict: true);
        if (!loaded.InScope(scope)) throw new InvalidDataException("Yedek bozuk veya farklı bir oyuna ya da dil çiftine ait.");
        Write(loaded.stored!, destination, true);
        return loaded;
    }

    private static void Write(Stored stored, string destination, bool backup)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
        var temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var f = File.Create(temp)) JsonSerializer.Serialize(f,stored);
            if (backup && File.Exists(destination))
            {
                var suffix = Read(destination) == Empty ? ".damaged-" + Guid.NewGuid().ToString("N") : ".bak";
                File.Replace(temp, destination, destination + suffix);
            }
            else File.Move(temp, destination, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
