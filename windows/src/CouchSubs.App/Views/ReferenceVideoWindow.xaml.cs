// SPDX-License-Identifier: AGPL-3.0-only
using System.Globalization;
using System.IO;
using System.Windows;
using CouchSubs.App.Services;
using CouchSubs.Core;
using Microsoft.Win32;
using Windows.Media.Editing;
using Windows.Storage;

namespace CouchSubs.App.Views;

public partial class ReferenceVideoWindow : Window
{
    private CancellationTokenSource? pending;
    private CancellationTokenSource? recording;

    public ReferenceVideoWindow()
    {
        InitializeComponent();
        AutoCapture.IsChecked = ReferenceLearning.CaptureEnabled;
    }

    private void OnAutoCapture(object sender, RoutedEventArgs e)
    {
        try { ReferenceLearning.SetCapture(AutoCapture.IsChecked == true); }
        catch (IOException error)
        {
            AutoCapture.IsChecked = ReferenceLearning.CaptureEnabled;
            Status.Text = error.Message;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        pending?.Cancel();
        recording?.Cancel();
        base.OnClosed(e);
    }

    private async void OnRecord(object sender, RoutedEventArgs e)
    {
        if (recording is not null) { recording.Cancel(); return; }
        if (pending is not null || Permission.IsChecked != true)
        {
            Status.Text = "Kendi oyun kaydın için kullanım iznini işaretle.";
            return;
        }
        var picker = new SaveFileDialog { Filter = "PXPlay videosu (*.avi)|*.avi", FileName = $"PXPlay {DateTime.Now:yyyy-MM-dd HH-mm-ss}.avi" };
        if (picker.ShowDialog(this) != true) return;
        using var cancellation = new CancellationTokenSource();
        recording = cancellation;
        Record.Content = "Kaydı bitir";
        Permission.IsEnabled = false;
        Import.IsEnabled = false;
        Status.Text = "Yalnız PXPlay görüntüsü ve oyun sesi kaydediliyor. En fazla 60 saniye.";
        try
        {
            var info = await Task.Run(() => PxPlayReferenceRecorder.RecordAsync(picker.FileName, cancellation.Token));
            var manifest = await ReferenceVideoImport.SaveAsync(Path.Combine(AppPaths.Data, "reference-analysis"),
                picker.FileName, true, null, null, (_, _) => Task.FromResult(info), CancellationToken.None, "Smart Dubbing");
            Permission.IsChecked = false;
            Status.Text = $"Oyun kaydı analiz listesine eklendi. {Path.GetFileName(manifest)}";
        }
        catch (Exception error) { Status.Text = error.Message; }
        finally
        {
            recording = null;
            Record.Content = "PXPlay kaydı al";
            Permission.IsEnabled = true;
            Import.IsEnabled = Permission.IsChecked == true;
        }
    }

    private void OnManage(object sender, RoutedEventArgs e)
    {
        if (pending is null && recording is null) new ReferenceAnalysisWindow { Owner = this }.ShowDialog();
    }

    private void OnPermissionChanged(object sender, RoutedEventArgs e)
    {
        if (Import is not null) Import.IsEnabled = pending is null && Permission.IsChecked == true;
    }

    private async void OnImport(object sender, RoutedEventArgs e)
    {
        if (pending is not null || recording is not null || Permission.IsChecked != true) return;
        if (!TryTime(StartTime.Text, out var start) || !TryTime(EndTime.Text, out var end))
        {
            Status.Text = "Zamanı 00:00:00 biçiminde gir.";
            return;
        }

        var picker = new OpenFileDialog { Multiselect = true, Filter = "Video (*.mp4;*.mov;*.m4v;*.avi;*.wmv)|*.mp4;*.mov;*.m4v;*.avi;*.wmv" };
        if (picker.ShowDialog(this) != true) return;

        using var cancellation = new CancellationTokenSource();
        pending = cancellation;
        Permission.IsEnabled = false;
        StartTime.IsEnabled = false;
        EndTime.IsEnabled = false;
        Import.IsEnabled = false;
        Status.Text = "Video bilgileri okunuyor…";
        try
        {
            var queued = 0;
            var errors = new List<string>();
            foreach (var path in picker.FileNames)
            {
                try
                {
                    var info = await InspectAsync(path, cancellation.Token);
                    var from = start ?? TimeSpan.Zero;
                    var to = end ?? info.Duration;
                    if (from < TimeSpan.Zero || to > info.Duration || from >= to || start.HasValue != end.HasValue)
                        throw new InvalidDataException("Başlangıç ve bitiş kayıt süresi içinde olmalı.");
                    for (; from < to; from += TimeSpan.FromSeconds(60))
                    {
                        var until = from + TimeSpan.FromSeconds(60);
                        if (until > to) until = to;
                        var manifest = await ReferenceVideoImport.SaveAsync(ReferenceLearning.DirectoryPath, path,
                            true, from, until, (_, _) => Task.FromResult(info), cancellation.Token, "Smart Dubbing");
                        ReferenceLearning.Queue(manifest, "auto");
                        queued++;
                    }
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    errors.Add($"{Path.GetFileName(path)}: {error.Message}");
                }
            }
            Status.Text = $"{queued} kayıt bölümü sıraya alındı. {string.Join(" ", errors)}";
            Permission.IsChecked = false;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error)
        {
            Status.Text = $"Video kaydedilemedi. {error.Message}";
        }
        finally
        {
            pending = null;
            Permission.IsEnabled = true;
            StartTime.IsEnabled = true;
            EndTime.IsEnabled = true;
            Import.IsEnabled = Permission.IsChecked == true;
        }
    }

    private static bool TryTime(string text, out TimeSpan? time)
    {
        time = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!TimeSpan.TryParseExact(text.Trim(), @"hh\:mm\:ss", CultureInfo.InvariantCulture, out var parsed))
            return false;
        time = parsed;
        return true;
    }

    private static async Task<ReferenceVideoImport.VideoInfo> InspectAsync(string path, CancellationToken token)
    {
        var file = await StorageFile.GetFileFromPathAsync(path).AsTask(token);
        var clip = await MediaClip.CreateFromFileAsync(file).AsTask(token);
        var video = clip.GetVideoEncodingProperties();
        return new(clip.OriginalDuration, video.Width, video.Height, clip.EmbeddedAudioTracks.Count);
    }
}