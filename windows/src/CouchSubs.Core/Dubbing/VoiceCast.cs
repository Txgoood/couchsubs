// SPDX-License-Identifier: AGPL-3.0-only

using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;

namespace CouchSubs.Core.Dubbing;

/// <summary>Dublaj sesleri: Pocket TTS Turkish'in hazır sesleri (yapay, gerçek kişi değil).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DubbingVoice>))]
public enum DubbingVoice { Female1, Female2, Female3, Male1, Male2, Male3, Female4, Female5, Female6, Male4, Male5, Male6, Female7, Female8, Female9, Female10, Female11, Female12, Male7, Male8, Male9, Male10, Male11, Male12 }

public enum VoiceGender { Female, Male }

/// <summary>Karakter düzenleme grubu. Ses üretici sayısını veya karakter havuzunu sınırlamaz.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CharacterGroup>))]
public enum CharacterGroup { Unknown, Male, Female, Child, Creature, Narrator }

public static class DubbingVoices
{
    public static readonly DubbingVoice[] All = Enum.GetValues<DubbingVoice>();
    public static readonly DubbingVoice[] References = [DubbingVoice.Female1, DubbingVoice.Female2, DubbingVoice.Female3,
        DubbingVoice.Male1, DubbingVoice.Male2, DubbingVoice.Male3];

    // Variants reuse the installed references and gently change the generated voice.
    public static DubbingVoice Reference(this DubbingVoice voice) => voice switch
    {
        DubbingVoice.Female4 => DubbingVoice.Female1,
        DubbingVoice.Female5 => DubbingVoice.Female2,
        DubbingVoice.Female6 => DubbingVoice.Female3,
        DubbingVoice.Male4 => DubbingVoice.Male1,
        DubbingVoice.Male5 => DubbingVoice.Male2,
        DubbingVoice.Male6 => DubbingVoice.Male3,
        DubbingVoice.Female7 or DubbingVoice.Female10 => DubbingVoice.Female1,
        DubbingVoice.Female8 or DubbingVoice.Female11 => DubbingVoice.Female2,
        DubbingVoice.Female9 or DubbingVoice.Female12 => DubbingVoice.Female3,
        DubbingVoice.Male7 or DubbingVoice.Male10 => DubbingVoice.Male1,
        DubbingVoice.Male8 or DubbingVoice.Male11 => DubbingVoice.Male2,
        DubbingVoice.Male9 or DubbingVoice.Male12 => DubbingVoice.Male3,
        _ => voice,
    };

    public static double PlaybackRate(this DubbingVoice voice) => voice switch
    {
        DubbingVoice.Female4 or DubbingVoice.Male4 => 1.09,
        DubbingVoice.Female5 or DubbingVoice.Male5 => 0.91,
        DubbingVoice.Female6 or DubbingVoice.Male6 => 0.94,
        DubbingVoice.Female7 or DubbingVoice.Male7 => 0.92,
        DubbingVoice.Female8 or DubbingVoice.Male8 => 1.09,
        DubbingVoice.Female9 or DubbingVoice.Male9 => 1.08,
        DubbingVoice.Female10 or DubbingVoice.Male10 => 1.15,
        DubbingVoice.Female11 or DubbingVoice.Male11 => 0.85,
        DubbingVoice.Female12 or DubbingVoice.Male12 => 1.15,
        _ => 1,
    };

    /// <summary>Modeldeki dosya adı ("female_1").</summary>
    public static string FileName(this DubbingVoice voice) => voice.Reference() switch
    {
        DubbingVoice.Female1 => "female_1",
        DubbingVoice.Female2 => "female_2",
        DubbingVoice.Female3 => "female_3",
        DubbingVoice.Male1 => "male_1",
        DubbingVoice.Male2 => "male_2",
        _ => "male_3",
    };

    public static VoiceGender Gender(this DubbingVoice voice) =>
        voice.Reference() is DubbingVoice.Female1 or DubbingVoice.Female2 or DubbingVoice.Female3 ? VoiceGender.Female : VoiceGender.Male;
}

