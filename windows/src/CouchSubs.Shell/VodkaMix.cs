// SPDX-License-Identifier: AGPL-3.0-only
namespace CouchSubs.Shell;

public static class VodkaMix
{
    public static int Level(int value) => value is 10 or 20 or 35 or 100 ? value : 20;
    public static float Target(float original, int percent) => original * (Level(percent) / 100f);
    public static bool Unchanged(float current, float applied) => Math.Abs(current - applied) < .0001f;

    // Apply modest, constant gain to quiet clips only. Avoid compression and raising peaks above -1 dBFS.
    public static double Gain(float[] samples)
    {
        double power = 0, peak = 0;
        foreach (var sample in samples)
        {
            peak = Math.Max(peak, Math.Abs(sample));
            power += sample * sample;
        }
        if (power <= 0 || peak < .02) return 1;
        return Math.Clamp(Math.Min(.89 / peak, .13 / Math.Sqrt(power / samples.Length)), 1, 1.5);
    }
}
