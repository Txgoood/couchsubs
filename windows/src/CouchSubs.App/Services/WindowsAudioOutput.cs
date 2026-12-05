// SPDX-License-Identifier: AGPL-3.0-only

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using CouchSubs.Core;
using CouchSubs.Shell;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace CouchSubs.App.Services;

internal sealed class WindowsAudioOutput : IPcDubbingAudio
{
    private readonly object gate = new();
    private readonly List<(AudioSessionControl Session, float Original, float Applied)> ducked = [];
    private string? deviceId;
    private bool duckPxPlay;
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

    public void ConfigurePcOutput(string? selectedDeviceId, bool duck)
    {
        lock (gate)
        {
            if (deviceId == selectedDeviceId && duckPxPlay == duck) return;
            StopCore();
            deviceId = selectedDeviceId;
            duckPxPlay = duck;
        }
    }

    public void Play(byte[] wav)
    {
        lock (gate)
        {
            StopCore();
            using var devices = new MMDeviceEnumerator();
            var started = Stopwatch.GetTimestamp();
            try
            {
                endpoint = SelectEndpoint(devices);
                wave = new WaveFileReader(new MemoryStream(wav, writable: false));
                var next = new WasapiOut(endpoint, AudioClientShareMode.Shared, true, 80);
                player = next;
                next.PlaybackStopped += OnPlaybackStopped;
                next.Init(wave);
                if (duckPxPlay) DuckPxPlay(devices);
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

    private void DuckPxPlay(MMDeviceEnumerator devices)
    {
        var processes = Process.GetProcessesByName("PXPlay");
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
                            var applied = original * 0.45f;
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
            Trace.TraceWarning("PXPlay ducking: {0}", error.Message);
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
                StopCore();
            }
        });
    }

    public void Stop()
    {
        lock (gate) StopCore();
    }

    private void StopCore()
    {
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
            foreach (var (session, original, applied) in ducked)
            {
                try
                {
                    // Respect manual volume adjustments made while speech was playing.
                    if (Math.Abs(session.SimpleAudioVolume.Volume - applied) < 0.001f)
                        session.SimpleAudioVolume.Volume = original;
                }
                catch (COMException) { }
                finally { session.Dispose(); }
            }
            ducked.Clear();
        }
    }
}
