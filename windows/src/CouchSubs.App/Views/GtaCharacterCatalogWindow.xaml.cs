// SPDX-License-Identifier: AGPL-3.0-only
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using NAudio.Wave;
using CouchSubs.App.Services;
using System.Windows;
using System.Windows.Controls;
using CouchSubs.Core.Dubbing;
using CouchSubs.Core;
using CouchSubs.Shell;
using System.Windows.Threading;

namespace CouchSubs.App.Views;

public partial class GtaCharacterCatalogWindow : Window
{
    private readonly GtaCharacterCatalog catalog = GtaCharacterCatalog.Embedded;

    private readonly AppController? controller;
    private readonly DispatcherTimer refreshTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    private bool updatingVoice;
    private CharacterLearningSnapshot snapshot = new();
    private GtaCharacter? SelectedCharacter => (Characters.SelectedItem as CharacterRow)?.Character;
    public sealed record CharacterRow(GtaCharacter Character, int Progress, string ProgressLabel, string Color, string Detail);

    public GtaCharacterCatalogWindow() : this(null) { }

    public GtaCharacterCatalogWindow(AppController? controller)
    {
        this.controller = controller;
        InitializeComponent();
        CreditsLink.Tag = catalog.CreditsUrl;
        DialogueLink.Tag = catalog.DialogueUrl;
        VoicePicker.ItemsSource = DubbingVoices.All;
        RefreshData();
        refreshTimer.Tick += (_, _) => { if (!busy) RefreshData(); };
        Loaded += (_, _) => refreshTimer.Start();
        Closed += (_, _) => refreshTimer.Stop();
    }

    private void OnFilter(object sender, SelectionChangedEventArgs e) { if (Characters is not null) RefreshList(); }
    private void OnSort(object sender, RoutedEventArgs e) { if (Characters is not null) RefreshList(); }
    private void OnRefresh(object sender, RoutedEventArgs e) => RefreshData();
    private void RefreshData()
    {
        if (busy) return;
        snapshot = CharacterLearningSnapshot.Read(AppPaths.GtaSpeakerReferences, Path.Combine(AppPaths.Data, "live-diagnostics.jsonl"));
        RefreshList();
    }

    private void OnSearch(object sender, TextChangedEventArgs e)
    {
        if (Characters is not null) RefreshList();
    }

    private void RefreshList()
    {
        if (Search is null || LearningFilter is null || Summary is null) return;
        var selected = SelectedCharacter?.Id;
        var query = Search.Text.Trim();
        var all = catalog.Characters.Select(character =>
        {
            var info = snapshot.For(GtaCharacterCatalog.VoiceKey(character));
            return new CharacterRow(character, info.Progress, info.Status, info.Color,
                $"Otomatik: {info.AutomaticCount} · Manuel: {info.ManualCount} · Aday: {info.PendingCount}" +
                (controller?.Settings.Dubbing.Cast is { UsesGtaCatalog: true } cast &&
                 cast.Assignments.TryGetValue(GtaCharacterCatalog.VoiceKey(character), out var voice) ? $" · {voice}" : ""));
        }).ToArray();
        var ready = all.Count(row => row.Progress == 100);
        var verified = all.Count(row => snapshot.For(GtaCharacterCatalog.VoiceKey(row.Character)).Verified);
        var learning = all.Count(row => row.Progress is > 0 and < 100);
        Summary.Text = $"Toplam {all.Length} · Otomatik profil {ready} · Doğrulandı {verified} · Öğreniyor {learning} · Bekliyor {all.Length - ready - learning}" +
            (snapshot.ReadError ? " · Bazı kayıtlar okunamadı" : "");
        var results = all.Where(row => (query.Length == 0 || row.Character.Matches(query)) &&
            (LearningFilter.SelectedIndex switch { 1 => row.Progress is > 0 and < 100, 2 => row.Progress == 100, 3 => row.Progress == 0, 4 => snapshot.For(GtaCharacterCatalog.VoiceKey(row.Character)).Verified, _ => true }));
        if (SortProgress?.IsChecked == true) results = results.OrderByDescending(row => row.Progress);
        var rows = results.ToArray();
        ResultCount.Text = $"{rows.Length} / {catalog.Characters.Count} kayıt";
        Characters.ItemsSource = rows;
        Characters.SelectedItem = rows.FirstOrDefault(row => row.Character.Id == selected) ?? rows.FirstOrDefault();
    }

