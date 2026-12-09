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
        if (!Eligible(items) || !OutsideDialogue(items, exclude)) return;
        var key = Key(frame, scope, display, exclude);
        if (key is null) return;
        lock (gate)
        {
            if (entries.Any(e => e.Key == key)) return;
            if (pending is not { } previous || previous.Key != key || !previous.Items.SequenceEqual(items))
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
    public void Invalidate()
    {
        lock (gate) { entries.Clear(); pending = null; Persist(); }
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
