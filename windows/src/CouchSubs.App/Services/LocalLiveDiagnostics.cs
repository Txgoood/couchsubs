// SPDX-License-Identifier: AGPL-3.0-only
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using CouchSubs.Core;

namespace CouchSubs.App.Services;

internal static class LocalLiveDiagnostics
{
    public static IDisposable Start(string directory)
    {
        var session = new Session(directory);
        LiveDiagnostics.Sink = session.Record;
        LiveDiagnostics.Record("diagnostics.session_started");
        return session;
    }

    // Only compact diagnostic events are stored, never PCM, screenshots or subtitle text.
    internal sealed class Session : IDisposable
    {
        private readonly Channel<LiveDiagnostic> buffer;
        private readonly Task writer;
        private readonly TaskCompletionSource stopping = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private long dropped;
        private int stopped;

        internal Session(string directory, int capacity = 512, long maxFileBytes = 2_000_000)
        {
            buffer = Channel.CreateBounded<LiveDiagnostic>(new BoundedChannelOptions(capacity)
            {
                SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest
            }, _ => Interlocked.Increment(ref dropped));
            writer = Task.Run(() => WriteAsync(directory, maxFileBytes));
        }

        internal void Record(LiveDiagnostic item) => buffer.Writer.TryWrite(item);

        internal Task StopAsync()
        {
            if (Interlocked.Exchange(ref stopped, 1) == 0)
            {
                if (LiveDiagnostics.Sink == Record) LiveDiagnostics.Sink = null;
                Record(new(DateTimeOffset.UtcNow, Environment.TickCount64, "diagnostics.session_ended",
                    null, null, null, null, null, null, null, null, null));
                buffer.Writer.TryComplete();
                stopping.TrySetResult();
            }
            return writer;
        }

        public void Dispose()
        {
            // Let normal Windows exits drain their tail, but do not hang shutdown on disk I/O.
            StopAsync().Wait(TimeSpan.FromMilliseconds(1500));
        }

        private static float? Finite(float? value) =>
            value is float scalar && float.IsFinite(scalar) ? scalar : null;

        private async Task WriteAsync(string directory, long maxFileBytes)
        {
            StreamWriter? output = null;
            try
            {
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, "live-diagnostics.jsonl");
                var length = File.Exists(path) ? new FileInfo(path).Length : 0;
                while (await buffer.Reader.WaitToReadAsync().ConfigureAwait(false))
                {
                    for (var i = 0; i < 128 && buffer.Reader.TryRead(out var record); i++)
                        await WriteAsync(record).ConfigureAwait(false);
                    var lost = Interlocked.Exchange(ref dropped, 0);
                    if (lost > 0)
                        await WriteAsync(new(DateTimeOffset.UtcNow, Environment.TickCount64, "diagnostics.events_dropped",
                            null, null, null, lost, null, null, null, null, null)).ConfigureAwait(false);
                    if (output is not null) await output.FlushAsync().ConfigureAwait(false);
                    // Batch disk work during play; stop skips the delay to flush the tail.
                    if (!stopping.Task.IsCompleted)
                        await Task.WhenAny(Task.Delay(100), stopping.Task).ConfigureAwait(false);
                }

                async Task WriteAsync(LiveDiagnostic record)
                {
                    // An invalid metric must not stop the writer or break application exit.
                    record = record with
                    {
                        Milliseconds = record.Milliseconds is double ms && double.IsFinite(ms) ? ms : null,
                        Score = Finite(record.Score),
                        RunnerUp = Finite(record.RunnerUp),
                        Rms = Finite(record.Rms),
                    };
                    var line = JsonSerializer.Serialize(record);
                    var bytes = Encoding.UTF8.GetByteCount(line) + 1;
                    if (bytes > maxFileBytes) return;
                    if (length > maxFileBytes - bytes)
                    {
                        if (output is not null) { output.Dispose(); output = null; }
                        File.Move(path, path + ".previous", overwrite: true);
                        length = 0;
                    }
                    output ??= new StreamWriter(path, append: true, new UTF8Encoding(false)) { NewLine = "\n" };
                    await output.WriteLineAsync(line).ConfigureAwait(false);
                    length += bytes;
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                if (LiveDiagnostics.Sink == Record) LiveDiagnostics.Sink = null;
                buffer.Writer.TryComplete();
            }
            finally
            {
                // A failing disk can also throw while the writer flushes on close.
                try { output?.Dispose(); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
