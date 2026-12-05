// SPDX-License-Identifier: AGPL-3.0-only
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CouchSubs.Core.Dubbing;

/// <summary>
/// Opt-in local game-scoped acoustic embeddings. No PCM is persisted.
/// All disk IO occurs in the isolated child, never on the audio callback.
/// </summary>
public sealed record SpeakerMemorySnapshot(Dictionary<string, float[]> Vectors, int NextAnonymous);

public sealed class GameSpeakerMemory(string directory)
{
    private sealed record Envelope(int Format, string Game, SpeakerMemorySnapshot Memory);
    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CouchSubs", "speaker-memory");
    public static string NormalizeGame(string? game)
    {
        var name = game?.Trim();
        if (string.IsNullOrWhiteSpace(name)) return "Genel";
        return name.Length > 120 ? name[..120] : name;
    }

    private string FileFor(string? game)
    {
        var safe = NormalizeGame(game).ToUpperInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(safe)));
        return Path.Combine(directory, hash + ".json");
    }

    public bool Load(string? game, HybridSpeakerRegistry registry, Action<string>? report = null)
    {
        return SpeakerProfileRecovery.Load(FileFor(game), path =>
        {
            if (new FileInfo(path).Length > 4_000_000)
                throw new InvalidDataException("Speaker memory is too large.");
            var value = JsonSerializer.Deserialize<Envelope>(File.ReadAllText(path));
            if (value is not { Format: 1, Memory: not null } ||
                !string.Equals(value.Game, NormalizeGame(game), StringComparison.OrdinalIgnoreCase) ||
                !registry.Restore(value.Memory))
                throw new InvalidDataException("Invalid speaker memory.");
            return value;
        }, status => report?.Invoke(status)) is not null;
    }

    public bool Save(string? game, HybridSpeakerRegistry registry, bool preservePrevious = true)
    {
        string? temp = null;
        try
        {
            var snapshot = registry.Snapshot();
            if (snapshot.Vectors.Count > HybridSpeakerRegistry.MaxEmbeddings) return false;
            Directory.CreateDirectory(directory);
            var path = FileFor(game);
            temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(
                new Envelope(1, NormalizeGame(game), snapshot)));
            SpeakerProfileRecovery.Commit(temp, path, preservePrevious);
            return true;
        }
        catch (Exception) { return false; }
        finally
        {
            if (temp is not null)
            {
                try { if (File.Exists(temp)) File.Delete(temp); }
                catch (Exception) { }
            }
        }
    }

    public void Delete(string? game)
    {
        try
        {
            var path = FileFor(game);
            File.Delete(path + ".previous");
            File.Delete(path);
        }
        catch (Exception) { }
    }
}