    private void OnSelected(object sender, SelectionChangedEventArgs e)
    {
        if (CharacterName is null || ReferenceActions is null || LearningLog is null) return;
        var character = SelectedCharacter;
        CharacterName.Text = character?.Name ?? "Karakter bulunamadı";
        Performer.Text = character is null ? "" : "Oyuncu · " + string.Join(", ", character.Performers);
        Aliases.Text = character?.Aliases is { Count: > 0 } aliases ? "Diğer adlar · " + string.Join(", ", aliases) : "";
        Note.Text = character?.Note ?? "";
        SetLink(ProfileLink, character?.ProfileUrl);
        SetLink(SceneLink, character?.SceneUrl);
        ReferenceActions.IsEnabled = character is not null && !busy;
        ShowProfile(character);
        ShowLearning(character);
    }

    private void ShowLearning(GtaCharacter? character)
    {
        if (AutomaticStatus is null || VoicePicker is null || LearningLog is null) return;
        var key = character is null ? null : GtaCharacterCatalog.VoiceKey(character);
        var info = snapshot.For(key);
        AutomaticStatus.Text = character is null ? "" : $"Otomatik: {info.Status} · %{info.Progress} (örnek hedefi, doğruluk değil)\nSon durum: {info.LastStatus ?? "—"}\nAkustik uyum: {(info.Quality is float q ? q.ToString("F2") : "Ölçülmedi")}";
        if (key is not null && snapshot.OriginalEmotions.TryGetValue(key, out var observed))
            AutomaticStatus.Text += $"\nSon orijinal ses duygusu: {OriginalEmotionPolicy.Label(observed.Source)} · model skoru {observed.Score:P0} · {observed.At.ToLocalTime():HH:mm:ss}";
        else if (key is not null) AutomaticStatus.Text += "\nOrijinal ses duygusu: henüz güvenilir ölçüm yok";
        LearningLog.Text = string.Join("\n", snapshot.Events.Where(item => item.Character == key).Take(8).Select(item => $"{item.At.ToLocalTime():HH:mm:ss} · {item.Source} · {item.Samples ?? 0} örnek"));
        updatingVoice = true;
        var cast = controller?.Settings.Dubbing.Cast;
        VoicePicker.IsEnabled = key is not null && cast?.UsesGtaCatalog == true;
        VoicePicker.SelectedItem = key is not null && cast?.UsesGtaCatalog == true && cast.Assignments.TryGetValue(key, out var voice) ? voice : null;
        if (key is not null && cast?.AcousticMatchedVoices.Contains(key) == true) AutomaticStatus.Text += "\nTürkçe ses: akustik eşleştirme";
        ListenVoice.IsEnabled = VoicePicker.SelectedItem is DubbingVoice;
        VoiceLock.IsEnabled = ListenVoice.IsEnabled;
        VoiceLock.IsChecked = key is not null && cast?.IsVoiceLocked(key) == true;
        ResetAutomatic.IsEnabled = key is not null && cast?.UsesGtaCatalog == true;
        updatingVoice = false;
    }

    private void OnLockChanged(object sender, RoutedEventArgs e)
    {
        if (updatingVoice || busy || controller?.Settings.Dubbing.Cast.UsesGtaCatalog != true || SelectedCharacter is not { } character) return;
        controller.SetCharacterVoiceLocked(GtaCharacterCatalog.VoiceKey(character), VoiceLock.IsChecked == true);
    }

    private void OnResetAutomatic(object sender, RoutedEventArgs e)
    {
        if (busy || controller is null || SelectedCharacter is not { } character) return;
        if (MessageBox.Show(this, $"{character.Name}: yalnız otomatik öğrenme sıfırlansın mı? Türkçe ses ve manuel referanslar korunur.", Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        var queued = controller.ResetAutomaticCharacterProfile(GtaCharacterCatalog.VoiceKey(character));
        MessageBox.Show(this, queued ? "Sıfırlama isteği ses işçisine gönderildi. İşçi çalışınca kayıt güncellenecek." : "GTA VI ses işçisi kullanılamıyor.", Title);
        RefreshData();
    }

    private void OnVoiceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updatingVoice || busy || controller?.Settings.Dubbing.Cast.UsesGtaCatalog != true || SelectedCharacter is not { } character || VoicePicker.SelectedItem is not DubbingVoice voice) return;
        controller.AssignVoice(voice, GtaCharacterCatalog.VoiceKey(character));
        ListenVoice.IsEnabled = true;
    }

    private async void OnListenVoice(object sender, RoutedEventArgs e)
    {
        if (controller is not null && VoicePicker.SelectedItem is DubbingVoice voice) await controller.PreviewVoiceAsync(voice);
    }

