// SPDX-License-Identifier: AGPL-3.0-only
using CouchSubs.Core.Dubbing;

namespace CouchSubs.Shell;

internal static class CaptionTempo
{
    // Age is measured from the first observation, including TTS and wait time.
    public static double Rate(double requested, long ageMs, bool following, bool crowded)
    {
        double catchUp = crowded ? 1.24 : following ? (ageMs > 550 ? 1.20 : 1.10)
            : ageMs >= 1100 ? 1.15 : ageMs >= 600 ? 1.08 : 1;
        return Math.Clamp(Math.Max(requested, catchUp), 1, 1.24);
    }

    // Long turns often start before OCR sees the next subtitle. Leave room
    // for the next speaker without changing short, on-time replies.
    public static double DialogueRate(double requested, double seconds, long ageMs, bool following, bool crowded)
    {
        var rate = Rate(requested, ageMs, following, crowded);
        if (seconds < .75) return rate;
        if (following || crowded) return Math.Max(rate, ageMs >= 500 ? 1.24 : 1.16);
        if (ageMs >= 1000) return Math.Max(rate, 1.22);
        if (seconds >= 1.8) return Math.Max(rate, ageMs >= 400 ? 1.16 : 1.08);
        return ageMs >= 450 ? Math.Max(rate, 1.10) : rate;
    }

    // Waveform similarity overlap-add. Seek the closest phase match near each
    // analysis position, keeping the sample rate and the end of the utterance.
    public static SpeechAudio Fit(SpeechAudio audio, double rate)
    {
        if (rate <= 1.005 || audio.Duration < .25 || audio.SampleRate < 8000) return audio;
        var x = audio.Samples;
        var span = audio.SampleRate / 100;
        int hop = span * 2;
        var y = new float[(int)Math.Round(x.Length / Math.Min(1.24, rate))];
        Array.Copy(x, y, hop + span);
        for (int pos = hop; pos + span < y.Length; pos += hop)
        {
            int size = Math.Min(hop + span, y.Length - pos);
            int center = Math.Min(x.Length - size, (int)Math.Round(pos * rate));
            int best = center;
            double bestScore = double.NegativeInfinity;
            int radius = span * 3 / 4;
            if (pos + size == y.Length) best = x.Length - size;
            else
            {
                for (int start = Math.Max(0, center - radius); start <= Math.Min(x.Length - size, center + radius); start++)
                {
                    double dot = 0, energy = 1e-9;
                    for (int k = 0; k < span; k += 3)
                    {
                        var sample = x[start + k];
                        dot += sample * y[pos + k];
                        energy += sample * sample;
                    }
                    double score = dot / Math.Sqrt(energy) - Math.Abs(start - center) * .000001;
                    if (score > bestScore) { bestScore = score; best = start; }
                }
            }
            for (int i = 0; i < span; i++)
            {
                float blend = (i + 1f) / span;
                y[pos + i] += blend * (x[best + i] - y[pos + i]);
            }
            Array.Copy(x, best + span, y, pos + span, size - span);
            if (pos + size == y.Length) break;
        }
        return new SpeechAudio(y, audio.SampleRate).SoftEdges(4);
    }
}
