// SPDX-License-Identifier: AGPL-3.0-only

using CouchSubs.Core.Dubbing;
using System.Text.Json;

namespace CouchSubs.Shell;

/// <summary>
/// Oyun değişiminde eski karakterleri korur. Ses dosyaları çoğaltılmaz:
/// her karakter yerel havuzdaki bir ses profiline işaret eder.
/// </summary>
public static class GameCastLibrary
{
    public const string DefaultGame = "Genel";

    public static string Normalize(string? game)
    {
        var title = (game ?? "").Trim();
        if (title.Length == 0) return DefaultGame;
        return title.Length > 80 ? title[..80] : title;
    }


    // Only voice mapping metadata is archived. Shared voice-model downloads and
    // transient PCM/ONNX samples are not copied into each game profile.
    public const int BackupSchema = 1;
    public sealed record GameBackup(int Schema, string Game, VoiceCast Cast, DateTimeOffset ExportedAtUtc);

    private static VoiceCast? ArchivedCast(DubbingSettings settings, string game) =>
        settings.GameCasts.FirstOrDefault(entry =>
            string.Equals(entry.Key, game, StringComparison.OrdinalIgnoreCase)).Value;

    public static string ExportJson(DubbingSettings settings, string game)
    {
        game = Normalize(game);
        var source = string.Equals(settings.ActiveGame, game, StringComparison.OrdinalIgnoreCase)
            ? settings.Cast : ArchivedCast(settings, game)
                ?? throw new InvalidOperationException("Oyun kütüphanesi bulunamadı.");
        return JsonSerializer.Serialize(new GameBackup(BackupSchema, game, source.Copy(),
            DateTimeOffset.UtcNow), new JsonSerializerOptions { WriteIndented = true });
    }

    private static bool ValidName(string? name) => !string.IsNullOrWhiteSpace(name) && name.Length <= 64;

    /// <summary>Import a versioned JSON backup. Existing games are never replaced implicitly.</summary>
    public static DubbingSettings ImportJson(DubbingSettings settings, string json, bool overwrite)
    {
        if (json.Length > 2_000_000) throw new InvalidDataException("Yedek dosyası çok büyük.");
        GameBackup backup;
        try { backup = JsonSerializer.Deserialize<GameBackup>(json)
                 ?? throw new InvalidDataException("Boş yedek."); }
        catch (JsonException error) { throw new InvalidDataException("Geçersiz kütüphane JSON dosyası.", error); }

        if (backup.Schema != BackupSchema || backup.Game is null ||
            backup.Game.Length is 0 or > 80 || backup.Game != Normalize(backup.Game) ||
            backup.Cast is null)
            throw new InvalidDataException("Desteklenmeyen veya bozuk kütüphane yedeği.");

        var cast = backup.Cast;
        static bool InvalidVoice(DubbingVoice? voice) => voice.HasValue && !Enum.IsDefined(voice.Value);
        if (!Pronunciation.Valid(cast.Pronunciations) || cast.Assignments is null || cast.Groups is null ||
            cast.SuggestedNames is null || cast.Aliases is null || cast.RemovedNames is null ||
            cast.AddedAt is null || cast.LastSpokenAt is null || cast.LockedVoices is null ||
            cast.AcousticMatchedVoices is null ||
            cast.AcousticMatchedVoices.Any(name => !ValidName(name) || !cast.Assignments.ContainsKey(name)) ||
            InvalidVoice(cast.MaleNpcVoice) || InvalidVoice(cast.FemaleNpcVoice) || InvalidVoice(cast.UnknownNpcVoice) ||
            cast.SuggestedNames.Keys.Any(name => !ValidName(name)) ||
            cast.SuggestedNames.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != cast.SuggestedNames.Count ||
            cast.AddedAt.Keys.Concat(cast.LastSpokenAt.Keys).Any(name => !ValidName(name)) ||
            cast.LockedVoices.Any(name => !ValidName(name) || !cast.Assignments.ContainsKey(name)) ||
            cast.Aliases.Any(pair => !ValidName(pair.Key) || !ValidName(pair.Value) ||
                cast.Assignments.ContainsKey(pair.Key) ||
                !(cast.Assignments.ContainsKey(pair.Value) || cast.RemovedNames.Contains(pair.Value))) ||
            cast.RemovedNames.Any(name => !ValidName(name) || cast.Assignments.ContainsKey(name)) ||
            !Enum.IsDefined(cast.Narrator) || !Enum.IsDefined(cast.Partner) ||
            cast.Assignments.Any(pair => string.IsNullOrWhiteSpace(pair.Key) ||
                pair.Key.Length > 64 || !Enum.IsDefined(pair.Value)) ||
            cast.Groups.Any(pair => string.IsNullOrWhiteSpace(pair.Key) ||
                pair.Key.Length > 64 || !Enum.IsDefined(pair.Value)))
            throw new InvalidDataException("Yedek karakter listesi veya ses değerleri geçersiz.");

        var name = backup.Game;
        var current = string.Equals(settings.ActiveGame, name, StringComparison.OrdinalIgnoreCase);
        var present = current || ArchivedCast(settings, name) is not null;
        if (present && !overwrite)
            throw new InvalidOperationException("Bu oyunun kütüphanesi zaten mevcut; üzerine yazma onayı gerekir.");

        var copies = new Dictionary<string, VoiceCast>(settings.GameCasts, StringComparer.OrdinalIgnoreCase)
        {
            [name] = cast.Copy()
        };
        var restored = settings with
        {
            Cast = current ? cast.Copy() : settings.Cast,
            GameCasts = copies,
            DeletedGameLibraries = settings.DeletedGameLibraries
                .Where(game => !string.Equals(game, name, StringComparison.OrdinalIgnoreCase)).ToArray()
        };
        return current ? InitializeGtaCatalog(restored) : restored;
    }

