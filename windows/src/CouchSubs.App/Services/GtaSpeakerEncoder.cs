// SPDX-License-Identifier: AGPL-3.0-only
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Diagnostics;
using CouchSubs.Core.Dubbing;
using CouchSubs.Translation;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SherpaOnnx;

namespace CouchSubs.App.Services;

/// <summary>The isolated process keeps a hot encoder and falls back to Sherpa CPU on provider or parity failure.</summary>
internal sealed class GtaSpeakerEncoder : IDisposable
{
    private readonly SpeakerEmbeddingExtractor cpu;
    private InferenceSession? directMl;
    private int parityChecks;
    private int slowWindows;
    public string? DirectMlAdapter { get; private set; }
    public int? DirectMlDeviceIndex { get; private set; }
    public float LastParityScore { get; private set; }
    public int Dimensions => cpu.Dim;
    public bool DirectMlRuntimeReady { get; private set; }
    public string Backend => directMl is not null && parityChecks >= 2 ? "DirectML" : "CPU";

    public GtaSpeakerEncoder(string absoluteModel, bool requestGpu)
    {
        if (!File.Exists(absoluteModel)) throw new FileNotFoundException("Ses modeli bulunamadı.", absoluteModel);
        var prior = Directory.GetCurrentDirectory();
        try
        {
            // The unmanaged reader opens a narrow path. Only the isolated process
            // changes directory, so model directories may contain arbitrary Unicode.
            Directory.SetCurrentDirectory(Path.GetDirectoryName(absoluteModel)!);
            cpu = new SpeakerEmbeddingExtractor(new SpeakerEmbeddingExtractorConfig
            { Model = Path.GetFileName(absoluteModel), NumThreads = 1, Debug = 0, Provider = "cpu" });
        }
        finally { Directory.SetCurrentDirectory(prior); }

        if (!requestGpu) return;
        try
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "speaker-gpu");
            var runtime = Path.Combine(folder, "onnxruntime-directml.dll");
            if (!File.Exists(runtime)) return;
            NativeLibrary.Load(Path.Combine(folder, "DirectML.dll"));
            var handle = NativeLibrary.Load(runtime);
            NativeLibrary.SetDllImportResolver(typeof(InferenceSession).Assembly, (name, _, _) =>
                name.Equals("onnxruntime", StringComparison.OrdinalIgnoreCase) ? handle : IntPtr.Zero);
            DirectMlRuntimeReady = true;
            var (index, adapter) = DxgiSpeakerAdapter.Preferred();
            var (session, gpu, _) = OptionalGpuSessionFactory.Open(absoluteModel, true, index);
            DirectMlAdapter = adapter;
            DirectMlDeviceIndex = index;
            if (gpu)
            {
                directMl = session;
                // Materialize the fixed two-second graph before the worker sends
                // its ready message. Its first real PCM packet has a shorter timeout.
                ExtractGpu(session, new float[32000]);
            }
            else session.Dispose();
        }
        catch (Exception error) when (error is DllNotFoundException or BadImageFormatException or
            InvalidOperationException or OnnxRuntimeException or EntryPointNotFoundException)
        { DisableGpu(); /* Native CPU recognition remains available when DirectML cannot start. */ }
    }

    public float[] Extract(float[] samples)
    {
        if (directMl is null) return ExtractCpu(samples);
        try
        {
            var start = Stopwatch.GetTimestamp();
            var gpu = ExtractGpu(directMl, samples);
            if (parityChecks >= 2)
            {
                slowWindows = Stopwatch.GetElapsedTime(start).TotalMilliseconds > 65
                    ? slowWindows + 1 : 0;
                if (slowWindows >= 2) DisableGpu();
                return gpu;
            }
            var expected = ExtractCpu(samples);
            var first = GtaReferenceSpeakerBank.Normalize(expected);
            var second = GtaReferenceSpeakerBank.Normalize(gpu);
            LastParityScore = first is null || second is null ? 0 : GtaReferenceSpeakerBank.Similarity(first, second);
            if (LastParityScore < 0.998f) DisableGpu();
            else parityChecks++;
            return expected;
        }
        catch (Exception error) when (error is OnnxRuntimeException or DllNotFoundException or InvalidOperationException or ArgumentException)
        {
            DisableGpu();
            return ExtractCpu(samples);
        }
    }

    private float[] ExtractCpu(float[] samples)
    {
        using var stream = cpu.CreateStream();
        stream.AcceptWaveform(16000, samples);
        stream.InputFinished();
        return cpu.IsReady(stream) ? cpu.Compute(stream) : [];
    }

    private static float[] ExtractGpu(InferenceSession session, float[] samples)
    {
        var metadata = session.ModelMetadata.CustomMetadataMap;
        var scale = metadata.GetValueOrDefault("normalize_samples") is "0" or "false" ? 32768f : 1f;
        var globalMean = metadata.GetValueOrDefault("feature_normalize_type") == "global-mean";
        var features = SpeakerFilterbank.Make(samples, scale, globalMean);
        var shape = new[] { 1, features.Length / 80, 80 };
        using var output = session.Run([NamedOnnxValue.CreateFromTensor("x", new DenseTensor<float>(features, shape))]);
        return output.First().AsTensor<float>().ToArray();
    }

    private void DisableGpu()
    {
        directMl?.Dispose();
        directMl = null;
    }

    public void Dispose()
    {
        DisableGpu();
        cpu.Dispose();
    }
}

