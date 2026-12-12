// SPDX-License-Identifier: AGPL-3.0-only
using System.Text.Json;
using CouchSubs.App.Services;
using CouchSubs.Core;

namespace CouchSubs.Shell.Tests;

public sealed class LocalLiveDiagnosticsTests
{
    [Fact]
    public async Task NormalShutdownDrainsTailAndKeepsOnlyTwoSizeBoundedSegments()
    {
        const int byteLimit = 850;
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            using var session = new LocalLiveDiagnostics.Session(root, capacity: 64, maxFileBytes: byteLimit);
            for (int i = 0; i < 30; i++)
                session.Record(new(DateTimeOffset.UtcNow, i, "test.turn",
                    null, null, i == 29 ? float.NaN : null, null, i, null, null, null, null));
            await session.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));

            var files = Directory.GetFiles(root);
            Assert.Equal(2, files.Length);
            Assert.All(files, file => Assert.InRange(new FileInfo(file).Length, 1, byteLimit));
            var current = File.ReadAllLines(Path.Combine(root, "live-diagnostics.jsonl"))
                .Select(line => JsonSerializer.Deserialize<LiveDiagnostic>(line)).ToArray();
            Assert.Equal("diagnostics.session_ended", current[^1].Event);
            Assert.Null(Assert.Single(current, item => item.Event == "test.turn" && item.Line == 29).Score);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
    [Fact]
    public async Task SaturatedBufferReportsLossAndStillFlushesTheLatestTurn()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            using var session = new LocalLiveDiagnostics.Session(root, capacity: 4);
            for (var i = 0; i < 4096; i++)
                session.Record(new(DateTimeOffset.UtcNow, i, "test.turn",
                    null, null, null, null, i, null, null, null, null));
            await session.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));

            var events = File.ReadLines(Path.Combine(root, "live-diagnostics.jsonl"))
                .Select(line => JsonSerializer.Deserialize<LiveDiagnostic>(line)).ToArray();
            Assert.Contains(events, item => item.Event == "test.turn" && item.Line == 4095);
            Assert.True(events.Where(item => item.Event == "diagnostics.events_dropped").Sum(item => item.Samples ?? 0) > 0);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
