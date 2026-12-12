// SPDX-License-Identifier: AGPL-3.0-only
using System.Security.Cryptography;
using System.Text.Json;
using CouchSubs.Core;

namespace CouchSubs.Shell;

internal sealed class VisualMenuMemory
{
    private const int Limit = 64;
    private sealed record Entry(string Key, ScreenTranslation.Item[] Items);
    private readonly string path;
    private readonly object gate = new();
    private readonly List<Entry> entries = [];
    private Entry? pending;
    private sealed record RegionEntry(string Scope, string Signature, ScreenTranslation.Item[] Items);
    private readonly List<RegionEntry> regions = [];
    private RegionEntry? pendingRegion;
    private static readonly HashSet<string> MapHeaders = new(StringComparer.OrdinalIgnoreCase)
        { "map", "game", "settings", "help", "store" };
    private static readonly HashSet<string> Labels = new(StringComparer.OrdinalIgnoreCase)
    {
        "map", "game", "settings", "help", "store", "display", "camera", "audio", "controls",
        "ui", "select", "back", "confirm", "cancel", "exit", "scroll", "save game", "load game",
        "new game", "add marker", "set destination", "clear destination", "2d view",
        "restore all", "restore default", "photo studio"
    };
    public VisualMenuMemory(string path)
    {
        this.path = path;
        try
        {
            if (File.Exists(path))
                entries.AddRange((JsonSerializer.Deserialize<Entry[]>(File.ReadAllText(path)) ?? [])
                    .Where(e => e is not null && e.Key is not null && e.Items is not null && Eligible(e.Items)).Take(Limit));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        try
        {
            if (File.Exists(path + ".regions"))
                regions.AddRange((JsonSerializer.Deserialize<RegionEntry[]>(File.ReadAllText(path + ".regions")) ?? [])
                    .Where(e => e is not null && e.Scope is not null && e.Signature is not null &&
                        e.Items is not null && EligibleHeaders(e.Items)).Take(Limit));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
    }
    private static bool Eligible(IReadOnlyList<ScreenTranslation.Item> items) =>
        items.Count is >= 3 and <= 40 &&
        items.All(i => i is not null && i.Source is not null && Labels.Contains(i.Source.Trim()) &&
            !string.IsNullOrWhiteSpace(i.Translation) &&
            i.Box.Left >= 0 && i.Box.Right <= 1 && i.Box.Top >= 0 && i.Box.Bottom <= 1 &&
            i.Box.Left < i.Box.Right && i.Box.Top < i.Box.Bottom) &&
        items.Any(i => i.Source.Trim().Equals("map", StringComparison.OrdinalIgnoreCase) ||
                       i.Source.Trim().Equals("settings", StringComparison.OrdinalIgnoreCase));
    private static string? Key(Frame frame, TranslationMemoryScope scope, string display, CropRegion exclude)
    {
        if (frame.Width <= 0 || frame.Height <= 0 || frame.IsBlack() ||
            frame.Stride < (long)frame.Width * 4 || frame.Pixels.LongLength < (long)frame.Stride * frame.Height)
            return null;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var row = new byte[frame.Width * 3];
        for (int y = 0; y < frame.Height; y++)
        {
            int start = y * frame.Stride;
            for (int x = 0; x < frame.Width; x++)
            {
                int p = start + x * 4, q = x * 3;
                row[q] = frame.Pixels[p]; row[q+1] = frame.Pixels[p+1]; row[q+2] = frame.Pixels[p+2];
            }
            hash.AppendData(row);
        }
        return JsonSerializer.Serialize(new { scope, display, exclude, frame.Width, frame.Height, Image = Convert.ToHexString(hash.GetHashAndReset()) });
    }
    // OCR can return the same layout in a different detection order.
    // Compare full items, counting duplicates, so changed text or placement still resets learning.
    private static bool SameObservation(IReadOnlyList<ScreenTranslation.Item> first,
        IReadOnlyList<ScreenTranslation.Item> second)
    {
        if (first.Count != second.Count) return false;
        if (first.SequenceEqual(second)) return true;
        var remaining = new Dictionary<ScreenTranslation.Item, int>();
        foreach (var item in first)
            remaining[item] = remaining.GetValueOrDefault(item) + 1;
        foreach (var item in second)
        {
            if (!remaining.TryGetValue(item, out int count)) return false;
            if (count == 1) remaining.Remove(item);
            else remaining[item] = count - 1;
        }
        return remaining.Count == 0;
    }

    private static bool OutsideDialogue(IReadOnlyList<ScreenTranslation.Item> items, CropRegion exclude) =>
        items.All(i => i.Box.Right <= exclude.Left || i.Box.Left >= exclude.Right ||
                       i.Box.Bottom <= exclude.Top || i.Box.Top >= exclude.Bottom);
    public IReadOnlyList<ScreenTranslation.Item>? Recall(Frame frame, TranslationMemoryScope scope, string display, CropRegion exclude)
    {
        var key = Key(frame, scope, display, exclude);
        if (key is null) return null;
        lock (gate)
            return entries.FirstOrDefault(e => e.Key == key && OutsideDialogue(e.Items, exclude))?.Items.ToArray();
    }
    public void Observe(Frame frame, TranslationMemoryScope scope, string display, CropRegion exclude, IReadOnlyList<ScreenTranslation.Item> items)
    {
        if (!Eligible(items) || !OutsideDialogue(items, exclude)) { lock (gate) pending = null; return; }
        var key = Key(frame, scope, display, exclude);
        if (key is null) { lock (gate) pending = null; return; }
        lock (gate)
        {
            if (entries.Any(e => e.Key == key)) { pending = null; return; }
            if (pending is not { } previous || previous.Key != key || !SameObservation(previous.Items, items))
            {
                pending = new Entry(key, items.ToArray());
                return;
            }
            entries.Insert(0, new Entry(key, items.ToArray()));
            if (entries.Count > Limit) entries.RemoveAt(entries.Count - 1);
            pending = null;
            Persist();
        }
    }
    private static bool EligibleHeaders(IReadOnlyList<ScreenTranslation.Item> items) =>
        items.Count is >= 3 and <= 5 && Eligible(items) &&
        items.All(i => MapHeaders.Contains(i.Source.Trim()) && i.Box.Bottom <= .20) &&
        items.Select(i => i.Source.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() == items.Count &&
        items.Any(i => i.Source.Trim().Equals("map", StringComparison.OrdinalIgnoreCase));

    private static string RegionScope(Frame frame, TranslationMemoryScope scope, string display, CropRegion exclude) =>
        JsonSerializer.Serialize(new { scope, display, exclude, frame.Width, frame.Height });

    // Hash every RGB pixel of the top navigation strip, not a downsampled image.
    // This preserves position and refuses changed selection highlights or text.
    private static string? HeaderSignature(Frame frame)
    {
        if (frame.Width <= 0 || frame.Height <= 0 || frame.Stride < (long)frame.Width * 4 ||
            frame.Pixels.LongLength < (long)frame.Stride * frame.Height) return null;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var row = new byte[frame.Width * 3];
        int bottom = Math.Max(1, (int)Math.Ceiling(frame.Height * .20));
        int min = 255, max = 0;
        for (int y = 0; y < bottom; y++)
        {
            for (int x = 0; x < frame.Width; x++)
            {
                int p = y * frame.Stride + x * 4, q = x * 3;
                row[q] = frame.Pixels[p]; row[q+1] = frame.Pixels[p+1]; row[q+2] = frame.Pixels[p+2];
                int brightness = (row[q] + row[q+1] + row[q+2]) / 3;
                min = Math.Min(min, brightness); max = Math.Max(max, brightness);
            }
            hash.AppendData(row);
        }
        return max - min < 25 ? null : Convert.ToHexString(hash.GetHashAndReset());
    }

    public IReadOnlyList<ScreenTranslation.Item>? RecallMapHeader(Frame frame, TranslationMemoryScope scope,
        string display, CropRegion exclude)
    {
        // A subtitle crop overlapping the strip disables partial reuse entirely.
        if (exclude.Top < .20 && exclude.Bottom > 0) return null;
        var signature = HeaderSignature(frame);
        if (signature is null) return null;
        var key = RegionScope(frame, scope, display, exclude);
        lock (gate)
            return regions.FirstOrDefault(e => e.Scope == key && e.Signature == signature &&
                OutsideDialogue(e.Items, exclude))?.Items.ToArray();
    }

    public void ObserveMapHeader(Frame frame, TranslationMemoryScope scope, string display,
        CropRegion exclude, IReadOnlyList<ScreenTranslation.Item> items)
    {
        if (exclude.Top < .20 && exclude.Bottom > 0) { lock (gate) pendingRegion = null; return; }
        var headers = items.Where(i => i.Box.Top < .20).ToArray();
        if (!EligibleHeaders(headers) || !OutsideDialogue(headers, exclude)) { lock (gate) pendingRegion = null; return; }
        var signature = HeaderSignature(frame);
        if (signature is null) { lock (gate) pendingRegion = null; return; }
        var key = RegionScope(frame, scope, display, exclude);
        lock (gate)
        {
            if (regions.Any(e => e.Scope == key && e.Signature == signature)) { pendingRegion = null; return; }
            if (pendingRegion is not { } prior || prior.Scope != key || prior.Signature != signature ||
                !SameObservation(prior.Items, headers))
            {
                pendingRegion = new RegionEntry(key, signature, headers);
                return;
            }
            regions.Insert(0, new RegionEntry(key, signature, headers));
            if (regions.Count > Limit) regions.RemoveAt(regions.Count - 1);
            pendingRegion = null;
            PersistRegions();
        }
    }

    private void PersistRegions()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var temp = path + ".regions.tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(regions));
            File.Move(temp, path + ".regions", true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public void Invalidate()
    {
        lock (gate) { entries.Clear(); pending = null; regions.Clear(); pendingRegion = null; Persist(); PersistRegions(); }
    }
    private void Persist()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(entries));
            File.Move(temp, path, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
