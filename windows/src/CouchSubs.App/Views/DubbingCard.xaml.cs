// SPDX-License-Identifier: AGPL-3.0-only

using System.ComponentModel;
using System.IO;
using Microsoft.Win32;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CouchSubs.Core;
using CouchSubs.Core.Dubbing;
using CouchSubs.Shell;

namespace CouchSubs.App.Views;

/// <summary>Ayarlardaki Türkçe dublaj bölümü (Mac: DubbingCard.swift). Ses motoru pakette yoksa görünmez.</summary>
public partial class DubbingCard : UserControl
{
    private AppController? controller;
    private bool loading;
    private VoiceCast? displayedCast;
    private string? displayedGame;
    private readonly DispatcherTimer healthTimer = new()
    { Interval = TimeSpan.FromSeconds(5) };

    private CancellationTokenSource? batch;
    private async void OnPrepareDialogue(object sender, RoutedEventArgs e)
    {
        if (controller is null) return;
        if (batch is not null) { batch.Cancel(); return; }
        using var stop = new CancellationTokenSource();
        batch = stop;
        PrepareDialogue.Content = "Hazırlamayı durdur";
        DialogueProgress.Text = "Kütüphane kontrol ediliyor…";
        try
        {
            var count = await controller.PrepareDialogueAsync(new Progress<int>(n =>
            {
                if (ReferenceEquals(batch, stop)) DialogueProgress.Text = $"{n} / 1.000";
            }), stop.Token);
            DialogueProgress.Text = $"{count} ses doğrulandı.";
        }
        catch (OperationCanceledException) { DialogueProgress.Text = "Durduruldu. Hazır sesler korundu."; }
        catch (Exception error) { DialogueProgress.Text = error.Message; }
        finally { batch = null; PrepareDialogue.Content = "Sesleri hazırla"; }
    }

    public DubbingCard()
    {
        InitializeComponent();
        healthTimer.Tick += (_, _) =>
        {
            if (controller is not null && DialogueStats.IsVisible)
            {
                GtaDialogue.Shared.Start();
                DialogueStats.Text = GtaDialogue.Shared.Status;
            }
            if (controller is not null && DubbingHealthInfo.IsVisible)
                DubbingHealthInfo.Text = controller.DubbingHealthSummary;
        };
        Loaded += (_, _) => healthTimer.Start();
        // Kesme işaretli metinler XAML biçimlendirme uzantısına yazılamıyor.
        SetupHint.Text = Localizer.Current["In the game's audio settings, turn the dialogue (voice) volume down; keep music and effects. If the game can show speaker names in subtitles, turn them on: every character then speaks with its own voice."];
        Credits.Text = Localizer.Current["Voices: Pocket TTS Turkish (wite-tech, CC BY 4.0) with Kyutai's pocket-tts. The voices are synthetic, not real people."];
        Unloaded += (_, _) =>
        {
            batch?.Cancel();
            healthTimer.Stop();
            if (controller is not null) controller.PropertyChanged -= OnChanged;
        };
    }

    internal void Attach(AppController attached)
    {
        controller = attached;
        Visibility = attached.DubbingAvailable ? Visibility.Visible : Visibility.Collapsed;
        attached.PropertyChanged += OnChanged;
        Refresh();
    }

    private static string Label(DubbingVoice voice) => voice switch
    {
        DubbingVoice.Female4 => "Kadın 4 (daha canlı)",
        DubbingVoice.Female5 => "Kadın 5 (daha tok)",
        DubbingVoice.Female6 => "Kadın 6 (daha sakin)",
        DubbingVoice.Male4 => "Erkek 4 (daha canlı)",
        DubbingVoice.Male5 => "Erkek 5 (daha tok)",
        DubbingVoice.Male6 => "Erkek 6 (daha sakin)",
        DubbingVoice.Female7 => "Kadın 7 (1 · yavaş/kalın)",
        DubbingVoice.Female8 => "Kadın 8 (2 · hızlı/ince)",
        DubbingVoice.Female9 => "Kadın 9 (3 · hızlı/ince)",
        DubbingVoice.Female10 => "Kadın 10 (1 · en hızlı)",
        DubbingVoice.Female11 => "Kadın 11 (2 · en yavaş)",
        DubbingVoice.Female12 => "Kadın 12 (3 · en hızlı)",
        DubbingVoice.Male7 => "Erkek 7 (1 · yavaş/kalın)",
        DubbingVoice.Male8 => "Erkek 8 (2 · hızlı/ince)",
        DubbingVoice.Male9 => "Erkek 9 (3 · hızlı/ince)",
        DubbingVoice.Male10 => "Erkek 10 (1 · en hızlı)",
        DubbingVoice.Male11 => "Erkek 11 (2 · en yavaş)",
        DubbingVoice.Male12 => "Erkek 12 (3 · en hızlı)",
        _ => ReferenceLabel(voice),
    };

