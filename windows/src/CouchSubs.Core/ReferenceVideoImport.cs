// SPDX-License-Identifier: AGPL-3.0-only
using System.Text.Json;

namespace CouchSubs.Core;

public static class ReferenceVideoImport
{
    public sealed record VideoInfo(TimeSpan Duration, uint Width, uint Height, int AudioTracks);

    private sealed record Manifest(int SchemaVersion, string Pilot, string SourcePath,
        VideoInfo Video, TimeSpan? Start, TimeSpan? End);

    public static async Task<string> SaveAsync(string directory, string sourcePath, bool authorized,
        TimeSpan? start, TimeSpan? end, Func<string, CancellationToken, Task<VideoInfo>> inspect,
        CancellationToken token, string pilot = "Day Release – Meet Mattia & Kat")
    {
        if (!authorized) throw new InvalidOperationException("Video kullanım iznini onayla.");
        token.ThrowIfCancellationRequested();
        if (!Path.IsPathFullyQualified(sourcePath) || sourcePath.StartsWith(@"\\", StringComparison.Ordinal))
            throw new InvalidDataException("Bu bilgisayardaki bir video dosyası seç.");

        var source = new FileInfo(sourcePath);
        if (new DriveInfo(Path.GetPathRoot(source.FullName)!).DriveType == DriveType.Network)
            throw new InvalidDataException("Bu bilgisayardaki bir video dosyası seç.");
        if (!source.Exists || source.Length == 0)
            throw new InvalidDataException("Video bulunamadı veya dosya boş.");

        var video = await inspect(source.FullName, token).ConfigureAwait(false);
        if (video.Duration <= TimeSpan.Zero || video.Width == 0 || video.Height == 0)
            throw new InvalidDataException("Dosyada okunabilir bir video izi bulunamadı.");
        if ((start is not null || end is not null) &&
            !(start is { } from && end is { } to && from >= TimeSpan.Zero && from < to && to <= video.Duration))
            throw new InvalidDataException("Başlangıç ve bitişi video süresi içinde, artan sırayla gir.");

        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(directory);
        var destination = Path.Combine(directory, $"{Guid.NewGuid():N}.json");
        var temporary = destination + ".tmp";
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var manifest = new Manifest(1, pilot, source.FullName, video, start, end);
                await JsonSerializer.SerializeAsync(stream, manifest,
                    new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }, token).ConfigureAwait(false);
                await stream.FlushAsync(token).ConfigureAwait(false);
            }

            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination);
            return destination;
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}