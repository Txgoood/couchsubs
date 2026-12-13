// SPDX-License-Identifier: AGPL-3.0-only
namespace CouchSubs.Core.Dubbing;

/// <summary>Conservative DirectML parity and speed gate. A failed comparison permanently
/// falls back for this worker session. First invocation may include graph compilation.</summary>
public sealed class EmotionGpuPolicy
{
    private int compared, sinceComparison, slow;
    public bool Approved => compared >= 3 && !Failed;
    public bool Failed { get; private set; }
    public bool NeedsComparison => !Approved || sinceComparison >= 12;
    public bool Compare(float[] cpu, float[] gpu, OriginalEmotionResult? a, OriginalEmotionResult? b,
        double cpuMs, double gpuMs)
    {
        if (Failed) return false;
        if (cpu.Length != gpu.Length || cpu.Length < 2 || cpu.Any(v => !float.IsFinite(v)) ||
            gpu.Any(v => !float.IsFinite(v)) || !double.IsFinite(cpuMs) || !double.IsFinite(gpuMs) ||
            cpuMs <= 0 || gpuMs <= 0 || (a is null) != (b is null) ||
            (a is not null && b is not null && a.Emotion != b.Emotion))
            return Reject();
        static double[] Probabilities(float[] x)
        {
            var peak = x.Max(); var p = x.Select(v => Math.Exp(v - peak)).ToArray();
            var sum = p.Sum(); return p.Select(v => v / sum).ToArray();
        }
        var p = Probabilities(cpu); var q = Probabilities(gpu);
        if (Array.IndexOf(p, p.Max()) != Array.IndexOf(q, q.Max()) ||
            p.Zip(q, (x,y) => Math.Abs(x-y)).Max() > .03)
            return Reject();
        // Allow graph compilation on first comparison; require meaningful speed thereafter.
        if (compared > 0 && (gpuMs > 450 || gpuMs >= cpuMs * .9)) return Reject();
        compared++; sinceComparison = 0; slow = 0;
        return true;
    }
    public bool ObserveGpu(double ms)
    {
        if (!Approved || !double.IsFinite(ms) || ms <= 0) return Reject();
        sinceComparison++;
        slow = ms > 450 ? slow + 1 : 0;
        return slow < 2 || Reject();
    }
    private bool Reject() { Failed = true; return false; }
}