    private static string ReferenceLabel(DubbingVoice voice) => Localizer.Current[voice switch
    {
        DubbingVoice.Female1 => "Woman 1 (bright)",
        DubbingVoice.Female2 => "Woman 2 (warm)",
        DubbingVoice.Female3 => "Woman 3 (confident)",
        DubbingVoice.Male1 => "Man 1 (calm, deep)",
        DubbingVoice.Male2 => "Man 2 (energetic)",
        _ => "Man 3 (crisp)",
    }];

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppController.Settings) or nameof(AppController.DubbingInstalled)
            or nameof(AppController.DubbingDownloading) or nameof(AppController.DubbingProgress) or nameof(AppController.DubbingError))
            Refresh();
    }

    private void Refresh()
    {
        if (controller is null) return;
        loading = true;
        var settings = controller.Settings.Dubbing;
        Enabled.IsChecked = settings.Enabled;
        PcCaptionModePanel.Visibility = controller.IsPcMode ? Visibility.Visible : Visibility.Collapsed;
        PcCaptionMode.SelectedIndex = settings.UsesDirectTurkishCaptions ? 1 : 0;
        AutoSpeakerTracking.IsEnabled = controller.SpeakerTrackingAvailable;
        AutoSpeakerTracking.IsChecked = settings.AutoSpeakerTracking && AutoSpeakerTracking.IsEnabled;
        MultiSpeakerSafety.IsChecked = settings.MultiSpeakerSafety;
        InterruptionGuard.IsEnabled = !settings.MultiSpeakerSafety;
        InterruptionGuard.IsChecked = settings.InterruptionGuard;
        InterruptionStats.Text = controller.InterruptionGuardSummary;
        foreach (ComboBoxItem item in SpeechDetectionPicker.Items)
            item.IsSelected = string.Equals(item.Tag as string, settings.SpeechDetection.ToString(), StringComparison.Ordinal);
        AiPerformanceInfo.Text = controller.AiPerformanceSummary;
        DubbingHealthInfo.Text = controller.DubbingHealthSummary;
        AutoGameLibrary.IsChecked = settings.AutoGameLibrary;
        foreach (ComboBoxItem item in EmotionModePicker.Items)
            item.IsSelected = string.Equals(item.Tag as string, settings.EmotionMode.ToString(), StringComparison.Ordinal);
        EnginePanel.Visibility = controller.FastDubbingAvailable ? Visibility.Visible : Visibility.Collapsed;
        var fast = controller.FastDubbingAvailable && settings.Engine == DubbingEngine.Fast;
        ExpressiveSafety.IsChecked = settings.ExpressiveSafety;
        ExpressiveSafety.IsEnabled = !fast && settings.EmotionMode != DubbingEmotionMode.Off;
        (fast ? FastEngine : NaturalEngine).IsChecked = true;
        EngineHint.Text = Localizer.Current[fast
            ? "Windows' own Turkish voice: speaks at once, nothing to download. Sounds more mechanical."
            : "Natural voices, downloaded once. Each line takes a moment to prepare, so the voice can come a little after the subtitle."];
        Credits.Visibility = fast ? Visibility.Collapsed : Visibility.Visible;
        Options.Visibility = settings.Enabled ? Visibility.Visible : Visibility.Collapsed;
        DownloadPanel.Visibility = controller.DubbingInstalled ? Visibility.Collapsed : Visibility.Visible;
        ReadyPanel.Visibility = controller.DubbingInstalled ? Visibility.Visible : Visibility.Collapsed;
        DownloadButton.IsEnabled = !controller.DubbingDownloading;
        Progress.Visibility = ProgressText.Visibility = controller.DubbingDownloading ? Visibility.Visible : Visibility.Collapsed;
        Progress.Value = controller.DubbingProgress;
        ProgressText.Text = Localizer.Current["Downloading voices… %lld%%"]
            .Replace("%lld", ((int)(controller.DubbingProgress * 100)).ToString()).Replace("%%", "%");
        PcAudioPanel.Visibility = controller.IsPcMode ? Visibility.Visible : Visibility.Collapsed;
        RemoteOutputPanel.Visibility = controller.IsPcMode ? Visibility.Collapsed : Visibility.Visible;
        VodkaPanel.Visibility = GameTitleDetector.Detect(settings.ActiveGame) == "GTA 6"
            ? Visibility.Visible : Visibility.Collapsed;
        VodkaLevel.SelectedIndex = settings.VodkaMixPercent switch { 10 => 0, 35 => 2, 100 => 3, _ => 1 };
        PcDuckPxPlay.IsChecked = settings.PcDuckPxPlay;
        if (controller.IsPcMode && PcAudioDevice.ItemsSource is null) RefreshPcAudioDevices();
        (settings.Output switch
        {
            DubbingOutput.Tv => OnTv,
            DubbingOutput.Agon => OnAgon,
            DubbingOutput.Headset => OnHeadset,
            _ => OnComputer
        }).IsChecked = true;
        AtmospherePanel.Visibility = !controller.IsPcMode && settings.Output == DubbingOutput.Headset
            ? Visibility.Visible : Visibility.Collapsed;
        foreach (ComboBoxItem option in AtmosphereModePicker.Items)
            option.IsSelected = string.Equals(option.Tag as string, settings.AtmosphereMode.ToString(), StringComparison.Ordinal);
        GameAtmosphere.Value = Math.Clamp(settings.GameAtmospherePercent, 35, 100);
        TurkishVoiceVolume.Value = Math.Clamp(settings.TurkishVoicePercent, 0, 100);
        GameAtmosphereValue.Text = $"{(int)GameAtmosphere.Value}%";
        TurkishVoiceVolumeValue.Text = $"{(int)TurkishVoiceVolume.Value}%";
        OutputHint.Text = settings.Output switch
        {
            DubbingOutput.Tv => "LG webOS TV: CouchSubs TV uygulamasının bağlı ve açık olması gerekir. Oyun sesiyle Türkçe dublaj TV'den duyulur.",
            DubbingOutput.Agon => "Agon monitör: Türkçe ses Windows'un varsayılan ses çıkışından çalar. PS5'in HDMI kablosu tek başına PC sesini monitöre taşımaz; PC sesini monitöre veya hoparlöre ayrıca bağlayın.",
            DubbingOutput.Headset => "PULSE 3D (deneysel): USB adaptörünü bilgisayarınıza takın ve Windows varsayılan ses çıkışı olarak PULSE 3D seçin. Ses gelmezse çeviriyi durdurup yeniden başlatın. PS5 Remote Play oyun sesi ve Türkçe dublaj aynı çıkışta karıştırılır. USB adaptör PS5 üzerinde kalırsa çalışmaz; gerçek cihazda henüz test edilmedi.",
            _ => "Türkçe dublaj bilgisayarın Windows varsayılan ses çıkışından çalar."
        };
        Error.Text = controller.DubbingError ?? "";
        Error.Visibility = controller.DubbingError is null ? Visibility.Collapsed : Visibility.Visible;
        BuildGames();
        BuildVoices(settings.Cast);
        loading = false;
    }

    private void BuildGames()
    {
        if (controller is null) return;
        var game = controller.Settings.Dubbing.ActiveGame;
        GameSelection.Items.Clear();
        foreach (var title in controller.KnownGames)
            GameSelection.Items.Add(new ComboBoxItem
            {
                Content = title,
                Tag = title,
                IsSelected = string.Equals(title, game, StringComparison.OrdinalIgnoreCase)
            });
        GameName.Text = game;
        GameInfo.Text = $"Oyun: {game} · {controller.Settings.Dubbing.Cast.Assignments.Count} kayıtlı karakter. Altı temel ses paylaşılır; karakter sayısı sınırı yok.";
    }

    private void OnGameSelection(object sender, SelectionChangedEventArgs e)
    {
        if (loading || GameSelection.SelectedItem is not ComboBoxItem { Tag: string game } || controller is null) return;
        controller.SelectGame(game);
    }

    private void OnSelectGame(object sender, RoutedEventArgs e)
    {
        if (controller is null) return;
        controller.SelectGame(GameName.Text);
    }

    private void OnAutoGameLibrary(object sender, RoutedEventArgs e)
    {
        if (loading || controller is null) return;
        Update(s => s with { Dubbing = s.Dubbing with { AutoGameLibrary = AutoGameLibrary.IsChecked == true } });
    }

    private async void OnExportDiagnostics(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "JSON (*.json)|*.json", FileName = "CouchSubs-tanilama.json" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            string path = Path.Combine(Services.AppPaths.Data, "live-diagnostics.jsonl");
            string version = typeof(DubbingCard).Assembly.GetName().Version?.ToString() ?? "dev";
            var report = await Task.Run(() => DiagnosticSummary.Read(path, version));
            await File.WriteAllTextAsync(dialog.FileName, report);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show("Tanılama özeti kaydedilemedi. Dosya izinlerini kontrol edip tekrar dene.");
        }
    }

    private void OnExportGame(object sender, RoutedEventArgs e)
    {
        if (controller is null) return;
        var game = controller.Settings.Dubbing.ActiveGame;
        var safe = string.Concat(game.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var dialog = new SaveFileDialog
        {
            Title = "Karakter kütüphanesini yedekle",
            Filter = "CouchSubs karakter kütüphanesi (*.json)|*.json",
            DefaultExt = ".json",
            FileName = safe + "-CouchSubs-karakterler.json",
            OverwritePrompt = true
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            File.WriteAllText(dialog.FileName, controller.ExportGameLibrary(game),
                new System.Text.UTF8Encoding(false));
            MessageBox.Show("Karakter kütüphanesi yedeklendi. Dosyayı güvenli bir yerde saklayın.",
                "CouchSubs", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MessageBox.Show(error.Message, "Dışarı aktarma hatası", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnImportGame(object sender, RoutedEventArgs e)
    {
        if (controller is null) return;
        var dialog = new OpenFileDialog
        {
            Title = "Karakter kütüphanesi yedeğini seç",
            Filter = "CouchSubs karakter kütüphanesi (*.json)|*.json",
            CheckFileExists = true
        };
        if (dialog.ShowDialog() != true) return;
        try
        {
            var file = new FileInfo(dialog.FileName);
            if (file.Length > 2_000_000)
                throw new InvalidDataException("Yedek dosyası boyut sınırını aşıyor.");
            var json = File.ReadAllText(dialog.FileName);
            string game;
            try
            {
                game = controller.ImportGameLibrary(json, overwrite: false);
            }
            catch (InvalidOperationException error) when (error.Message.Contains("zaten", StringComparison.OrdinalIgnoreCase))
            {
                if (MessageBox.Show(
                    "Bu oyunun kütüphanesi zaten mevcut. Yedekteki karakterlerle üzerine yazmak istiyor musun?\n" +
                    "Mevcut kayıtlar değiştirilecektir.",
                    "Kütüphane çakışması", MessageBoxButton.YesNo,
                    MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
                game = controller.ImportGameLibrary(json, overwrite: true);
            }
            MessageBox.Show(game + " karakter kütüphanesi içe aktarıldı.",
                "CouchSubs", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
            InvalidDataException or InvalidOperationException or System.Text.Json.JsonException)
        {
            MessageBox.Show(error.Message, "İçe aktarma hatası", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnDeleteGame(object sender, RoutedEventArgs e)
    {
        if (controller is null) return;
        var game = controller.Settings.Dubbing.ActiveGame;
        if (game == GameCastLibrary.DefaultGame)
        {
            MessageBox.Show("Genel profili silinemez. Silmek istediğin oyunu seç.",
                "CouchSubs", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (MessageBox.Show(
            game + " oyununa ait karakter kayıtları silinsin mi?\n" +
            "Bu işlem geri alınamaz. Önce 'Dışarı aktar' ile JSON yedeği oluşturabilirsin.",
            "Oyun kütüphanesini sil", MessageBoxButton.YesNo,
            MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try { controller.DeleteGameLibrary(game); }
        catch (InvalidOperationException error)
        {
            MessageBox.Show(error.Message, "Silme hatası", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnGtaCharacterCatalog(object sender, RoutedEventArgs e) =>
        new GtaCharacterCatalogWindow(controller) { Owner = Window.GetWindow(this) }.ShowDialog();

    private void OnAddCharacter(object sender, RoutedEventArgs e)
    {
        if (controller is null || string.IsNullOrWhiteSpace(CharacterName.Text)) return;
        var group = NewCharacterGroup.SelectedItem is ComboBoxItem { Tag: string tag }
            ? Enum.Parse<CharacterGroup>(tag) : CharacterGroup.Unknown;
        controller.AddCharacter(CharacterName.Text, group);
        CharacterName.Clear();
    }

    private static string GroupLabel(CharacterGroup group) => group switch
    {
        CharacterGroup.Male => "Erkek",
        CharacterGroup.Female => "Kadın",
        CharacterGroup.Child => "Çocuk",
        CharacterGroup.Creature => "Canlı / Fantastik",
        CharacterGroup.Narrator => "Anlatıcı",
        _ => "Bilinmeyen",
    };

    private WrapPanel CharacterRow(string name, VoiceCast cast)
    {
        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };

        var nameEditor = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 0) };
        var nameText = new System.Windows.Controls.TextBox
        {
            Text = name, Width = 126, VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "Karakterin adını düzelt; Türkçe ses tercihi kaybolmaz."
        };
        var rename = new Button { Content = "✓", MinWidth = 38, Padding = new Thickness(7, 4, 7, 4), Margin = new Thickness(4, 0, 0, 0),
            ToolTip = "Yeni ismi kaydet" };
        rename.Click += (_, _) =>
        {
            if (controller is null) return;
            try { controller.RenameCharacter(name, nameText.Text); }
            catch (InvalidOperationException error)
            {
                MessageBox.Show(error.Message, "Karakter adı", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };
        nameEditor.Children.Add(nameText);
        nameEditor.Children.Add(rename);
        row.Children.Add(nameEditor);
        var kind = new ComboBox { Width = 125, Margin = new Thickness(0, 0, 6, 0) };
        foreach (var group in Enum.GetValues<CharacterGroup>())
            kind.Items.Add(new ComboBoxItem
            {
                Content = GroupLabel(group), Tag = group,
                IsSelected = group == cast.GroupFor(name)
            });
        kind.SelectionChanged += (_, _) =>
        {
            if (!loading && kind.SelectedItem is ComboBoxItem { Tag: CharacterGroup group })
                controller?.SetCharacterGroup(name, group);
        };
        row.Children.Add(kind);

        var voicePicker = new ComboBox { Width = 164, Margin = new Thickness(0, 0, 6, 0) };
        foreach (var voice in DubbingVoices.All)
            voicePicker.Items.Add(new ComboBoxItem
            {
                Content = Label(voice), Tag = voice,
                IsSelected = voice == cast.Assignments[name]
            });
        voicePicker.SelectionChanged += (_, _) =>
        {
            if (!loading && voicePicker.SelectedItem is ComboBoxItem { Tag: DubbingVoice voice })
                controller?.AssignVoice(voice, name);
        };
        row.Children.Add(voicePicker);
        var automatic = new Button { Content = "Oto", ToolTip = "Bu karaktere havuzdan yeniden otomatik ses ata",
            Margin = new Thickness(0, 0, 6, 0) };
        automatic.Click += (_, _) => controller?.ReassignCharacterVoice(name);
        row.Children.Add(automatic);
        var merge = new Button { Content = "Birleştir…", Margin = new Thickness(0, 0, 6, 0) };
        merge.Click += (_, _) => ShowMergePicker(name);
        row.Children.Add(merge);
        var remove = new Button { Content = "Sil", ToolTip = "Bu oyundan karakter kaydını sil" };
        remove.Click += (_, _) => controller?.RemoveCharacter(name);
        row.Children.Add(remove);
        return row;
    }

    private void OnCharacterSearch(object sender, TextChangedEventArgs e) => RefreshCharacters();
    private void OnCharacterViewChanged(object sender, SelectionChangedEventArgs e) => RefreshCharacters();

    private void OnCharacterSelected(object sender, SelectionChangedEventArgs e) => BuildCharacterEditor();

    private void BuildCharacterEditor()
    {
        if (CharacterEditor is null) return;
        CharacterEditor.Children.Clear();
        if (displayedCast is { } cast && Characters.SelectedItem is string name)
            CharacterEditor.Children.Add(CharacterRow(name, cast));
    }

    private void RefreshCharacters()
    {
        if (displayedCast is not { } cast) return;
        var selected = Characters.SelectedItem as string;
        var filter = CharacterSearch.Text.Trim();
        var matches = cast.SearchNames(filter);
        var sorted = CharacterSort.SelectedIndex switch
        {
            1 => matches.OrderByDescending(name => cast.LastSpokenAt.GetValueOrDefault(name)),
            2 => matches.OrderByDescending(name => cast.AddedAt.GetValueOrDefault(name)),
            _ => matches.OrderBy(_ => 0),
        };
        var names = sorted.ThenBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        CharacterPageInfo.Text = filter.Length == 0 ? $"Toplam {cast.Assignments.Count} karakter"
            : $"{names.Length} sonuç · toplam {cast.Assignments.Count} karakter";
        if (Characters.ItemsSource is string[] previous && previous.SequenceEqual(names))
        {
            BuildCharacterEditor();
            return;
        }
        Characters.ItemsSource = names;
        if (selected is not null)
            Characters.SelectedItem = cast.SpeakerKey(selected);
    }

    private void ShowMergePicker(string source)
    {
        if (controller is null || displayedCast is not { } cast) return;
        var game = controller.Settings.Dubbing.ActiveGame;
        var voiceCandidate = controller.VoiceSupportedMergeCandidate(source);
        var targets = cast.Assignments.Keys.Where(name => name != source)
            .OrderByDescending(name => name == voiceCandidate)
            .ThenByDescending(name => VoiceCast.IsSimilarName(source, name))
            .ThenBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        var picker = new ComboBox { ItemsSource = targets, IsTextSearchEnabled = true, Margin = new Thickness(0, 10, 0, 10) };
        var confirm = new Button { Content = "Birleştir", IsEnabled = false, IsDefault = true };
        var content = new StackPanel { Margin = new Thickness(16) };
        content.Children.Add(new TextBlock
        {
            Text = $"{source} için hedef karakteri seç. Hedefin sesi ve grubu korunur. Benzer adlar listenin başındadır.",
            TextWrapping = TextWrapping.Wrap
        });
        if (voiceCandidate is not null)
            content.Children.Add(new TextBlock
            {
                Text = $"Benzer ad ve son ses iziyle bulunan aday: {voiceCandidate}. Oyundaki karakteri kontrol et.",
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0)
            });
        content.Children.Add(picker);
        content.Children.Add(confirm);
        var dialog = new Window
        {
            Title = "Karakter birleştir", Owner = Window.GetWindow(this), Content = content,
            Width = 420, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        picker.SelectionChanged += (_, _) => confirm.IsEnabled = picker.SelectedItem is string;
        confirm.Click += (_, _) =>
        {
            if (picker.SelectedItem is not string target ||
                !string.Equals(game, controller.Settings.Dubbing.ActiveGame, StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                controller.MergeCharacters(source, target);
                dialog.Close();
            }
            catch (InvalidOperationException error)
            {
                MessageBox.Show(dialog, error.Message, "Karakter birleştir", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };
        dialog.ShowDialog();
    }

    private void BuildVoices(VoiceCast cast)
    {
        var game = controller?.Settings.Dubbing.ActiveGame;
        if (ReferenceEquals(displayedCast, cast) && displayedGame == game) return;
        if (displayedGame != game || displayedCast is null ||
            !cast.Pronunciations.OrderBy(p => p.Key).SequenceEqual(displayedCast.Pronunciations.OrderBy(p => p.Key)))
        {
            PronunciationText.Text = string.Join(Environment.NewLine,
                cast.Pronunciations.OrderBy(p => p.Key).Select(p => $"{p.Key} = {p.Value}"));
            PronunciationStatus.Text = "";
        }
        if (displayedGame != game) Characters.SelectedItem = null;
        displayedCast = cast;
        displayedGame = game;
        RefreshCharacters();
        RefreshSuggestedNames(cast);
        Voices.Children.Clear();
        Voices.Children.Add(new TextBlock { Text = "12 yerel ses profili · 6 temel ses ve 6 ton varyasyonu",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 8) });
        Voices.Children.Add(VoiceRow(Localizer.Current["Narrator and unnamed lines"], cast.Narrator,
            voice => Update(s => s with { Dubbing = s.Dubbing with { Cast = WithRoles(s.Dubbing.Cast, narrator: voice) } })));
        Voices.Children.Add(VoiceRow(Localizer.Current["Second speaker in dialogue"], cast.Partner,
            voice => Update(s => s with { Dubbing = s.Dubbing with { Cast = WithRoles(s.Dubbing.Cast, partner: voice) } })));
        Voices.Children.Add(VoiceRow("Genel NPC · Erkek", cast.NpcVoice(CharacterGroup.Male),
            voice => ChangeNpcVoice(CharacterGroup.Male, voice)));
        Voices.Children.Add(VoiceRow("Genel NPC · Kadın", cast.NpcVoice(CharacterGroup.Female),
            voice => ChangeNpcVoice(CharacterGroup.Female, voice)));
        Voices.Children.Add(VoiceRow("Genel NPC · Bilinmeyen", cast.NpcVoice(CharacterGroup.Unknown),
            voice => ChangeNpcVoice(CharacterGroup.Unknown, voice)));
    }

    private void ChangeNpcVoice(CharacterGroup group, DubbingVoice voice) =>
        Update(s =>
        {
            var cast = s.Dubbing.Cast.Copy();
            switch (group)
            {
                case CharacterGroup.Male: cast.MaleNpcVoice = voice; break;
                case CharacterGroup.Female: cast.FemaleNpcVoice = voice; break;
                default: cast.UnknownNpcVoice = voice; break;
            }
            return s with { Dubbing = s.Dubbing with { Cast = cast } };
        });

    private sealed record NameSuggestion(string Name, string Label);

    private void RefreshSuggestedNames(VoiceCast cast)
    {
        var suggestions = cast.SuggestedNames
            .Where(pair => !cast.Assignments.ContainsKey(pair.Key)
                && VoiceCast.GenericSpeakerGroup(pair.Key) == null)
            .OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key)
            .Select(pair => new NameSuggestion(pair.Key, $"{DisplayName(pair.Key)} ({pair.Value} kez)"))
            .ToArray();
        NameSuggestionCount.Text = suggestions.Length == 0 ? "Henüz tahmini isim yok." : $"{suggestions.Length} isim adayı";
        NameSuggestions.Visibility = suggestions.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (NameSuggestions.ItemsSource is not NameSuggestion[] previous || !previous.SequenceEqual(suggestions))
            NameSuggestions.ItemsSource = suggestions;
    }

    private void OnAcceptNameSuggestion(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string name }) controller?.AcceptCharacterSuggestion(name);
    }

    private void OnDismissNameSuggestion(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string name }) controller?.DismissCharacterSuggestion(name);
    }

    private static VoiceCast WithRoles(VoiceCast cast, DubbingVoice? narrator = null, DubbingVoice? partner = null)
    {
        var copy = cast.Copy();
        if (narrator is { } n) copy.Narrator = n;
        if (partner is { } p) copy.Partner = p;
        return copy;
    }

    /// <summary>"OLD MAN" → "Old Man"</summary>
    private static string DisplayName(string name) =>
        string.Join(' ', name.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(word => char.ToUpperInvariant(word[0]) + word[1..]));

    private void OnSpeechDetection(object sender, SelectionChangedEventArgs e)
    {
        if (loading || controller is null ||
            SpeechDetectionPicker.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        if (Enum.TryParse<SpeechDetectionEngine>(tag, out var mode))
            Update(s => s with { Dubbing = s.Dubbing with { SpeechDetection = mode } });
    }

    private void OnRefreshAiPerformance(object sender, RoutedEventArgs e)
    {
        if (controller is null) return;
        AiPerformanceInfo.Text = controller.AiPerformanceSummary;
    }

    private void OnInterruptionGuard(object sender, RoutedEventArgs e)
    {
        if (loading || controller is null) return;
        Update(s => s with { Dubbing = s.Dubbing with
        { InterruptionGuard = InterruptionGuard.IsChecked == true } });
    }

    private void OnRefreshInterruption(object sender, RoutedEventArgs e)
    {
        if (controller is null) return;
        InterruptionStats.Text = controller.InterruptionGuardSummary;
    }

    private void OnMultiSpeakerSafety(object sender, RoutedEventArgs e) =>
        Update(s => s with { Dubbing = s.Dubbing with { MultiSpeakerSafety = MultiSpeakerSafety.IsChecked == true } });

    private void OnSavePronunciations(object sender, RoutedEventArgs e)
    {
        if (controller is null || displayedGame is null) return;
        PronunciationStatus.Text = controller.SavePronunciations(displayedGame, PronunciationText.Text)
            ? "Telaffuzlar bu oyun için kaydedildi."
            : "Oyun ve satırları kontrol et. En fazla 128 benzersiz kayıt, her alanda en fazla 64 harf, boşluk, nokta, kesme veya kısa çizgi kullan.";
    }

    private void OnSpeakerTracking(object sender, RoutedEventArgs e)
    {
        if (loading || controller is null) return;
        Update(s => s with { Dubbing = s.Dubbing with { AutoSpeakerTracking = AutoSpeakerTracking.IsChecked == true } });
    }

    private void OnPcCaptionMode(object sender, SelectionChangedEventArgs e)
    {
        if (loading || controller is not { IsPcMode: true } || PcCaptionMode.SelectedIndex < 0) return;
        Update(s =>
        {
            var game = GameCastLibrary.Normalize(s.Dubbing.ActiveGame);
            var games = (s.Dubbing.DirectTurkishCaptionGames ?? []).Where(name =>
                !string.Equals(name, game, StringComparison.OrdinalIgnoreCase));
            if (PcCaptionMode.SelectedIndex == 1) games = games.Append(game);
            return s with { Dubbing = s.Dubbing with { DirectTurkishCaptionGames = games.ToArray() } };
        });
    }

    private void OnEmotionMode(object sender, SelectionChangedEventArgs e)
    {
        if (loading || controller is null || EmotionModePicker.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        if (Enum.TryParse<DubbingEmotionMode>(tag, out var mode))
            Update(s => s with { Dubbing = s.Dubbing with { EmotionMode = mode } });
    }

    private void OnExpressiveSafety(object sender, RoutedEventArgs e)
    {
        if (loading || controller is null) return;
        Update(s => s with { Dubbing = s.Dubbing with { ExpressiveSafety = ExpressiveSafety.IsChecked == true } });
    }

    private void OnAtmosphereModeChange(object sender, SelectionChangedEventArgs e)
    {
        if (loading || controller is null ||
            AtmosphereModePicker.SelectedItem is not ComboBoxItem { Tag: string tag } ||
            !Enum.TryParse<AtmosphereMixMode>(tag, out var mode)) return;

        // The initial 90/85 mix is a preference of the spatial preset only;
        // never silently overwrite custom levels in legacy installations.
        var current = controller.Settings.Dubbing;
        var keep = mode switch
        {
            AtmosphereMixMode.SafeOriginal => 100,
            AtmosphereMixMode.SpatialBalanced when current.GameAtmospherePercent == 82 => 90,
            _ => current.GameAtmospherePercent
        };
        Update(settings => settings with { Dubbing = settings.Dubbing with
        {
            AtmosphereMode = mode,
            GameAtmospherePercent = keep
        } });
    }

    private void OnAtmosphereChange(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (GameAtmosphere is null || TurkishVoiceVolume is null) return;
        if (GameAtmosphereValue is not null)
            GameAtmosphereValue.Text = $"{(int)GameAtmosphere.Value}%";
        if (TurkishVoiceVolumeValue is not null)
            TurkishVoiceVolumeValue.Text = $"{(int)TurkishVoiceVolume.Value}%";
        if (loading || controller is null) return;
        Update(s => s with { Dubbing = s.Dubbing with
        {
            GameAtmospherePercent = (int)GameAtmosphere.Value,
            TurkishVoicePercent = (int)TurkishVoiceVolume.Value
        } });
    }

    private void OnEngine(object sender, RoutedEventArgs e)
    {
        if (loading || sender is not RadioButton { Tag: string tag }) return;
        var engine = Enum.Parse<DubbingEngine>(tag);
        Update(s => s with { Dubbing = s.Dubbing with { Engine = engine } });
    }

    private Grid VoiceRow(string title, DubbingVoice selected, Action<DubbingVoice> choose)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = new TextBlock { Text = title, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 12, 0) };
        var picker = new ComboBox { Margin = new Thickness(0, 0, 8, 0) };
        foreach (var voice in DubbingVoices.All)
            picker.Items.Add(new ComboBoxItem { Content = Label(voice), Tag = voice, IsSelected = voice == selected });
        picker.SelectionChanged += (_, _) =>
        {
            if (!loading && picker.SelectedItem is ComboBoxItem { Tag: DubbingVoice voice }) choose(voice);
        };
        var listen = new Button { Content = Localizer.Current["Listen"] };
        listen.Click += async (_, _) =>
        {
            if (controller is not null && picker.SelectedItem is ComboBoxItem { Tag: DubbingVoice voice }) await controller.PreviewVoiceAsync(voice);
        };
        Grid.SetColumn(picker, 1);
        Grid.SetColumn(listen, 2);
        row.Children.Add(label);
        row.Children.Add(picker);
        row.Children.Add(listen);
        return row;
    }

    private void Update(Func<UserSettings, UserSettings> change)
    {
        if (!loading && controller is not null) controller.Settings = change(controller.Settings);
    }

    private void OnBalancedTiming(object sender, RoutedEventArgs e) =>
        Update(s => s with { Dubbing = s.Dubbing.WithBalancedTiming() });

    private void OnEnabled(object sender, RoutedEventArgs e) =>
        Update(s => s with { Dubbing = s.Dubbing with { Enabled = Enabled.IsChecked == true } });

    private void RefreshPcAudioDevices()
    {
        if (controller is null) return;
        var selected = controller.Settings.Dubbing.PcAudioDeviceId ?? "";
        var devices = controller.PcDubbingDevices().ToList();
        devices.Insert(0, new("", "Windows varsayılan çıkışı"));
        if (!devices.Any(device => device.Id == selected))
            devices.Add(new(selected, "Seçili aygıt bağlı değil · varsayılan çıkış kullanılır"));

        var wasLoading = loading;
        loading = true;
        PcAudioDevice.DisplayMemberPath = nameof(DubbingAudioDevice.Name);
        PcAudioDevice.SelectedValuePath = nameof(DubbingAudioDevice.Id);
        PcAudioDevice.ItemsSource = devices;
        PcAudioDevice.SelectedValue = selected;
        loading = wasLoading;
    }

    private void OnPcAudioDevicesOpened(object sender, EventArgs e) => RefreshPcAudioDevices();

    private void OnPcAudioDeviceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (PcAudioDevice.SelectedValue is string id)
            Update(s => s with { Dubbing = s.Dubbing with { PcAudioDeviceId = id.Length > 0 ? id : null } });
    }

    private void OnVodkaLevel(object sender, SelectionChangedEventArgs e)
    {
        if (VodkaLevel.SelectedItem is ComboBoxItem { Tag: string tag } && int.TryParse(tag, out var value))
            Update(s => s with { Dubbing = s.Dubbing with { VodkaMixPercent = value } });
    }

    private void OnPcDuckChanged(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox check)
            Update(s => s with { Dubbing = s.Dubbing with { PcDuckPxPlay = check.IsChecked == true } });
    }

    private void OnOutput(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag }) Update(s => s with { Dubbing = s.Dubbing with { Output = Enum.Parse<DubbingOutput>(tag) } });
    }

    private async void OnDownload(object sender, RoutedEventArgs e)
    {
        if (controller is not null) await controller.DownloadDubbingAsync();
    }
}
