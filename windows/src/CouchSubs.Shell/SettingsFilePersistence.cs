// SPDX-License-Identifier: AGPL-3.0-only
using CouchSubs.Core.Dubbing;
using System.IO;
using System.Text.Json;

namespace CouchSubs.Shell;

/// <summary>
/// Crash-safe Windows settings persistence. User game casts and keyboard
/// preferences are never overwritten in-place by a partially written JSON file.
/// The .bak file remains at the same location for recovery.
/// </summary>
public static class SettingsFilePersistence
{
    public static UserSettings Load(string path)
    {
        if (TryRead(path, out var primary)) return primary!;
        if (TryRead(path + ".bak", out var backup)) return backup!;
        return new UserSettings();
    }

    public static void Save(string path, UserSettings settings)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))
            ?? throw new IOException("Cannot determine settings directory.");
        Directory.CreateDirectory(directory);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var json = JsonSerializer.Serialize(settings);
            // Serialize first and flush before touching the existing settings.
            using (var stream = new FileStream(temporary, FileMode.CreateNew,
                       FileAccess.Write, FileShare.None, bufferSize: 16384))
            using (var writer = new StreamWriter(stream, new System.Text.UTF8Encoding(false)))
            {
                writer.Write(json);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(path))
            {
                // Old valid settings are backed up atomically on successful swap.
                // If the old primary was damaged, preserve any VALID backup.
                if (TryRead(path, out _))
                    File.Replace(temporary, path, path + ".bak", ignoreMetadataErrors: true);
                else
                    File.Replace(temporary, path, path + ".damaged-" + Guid.NewGuid().ToString("N"), ignoreMetadataErrors: true);
            }
            else
                File.Move(temporary, path);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static bool ValidGames(Dictionary<string, VoiceCast>? games) =>
        games is not null && games.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() == games.Count &&
        games.All(pair => !string.IsNullOrWhiteSpace(pair.Key) && ValidCast(pair.Value));

    private static bool ValidCast(VoiceCast? cast) =>
        cast is { Assignments: not null, Groups: not null, SuggestedNames: not null,
            LockedVoices: not null, AcousticMatchedVoices: not null, Aliases: not null, RemovedNames: not null,
            AddedAt: not null, LastSpokenAt: not null } &&
        Pronunciation.Valid(cast.Pronunciations) &&
        cast.SuggestedNames.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() == cast.SuggestedNames.Count &&
        cast.Aliases.Values.All(value => !string.IsNullOrWhiteSpace(value)) &&
        cast.Assignments.Values.All(voice => Enum.IsDefined(voice)) &&
        cast.Groups.Values.All(group => Enum.IsDefined(group)) &&
        Enum.IsDefined(cast.Narrator) && Enum.IsDefined(cast.Partner);

    private static bool TryRead(string path, out UserSettings? value)
    {
        value = null;
        try
        {
            if (!File.Exists(path)) return false;
            value = JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(path));
            return value is { Region: not null, Style: not null, Dubbing: { } dubbing } &&
                !string.IsNullOrWhiteSpace(value.SourceLanguage) && !string.IsNullOrWhiteSpace(value.TargetLanguage) &&
                Enum.IsDefined(value.Source) && Enum.IsDefined(dubbing.Output) && Enum.IsDefined(dubbing.Engine) &&
                Enum.IsDefined(dubbing.EmotionMode) && Enum.IsDefined(dubbing.AtmosphereMode) &&
                Enum.IsDefined(dubbing.SpeechDetection) && !string.IsNullOrWhiteSpace(dubbing.ActiveGame) &&
                dubbing.DeletedGameLibraries is not null && ValidCast(dubbing.Cast) &&
                ValidGames(dubbing.GameCasts) && ValidGames(dubbing.GtaCatalogLegacyCasts);
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