    private bool busy;
    private const string AudioFiles = "Ses dosyaları (*.wav;*.mp3;*.ogg;*.m4a;*.flac)|*.wav;*.mp3;*.ogg;*.m4a;*.flac";
    private const string ProfileFiles = "CouchSubs ses profili (*.json)|*.json";

    private void ShowProfile(GtaCharacter? character)
    {
        if (busy || character is null) return;
        ProfileStatus.Text = "Ses profili bulunamadı.";
        var path = AppPaths.GtaSpeakerReferences;
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > GtaReferenceSpeakerBank.MaxFileBytes) return;
            using var stream = File.OpenRead(path);
            using var json = JsonDocument.Parse(stream);
            if (json.RootElement.TryGetProperty("Profiles", out var profiles) &&
                profiles.TryGetProperty(GtaCharacterCatalog.VoiceKey(character), out var profile))
            {
                var count = profile.GetProperty("Count").GetInt64();
                var quality = profile.GetProperty("Quality").GetSingle();
                ProfileStatus.Text = count < 2 ? "1 örnek · Üzerinde karşılaştırma yapılacak ikinci örnek yok."
                    : $"{count} örnek · Örnek uyumu %{quality * 100:F0}";
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or KeyNotFoundException)
        { ProfileStatus.Text = "Yerel ses profili okunamadı."; }
    }

    private async void OnAddReference(object sender, RoutedEventArgs e) => await SelectReferenceFiles("add", multiple: true);
    private async void OnTestReference(object sender, RoutedEventArgs e) => await SelectReferenceFiles("test", multiple: false);

    private async void OnReplaceReference(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Seçili karakterin ses profili yeni örneklerle değiştirilsin mi?",
            Title, MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            await SelectReferenceFiles("replace", multiple: true);
    }

    private async Task SelectReferenceFiles(string action, bool multiple)
    {
        if (busy || SelectedCharacter is not GtaCharacter character) return;
        var picker = new OpenFileDialog { Filter = AudioFiles, Multiselect = multiple };
        if (picker.ShowDialog(this) != true) return;
        if (picker.FileNames.Length > 30)
        {
            ProfileStatus.Text = "Bir seferde en fazla 30 dosya seç. Sonraki partiyi aynı profile ekleyebilirsin.";
            return;
        }
        await RunReference(action, character, picker.FileNames);
    }

    private async void OnForgetReference(object sender, RoutedEventArgs e)
    {
        if (SelectedCharacter is GtaCharacter character &&
            MessageBox.Show(this, $"{character.Name} için yerel ses profili silinsin mi?", Title,
                MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            await RunReference("remove", character, []);
    }

    private async void OnCaptureReference(object sender, RoutedEventArgs e)
    {
        if (busy || SelectedCharacter is not GtaCharacter character) return;
        var approved = MessageBox.Show(this,
            $"{character.Name} için bilgisayarın oynattığı ses yaklaşık 2,5 saniye yakalanacak. Yalnız bu karakteri oynat, müziği ve diğer sesleri kapat.",
            Title, MessageBoxButton.OKCancel);
        if (approved != MessageBoxResult.OK) return;
        var capture = new TranslationClipAudio();
        var temporary = Path.Combine(Path.GetTempPath(), $"couchsubs-reference-{Guid.NewGuid():N}.wav");
        try
        {
            SetBusy(true);
            ProfileStatus.Text = "Bilgisayar sesi yakalanıyor…";
            capture.Arm(true);
            if (!capture.IsRunning) throw new InvalidOperationException("Varsayılan ses çıkışı açılamadı.");
            var started = Environment.TickCount64;
            await Task.Delay(2800);
            var track = capture.Snapshot();
            capture.Arm(false);
            var pcm = track.Align(started + 100, 2400) ?? throw new InvalidOperationException("Oynatılan ses yakalanamadı.");
            using (var file = new WaveFileWriter(temporary, new WaveFormat(track.Format.SampleRate, 16, track.Format.Channels)))
                file.Write(pcm, 0, pcm.Length);
            await RunReference("add", character, [temporary]);
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException)
        { ProfileStatus.Text = error.Message; }
        finally
        {
            capture.Arm(false);
            try { File.Delete(temporary); } catch (IOException) { }
            SetBusy(false);
        }
    }

    private void OnBackupReferences(object sender, RoutedEventArgs e)
    {
        if (busy || !File.Exists(AppPaths.GtaSpeakerReferences)) return;
        var picker = new SaveFileDialog { Filter = ProfileFiles, FileName = "gta-vi-ses-profilleri.json" };
        if (picker.ShowDialog(this) == true)
        {
            try { File.Copy(AppPaths.GtaSpeakerReferences, picker.FileName, overwrite: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { ProfileStatus.Text = error.Message; }
        }
    }

    private async void OnRestoreReferences(object sender, RoutedEventArgs e)
    {
        if (busy || SelectedCharacter is not GtaCharacter character) return;
        var picker = new OpenFileDialog { Filter = ProfileFiles };
        if (picker.ShowDialog(this) == true &&
            MessageBox.Show(this, "Yerel ses profilleri seçilen yedekle değiştirilsin mi?", Title,
                MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            await RunReference("restore", character, [picker.FileName]);
    }

    private async void OnUndoReferences(object sender, RoutedEventArgs e)
    {
        if (busy || SelectedCharacter is not GtaCharacter character) return;
        if (File.Exists(AppPaths.GtaSpeakerReferences + ".refined"))
        {
            if (MessageBox.Show(this, "Oyun sırasında öğrenilen düzeltmeler silinsin ve onaylı profiller geri gelsin?",
                Title, MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
            try
            {
                File.SetLastWriteTimeUtc(AppPaths.GtaSpeakerReferences, DateTime.UtcNow);
                File.Delete(AppPaths.GtaSpeakerReferences + ".refined");
                ProfileStatus.Text = "Onaylı profiller korunuyor. Tanımada kullanmak için CouchSubs’u yeniden aç.";
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { ProfileStatus.Text = error.Message; }
            return;
        }
        if (MessageBox.Show(this, "Yerel ses profilleri önceki kayda döndürülsün mü?", Title,
            MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            await RunReference("undo", character, []);
    }

    private void SetBusy(bool value)
    {
        busy = value;
        Characters.IsEnabled = !value;
        Search.IsEnabled = !value;
        ReferenceActions.IsEnabled = !value && SelectedCharacter is GtaCharacter;
    }

    private async Task RunReference(string action, GtaCharacter character, IReadOnlyList<string> paths)
    {
        SetBusy(true);
        ProfileStatus.Text = "Ses örnekleri yerel olarak işleniyor…";
        try
        {
            var executable = Environment.ProcessPath ?? throw new InvalidOperationException("CouchSubs uygulama yolu bulunamadı.");
            var start = new ProcessStartInfo(executable)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (var argument in new[] { "--gta-speaker-reference", action, AppPaths.GtaSpeakerReferences, character.Name }.Concat(paths))
                start.ArgumentList.Add(argument);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Ses işçisi başlatılamadı.");
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                throw new InvalidOperationException("Ses işleme zaman aşımına uğradı.");
            }
            if (process.ExitCode != 0)
            {
                var details = (await error).Trim();
                throw new InvalidOperationException(process.ExitCode == 2 && details.Length > 0 ? details :
                    "Ses tanıma modeli çalıştırılamadı. CouchSubs açık kalacak.");
            }
            using var payload = JsonDocument.Parse(await output);
            if (action == "test")
            {
                var result = payload.RootElement;
                var elapsed = result.GetProperty("elapsedMs").GetDouble();
                var key = result.GetProperty("name").GetString();
                var name = catalog.Characters.FirstOrDefault(item => GtaCharacterCatalog.VoiceKey(item) == key)?.Name;
                ProfileStatus.Text = name is null ? $"Güvenli eşleşme bulunmadı · {elapsed:F0} ms"
                    : $"{name} · Eşleşme skoru %{result.GetProperty("confidence").GetDouble() * 100:F1} · {elapsed:F0} ms";
            }
            else
            {
                SetBusy(false);
                RefreshData();
                ShowProfile(character);
                ProfileStatus.Text += " Oyun tanımasında kullanmak için CouchSubs’u yeniden aç.";
            }
        }
        catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException or JsonException or System.ComponentModel.Win32Exception)
        { ProfileStatus.Text = error.Message; }
        finally { SetBusy(false); }
    }

    private static void SetLink(Button button, Uri? link)
    {
        button.Tag = link;
        button.Visibility = link is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnOpenLink(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Uri { IsAbsoluteUri: true, Scheme: "https" } link }) return;
        try { Process.Start(new ProcessStartInfo(link.AbsoluteUri) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(this, "Bağlantı tarayıcıda açılamadı.", Title);
        }
    }
}
