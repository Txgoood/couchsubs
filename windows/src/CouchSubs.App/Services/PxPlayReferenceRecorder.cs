// SPDX-License-Identifier: AGPL-3.0-only
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using CouchSubs.Core;

namespace CouchSubs.App.Services;

/// <summary>Explicit pilot recording of the exact PXPlay window and its process tree.</summary>
internal static class PxPlayReferenceRecorder
{
    private static readonly TranslationClipAudio.PcmFormat Format = new(48000, 2);
    private static readonly SemaphoreSlim CaptureSlot = new(1);
    private const int IntervalMs = 1000 / TranslationClip.Fps;

    public static async Task<ReferenceVideoImport.VideoInfo> RecordAsync(string path, CancellationToken stop, bool automatic = false)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348))
            throw new PlatformNotSupportedException("PXPlay süreç sesi için Windows 11 gerekli.");

        if (!await CaptureSlot.WaitAsync(0, stop).ConfigureAwait(false))
            throw new InvalidOperationException("PXPlay kaydı zaten devam ediyor.");
        try { return await RecordWindowAsync(path, stop, automatic).ConfigureAwait(false); }
        finally { CaptureSlot.Release(); }
    }

    private static async Task<ReferenceVideoImport.VideoInfo> RecordWindowAsync(string path, CancellationToken stop, bool automatic)
    {
        var processes = Process.GetProcessesByName("PXPlay").Concat(Process.GetProcessesByName("javaw")).ToArray();
        try
        {
            var sources = processes.Where(p => p.ProcessName.Equals("PXPlay", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (sources.Length != 1)
                throw new InvalidOperationException("Kayıt için tek bir PXPlay oturumu açık olmalı.");
            var source = sources[0];
            var windows = processes.Where(p => (p.Id == source.Id || ParentId(p) == source.Id) &&
                p.MainWindowHandle != 0 && p.MainWindowTitle == "PXPlay").ToArray();
            if (windows.Length != 1)
                throw new InvalidOperationException("PXPlay oyun penceresi bulunamadı.");

            using var capture = new ScaledGameCapture(windows[0].MainWindowHandle, true,
                TranslationClip.Width, TranslationClip.Height);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
            limit.CancelAfter(TimeSpan.FromSeconds(automatic ? 12 : 60));
            return await CaptureAsync(source, capture, path, limit).ConfigureAwait(false);
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    private static async Task<ReferenceVideoImport.VideoInfo> CaptureAsync(Process source, ScaledGameCapture capture, string path,
        CancellationTokenSource limit)
    {
        var pictures = new List<(long At, byte[] Jpeg)>();
        var packets = new List<TranslationClipAudio.Packet>();
        var token = limit.Token;
        var soundTask = PxPlayAudioCapture.CaptureProcessAsync(source, (_, _, _) => { }, token,
            timedReceive: (samples, timestamp) =>
            {
                var data = new byte[samples.Length * sizeof(short)];
                Buffer.BlockCopy(samples, 0, data, 0, data.Length);
                packets.Add(new(Format.AtMilliseconds(timestamp / TimeSpan.TicksPerMillisecond), data));
            });
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(IntervalMs));
            var pixels = new byte[TranslationClip.Width * TranslationClip.Height * 4];
            while (!soundTask.IsCompleted && await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                if (await capture.CopyTimedAsync(pixels, token).ConfigureAwait(false) is { } stamp)
                    pictures.Add((stamp.Ticks / TimeSpan.TicksPerMillisecond,
                        TranslationClip.Encode(new Frame(pixels, TranslationClip.Width, TranslationClip.Height, TranslationClip.Width * 4))));
            }
            if (soundTask.IsCompleted && !token.IsCancellationRequested)
                throw new IOException("PXPlay ses kaynağı kayıt sırasında kapandı.");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            limit.Cancel();
            try { await soundTask.ConfigureAwait(false); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        }

        if (pictures.Count < 5 || packets.Count == 0)
            throw new InvalidDataException("Ortak zaman damgalı PXPlay görüntüsü ve sesi kaydedilemedi.");
        var firstSound = packets[0].Start * 1000 / Format.SampleRate;
        var lastSound = (packets[^1].Start + packets[^1].Pcm.Length / Format.BlockAlign) * 1000 / Format.SampleRate;
        var start = Math.Max(pictures[0].At, firstSound);
        var end = Math.Min(pictures[^1].At + IntervalMs, lastSound);
        var count = (int)Math.Min(60_000 / IntervalMs, (end - start) / IntervalMs);
        if (count < 5)
            throw new InvalidDataException("Eş zamanlı kayıt için en az bir saniye görüntü ve ses gerekli.");

        var video = new List<byte[]>(count);
        var index = 0;
        for (var frame = 0; frame < count; frame++)
        {
            var at = start + frame * IntervalMs;
            while (index + 1 < pictures.Count && pictures[index + 1].At <= at) index++;
            video.Add(pictures[index].Jpeg);
        }
        var pcm = new TranslationClipAudio.Track(Format, packets.ToArray()).Align(start, count * IntervalMs);
        if (pcm is null || !pcm.Any(value => value != 0))
            throw new InvalidDataException("PXPlay ses izi sessiz. Oyun sesi duyulurken tekrar kaydet.");
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            TranslationClip.WriteAvi(temporary, video, pcm, Format);
            File.Move(temporary, path, overwrite: true);
            return new(TimeSpan.FromMilliseconds(count * IntervalMs), TranslationClip.Width, TranslationClip.Height, 1);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInfo
    {
        public nint ExitStatus, Peb, Affinity, Priority, Process, Parent;
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(nint process, int infoClass, out BasicInfo info, int size, out int length);

    private static int ParentId(Process process)
    {
        try
        {
            return NtQueryInformationProcess(process.Handle, 0, out var info, Marshal.SizeOf<BasicInfo>(), out _) == 0
                ? (int)info.Parent : 0;
        }
        catch (InvalidOperationException) { return 0; }
        catch (System.ComponentModel.Win32Exception) { return 0; }
    }
}