// SPDX-License-Identifier: AGPL-3.0-only
using System.Text.Json;
using CouchSubs.Core;
using Xunit;

namespace CouchSubs.Core.Tests;

public sealed class ReferenceVideoImportTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private string Output => Path.Combine(root, "reference-analysis");
    private static readonly ReferenceVideoImport.VideoInfo Video = new(TimeSpan.FromSeconds(10), 640, 360, 1);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SavesOnlyOneManifestWithOptionalSceneRange(bool hasRange)
    {
        var source = MakeSource();
        var start = hasRange ? TimeSpan.FromSeconds(1) : (TimeSpan?)null;
        var end = hasRange ? TimeSpan.FromSeconds(9) : (TimeSpan?)null;
        var path = await ReferenceVideoImport.SaveAsync(Output, source, true, start, end,
            (file, _) =>
            {
                Assert.Equal(source, file);
                return Task.FromResult(Video);
            }, default);

        Assert.Equal(path, Assert.Single(Directory.GetFiles(Output)));
        using var document = JsonDocument.Parse(await File.ReadAllTextAsync(path));
        var manifest = document.RootElement;
        Assert.Equal(1, manifest.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(source, manifest.GetProperty("sourcePath").GetString());
        Assert.Equal(start?.ToString("c"), manifest.GetProperty("start").GetString());
        Assert.Equal(end?.ToString("c"), manifest.GetProperty("end").GetString());
        Assert.Equal(1, manifest.GetProperty("video").GetProperty("audioTracks").GetInt32());
        Assert.Equal(new byte[] { 1 }, await File.ReadAllBytesAsync(source));
    }

    [Fact]
    public async Task RequiresPermissionBeforeOpeningSource()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => ReferenceVideoImport.SaveAsync(
            Output, MakeSource(), false, null, null, (_, _) => throw new Exception("Probe was called."), default));
        Assert.False(Directory.Exists(Output));
    }

    [Theory]
    [InlineData(1, null)]
    [InlineData(5, 4)]
    [InlineData(0, 11)]
    public async Task RejectsInvalidSceneRanges(int start, int? end)
    {
        await Assert.ThrowsAsync<InvalidDataException>(() => ReferenceVideoImport.SaveAsync(
            Output, MakeSource(), true, TimeSpan.FromSeconds(start), end is { } seconds ? TimeSpan.FromSeconds(seconds) : null,
            (_, _) => Task.FromResult(Video), default));
        Assert.False(Directory.Exists(Output));
    }

    [Fact]
    public async Task RejectsUnreadableVideoAndDoesNotSaveOnCancellation()
    {
        var source = MakeSource();
        await Assert.ThrowsAsync<InvalidDataException>(() => ReferenceVideoImport.SaveAsync(
            Output, source, true, null, null, (_, _) => Task.FromResult(Video with { Width = 0 }), default));
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ReferenceVideoImport.SaveAsync(
            Output, source, true, null, null, (_, _) =>
            {
                cancellation.Cancel();
                return Task.FromResult(Video);
            }, cancellation.Token));
        Assert.False(Directory.Exists(Output));
    }

    private string MakeSource()
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "sample.mp4");
        File.WriteAllBytes(path, [1]);
        return path;
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}