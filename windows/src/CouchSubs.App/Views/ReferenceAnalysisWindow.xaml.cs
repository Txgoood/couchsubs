// SPDX-License-Identifier: AGPL-3.0-only
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using CouchSubs.App.Services;
using CouchSubs.Core.Dubbing;
using Microsoft.Win32;

namespace CouchSubs.App.Views;

public partial class ReferenceAnalysisWindow : Window
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static string PilotDirectory => Path.Combine(AppPaths.Data, "reference-analysis");
    private readonly Dictionary<string, string> assignments = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> names;
    private string? manifest;
    private string? python = Environment.GetEnvironmentVariable("COUCHSUBS_REFERENCE_PYTHON");
    private string? model = Environment.GetEnvironmentVariable("COUCHSUBS_REFERENCE_ASR_MODEL");
    private CancellationTokenSource? pending;
    private AnalysisResult? result;

    public ReferenceAnalysisWindow()
    {
        InitializeComponent();
        var catalog = GtaCharacterCatalog.Embedded.Characters.OrderBy(c => c.Name).ToArray();
        names = catalog.ToDictionary(c => c.Id, c => c.Name);
        Character.ItemsSource = new[] { new CharacterChoice("", "Belirsiz") }
            .Concat(catalog.Select(c => new CharacterChoice(c.Id, c.Name)));
        Character.SelectedIndex = 0;
        UpdateSource();
    }

    protected override void OnClosed(EventArgs e)
    {
        pending?.Cancel();
        base.OnClosed(e);
    }

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        if (pending is not null) return;
        var picker = new OpenFileDialog { InitialDirectory = PilotDirectory, Filter = "Pilot kaydı (*.json)|*.json" };
        if (picker.ShowDialog(this) != true) return;
        if (!string.Equals(Path.GetDirectoryName(picker.FileName), PilotDirectory, StringComparison.OrdinalIgnoreCase) ||
            !Guid.TryParseExact(Path.GetFileNameWithoutExtension(picker.FileName), "N", out _))
        {
            Status.Text = "Referans analizi klasöründeki bir pilot kaydını seç.";
            return;
        }

        manifest = picker.FileName;
        Permission.IsChecked = false;
        Status.Text = "";
        try { LoadResult(); }
        catch (Exception error) { Status.Text = error.Message; }
        UpdateSource();
    }

    private void OnPython(object sender, RoutedEventArgs e)
    {
        if (pending is not null) return;
        var picker = new OpenFileDialog { Filter = "Python (python.exe)|python.exe" };
        if (picker.ShowDialog(this) == true) python = picker.FileName;
        UpdateSource();
    }

    private void OnModel(object sender, RoutedEventArgs e)
    {
        if (pending is not null) return;
        var picker = new OpenFolderDialog { Title = "Yerel çok dilli faster-whisper model klasörü" };
        if (picker.ShowDialog(this) == true) model = picker.FolderName;
        UpdateSource();
    }

    private void UpdateSource()
    {
        SourceInfo.Text = $"Pilot: {Path.GetFileName(manifest) ?? "seçilmedi"} · " +
                          $"Python: {python ?? "seçilmedi"} · ASR modeli: {model ?? "seçilmedi"}";
        Run.IsEnabled = manifest is not null && pending is null && result is null;
        Cancel.IsEnabled = pending is not null;
    }

    private async void OnAnalyze(object sender, RoutedEventArgs e)
    {
        if (pending is not null || manifest is null || result is not null) return;
        if (Permission.IsChecked != true)
        {
            Status.Text = "Analize başlamadan önce video kullanım iznini onayla.";
            return;
        }
        if (python is null || !File.Exists(python) || model is null || !File.Exists(Path.Combine(model, "model.bin")) ||
            !SherpaSpeakerService.IsBundled)
        {
            Status.Text = "Python, yerel faster-whisper modeli ve paketli konuşmacı modeli gerekli.";
            return;
        }

        using var cancellation = new CancellationTokenSource();
        pending = cancellation;
        UpdateSource();
        try
        {
            var start = new ProcessStartInfo(python)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            };
            foreach (var argument in new[] { "-X", "utf8", Path.Combine(AppContext.BaseDirectory, "reference-analysis", "ReferenceAnalysisWorker.py"),
                         manifest, "--asr-model", model, "--speaker-model", SherpaSpeakerService.ModelPath,
                         "--language", (string)((ComboBoxItem)SourceLanguage.SelectedItem).Tag,
                         "--device", Cuda.IsChecked == true ? "cuda" : "cpu" })
                start.ArgumentList.Add(argument);
            if (Stems.IsChecked == true) start.ArgumentList.Add("--save-stems");
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Analiz başlatılamadı.");
            process.OutputDataReceived += (_, line) =>
            {
                if (line.Data is { } message)
                    _ = Dispatcher.InvokeAsync(() => { if (pending == cancellation) Status.Text = message; });
            };
            process.BeginOutputReadLine();
            var errors = process.StandardError.ReadToEndAsync();
            try { await process.WaitForExitAsync(cancellation.Token); }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                await process.WaitForExitAsync();
                throw;
            }
            var errorText = await errors;
            if (process.ExitCode != 0)
                throw new InvalidOperationException(errorText.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim()
                    ?? "Analiz tamamlanamadı.");
            LoadResult();
            Permission.IsChecked = false;
        }
        catch (OperationCanceledException) { Status.Text = "Analiz iptal edildi."; }
        catch (Exception error) { Status.Text = error.Message; }
        finally
        {
            pending = null;
            UpdateSource();
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => pending?.Cancel();

    private void LoadResult()
    {
        Lines.ItemsSource = null;
        Scenes.ItemsSource = null;
        result = null;
        assignments.Clear();
        var analysisPath = Path.Combine(Path.ChangeExtension(manifest!, ".analysis"), "analysis.json");
        if (!File.Exists(analysisPath)) return;
        var loaded = JsonSerializer.Deserialize<AnalysisResult>(File.ReadAllText(analysisPath), Json)
            ?? throw new InvalidDataException("Analiz kaydı okunamadı.");
        var review = Path.ChangeExtension(manifest!, ".review.json");
        if (File.Exists(review))
        {
            var saved = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(review), Json);
            foreach (var item in saved ?? [])
                if (names.ContainsKey(item.Value)) assignments[item.Key] = item.Value;
        }
        result = loaded;
        Scenes.ItemsSource = loaded.Scenes;
        RefreshLines();
        Status.Text = $"{loaded.Lines.Length} replik · {loaded.Scenes.Length} sahne imzası · " +
            string.Join(" · ", loaded.Stages.Select(s =>
                $"{(s.Key == "separation" ? "Ayrıştırma" : "Yazıya dökme")} {s.Value.Device.ToUpperInvariant()} ({s.Value.ElapsedSeconds:F1} sn)" +
                (s.Value.Fallback is not null ? ", CPU'ya geçildi" : "")));
    }

    private void RefreshLines()
    {
        var index = Lines.SelectedIndex;
        Lines.ItemsSource = result!.Lines.Select(line =>
        {
            var key = $"line-{line.Order}";
            var character = assignments.TryGetValue(key, out var id) ? names[id] :
                line.Speaker is { } previous && assignments.TryGetValue(previous, out var prior)
                    ? $"{names[prior]}?" : SuggestCharacter(line.Text);
            var delivery = line.EmotionCandidate == "surprised" ? "Şaşkınlık?" : line.Prosody.ToneCandidate switch
            {
                "animated" => "Canlı?", "restrained" => "Ölçülü?", _ => "",
            };
            return new LineRow(key, line.Start, line.End, line.Speaker, character, line.Text, delivery);
        }).ToArray();
        Lines.SelectedIndex = index;
    }

    private static string? SuggestCharacter(string text)
    {
        var split = text.IndexOf(':');
        if (split is <= 0 or > 64) return null;
        var key = GtaCharacterCatalog.MatchSpeaker(text[..split]);
        if (key is null) return null;
        return GtaCharacterCatalog.Embedded.Characters.FirstOrDefault(c => GtaCharacterCatalog.VoiceKey(c) == key)
            is { } character ? $"{character.Name}?" : null;
    }

    private void OnLineChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Character is null) return;
        Character.SelectedValue = Lines.SelectedItem is LineRow row && assignments.TryGetValue(row.Key, out var id) ? id : "";
    }

    private void OnAssign(object sender, RoutedEventArgs e)
    {
        if (manifest is null || Lines.SelectedItem is not LineRow row || Character.SelectedValue is not string id) return;
        var updated = new Dictionary<string, string>(assignments, StringComparer.Ordinal);
        if (id.Length == 0) updated.Remove(row.Key);
        else updated[row.Key] = id;
        var path = Path.ChangeExtension(manifest, ".review.json");
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(updated, Json));
            File.Move(temporary, path, overwrite: true);
            assignments.Clear();
            foreach (var item in updated) assignments.Add(item.Key, item.Value);
            RefreshLines();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Status.Text = error.Message; }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    public sealed record Scene(double Time, string Hash, bool CutCandidate);
    private sealed record Stage(string Device, double ElapsedSeconds, string? Fallback);
    private sealed record Prosody(string? ToneCandidate);
    private sealed record Line(int Order, double Start, double End, string Text, string? Speaker,
        string? EmotionCandidate, Prosody Prosody);
    private sealed record AnalysisResult(Line[] Lines, Scene[] Scenes, Dictionary<string, Stage> Stages);
    public sealed record LineRow(string Key, double Start, double End, string? Speaker, string? Character,
        string Text, string Delivery);
    public sealed record CharacterChoice(string Id, string Name);
}