/// <summary>
/// Karakterlere ses dağıtır (Mac: VoiceCast.swift). Her konuşmacı adı kalıcı olarak bir sese bağlanır; etiketsiz
/// satırlar anlatıcı sesiyle, tireyle değişen konuşmalar iki ses arasında sırayla okunur.
/// </summary>
public sealed class VoiceCast
{
    /// <summary>Adın büyük harfli biçimi → ses. Ayarlardan değiştirilebilir.</summary>
    public Dictionary<string, string> Pronunciations { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, DubbingVoice> Assignments { get; init; } = new(StringComparer.Ordinal);
    public HashSet<string> LockedVoices { get; init; } = new(StringComparer.Ordinal);
    public HashSet<string> AcousticMatchedVoices { get; init; } = new(StringComparer.Ordinal);
    public bool IsVoiceLocked(string name) => LockedVoices.Contains(SpeakerKey(name));
    public void SetVoiceLocked(string name, bool locked)
    {
        var key = SpeakerKey(name);
        if (locked && Assignments.ContainsKey(key)) LockedVoices.Add(key);
        else LockedVoices.Remove(key);
    }
    /// <summary>Karakterin düzenleme grubu; modelin sesini değiştirmez, kullanıcı isterse ayarlar.</summary>
    public Dictionary<string, CharacterGroup> Groups { get; init; } = new(StringComparer.Ordinal);
    /// <summary>Unconfirmed names heard in dialogue (NOT a mapping to whoever is speaking).</summary>
    public Dictionary<string, int> SuggestedNames { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Aliases { get; init; } = new(StringComparer.Ordinal);
    public HashSet<string> RemovedNames { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, DateTimeOffset> AddedAt { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, DateTimeOffset> LastSpokenAt { get; init; } = new(StringComparer.Ordinal);
    public DubbingVoice Narrator { get; set; } = DubbingVoice.Male1;
    /// <summary>Tireli konuşmada sıradaki kişinin sesi.</summary>
    public DubbingVoice Partner { get; set; } = DubbingVoice.Female1;
    public DubbingVoice? MaleNpcVoice { get; set; }
    public DubbingVoice? FemaleNpcVoice { get; set; }
    public DubbingVoice? UnknownNpcVoice { get; set; }
    public bool UsesGtaCatalog { get; init; }
    [JsonIgnore] public bool ReserveGtaLeadVoices { get; init; }

    // Etiketsiz repliklerde sadece açık diyalog tiresi varsa dönüşümlü ses verilir.
    // İlk tireli konuşma anlatıcıdan başlar.
    private bool _lastWasPartner = true;

    public static string Key(string name) => name.Trim().ToUpperInvariant();

    public static bool IsMandyAlias(string name) => Key(name).TrimEnd('•', '.', ' ') is
        "MANDV" or "MAPDY" or "MÄH'DY" or "MÄH’DY" or "MÅÖDY";

    // Repair legacy OCR aliases in the GTA profile once. Keep an explicitly
    // grouped character or an already suitable canonical voice.
    public bool ConsolidateMandyAliases()
    {
        var aliases = Assignments.Keys.Concat(Groups.Keys).Concat(SuggestedNames.Keys)
            .Where(IsMandyAlias).Distinct(StringComparer.Ordinal).ToArray();
        if (aliases.Length == 0) return false;
        const string name = "MANDY";
        if (!Groups.ContainsKey(name) && (!Assignments.TryGetValue(name, out var current) ||
            current.Gender() != VoiceGender.Female))
        {
            Assignments[name] = aliases.Select(alias => Assignments.TryGetValue(alias, out var voice)
                ? (DubbingVoice?)voice : null).FirstOrDefault(voice => voice?.Gender() == VoiceGender.Female)
                ?? FemaleNpcVoice ?? ChooseVoice(CharacterGroup.Female);
        }
        foreach (var alias in aliases)
        {
            Assignments.Remove(alias);
            Groups.Remove(alias);
            SuggestedNames.Remove(alias);
        }
        return true;
    }

    public static CharacterGroup? GenericSpeakerGroup(string name)
    {
        var label = string.Concat(name.Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark &&
                        char.IsLetter(c))).ToUpperInvariant();
        return label switch
        {
            "MAN" or "MEN" or "MALE" or "OLDMAN" or "BOY" or "MALEVOICE" => CharacterGroup.Male,
            "WOMAN" or "WOMEN" or "FEMALE" or "OLDWOMAN" or "GIRL" or "FEMALEVOICE" => CharacterGroup.Female,
            "WORKER" or "WORKERS" or "VORKER" or "WOIKERS" or "LOCAL" or "LOCALS" or "LDCAL" or
            "TOURIST" or "TOURISTS" or "STAFFMEMBER" or "STAFFMEMBERS" or "STAFFMEMBE" or
            "STAFF" or "MEMBER" or "CIVILIAN" or "CIVILIANS" or "PEDESTRIAN" or "PEDESTRIANS" or
            "CUSTOMER" or "CUSTOMERS" or "CLERK" or "SHOPKEEPER" or "CASHIER" or
            "GUNSMITH" or "GUNSTORECLERK" or "UNKNOWN" or "UNKNOWNSPEAKER" or "IN" or "INSPANISH"
                => CharacterGroup.Unknown,
            _ => null
        };
    }

    private DubbingVoice? NpcOverride(CharacterGroup group) => group switch
    {
        CharacterGroup.Male => MaleNpcVoice,
        CharacterGroup.Female => FemaleNpcVoice,
        _ => UnknownNpcVoice,
    };

    private DubbingVoice? LeadVoice(string key) => ReserveGtaLeadVoices ? key switch
    {
        "JASON" => Assignments.GetValueOrDefault("JASON", Assignments.GetValueOrDefault("JASON DUVAL", DubbingVoice.Male1)),
        "LUCIA" => Assignments.GetValueOrDefault("LUCIA", Assignments.GetValueOrDefault("LUCIA CAMINOS", DubbingVoice.Female1)),
        _ => null,
    } : null;

    private string BuiltInKey(string name) => (ReserveGtaLeadVoices ? Key(name) : "") switch
    {
        "JASON DUVAL" => "JASON",
        "LUCIA CAMINOS" => "LUCIA",
        var key when IsMandyAlias(key) => "MANDY",
        _ => Key(name),
    };

    public string SpeakerKey(string name)
    {
        var key = (UsesGtaCatalog ? GtaCharacterCatalog.MatchDialogueNickname(name) : null) ?? BuiltInKey(name);
        return Aliases.GetValueOrDefault(key, key);
    }

    public static VoiceCast CreateGtaCatalogCast()
    {
        var cast = new VoiceCast { UsesGtaCatalog = true, ReserveGtaLeadVoices = true };
        foreach (var character in GtaCharacterCatalog.Embedded.Characters.OrderBy(c => c.Id, StringComparer.Ordinal))
        {
            var key = GtaCharacterCatalog.VoiceKey(character);
            var group = character.Id switch
            {
                "brian-heder" or "cal" or "andrew-from-chuck-s" => CharacterGroup.Male,
                "shirley-baker" or "andy" => CharacterGroup.Female,
                _ => cast.GroupFor(key)
            };
            cast.Assignments.TryAdd(key, cast.LeadVoice(key) ?? cast.ChooseVoice(group));
            if (group != CharacterGroup.Unknown) cast.Groups[key] = group;
        }
        return cast;
    }

    public static bool IsAnonymousSpeaker(string? name) => name is { Length: > 4 } &&
        name.StartsWith("Ses ", StringComparison.OrdinalIgnoreCase) &&
        int.TryParse(name.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0;

    public string? ResolveGtaSpeechSpeaker(string? label, bool allowOcrCorrection)
    {
        if (string.IsNullOrWhiteSpace(label)) return null;
        var raw = SpeakerKey(label);
        if (RemovedNames.Contains(raw) || Assignments.ContainsKey(raw)) return raw;
        var catalogKey = GtaCharacterCatalog.MatchSpeaker(label, allowOcrCorrection);
        return catalogKey is null ? null : SpeakerKey(catalogKey);
    }

    public bool CanLearn(string name)
    {
        var key = SpeakerKey(name);
        return key.Length is > 0 and <= 64 && !RemovedNames.Contains(key) &&
            (GenericSpeakerGroup(key) is null || key.Any(char.IsDigit));
    }

    public bool ObserveSpeaker(string name, DateTimeOffset now)
    {
        if (!CanLearn(name)) return false;
        var key = SpeakerKey(name);
        if (!Assignments.ContainsKey(key))
            VoiceFor(new SpokenLine("", "", key), out _);
        if (now - LastSpokenAt.GetValueOrDefault(key) < TimeSpan.FromMinutes(1)) return false;
        LastSpokenAt[key] = now;
        return true;
    }

    public bool TryApplyAutomaticVoice(string name, DubbingVoice voice, DateTimeOffset now)
    {
        if (!CanLearn(name) || !Assignments.TryAdd(SpeakerKey(name), voice)) return false;
        var key = SpeakerKey(name);
        AddedAt[key] = now;
        LastSpokenAt[key] = now;
        return true;
    }

    private static string FoldName(string name) => string.Concat(Key(name)
        .Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark));

    public IEnumerable<string> SearchNames(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return Assignments.Keys;
        var search = FoldName(query);
        var targets = Aliases.Where(pair => FoldName(pair.Key).Contains(search, StringComparison.Ordinal))
            .Select(pair => pair.Value).ToHashSet(StringComparer.Ordinal);
        return Assignments.Keys.Where(name => targets.Contains(name) ||
            FoldName(name).Contains(search, StringComparison.Ordinal));
    }

    public string? VoiceSupportedCandidate(string observed, SpeakerIdentityResult? evidence)
    {
        if (evidence is not { Name: { } named, Source: SpeakerIdentitySource.VoiceEmbedding,
            Confidence: >= 0.90f and <= 1f }) return null;
        var source = SpeakerKey(observed);
        var target = SpeakerKey(named);
        return source != target && CanLearn(source) && Assignments.ContainsKey(target) &&
            IsSimilarName(source, target) ? target : null;
    }

    public static bool IsSimilarName(string first, string second)
    {
        first = FoldName(first);
        second = FoldName(second);
        if (first.Length < 4 || second.Length < 4) return false;
        if (first.Length > second.Length) (first, second) = (second, first);
        if (second.Length - first.Length > 1) return false;
        int left = 0, right = 0, errors = 0;
        while (left < first.Length && right < second.Length)
        {
            if (first[left] == second[right]) { left++; right++; continue; }
            if (++errors > 1) return false;
            if (first.Length == second.Length) left++;
            right++;
        }
        return errors + second.Length - right <= 1;
    }

    private void RedirectAliases(string from, string to)
    {
        foreach (var alias in Aliases.Where(pair => pair.Value == from).Select(pair => pair.Key).ToArray())
            Aliases[alias] = to;
        Aliases[from] = to;
    }

    public void Merge(string source, string target)
    {
        var from = SpeakerKey(source);
        var to = SpeakerKey(target);
        if (from == to || !Assignments.ContainsKey(to) || !Assignments.Remove(from))
            throw new InvalidOperationException("İki farklı kayıtlı karakter seç.");
        LockedVoices.Remove(from);
        AcousticMatchedVoices.Remove(from);
        Groups.Remove(from);
        SuggestedNames.Remove(from);
        AddedAt.Remove(from);
        if (LastSpokenAt.Remove(from, out var seen) && seen > LastSpokenAt.GetValueOrDefault(to))
            LastSpokenAt[to] = seen;
        RedirectAliases(from, to);
    }

    private DubbingVoice ChooseVoice(CharacterGroup group, bool balance = true)
    {
        var reserved = ReserveGtaLeadVoices
            ? new[] { LeadVoice("JASON")!.Value.Reference(), LeadVoice("LUCIA")!.Value.Reference() }
            : new[] { Narrator.Reference(), Partner.Reference() };
        // Two primary voices may be manually set to the same gender; that still leaves alternatives.
        var ordered = DubbingVoices.All.Where(voice => group switch
        {
            CharacterGroup.Male => voice.Gender() == VoiceGender.Male,
            CharacterGroup.Female or CharacterGroup.Child => voice.Gender() == VoiceGender.Female,
            _ => true,
        });
        var available = ordered.Where(voice => !reserved.Contains(voice.Reference()));
        return balance ? available.OrderBy(voice => Assignments.Values.Count(used => used == voice))
            .ThenBy(voice => Assignments.Values.Count(used => used.Reference() == voice.Reference()))
            .First() : available.First();
    }

    public DubbingVoice NpcVoice(CharacterGroup group) => NpcOverride(group) ?? ChooseVoice(group, balance: false);

    /// <summary>
    /// Persistent character voices use their group and the least-used unreserved profile.
    /// </summary>
    public DubbingVoice VoiceFor(SpokenLine line, out bool assigned)
    {
        assigned = false;
        if (line.ForceNarrator) return Narrator;
        if (!string.IsNullOrWhiteSpace(line.Speaker))
        {
            // Saved profile keys use invariant uppercase. Turkish OCR may give
            // İPEK for İpek or ALİ for Ali. Prefer exact keys, never merge profiles.
            if (line.DirectTurkish)
            {
                var exact = SpeakerKey(line.Speaker);
                if (Assignments.TryGetValue(exact, out var selected)) return selected;
                var folded = exact.Replace('İ', 'I').Replace('ı', 'I');
                if (folded != exact && Assignments.TryGetValue(folded, out selected)) return selected;
            }
            var group = GenericSpeakerGroup(line.Speaker);
            var key = UsesGtaCatalog && group is null && !(line.IdentifiedByAudio && IsAnonymousSpeaker(line.Speaker))
                ? ResolveGtaSpeechSpeaker(line.Speaker, allowOcrCorrection: true)
                : SpeakerKey(line.Speaker);
            if (key is null) return NpcVoice(CharacterGroup.Unknown);
            // Labels like WOMAN 1 and WOMAN 2 are distinct. A bare WOMAN label
            // cannot identify a different person in each scene.
            if (group is { } generic && !key.Any(char.IsDigit)) return NpcVoice(generic);
            if (!CanLearn(key)) return NpcVoice(group ?? CharacterGroup.Unknown);
            if (Assignments.TryGetValue(key, out var known)) return known;
            var voice = LeadVoice(key) ?? ChooseVoice(group ?? GroupFor(key));
            Assignments[key] = voice;
            AddedAt[key] = DateTimeOffset.UtcNow;
            assigned = true;
            return voice;
        }
        if (line.NewTurn) _lastWasPartner = !_lastWasPartner;
        return _lastWasPartner ? Partner : Narrator;
    }

    /// <summary>Collect a dialogue clue; never assign it to the current speaker.</summary>
    public bool SuggestName(string name)
    {
        name = name.Trim();
        if (name.Length is < 2 or > 32 || SuggestedNames.Count > 250 || GenericSpeakerGroup(name) is not null)
            return false;
        var key = SpeakerKey(name);
        if (!CanLearn(key) || Assignments.ContainsKey(key) || SuggestedNames.GetValueOrDefault(key) >= 3) return false;
        SuggestedNames[key] = SuggestedNames.GetValueOrDefault(key) + 1;
        return true;
    }

    public void DismissSuggestion(string name) => SuggestedNames.Remove(SpeakerKey(name));

    /// <summary>Manually correct a character name without changing its chosen Turkish voice.</summary>
    public void Rename(string oldName, string newName)
    {
        var oldKey = SpeakerKey(oldName);
        var newKey = BuiltInKey(newName);
        if (newKey == oldKey && Assignments.ContainsKey(oldKey)) return;
        if (newKey.Length is 0 or > 64 ||
            (GenericSpeakerGroup(newKey) is not null && !newKey.Any(char.IsDigit)) ||
            !Assignments.TryGetValue(oldKey, out var voice))
            throw new InvalidOperationException("Geçersiz karakter adı veya kaynak bulunamadı.");
        if (Assignments.ContainsKey(newKey) || (Aliases.TryGetValue(newKey, out var owner) && owner != oldKey))
            throw new InvalidOperationException("Bu karakter adı zaten kayıtlı; yanlışlıkla iki sesi birleştirmemek için önce kontrol et.");
        Assignments.Remove(oldKey);
        Assignments[newKey] = voice;
        if (LockedVoices.Remove(oldKey)) LockedVoices.Add(newKey);
        if (AcousticMatchedVoices.Remove(oldKey)) AcousticMatchedVoices.Add(newKey);
        Aliases.Remove(newKey);
        RemovedNames.Remove(newKey);
        RedirectAliases(oldKey, newKey);
        if (AddedAt.Remove(oldKey, out var added)) AddedAt[newKey] = added;
        if (LastSpokenAt.Remove(oldKey, out var seen)) LastSpokenAt[newKey] = seen;
        if (Groups.Remove(oldKey, out var group)) Groups[newKey] = group;
        SuggestedNames.Remove(newKey);
        SuggestedNames.Remove(oldKey);
    }

    public void AcceptSuggestion(string name, CharacterGroup group = CharacterGroup.Unknown)
    {
        if (!SuggestedNames.Remove(SpeakerKey(name))) return;
        SetGroup(name, group == CharacterGroup.Unknown ? GroupFor(name) : group);
    }

    public void Assign(DubbingVoice voice, string name)
    {
        var key = SpeakerKey(name);
        RemovedNames.Remove(key);
        SuggestedNames.Remove(key);
        Assignments[key] = voice;
        AcousticMatchedVoices.Remove(key);
    }

    public bool TryApplyAcousticVoice(string name, DubbingVoice voice)
    {
        var key = SpeakerKey(name);
        if (!UsesGtaCatalog || key is "JASON" or "LUCIA" ||
            !Assignments.TryGetValue(key, out var previous) || LockedVoices.Contains(key) ||
            AcousticMatchedVoices.Contains(key) || previous.Gender() != voice.Gender() ||
            (ReserveGtaLeadVoices && (voice.Reference() == LeadVoice("JASON")!.Value.Reference() ||
                voice.Reference() == LeadVoice("LUCIA")!.Value.Reference()))) return false;
        Assignments[key] = voice;
        AcousticMatchedVoices.Add(key);
        return true;
    }

    public CharacterGroup GroupFor(string name)
    {
        var key = SpeakerKey(name);
        if (Groups.TryGetValue(key, out var group)) return group;
        return NameGender.Guess(key) switch
        {
            VoiceGender.Male => CharacterGroup.Male,
            VoiceGender.Female => CharacterGroup.Female,
            _ => CharacterGroup.Unknown,
        };
    }

    public void SetGroup(string name, CharacterGroup group)
    {
        var key = SpeakerKey(name);
        Groups[key] = group;
        RemovedNames.Remove(key);
        if (!Assignments.ContainsKey(key))
        {
            Assignments[key] = LeadVoice(key) ?? ChooseVoice(group);
            AddedAt[key] = DateTimeOffset.UtcNow;
        }
    }

    public void ReassignAutomatically(string name)
    {
        var key = SpeakerKey(name);
        if (LockedVoices.Contains(key)) return;
        AcousticMatchedVoices.Remove(key);
        Assignments.Remove(key);
        if (ReserveGtaLeadVoices && key == "JASON") Assignments.Remove("JASON DUVAL");
        if (ReserveGtaLeadVoices && key == "LUCIA") Assignments.Remove("LUCIA CAMINOS");
        VoiceFor(new SpokenLine("", "", key), out _);
    }

    public void Remove(string name)
    {
        var key = SpeakerKey(name);
        Assignments.Remove(key);
        Groups.Remove(key);
        SuggestedNames.Remove(key);
        AddedAt.Remove(key);
        LastSpokenAt.Remove(key);
        LockedVoices.Remove(key);
        AcousticMatchedVoices.Remove(key);
        RemovedNames.Add(key);
    }

    public VoiceCast Copy(bool? reserveGtaLeadVoices = null) => new()
    {
        Pronunciations = new(Pronunciations, StringComparer.OrdinalIgnoreCase),
        Assignments = new Dictionary<string, DubbingVoice>(Assignments, StringComparer.Ordinal),
        LockedVoices = new(LockedVoices, StringComparer.Ordinal),
        AcousticMatchedVoices = new(AcousticMatchedVoices, StringComparer.Ordinal),
        Groups = new Dictionary<string, CharacterGroup>(Groups, StringComparer.Ordinal),
        SuggestedNames = new Dictionary<string, int>(SuggestedNames, StringComparer.OrdinalIgnoreCase),
        Aliases = new(Aliases, StringComparer.Ordinal),
        RemovedNames = new(RemovedNames, StringComparer.Ordinal),
        AddedAt = new(AddedAt, StringComparer.Ordinal),
        LastSpokenAt = new(LastSpokenAt, StringComparer.Ordinal),
        Narrator = Narrator,
        Partner = Partner,
        MaleNpcVoice = MaleNpcVoice,
        FemaleNpcVoice = FemaleNpcVoice,
        UnknownNpcVoice = UnknownNpcVoice,
        UsesGtaCatalog = UsesGtaCatalog,
        ReserveGtaLeadVoices = reserveGtaLeadVoices ?? ReserveGtaLeadVoices,
    };
}

/// <summary>Addan cinsiyet tahmini: oyun karakterleri ve yaygın İngilizce adlar (Mac ile aynı listeler).</summary>
public static class NameGender
{
    private static readonly HashSet<string> Female = new(StringComparer.Ordinal)
    {
        "lucia", "amanda", "tracey", "tanisha", "denise", "patricia", "paige", "maude", "molly", "taliana",
        "freya", "faye", "angrboda", "sif", "thrud", "ellie", "abby", "dina", "tess", "marlene", "riley", "aloy", "elisabet",
        "beta", "mary", "jane", "mj", "may", "rio", "hailey", "lara", "jill", "claire", "ada", "ashley", "tifa", "aerith",
        "yuffie", "jessie", "yuna", "lulu", "rikku", "ciri", "yennefer", "triss", "kassandra", "aya", "evie", "lydia",
        "anna", "emma", "olivia", "sophia", "isabella", "mia", "amelia", "harper", "evelyn", "abigail", "emily", "ella",
        "elizabeth", "sofia", "avery", "scarlett", "grace", "chloe", "victoria", "lily", "hannah", "zoe", "nora", "sarah",
        "rachel", "rebecca", "laura", "julia", "maria", "kate", "katie", "lucy", "alice", "eve", "helen", "linda", "susan",
        "karen", "nancy", "lisa", "betty", "margaret", "sandra", "kim", "mandy", "shirley", "mother", "mom", "mum", "queen", "princess", "lady",
        "girl", "woman", "sister", "aunt", "grandma", "witch", "goddess", "daughter", "wife",
    };

    private static readonly HashSet<string> Male = new(StringComparer.Ordinal)
    {
        "michael", "franklin", "trevor", "lamar", "lester", "jimmy", "ron", "wade", "devin", "solomon", "martin",
        "brad", "dave", "jason", "niko", "roman", "luis", "johnny", "chop",
        "kratos", "atreus", "mimir", "baldur", "thor", "odin", "brok", "sindri", "tyr", "heimdall", "freyr", "durlin", "joel",
        "tommy", "bill", "henry", "jesse", "lev", "isaac", "owen", "manny", "jerry", "rost", "erend", "varl", "sylens",
        "kotallo", "peter", "miles", "harry", "otto", "kraven", "venom", "norman", "aaron", "ganke", "leon", "chris",
        "albert", "wesker", "ethan", "cloud", "barret", "zack", "sephiroth", "noctis", "tidus", "auron", "geralt",
        "jaskier", "alexios", "bayek", "ezio", "altair", "connor", "edward", "arthur", "dutch", "john", "micah", "hosea",
        "nathan", "nate", "drake", "sully", "jin", "khotun", "deacon", "boozer", "james", "robert", "michael", "william",
        "david", "richard", "joseph", "thomas", "charles", "daniel", "matthew", "anthony", "mark", "paul", "steven",
        "andrew", "kenneth", "kevin", "brian", "arnold", "cal", "george", "jack", "jacob", "luke", "max", "father", "dad", "boy", "king",
        "prince", "lord", "sir", "man", "brother", "uncle", "grandpa", "son", "husband", "soldier", "guard", "captain",
        "commander", "general",
    };

    public static VoiceGender? Guess(string name)
    {
        var lower = name.ToLowerInvariant();
        if (Female.Contains(lower)) return VoiceGender.Female;
        if (Male.Contains(lower)) return VoiceGender.Male;
        // Çok sözcüklü adda sözcüklere bakılır ("OLD MAN", "Mary Jane").
        foreach (var word in lower.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (Female.Contains(word)) return VoiceGender.Female;
            if (Male.Contains(word)) return VoiceGender.Male;
        }
        return null;
    }
}
