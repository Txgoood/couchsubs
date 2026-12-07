// SPDX-License-Identifier: AGPL-3.0-only
namespace CouchSubs.Core.Dubbing;

/// <summary>A contiguous, explicitly labelled audio slice. The encoder keeps its fixed input shape.</summary>
public static class PxPlayEnrollmentWindow
{
    public const int MinimumSamples = 19200;
    public const int MinimumShortEnrollmentSamples = 12800;

    public static bool CanCollectShort(int samples, string? label) =>
        label is not null && samples >= MinimumShortEnrollmentSamples && samples < MinimumSamples;

    public static bool CanMatchShortLine(int samples) => samples >= MinimumSamples;

    public static bool CanEnroll(int count, bool complete, string? label) =>
        label is not null && (complete || count >= MinimumSamples);

    public static float[] Repeat(ReadOnlySpan<float> input, int length)
    {
        if (input.Length == 0 || length <= 0) return [];
        var output = new float[length];
        for (var offset = 0; offset < length; offset += input.Length)
            input[..Math.Min(input.Length, length - offset)].CopyTo(output.AsSpan(offset));
        return output;
    }
}