/// <summary>80-band log-mel frontend aligned with the bundled model's Sherpa feature configuration.</summary>
internal static class SpeakerFilterbank
{
    private const int FrameSize = 400;
    private const int FftSize = 512;
    private const int Features = 80;
    private static readonly double[] Window = Enumerable.Range(0, FrameSize)
        .Select(i => Math.Pow(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (FrameSize - 1)), 0.85)).ToArray();
    private static readonly Complex[] Roots = Enumerable.Range(0, FftSize / 2)
        .Select(i => Complex.FromPolarCoordinates(1, -2 * Math.PI * i / FftSize)).ToArray();
    private static readonly (int Bin, double Weight)[][] Filters = BuildFilters();

    public static float[] Make(float[] samples, float scale, bool globalMean)
    {
        var frames = (samples.Length + 80) / 160;
        var features = new float[frames * Features];
        var time = new double[FrameSize];
        var fft = new Complex[FftSize];
        var power = new double[FftSize / 2];
        for (var frame = 0; frame < frames; frame++)
        {
            Array.Clear(fft);
            var start = frame * 160 - 120;
            double sum = 0;
            for (var i = 0; i < FrameSize; i++)
            {
                var index = start + i;
                if (index < 0) index = -index - 1;
                if (index >= samples.Length) index = 2 * samples.Length - index - 1;
                time[i] = samples[index] * scale;
                sum += time[i];
            }
            var average = sum / FrameSize;
            for (var i = 0; i < FrameSize; i++) time[i] -= average;
            for (var i = 0; i < FrameSize; i++)
                fft[i] = (time[i] - 0.97 * time[Math.Max(i - 1, 0)]) * Window[i];
            Transform(fft);
            for (var i = 0; i < power.Length; i++)
                power[i] = fft[i].Real * fft[i].Real + fft[i].Imaginary * fft[i].Imaginary;
            for (var band = 0; band < Features; band++)
            {
                double energy = 0;
                foreach (var (bin, weight) in Filters[band]) energy += power[bin] * weight;
                features[frame * Features + band] = (float)Math.Log(Math.Max(energy, 1.1920928955078125e-7));
            }
        }
        if (globalMean)
        {
            for (var band = 0; band < Features; band++)
            {
                float sum = 0;
                for (var frame = 0; frame < frames; frame++) sum += features[frame * Features + band];
                for (var frame = 0; frame < frames; frame++) features[frame * Features + band] -= sum / frames;
            }
        }
        return features;
    }

    private static (int Bin, double Weight)[][] BuildFilters()
    {
        static double Mel(double hz) => 1127 * Math.Log(1 + hz / 700);
        var min = Mel(20);
        var step = (Mel(7600) - min) / (Features + 1);
        return Enumerable.Range(0, Features).Select(band =>
        {
            var center = min + (band + 1) * step;
            return Enumerable.Range(0, FftSize / 2)
                .Select(bin => (Bin: bin, Weight: 1 - Math.Abs(Mel(bin * (16000d / FftSize)) - center) / step))
                .Where(item => item.Weight > 0).ToArray();
        }).ToArray();
    }

    private static void Transform(Complex[] x)
    {
        for (int i = 1, j = 0; i < x.Length; i++)
        {
            var bit = x.Length >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) (x[i], x[j]) = (x[j], x[i]);
        }
        for (var size = 2; size <= x.Length; size *= 2)
        {
            var half = size / 2;
            var step = x.Length / size;
            for (var start = 0; start < x.Length; start += size)
                for (var j = 0; j < half; j++)
                {
                    var even = x[start + j];
                    var odd = x[start + j + half] * Roots[j * step];
                    x[start + j] = even + odd;
                    x[start + j + half] = even - odd;
                }
        }
    }
}
