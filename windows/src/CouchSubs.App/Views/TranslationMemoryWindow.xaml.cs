// SPDX-License-Identifier: AGPL-3.0-only

using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using CouchSubs.Shell;

namespace CouchSubs.App.Views;

public partial class TranslationMemoryWindow : Window
{
    private readonly AppController controller;
    private readonly TranslationMemoryScope scope;
    private bool writing;
    private int pageOffset;

    public TranslationMemoryWindow(AppController controller)
    {
        this.controller = controller;
        scope = controller.CurrentTranslationMemoryScope;
        InitializeComponent();
        ScopeText.Text = $"{scope.Game} · {scope.SourceLanguage.ToUpperInvariant()} → {scope.TargetLanguage.ToUpperInvariant()}";
        RefreshEntries();
    }

    private void RefreshEntries(string? selectSource = null)
    {
        var entries = ListType.SelectedIndex == 2 ? controller.SearchLibrary(scope, LibrarySearch?.Text ?? "", pageOffset)
            : ListType.SelectedIndex == 1 ? controller.SavedTranslations(scope) : controller.RecentTranslations(scope);
        Entries.ItemsSource = entries;
        Entries.SelectedItem = entries.FirstOrDefault(line => line.Source == selectSource) ?? entries.FirstOrDefault();
        Status.Text = entries.Count == 0
            ? "Otomatik kayıt açık. Oyun sırasında görünen çeviriler burada birikir."
            : "Otomatik kayıt açık. Bir satırı seçip çevirisini düzeltebilirsin.";
        if (ListType.SelectedIndex == 2)
        {
            var stats = controller.LibraryStatistics(scope);
            Status.Text = $"Hazır: {stats.Count:N0} · Tam: {stats.Hits-stats.FormattingHits:N0} · Biçim: {stats.FormattingHits:N0} · Belirsiz: {stats.Ambiguous:N0} · Bulunamadı: {stats.Misses:N0}\nKişisel: {stats.ManualHits:N0} · Öğrenilmiş: {stats.AutomaticHits:N0} · Model isteği: {stats.FallbackRequests:N0} · Hariç: {stats.ExcludedLookups:N0} · Sayfa: {pageOffset / 200 + 1}";
        }
        UpdateButtons();
    }
    private void OnSearch(object sender, TextChangedEventArgs e)
    { pageOffset = 0; if (Entries is not null && ListType.SelectedIndex == 2) RefreshEntries(); }
    private void OnNextPage(object sender, RoutedEventArgs e)
    { if (ListType.SelectedIndex == 2 && Entries.Items.Count == 200) { pageOffset += 200; RefreshEntries(); } }
    private void OnPreviousPage(object sender, RoutedEventArgs e)
    { if (ListType.SelectedIndex == 2) { pageOffset = Math.Max(0,pageOffset-200); RefreshEntries(); } }
    private void OnListTypeChanged(object sender, SelectionChangedEventArgs e)
    {
        pageOffset = 0; if (Entries is not null) RefreshEntries();
    }

