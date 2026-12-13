// SPDX-License-Identifier: AGPL-3.0-only
using System.Diagnostics;
using CouchSubs.Core.Dubbing;

// Hardware-free real-time render simulation. No network or microphone access.
var seconds = args.Length == 0 ? 7200 : int.Parse(args.Single());
if (seconds < 1 || seconds > 86400) throw new ArgumentOutOfRangeException(nameof(seconds));
var timer = Stopwatch.StartNew();
var ring = new GameAudioBuffer(9600);
var envelope = new AtmosphereMixEnvelope();
var modes = Enum.GetValues<AtmosphereMixMode>();
var pcm = new short[960];
var output = new float[pcm.Length];
var random = new Random(227);
int slow = 0;
for (int block = 0; block < seconds * 100; ++block)
{
    random.NextBytes(System.Runtime.InteropServices.MemoryMarshal.AsBytes(pcm.AsSpan()));
    long start = Stopwatch.GetTimestamp();
    ring.WritePcm16(pcm);
    ring.Read(output);
    float voice = block % 300 < 120 ? .4f : 0;
    for (int i = 0; i < output.Length; i += 2)
    {
        if (output[i] != pcm[i] / 32768f || output[i+1] != pcm[i+1] / 32768f)
            throw new InvalidDataException($"PCM mismatch at {block}");
        var pair = envelope.Step(output[i], output[i+1], voice, voice, .5f,
            block % 500 < 75 ? 0 : 1, modes[(block / 500) % modes.Length]);
        if (!(Math.Abs(pair.Left) <= 1 && Math.Abs(pair.Right) <= 1))
            throw new InvalidDataException($"Non-finite or clipped output at {block}");
    }
    if (Stopwatch.GetElapsedTime(start).TotalMilliseconds > 10) slow++;
    long wait = (block + 1) * 10L - timer.ElapsedMilliseconds;
    if (wait > 0) Thread.Sleep((int)wait);
    if ((block + 1) % 6000 == 0 || block + 1 == seconds * 100)
        Console.WriteLine($"{DateTime.UtcNow:O} elapsed={timer.ElapsedMilliseconds}ms blocks={block+1} slow={slow} heap={GC.GetTotalMemory(false)} rss={Environment.WorkingSet} {ring.Statistics}");
}
if (ring.Statistics is not { DroppedSamples: 0, UnderrunSamples: 0, BufferedSamples: 0 })
    throw new InvalidDataException("Buffer accounting mismatch");
Console.WriteLine("PASS");
