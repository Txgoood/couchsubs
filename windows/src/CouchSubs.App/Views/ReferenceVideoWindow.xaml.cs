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

    public ReferenceVideoWindow() => InitializeComponent();

    protected override void OnClosed(EventArgs e)
    {
        pending?.Cancel();
        base.OnClosed(e);
    }

    private void OnManage(object sender, RoutedEventArgs e)
    {
        if (pending is null) new ReferenceAnalysisWindow { Owner = this }.ShowDialog();
    }

    private void OnPermissionChanged(object sender, RoutedEventArgs e)
    {
        if (Import is not null) Import.IsEnabled = pending is null && Permission.IsChecked == true;
    }

    private async void OnImport(object sender, RoutedEventArgs e)
    {
        if (pending is not null || Permission.IsChecked != true) return;
        if (!TryTime(StartTime.Text, out var start) || !TryTime(EndTime.Text, out var end))
        {
            Status.Text = "Zamanı 00:00:00 biçiminde gir.";
            return;
        }

        var picker = new OpenFileDialog { Filter = "Video (*.mp4;*.mov;*.m4v;*.avi;*.wmv)|*.mp4;*.mov;*.m4v;*.avi;*.wmv" };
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
            var manifest = await ReferenceVideoImport.SaveAsync(Path.Combine(AppPaths.Data, "reference-analysis"),
                picker.FileName, Permission.IsChecked == true, start, end, InspectAsync, cancellation.Token);
            Status.Text = $"Pilot kaydı oluşturuldu. {Path.GetFileName(manifest)}";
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