// SPDX-License-Identifier: AGPL-3.0-only
using CouchSubs.Core;
using CouchSubs.Core.Dubbing;

namespace CouchSubs.Shell;

public sealed class GtaDialogue
{
    public static string[] Files => new[] { "06_story_subtitles.tsv", "07_ped_dialogue.tsv" }
        .Select(name => Path.Combine(AppContext.BaseDirectory, "gta-dialogue", name)).ToArray();
    public static GtaDialogue Shared { get; } = new();
    internal GtaDialogue(string? directory = null) => Clips = new(directory ?? DialogueClips.DefaultRoot);
    public DialogueClips Clips { get; }
    private readonly Lazy<Task<Index>> index = new(() => Task.Run(() =>
    {
        try { return Build(Files); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { return new([], []); }
    }));
    private long matches, repairs;
    public void Start() => _ = index.Value;
    public string Status => !index.IsValueCreated || !index.Value.IsCompletedSuccessfully ? "Sözlük hazırlanıyor" :
        $"{index.Value.Result.Rows:N0} satır · {Interlocked.Read(ref matches)} eşleşme · {Interlocked.Read(ref repairs)} düzeltme · {Clips.Hits} disk okuması · {Clips.Writes} kayıt";

    internal sealed record Index(Dictionary<string,string?> Keys, string[] Common, int Rows = 0);
    // Restrict repair to missing Turkish diacritics. Never fuzzy-match digits,
    // names, negations, changed word order, or an ambiguous folded key.
    private static string Fold(string text) => string.Create(text.Length, text, (dst, src) =>
    {
        for (int i = 0; i < src.Length; i++)
            dst[i] = src[i] switch
            {
                'İ' => 'I', 'ı' => 'i', 'ş' => 's', 'Ş' => 'S', 'ğ' => 'g', 'Ğ' => 'G',
                'ç' => 'c', 'Ç' => 'C', 'ö' => 'o', 'Ö' => 'O', 'ü' => 'u', 'Ü' => 'U', _ => src[i]
            };
    });
    internal static Index Build(IEnumerable<string> files)
    {
        Dictionary<string,string?> keys = new(StringComparer.Ordinal);
        Dictionary<string,int> counts = new(StringComparer.Ordinal);
        int rows = 0;
        foreach (var file in files)
        foreach (var row in File.ReadLines(file))
        {
            if (row.Length < 10 || row[8] != '\t' || !uint.TryParse(row.AsSpan(0,8),
                System.Globalization.NumberStyles.HexNumber, null, out _)) continue;
            rows++;
            var tr = row[9..].Trim();
            if (tr.Length is < 2 or > 300 || tr.IndexOfAny(['~','{','}','\\','\t','<','>']) >= 0) continue;
            var key = Fold(tr);
            if (!keys.TryAdd(key,tr) && keys[key] != tr) keys[key] = null;
            if (tr.Length is >= 6 and <= 50 && tr.All(c => char.IsLetter(c) || " !?,.'…".Contains(c)))
                counts[tr] = counts.GetValueOrDefault(tr) + 1;
        }
        return new(keys, counts.OrderByDescending(p => p.Value).ThenBy(p => p.Key,StringComparer.Ordinal)
            .Select(p => SpeechText.Prepare(p.Key)).Distinct().Take(1000).ToArray(), rows);
    }

    internal static string Check(Index data, string text)
    {
        if (text.Length is < 14 or > 300 || !data.Keys.TryGetValue(Fold(text), out var tr) || tr is null)
            return text;
        int changes = 0;
        for (int i = 0; i < tr.Length; i++)
            if (text[i] != tr[i] && (text[i] > 127 || ++changes > 3)) return text;
        return tr;
    }
    public string Correct(string text)
    {
        if (!index.Value.IsCompletedSuccessfully) return text;
        var data = index.Value.Result;
        var checkedText = Check(data, text);
        if (checkedText != text) Interlocked.Increment(ref repairs);
        if (data.Keys.GetValueOrDefault(Fold(checkedText)) == checkedText) Interlocked.Increment(ref matches);
        return checkedText;
    }

    public async Task<int> PrepareAsync(IDubbingModel model, DubbingVoice voice, IProgress<int> progress, CancellationToken token)
    {
        var data = await index.Value.WaitAsync(token).ConfigureAwait(false);
        if (data.Common.Length == 0) throw new InvalidDataException("Türkçe diyalog dosyaları bulunamadı.");
        using var server = new SubtitleServer(0);
        int port = await server.StartAsync().ConfigureAwait(false);
        var reference = voice.FileName();
        server.Publish(model.VoiceFile(voice.Reference()), $"/voices/{reference}.wav");
        var uri = new Uri($"http://127.0.0.1:{port}/voices/{reference}.wav");
        await using var synth = model.CreateSynthesizer();
        int count = 0;
        foreach (var text in data.Common)
        {
            token.ThrowIfCancellationRequested();
            if (Clips.Read(text, reference) is null)
            {
                var raw = await synth.SynthesizeAsync(text, uri, token).ConfigureAwait(false);
                Clips.Save(text, reference, raw);
                if (Clips.Read(text, reference) is null) throw new IOException("Ses kaydı doğrulanamadı.");
            }
            progress.Report(++count);
        }
        return count;
    }
}
