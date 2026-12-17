// SPDX-License-Identifier: AGPL-3.0-only

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using CouchSubs.Core;
using CouchSubs.Core.Dubbing;
using CouchSubs.Shell;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace CouchSubs.App.Services;

internal sealed class WindowsAudioOutput : IPcDubbingAudio, IPlaybackCompletion
{
    public bool Finished { get { lock (gate) return player is null; } }
    private readonly object gate = new();
    private readonly List<(AudioSessionControl Session, float Original, float Applied)> ducked = [];
    private string? deviceId;
    private bool duckPxPlay;
    private int vodkaPercent = 100;
    private int releaseEpoch;
    private bool vodkaActive;
    private WasapiOut? player;
    private WaveFileReader? wave;
    private MMDevice? endpoint;

    public IReadOnlyList<DubbingAudioDevice> Devices()
    {
        try
        {
            using var devices = new MMDeviceEnumerator();
            var result = new List<DubbingAudioDevice>();
            foreach (var device in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (device) result.Add(new(device.ID, device.FriendlyName));
            }
            return result;
        }
        catch (COMException) { return []; }
    }

    public void ConfigurePcOutput(string? selectedDeviceId, bool duck, int vodkaLevel)
    {
        lock (gate)
        {
            if (deviceId == selectedDeviceId && duckPxPlay == duck && vodkaPercent == VodkaMix.Level(vodkaLevel)) return;
            StopCore();
            deviceId = selectedDeviceId;
            duckPxPlay = duck;
            vodkaPercent = VodkaMix.Level(vodkaLevel);
        }
    }

    public void Play(byte[] wav)
    {
        lock (gate)
        {
            StopCore(keepMix: true);
            var started = Stopwatch.GetTimestamp();
            try
            {
                using var devices = new MMDeviceEnumerator();
                endpoint = SelectEndpoint(devices);
                if (ducked.Count == 0)
                {
                    if (vodkaPercent < 100)
                    {
                        DuckGame(devices, "vodka", vodkaPercent);
                        vodkaActive = ducked.Count != 0;
                    }
                    if (duckPxPlay) DuckGame(devices, "PXPlay", 45);
                }
                if (vodkaActive)
                {
                    var clip = SpeechAudio.FromWav(wav);
                    var gain = VodkaMix.Gain(clip.Samples);
                    if (gain > 1)
                    {
                        for (int i = 0; i < clip.Samples.Length; i++) clip.Samples[i] *= (float)gain;
                        wav = clip.ToWav();
                    }
                    LiveDiagnostics.Record("dubbing.vodka_mix", source: vodkaPercent.ToString(), score: (float)gain);
                }
                wave = new WaveFileReader(new MemoryStream(wav, writable: false));
                var next = new WasapiOut(endpoint, AudioClientShareMode.Shared, true, vodkaActive ? 40 : 80);
                player = next;
                next.PlaybackStopped += OnPlaybackStopped;
                next.Init(wave);
                next.Play();
                LiveDiagnostics.Record("dubbing.windows.accepted", Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }
            catch (Exception error)
            {
                StopCore();
                LiveDiagnostics.Record("dubbing.windows.failed", Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                    source: error.GetType().Name);
                throw;
            }
        }
    }

    private MMDevice SelectEndpoint(MMDeviceEnumerator devices)
    {
        if (deviceId is { Length: > 0 } id)
        {
            try
            {
                var selected = devices.GetDevice(id);
                if (selected.State == DeviceState.Active) return selected;
                selected.Dispose();
            }
            catch (Exception error) when (error is COMException or ArgumentException) { }
            LiveDiagnostics.Record("dubbing.windows.device_fallback");
        }
        return devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
    }

    private void DuckGame(MMDeviceEnumerator devices, string processName, int percent)
    {
        var processes = Process.GetProcessesByName(processName);
        try
        {
            var ids = processes.Select(process => (uint)process.Id).ToHashSet();
            if (ids.Count == 0) return;

            foreach (var device in devices.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (device)
                {
                    var sessions = device.AudioSessionManager.Sessions;
                    for (var i = 0; i < sessions.Count; i++)
                    {
                        var session = sessions[i];
                        var retained = false;
                        try
                        {
                            if (!ids.Contains(session.GetProcessID)) continue;
                            var original = session.SimpleAudioVolume.Volume;
                            if (session.SimpleAudioVolume.Mute || original <= 0) continue;
                            var applied = processName == "vodka" ? VodkaMix.Target(original, percent) : original * .45f;
                            session.SimpleAudioVolume.Volume = applied;
                            ducked.Add((session, original, applied));
                            retained = true;
                        }
                        catch (COMException) { }
                        finally { if (!retained) session.Dispose(); }
                    }
                }
            }
        }
        catch (COMException error)
        {
            Trace.TraceWarning("{0} ducking: {1}", processName, error.Message);
        }
        finally { foreach (var process in processes) process.Dispose(); }
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        // The audio thread must return before WasapiOut can be disposed.
        _ = Task.Run(() =>
        {
            lock (gate)
            {
                if (!ReferenceEquals(player, sender)) return;
                if (e.Exception is { } error) Trace.TraceWarning("Windows dubbing playback: {0}", error);
                StopCore(keepMix: vodkaActive);
                if (vodkaActive) _ = ReleaseAfterGap(releaseEpoch);
            }
        });
    }

    public void Stop()
    {
        lock (gate) StopCore();
    }

    private async Task ReleaseAfterGap(int epoch)
    {
        // A short hold bridges adjacent clauses without pumping game volume.
        await Task.Delay(180).ConfigureAwait(false);
        lock (gate)
        {
            if (releaseEpoch == epoch && player is null) RestoreGame();
        }
    }

    private void StopCore(bool keepMix = false)
    {
        releaseEpoch++;
        try
        {
            if (player is { } previous)
            {
                player = null;
                previous.PlaybackStopped -= OnPlaybackStopped;
                try { previous.Dispose(); }
                catch (COMException error) { Trace.TraceWarning("Windows dubbing shutdown: {0}", error.Message); }
            }
        }
        finally
        {
            wave?.Dispose();
            wave = null;
            endpoint?.Dispose();
            endpoint = null;
            if (!keepMix) RestoreGame();
        }
    }

    private void RestoreGame()
    {
        vodkaActive = false;
        foreach (var (session, original, applied) in ducked)
        {
            try
            {
                // Respect manual volume adjustments made while speech was playing.
                if (VodkaMix.Unchanged(session.SimpleAudioVolume.Volume, applied))
                    session.SimpleAudioVolume.Volume = original;
            }
            catch (COMException) { }
            finally { session.Dispose(); }
        }
        ducked.Clear();
    }
}