    private void OnRefresh(object sender, RoutedEventArgs e) => RefreshEntries((Entries.SelectedItem as TranslationMemoryLine)?.Source);

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var line = Entries.SelectedItem as TranslationMemoryLine;
        SourceText.Text = line?.Source ?? "";
        EditedText.Text = line is null ? "" : ListType.SelectedIndex == 2 ? line.Translation : controller.SavedTranslation(line) ?? line.Translation;
        UpdateButtons();
    }

    private void OnEdited(object sender, TextChangedEventArgs e) => UpdateButtons();

    private void UpdateButtons()
    {
        if (SaveButton is null || RemoveButton is null) return;
        var selected = Entries.SelectedItem is TranslationMemoryLine;
        SaveButton.IsEnabled = !writing && selected && !string.IsNullOrWhiteSpace(EditedText.Text);
        RemoveButton.IsEnabled = !writing && selected && ListType.SelectedIndex == 1;
        EditedText.IsEnabled = !writing && selected;
        Entries.IsEnabled = !writing;
        ListType.IsEnabled = !writing;
    }

    private async void OnBackup(object sender, RoutedEventArgs e)
    {
        if (writing) return;
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "CouchSubs (*.json)|*.json", FileName = "CouchSubs-library.json" };
        if (dialog.ShowDialog(this) != true) return;
        writing = true;
        UpdateButtons();
        try
        {
            await controller.ExportLibraryAsync(scope, dialog.FileName);
            Status.Text = "Hazır kütüphane yedeklendi. Kişisel düzeltmeler bu dosyaya dahil değildir.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or JsonException)
        { Status.Text = "Yedek kaydedilemedi. Kütüphaneyi ve dosya izinlerini kontrol et."; }
        finally { writing = false; UpdateButtons(); }
    }

    private async void OnRestore(object sender, RoutedEventArgs e)
    {
        if (writing) return;
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "CouchSubs (*.json)|*.json" };
        if (dialog.ShowDialog(this) != true ||
            MessageBox.Show(this, "Bu oyun ve dil çiftinin hazır kütüphanesi yedekle değiştirilsin mi?",
                "Geri yükle", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        writing = true;
        UpdateButtons();
        try
        {
            var count = await controller.RestoreLibraryAsync(scope, dialog.FileName);
            pageOffset = 0;
            ListType.SelectedIndex = 2;
            RefreshEntries();
            Status.Text = $"{count:N0} çeviri geri yüklendi.";
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException or JsonException)
        { Status.Text = "Geri yüklenemedi. Yedek dosyasını, oyun adını ve dil çiftini kontrol et."; }
        finally { writing = false; UpdateButtons(); }
    }

    private async void OnImportLibrary(object sender, RoutedEventArgs e)
    {
        if (writing) return;
        if (MessageBox.Show("Yalnızca kullanım hakkınız bulunan İngilizce ve Türkçe verileri seçin. İçe aktarma yalnız bu oyun ve dil çiftinin hazır kütüphanesini değiştirir. Kişisel hafıza korunur.", "Yerel çeviri kütüphanesi", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        var en = new Microsoft.Win32.OpenFileDialog { Filter = "İngilizce metinler|*.json;*.tsv", Title = "İngilizce dump_en.tsv veya JSON (label, text)" };
        if (en.ShowDialog(this) != true) return;
        var tr = new Microsoft.Win32.OpenFileDialog { Filter = "TSV (*.tsv)|*.tsv", Multiselect = true, Title = "Türkçe hash + metin TSV dosyaları" };
        var bundled = GameTitleDetector.Detect(scope.Game) == "GTA 6" &&
            scope.SourceLanguage == "en" && scope.TargetLanguage == "tr" && GtaDialogue.Files.All(File.Exists) &&
            MessageBox.Show(this, "Paketteki GTA VI hikâye ve NPC çevirileri kullanılsın mı?", "Türkçe kaynak",
                MessageBoxButton.YesNo) == MessageBoxResult.Yes;
        if (!bundled && tr.ShowDialog(this) != true) return;
        writing = true;
        ImportButton.IsEnabled = false;
        UpdateButtons();
        Status.Text = "Yerel kütüphane hazırlanıyor...";
        try
        {
            var report = await controller.ImportTranslationLibraryAsync(scope, en.FileName, bundled ? GtaDialogue.Files : tr.FileNames, bundled ? "https://github.com/emretascii/gta6-tr-yama" : "User-provided; permission confirmed by user");
            ListType.SelectedIndex = 2;
            RefreshEntries();
            Status.Text = $"EN: {report.English} · TR: {report.Turkish} · Ortak hash: {report.Matched} · Belirsiz metin: {report.Ambiguous} · Hazır: {report.Ready} · {report.Milliseconds} ms";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        { Status.Text = "İçe aktarma başarısız. Önceki kütüphane korundu."; }
        finally { writing = false; ImportButton.IsEnabled = true; UpdateButtons(); }
    }

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        if (Entries.SelectedItem is not TranslationMemoryLine line) return;
        var updated = line with { Translation = EditedText.Text };
        await WriteAsync(() => controller.SaveTranslationAsync(updated), line.Source, "Hafızaya kaydedildi.");
    }

    private async void OnRemove(object sender, RoutedEventArgs e)
    {
        if (Entries.SelectedItem is not TranslationMemoryLine line) return;
        await WriteAsync(() => controller.RemoveTranslationAsync(line), null, "Hafızadan silindi.");
    }

    private async Task WriteAsync(Func<Task> write, string? selectSource, string success)
    {
        if (writing) return;
        writing = true;
        UpdateButtons();
        try
        {
            await write();
            RefreshEntries(selectSource);
            Status.Text = success;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            Status.Text = "Çeviri hafızası dosyası güncellenemedi.";
        }
        finally
        {
            writing = false;
            UpdateButtons();
        }
    }
}
