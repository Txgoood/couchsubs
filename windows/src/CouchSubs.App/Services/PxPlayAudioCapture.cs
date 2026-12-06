// SPDX-License-Identifier: AGPL-3.0-only
using System.Diagnostics;
using System.Runtime.InteropServices;
using CouchSubs.Shell;

namespace CouchSubs.App.Services;

internal sealed class PxPlayAudioCapture : IPxPlayAudioCapture
{
    private const int Rate = 48000;
    private const int Channels = 2;

    public async Task CaptureAsync(Action<short[], int, int> receive, Action<string?> report, CancellationToken token)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348)) return;
        while (!token.IsCancellationRequested)
        {
            Process[] processes = [];
            try
            {
                processes = Process.GetProcessesByName("PXPlay");
                var visible = processes.Where(process => process.MainWindowHandle != IntPtr.Zero).ToArray();
                var target = visible.Length == 1 ? visible[0] : processes.Length == 1 ? processes[0] : null;
                if (target is null)
                    report(processes.Length == 0 ? "PXPlay ses yakalama: PXPlay bekleniyor."
                        : "PXPlay ses yakalama: birden çok süreç var. Tek oyun penceresi açık bırak.");
                else
                {
                    await CaptureProcessAsync(target, receive, token, () => report(null)).ConfigureAwait(false);
                    if (!token.IsCancellationRequested) report("PXPlay kapandı. Ses yakalama yeniden bağlanmayı bekliyor.");
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception error)
            {
                Trace.TraceWarning("PXPlay audio capture: {0}", error);
                report("PXPlay sesi yakalanamadı. Yeniden deneniyor. " + error.Message);
            }
            finally
            {
                foreach (var process in processes) process.Dispose();
            }
            await Task.Delay(1500, token).ConfigureAwait(false);
        }
    }

    internal static async Task CaptureProcessAsync(Process process, Action<short[], int, int> receive,
        CancellationToken token, Action? started = null, Action<short[], long>? timedReceive = null)
    {
        using var activation = new AudioActivation(process.Id);
        var audio = await activation.OpenAsync(token).ConfigureAwait(false);
        ICaptureClient? capture = null;
        try
        {
            if (process.HasExited) return;
            var format = new WaveFormat { Tag = 1, Channels = Channels, SamplesPerSecond = Rate,
                BytesPerSecond = Rate * Channels * 2, BlockAlign = Channels * 2, Bits = 16 };
            // Shared loopback with PCM conversion. This interface only includes the target process tree.
            audio.Initialize(0, 0x80020000, 0, 0, ref format, IntPtr.Zero);
            var captureId = typeof(ICaptureClient).GUID;
            audio.GetService(ref captureId, out var service);
            capture = (ICaptureClient)service;
            audio.Start();
            started?.Invoke();
            var packet = new short[Rate * Channels / 10];
            var used = 0;
            long packetStarted = 0;
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(20));
            while (!process.HasExited && await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                capture.GetNextPacketSize(out var pending);
                if (used != 0 && Environment.TickCount64 - packetStarted > 200) used = 0;
                while (pending != 0)
                {
                    token.ThrowIfCancellationRequested();
                    capture.GetBuffer(out var data, out var frames, out var flags, out _, out var timestamp);
                    try
                    {
                        if (timedReceive is not null)
                        {
                            // WASAPI QPC is in 100 ns units, like WGC SystemRelativeTime.
                            if (timestamp != 0 && (flags & 4) == 0 && frames > 0)
                            {
                                var samples = new short[frames * Channels];
                                if ((flags & 2) == 0) Marshal.Copy(data, samples, 0, samples.Length);
                                timedReceive(samples, checked((long)timestamp));
                            }
                        }
                        else
                        {
                            if ((flags & 1) != 0) used = 0; // discontinuity
                            for (var offset = 0; offset < frames * Channels;)
                            {
                                if (used == 0) packetStarted = Environment.TickCount64;
                                var length = Math.Min(packet.Length - used, frames * Channels - offset);
                                if ((flags & 2) != 0) Array.Clear(packet, used, length);
                                else Marshal.Copy(IntPtr.Add(data, offset * sizeof(short)), packet, used, length);
                                used += length;
                                offset += length;
                                if (used != packet.Length) continue;
                                receive(packet, Channels, Rate);
                                packet = new short[packet.Length];
                                used = 0;
                            }
                        }
                    }
                    finally { capture.ReleaseBuffer(frames); }
                    capture.GetNextPacketSize(out pending);
                }
            }
        }
        finally
        {
            try { audio.Stop(); }
            catch (COMException) { }
            if (capture is not null) Marshal.ReleaseComObject(capture);
            Marshal.ReleaseComObject(audio);
        }
    }

    // Windows owns a reference to the completion handler until activation finishes.
    // Keep the activation parameters alive across cancellation as well.
    private sealed class AudioActivation : IDisposable
    {
        private readonly IntPtr parameters = Marshal.AllocHGlobal(12);
        private readonly Completion completion = new();
        private IActivationOperation? operation;
        private bool started;
        private bool handedOff;

        public AudioActivation(int processId)
        {
            Marshal.WriteInt32(parameters, 0, 1); // AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK
            Marshal.WriteInt32(parameters, 4, processId);
            Marshal.WriteInt32(parameters, 8, 0); // INCLUDE_TARGET_PROCESS_TREE
        }

        public async Task<IAudioClient> OpenAsync(CancellationToken token)
        {
            var blob = new Variant { Type = 65, Blob = new Blob { Size = 12, Data = parameters } };
            var clientId = typeof(IAudioClient).GUID;
            Marshal.ThrowExceptionForHR(ActivateAudioInterfaceAsync("VAD\\Process_Loopback",
                ref clientId, ref blob, completion, out operation));
            started = true;
            var audio = await completion.Result.Task.WaitAsync(TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
            handedOff = true;
            return audio;
        }

        public void Dispose()
        {
            if (!started || handedOff)
                Release();
            else
                _ = ReleaseAfterCompletionAsync();
        }

        private async Task ReleaseAfterCompletionAsync()
        {
            try { Marshal.ReleaseComObject(await completion.Result.Task.ConfigureAwait(false)); }
            catch (Exception) { /* A cancelled activation can still report a native failure. */ }
            finally { Release(); }
        }

        private void Release()
        {
            if (operation is not null) Marshal.ReleaseComObject(operation);
            Marshal.FreeHGlobal(parameters);
        }
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class Completion : ICompletionHandler, IAgileObject
    {
        public TaskCompletionSource<IAudioClient> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int ActivateCompleted(IActivationOperation operation)
        {
            try
            {
                Marshal.ThrowExceptionForHR(operation.GetActivateResult(out var result, out var client));
                Marshal.ThrowExceptionForHR(result);
                Result.TrySetResult((IAudioClient)client);
            }
            catch (Exception error) { Result.TrySetException(error); }
            return 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob { public int Size; public IntPtr Data; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Variant { public ushort Type, Reserved1, Reserved2, Reserved3; public Blob Blob; }
    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct WaveFormat
    {
        public ushort Tag, Channels;
        public uint SamplesPerSecond, BytesPerSecond;
        public ushort BlockAlign, Bits, Extra;
    }

    [DllImport("Mmdevapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int ActivateAudioInterfaceAsync(string path, ref Guid iid, ref Variant parameters,
        ICompletionHandler completion, out IActivationOperation operation);

    [ComImport, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAgileObject { }
    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICompletionHandler
    {
        [PreserveSig] int ActivateCompleted(IActivationOperation operation);
    }
    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivationOperation
    {
        [PreserveSig] int GetActivateResult(out int result, [MarshalAs(UnmanagedType.IUnknown)] out object client);
    }
    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        void Initialize(int mode, uint flags, long duration, long periodicity, ref WaveFormat format, IntPtr session);
        void GetBufferSize(out uint frames);
        void GetStreamLatency(out long latency);
        void GetCurrentPadding(out uint frames);
        void IsFormatSupported(int mode, ref WaveFormat format, out IntPtr closestFormat);
        void GetMixFormat(out IntPtr format);
        void GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        void Start();
        void Stop();
        void Reset();
        void SetEventHandle(IntPtr handle);
        void GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }
    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICaptureClient
    {
        void GetBuffer(out IntPtr data, out int frames, out uint flags, out ulong devicePosition, out ulong timestamp);
        void ReleaseBuffer(int frames);
        void GetNextPacketSize(out int frames);
    }
}
