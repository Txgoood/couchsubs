// SPDX-License-Identifier: AGPL-3.0-only
using System.Security.Cryptography;
using System.Text;

namespace CouchSubs.Core.Dubbing;

// Store the raw reference voice. Rate, volume and emotion envelopes are applied afterwards.
public sealed class DialogueClips(string root)
{
    public static string DefaultRoot => Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), "CouchSubs", "dialogue-v1");
    private const int MaxClip = 768000;
    private long hits, writes;
    public long Hits => Interlocked.Read(ref hits);
    public long Writes => Interlocked.Read(ref writes);
    public static string Key(string text, string voice) => Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(DubbingModel.Revision + "\n" + voice + "\n" + text)));
    private string FileFor(string key) => Path.Combine(root, key[..2], key + ".wav");

    public SpeechAudio? Read(string text, string voice)
    {
        try
        {
            var file = new FileInfo(FileFor(Key(text, voice)));
            if (!file.Exists || file.Length is < 46 or > MaxClip) return null;
            var bytes = File.ReadAllBytes(file.FullName);
            if (BitConverter.ToInt32(bytes, 40) != bytes.Length - 44) return null;
            var audio = SpeechAudio.FromWav(bytes);
            if (audio.SampleRate != 24000 || audio.Samples.Length == 0) return null;
            Interlocked.Increment(ref hits);
            return audio;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or OverflowException or FormatException) { return null; }
    }

    public void Save(string text, string voice, SpeechAudio audio)
    {
        if (audio.SampleRate != 24000 || audio.Samples.Length is < 1 or > (MaxClip - 44) / 2) return;
        var path = FileFor(Key(text, voice));
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var dir = Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            // Bounded shards avoid a full library scan on the playback path.
            var files = dir.GetFiles("*.wav");
            if (files.Length >= 128 || files.Sum(f => f.Length) >= 8L * 1024 * 1024)
            {
                var oldest = files.Where(f => f.Name.Length == 68 && f.Name[..64].All(Uri.IsHexDigit))
                    .MinBy(f => f.LastWriteTimeUtc);
                if (oldest is null) return;
                oldest.Delete();
            }
            File.WriteAllBytes(tmp, audio.ToWav());
            File.Move(tmp, path, true);
            Interlocked.Increment(ref writes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        finally { try { File.Delete(tmp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } }
    }
}