    /// <summary>Delete one game's mapping, never delete global voices or translation models.</summary>
    public static DubbingSettings Delete(DubbingSettings settings, string game)
    {
        game = Normalize(game);
        if (string.Equals(game, DefaultGame, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Genel profili silinemez.");
        var active = string.Equals(settings.ActiveGame, game, StringComparison.OrdinalIgnoreCase);
        if (!active && ArchivedCast(settings, game) is null)
            throw new InvalidOperationException("Silinecek oyun bulunamadı.");

        var copies = new Dictionary<string, VoiceCast>(settings.GameCasts, StringComparer.OrdinalIgnoreCase);
        copies.Remove(game);
        settings = settings with
        {
            DeletedGameLibraries = [.. settings.DeletedGameLibraries, game],
            DirectTurkishCaptionGames = (settings.DirectTurkishCaptionGames ?? [])
                .Where(name => !string.Equals(name, game, StringComparison.OrdinalIgnoreCase)).ToArray()
        };
        if (!active) return settings with { GameCasts = copies };

        var fallback = copies.TryGetValue(DefaultGame, out var generic)
            ? generic.Copy() : new VoiceCast();
        // Do not call Switch: Switch intentionally saves the outgoing game.
        return settings with { ActiveGame = DefaultGame, Cast = fallback, GameCasts = copies };
    }

    public static IReadOnlyList<string> Games(DubbingSettings settings)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            DefaultGame,
            Normalize(settings.ActiveGame)
        };
        foreach (var title in settings.GameCasts.Keys)
            names.Add(Normalize(title));
        return names.OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    public static DubbingSettings Switch(DubbingSettings settings, string? game)
    {
        var target = Normalize(game);
        var current = Normalize(settings.ActiveGame);
        if (string.Equals(target, current, StringComparison.OrdinalIgnoreCase)) return settings;
        var saved = new Dictionary<string, VoiceCast>(settings.GameCasts, StringComparer.OrdinalIgnoreCase)
        {
            [current] = settings.Cast.Copy()
        };
        var next = saved.TryGetValue(target, out var cast) ? cast.Copy() : new VoiceCast
        {
            Narrator = settings.Cast.Narrator,
            Partner = settings.Cast.Partner,
            MaleNpcVoice = settings.Cast.MaleNpcVoice,
            FemaleNpcVoice = settings.Cast.FemaleNpcVoice,
            UnknownNpcVoice = settings.Cast.UnknownNpcVoice,
        };
        return InitializeGtaCatalog(settings with { ActiveGame = target, Cast = next, GameCasts = saved });
    }

    public static DubbingSettings InitializeGtaCatalog(DubbingSettings settings)
    {
        if (GameTitleDetector.Detect(settings.ActiveGame) != "GTA 6" || settings.Cast.UsesGtaCatalog)
            return settings;

        var games = new Dictionary<string, VoiceCast>(settings.GameCasts, StringComparer.OrdinalIgnoreCase);
        var legacy = new Dictionary<string, VoiceCast>(settings.GtaCatalogLegacyCasts, StringComparer.OrdinalIgnoreCase);
        if (settings.Cast.Assignments.Count > 0 || settings.Cast.SuggestedNames.Count > 0)
            legacy.TryAdd(Normalize(settings.ActiveGame), settings.Cast.Copy());
        var cast = VoiceCast.CreateGtaCatalogCast();
        cast.Pronunciations = new(settings.Cast.Pronunciations, StringComparer.OrdinalIgnoreCase);
        games[Normalize(settings.ActiveGame)] = cast.Copy();
        return settings with { Cast = cast, GameCasts = games, GtaCatalogLegacyCasts = legacy };
    }

    public static DubbingSettings SaveCurrent(DubbingSettings settings)
    {
        var saved = new Dictionary<string, VoiceCast>(settings.GameCasts, StringComparer.OrdinalIgnoreCase)
        {
            [Normalize(settings.ActiveGame)] = settings.Cast.Copy()
        };
        return settings with { GameCasts = saved };
    }
}
