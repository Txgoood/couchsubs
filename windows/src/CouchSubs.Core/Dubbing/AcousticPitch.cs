// SPDX-License-Identifier: AGPL-3.0-only
namespace CouchSubs.Core.Dubbing;

/// <summary>Conservative fundamental frequency estimate, not speaker identity or emotion.</summary>
public static class AcousticPitch
{
    public static float? Measure(ReadOnlySpan<float> pcm, int rate)
    {
        if (rate is < 8000 or > 48000 || pcm.Length < rate / 2) return null;
        var frame = rate / 25;
        var minLag = rate / 400;
        var maxLag = rate / 65;
        var pitches = new List<float>();
        var hop = Math.Max(frame, pcm.Length / 32);
        for (int start = 0; start + frame <= pcm.Length; start += hop)
        {
            var data = pcm.Slice(start, frame);
            double energy = 0, mean = 0;
            foreach (var x in data) mean += x;
            mean /= frame;
            foreach (var x in data) energy += (x - mean) * (x - mean);
            if (!double.IsFinite(energy) || energy / frame < .0001) continue;
            var scores = new double[maxLag + 2];
            for (int lag = minLag; lag <= maxLag; lag++)
            {
                double cross = 0, a = 0, b = 0;
                for (int i = 0; i < frame - lag; i += 2)
                {
                    var x = data[i] - mean; var y = data[i + lag] - mean;
                    cross += x * y; a += x * x; b += y * y;
                }
                scores[lag] = cross / Math.Max(1e-12, Math.Sqrt(a * b));
            }
            var best = scores.Max();
            if (best < .80) continue;
            for (int lag = minLag + 1; lag < maxLag; lag++)
                if (scores[lag] >= Math.Max(.80, best * .94) && scores[lag] >= scores[lag - 1] && scores[lag] >= scores[lag + 1])
                { pitches.Add((float)rate / lag); break; }
        }
        if (pitches.Count < 5) return null;
        return StableMedian(pitches);
    }

    public static float? StableMedian(IEnumerable<float> observations)
    {
        var values = observations.Where(hz => float.IsFinite(hz) && hz is >= 65 and <= 400).OrderBy(hz => hz).ToArray();
        if (values.Length < 5) return null;
        var middle = values[values.Length / 2];
        if (values.Count(hz => Math.Abs(Math.Log(hz / middle)) <= .20) < Math.Ceiling(values.Length * .8)) return null;
        return middle;
    }

    public static DubbingVoice? Choose(float hz, IEnumerable<KeyValuePair<DubbingVoice, float>> references)
    {
        if (!float.IsFinite(hz) || hz is < 65 or > 400) return null;
        var ranked = references.Where(p => float.IsFinite(p.Value) && p.Value is >= 65 and <= 400)
            .Select(p => (p.Key, Distance: Math.Abs(Math.Log(hz / p.Value)))).OrderBy(p => p.Distance).ToArray();
        if (ranked.Length == 0 || ranked[0].Distance > .25 ||
            (ranked.Length > 1 && ranked[1].Distance - ranked[0].Distance < .06)) return null;
        return ranked[0].Key;
    }
}
