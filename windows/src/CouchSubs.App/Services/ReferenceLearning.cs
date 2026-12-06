// SPDX-License-Identifier: AGPL-3.0-only
using System.Diagnostics;
using System.IO;
using CouchSubs.Core;

namespace CouchSubs.App.Services;

internal static class ReferenceLearning
{
    internal static string DirectoryPath => Path.Combine(AppPaths.Data, "reference-analysis");
    private static string OptIn => Path.Combine(DirectoryPath, "capture-enabled");
    public static bool CaptureEnabled => File.Exists(OptIn);

    public static void SetCapture(bool enabled)
    {
        Directory.CreateDirectory(DirectoryPath);
        if (enabled) using (File.Create(OptIn)) { }
        else File.Delete(OptIn);
    }

    public static string Queue(string manifest, string language)
    {
        var job = manifest + ".queued";
        var pending = job + ".tmp";
        try
        {
            File.WriteAllText(pending, language);
            File.Move(pending, job, overwrite: true);
        }
        finally { File.Delete(pending); }
        return manifest;
    }

    public static async Task RunAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        var nextCapture = DateTimeOffset.MinValue;
        while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
        {
            try
            {
                if (GameOpen())
                {
                    if (CaptureEnabled && DateTimeOffset.UtcNow >= nextCapture)
                    {
                        nextCapture = DateTimeOffset.UtcNow.AddMinutes(2);
                        await SampleAsync(token).ConfigureAwait(false);
                    }
                }
                else if (Directory.Exists(DirectoryPath))
                    await AnalyzeNextAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception error) { Trace.TraceWarning("Reference learning: {0}", error.Message); }
        }
    }

    private static bool GameOpen()
    {
        var processes = Process.GetProcessesByName("PXPlay");
        foreach (var process in processes) process.Dispose();
        return processes.Length > 0;
    }

    private static async Task SampleAsync(CancellationToken token)
    {
        var folder = Path.Combine(DirectoryPath, "sessions");
        Directory.CreateDirectory(folder);
        // Limit retained raw samples; approved imported files remain user-owned.
        if (Directory.EnumerateFiles(folder, "*.avi").Take(20).Count() >= 20) return;
        var path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".avi");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var recording = PxPlayReferenceRecorder.RecordAsync(path, stop.Token, automatic: true);
        while (!recording.IsCompleted)
        {
            await Task.WhenAny(recording, Task.Delay(1000, token)).ConfigureAwait(false);
            if (token.IsCancellationRequested || !CaptureEnabled)
            {
                stop.Cancel();
                try { await recording.ConfigureAwait(false); }
                finally { File.Delete(path); }
                return;
            }
        }
        var info = await recording.ConfigureAwait(false);
        try
        {
            var manifest = await ReferenceVideoImport.SaveAsync(DirectoryPath, path, true, null, null,
                (_, _) => Task.FromResult(info), token, "Smart Dubbing").ConfigureAwait(false);
            Queue(manifest, "auto");
        }
        catch
        {
            File.Delete(path);
            throw;
        }
    }

    private static void Finish(string job, string manifest)
    {
        using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifest));
        var source = json.RootElement.GetProperty("sourcePath").GetString();
        if (source is not null &&
            string.Equals(Path.GetDirectoryName(source), Path.Combine(DirectoryPath, "sessions"), StringComparison.OrdinalIgnoreCase) &&
            Guid.TryParseExact(Path.GetFileNameWithoutExtension(source), "N", out _))
            File.Delete(source);
        File.Delete(job);
    }

    private static async Task AnalyzeNextAsync(CancellationToken token)
    {
        var python = Environment.GetEnvironmentVariable("COUCHSUBS_REFERENCE_PYTHON");
        var model = Environment.GetEnvironmentVariable("COUCHSUBS_REFERENCE_ASR_MODEL");
        if (python is null || !File.Exists(python) || model is null ||
            !File.Exists(Path.Combine(model, "model.bin")) || !SherpaSpeakerService.IsBundled) return;
        var job = Directory.EnumerateFiles(DirectoryPath, "*.json.queued").OrderBy(File.GetCreationTimeUtc).FirstOrDefault();
        if (job is null) return;
        var manifest = job[..^".queued".Length];
        if (Directory.Exists(Path.ChangeExtension(manifest, ".analysis")))
        {
            Finish(job, manifest);
            return;
        }
        var start = new ProcessStartInfo(python) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
        foreach (var arg in new[] { "-X", "utf8", Path.Combine(AppContext.BaseDirectory, "reference-analysis", "ReferenceAnalysisWorker.py"),
                     manifest, "--asr-model", model, "--speaker-model", SherpaSpeakerService.ModelPath,
                     "--language", File.ReadAllText(job), "--device", "cuda" })
            start.ArgumentList.Add(arg);
        if (GameOpen()) return;
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Referans analizi başlatılamadı.");
        var errors = process.StandardError.ReadToEndAsync();
        try
        {
            try { process.PriorityClass = ProcessPriorityClass.BelowNormal; }
            catch (InvalidOperationException) { }
            var completion = process.WaitForExitAsync();
            while (!completion.IsCompleted)
            {
                await Task.WhenAny(completion, Task.Delay(750, token)).ConfigureAwait(false);
                if (token.IsCancellationRequested || GameOpen()) return;
            }
            if (process.ExitCode == 0) Finish(job, manifest);
            else File.Move(job, job + ".failed", overwrite: true);
            var error = await errors.ConfigureAwait(false);
            if (process.ExitCode != 0) File.WriteAllText(job + ".error.txt", error);
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                await process.WaitForExitAsync().ConfigureAwait(false);
            }
        }
    }
}
