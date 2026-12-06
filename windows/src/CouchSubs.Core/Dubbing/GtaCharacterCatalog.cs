// SPDX-License-Identifier: AGPL-3.0-only
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace CouchSubs.Core.Dubbing;

public sealed record GtaCharacter(string Id, string Name, IReadOnlyList<string> Performers,
    string CreditsSection, IReadOnlyList<string>? Aliases, string? Note, Uri? ProfileUrl, Uri? SceneUrl)
{
    public bool Matches(string query)
    {
        var compare = System.Globalization.CultureInfo.InvariantCulture.CompareInfo;
        const System.Globalization.CompareOptions options =
            System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace;
        return GtaCharacterCatalog.MatchDialogueNickname(query) == GtaCharacterCatalog.VoiceKey(this) ||
            compare.IndexOf(Name, query, options) >= 0 ||
            Aliases?.Any(alias => compare.IndexOf(alias, query, options) >= 0) == true ||
            Performers.Any(performer => compare.IndexOf(performer, query, options) >= 0);
    }
}

/// <summary>Offline reference metadata. IDs are separate from the user's editable voice library.</summary>
public sealed record GtaCharacterCatalog(int SchemaVersion, string Game, Uri CreditsUrl, Uri DialogueUrl,
    IReadOnlyList<GtaCharacter> Characters)
{
    private static readonly Lazy<GtaCharacterCatalog> Catalog = new(Load);
    public static GtaCharacterCatalog Embedded => Catalog.Value;

    private static readonly Lazy<Dictionary<string, string?>> SpeakerNames = new(BuildSpeakerNames);

    private static Dictionary<string, string?> BuildSpeakerNames()
    {
        var result = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var character in Embedded.Characters)
        {
            var key = VoiceKey(character);
            foreach (var name in new[] { character.Name, key }.Concat(character.Aliases ?? []))
            {
                var normalized = NormalizeLabel(name);
                if (!result.TryAdd(normalized, key) && result[normalized] != key)
                    result[normalized] = null;
            }
        }
        return result;
    }

    public static string VoiceKey(GtaCharacter character) => character.Id switch
    {
        "jason-duval" => "JASON",
        "lucia-caminos" => "LUCIA",
        _ => VoiceCast.Key(character.Name),
    };

    // These intentionally use exact tokens, never the OCR/fuzzy alias matcher.
    public static string? MatchDialogueNickname(string? name) => name?.Trim().ToUpperInvariant() switch
    {
        "LU" => "LUCIA",
        "J" => "JASON",
        _ => null,
    };

    private static string NormalizeLabel(string name)
    {
        var text = name.ToUpperInvariant().Replace('’', '\'').Normalize(NormalizationForm.FormD);
        var letters = string.Concat(text.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));
        return string.Join(' ', letters.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    public static string? MatchSpeaker(string label, bool allowOcrCorrection = false)
    {
        if (string.IsNullOrWhiteSpace(label) || label.Length > 64) return null;
        if (MatchDialogueNickname(label) is { } nickname) return nickname;
        var name = NormalizeLabel(label);
        if (SpeakerNames.Value.TryGetValue(name, out var exact)) return exact;
        if (!allowOcrCorrection || name.Length < 5 || !name.All(c => char.IsLetter(c) || c == ' '))
            return null;
        var spaces = name.Count(c => c == ' ');
        string? match = null;
        foreach (var (known, key) in SpeakerNames.Value)
        {
            if (Math.Abs(known.Length - name.Length) > 1 ||
                known.Count(c => c == ' ') != spaces ||
                !VoiceCast.IsSimilarName(name, known)) continue;
            if (key is null || (match is not null && match != key)) return null;
            match = key;
        }
        return match;
    }

    private static GtaCharacterCatalog Load()
    {
        using var source = typeof(GtaCharacterCatalog).Assembly.GetManifestResourceStream("gta-vi-characters.json")
            ?? throw new InvalidOperationException("GTA VI character catalog is missing.");
        return JsonSerializer.Deserialize<GtaCharacterCatalog>(source, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            is { SchemaVersion: 1 } catalog ? catalog
            : throw new InvalidDataException("Unsupported GTA VI character catalog.");
    }
}
