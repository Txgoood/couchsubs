// SPDX-License-Identifier: AGPL-3.0-only

using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Navigation;
using CouchSubs.Core;
using CouchSubs.Shell;

namespace CouchSubs.App.Views;

public partial class SettingsWindow : Window
{
    private static readonly (string Code, string Name)[] Languages =
        [("en", "English"), ("ja", "Japanese"), ("de", "German"), ("fr", "French"), ("es", "Spanish")];

    /// <summary>Ek bölgeler ilk açıldığında (sağ üst köşe, sağ alt köşe, ekranın ortası) bu alanlarla başlar.</summary>
    private static readonly CropRegion[] ExtraDefaults = [new(0.05, 0.28, 0.60, 0.97), new(0.72, 0.95, 0.60, 0.97), new(0.35, 0.65, 0.30, 0.70)];

    private readonly AppController controller;
    private bool loading = true;
    /// <summary>Çerçevesi düzenlenen bölge: 0 altyazı, 1, 2 ve 3 ek bölgeler.</summary>
    private int area;

    internal SettingsWindow(AppController controller)
    {
        this.controller = controller;
        InitializeComponent();
        DataContext = controller;
        SelectSection(0);
        var version = Assembly.GetEntryAssembly()?.GetName().Version;
        BuildInfo.Text = version is null ? "" : $"CouchSubs v{version.Major}.{version.Minor}.{version.Build} · Build #{version.Revision}";
        var settings = controller.Settings;
        // Every action is editable. The previous F11/F12 and Num 0/1/2/3/8
        // values remain the defaults for existing settings files.
        var hotkeyValues = HotkeyAssignments.From(settings).AllKeys();
        var pickers = AllHotkeyPickers;
        for (int i = 0; i < pickers.Length; i++)
        {
            foreach (var key in Enumerable.Range(0x70, 11).Concat(Enumerable.Range(0x60, 10)))
            {
                var label = HotkeyAssignments.KeyLabel(key);
                pickers[i].Items.Add(new ComboBoxItem
                {
                    Content = label,
                    Tag = key,
                    IsSelected = hotkeyValues[i] == key
                });
            }
        }
        UpdateActionKeys();
        TextSize.Value = Math.Clamp(settings.Style.FontSize, TextSize.Minimum, TextSize.Maximum);
        TextSizeValue.Text = ((int)TextSize.Value).ToString();
        Position.Value = settings.Style.BottomPercent;
        Placement.SelectedItem = Placement.Items.Cast<ComboBoxItem>().First(item => (string)item.Tag == settings.Style.Placement.ToString());
        ShowPlacement(settings.Style.Placement);
        BackgroundOpacity.Value = settings.Style.Background;
        MatchGameBackground.IsChecked = settings.Style.MatchGameBackground;
        Bold.IsChecked = settings.Style.Bold;
        SubtitleColor.SelectedItem = SubtitleColor.Items.Cast<ComboBoxItem>()
            .First(item => (string)item.Tag == settings.Style.TextColor.ToString());
        SubtitleTiming.SelectedItem = SubtitleTiming.Items.Cast<ComboBoxItem>()
            .First(item => (string)item.Tag == settings.Style.Timing.ToString());
        // Yalnız çeviri modeli olan diller listelenir; tek dil varsa seçim gösterilmez.
        foreach (var (code, name) in Languages.Where(l => controller.SupportsLanguage(l.Code)))
            GameLanguage.Items.Add(new ComboBoxItem { Content = Localizer.Current[name], Tag = code, IsSelected = code == settings.SourceLanguage });
        LanguageCard.Visibility = GameLanguage.Items.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        (controller.IsPcMode ? FreePc : settings.FreeAreaTarget switch
            { ResultTarget.Pc => FreePc, ResultTarget.Both => FreeBoth, _ => FreeTv }).IsChecked = true;
        FreeTv.IsEnabled = FreeBoth.IsEnabled = !controller.IsPcMode;
        Region.Frame = controller.LastFrame;
        ObsAddress.Text = $"http://localhost:{controller.ServerPort}/obs";
        ObsScreenAddress.Text = $"{ObsAddress.Text}?layer=screen";
        ShowArea(0);
        // Num 8: oyunun o anki görüntüsü önizlemeye alınır.
        controller.SnapshotRequested += OnSnapshot;
        Closed += (_, _) => controller.SnapshotRequested -= OnSnapshot;
        AutoWorldText.IsChecked = settings.AutoWorldText;
        PcPerformanceProfile.IsChecked = settings.PcPerformanceProfile;
        Dubbing.Attach(controller);
        ShowDeepL();
        if (controller.HasDeepLKey) _ = ShowDeepLUsageAsync();
        loading = false;
    }

    internal void SelectSection(int index) => SettingsNavigation.SelectedIndex = index;

    private void OnSectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, SettingsNavigation) || SettingsPages is null || SettingsNavigation.SelectedIndex < 0)
            return;
        for (var i = 0; i < SettingsPages.Children.Count; i++)
            SettingsPages.Children[i].Visibility = i == SettingsNavigation.SelectedIndex ? Visibility.Visible : Visibility.Collapsed;
        SettingsScroll.ScrollToTop();
    }

    private ComboBox[] AllHotkeyPickers =>
        [ScreenHotkeyPicker, FreeAreaHotkeyPicker, PauseHotkeyPicker,
         Region1HotkeyPicker, Region2HotkeyPicker, Region3HotkeyPicker, SnapshotHotkeyPicker];

    private void OnHotkeysChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading) return;
        var pickers = AllHotkeyPickers;
        if (pickers.Any(p => p.SelectedItem is not ComboBoxItem { Tag: int })) return;

        var selected = pickers.Select(p => (int)((ComboBoxItem)p.SelectedItem).Tag).ToArray();
        var mapping = new HotkeyAssignments(
            selected[0], selected[1], selected[2], selected[3],
            selected[4], selected[5], selected[6]);

        if (!mapping.IsValid)
        {
            // Never save conflicting bindings: Windows RegisterHotKey would silently
            // leave one action unreachable. Restore ALL seven previous assignments.
            loading = true;
            try
            {
                var prior = HotkeyAssignments.From(controller.Settings).AllKeys();
                for (int i = 0; i < pickers.Length; i++)
                {
                    var key = prior[i];
                    pickers[i].SelectedItem = pickers[i].Items.Cast<ComboBoxItem>()
                        .FirstOrDefault(item => item.Tag is int value && value == key);
                }
            }
            finally { loading = false; }
            MessageBox.Show(
                "Tuş çakışması veya geçersiz kısayol. Her işlev için farklı bir F1–F11 veya Num 0–9 tuşu seç.",
                "Kısayol çakışması", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        controller.Settings = mapping.ApplyTo(controller.Settings);
        UpdateActionKeys();
    }

    private void UpdateActionKeys()
    {
        var mapping = HotkeyAssignments.From(controller.Settings);
        ScreenActionButton.Content = $"Ekranı çevir · {HotkeyAssignments.KeyLabel(mapping.Screen)}";
        FreeAreaActionButton.Content = $"Alan seç · {HotkeyAssignments.KeyLabel(mapping.FreeArea)}";
        RefreshPictureButton.Content = $"Görüntüyü yenile · {HotkeyAssignments.KeyLabel(mapping.Snapshot)}";
        ScreenActionButton.IsEnabled = FreeAreaActionButton.IsEnabled = controller.IsRunning;
    }

    private async void OnScreenAction(object sender, RoutedEventArgs e)
    {
        Close();
        await Task.Delay(350);
        await controller.TranslateScreenAsync();
    }

    private async void OnFreeAreaAction(object sender, RoutedEventArgs e)
    {
        Close();
        await Task.Delay(350);
        await FreeAreaWindow.OpenAsync(controller);
    }

    private void OnObsScreenCopy(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(ObsScreenAddress.Text); }
        catch (System.Runtime.InteropServices.COMException) { }
    }

    private void ShowDeepL()
    {
        var saved = controller.HasDeepLKey;
        DeepLNewKey.Visibility = saved ? Visibility.Collapsed : Visibility.Visible;
        DeepLSaved.Visibility = saved ? Visibility.Visible : Visibility.Collapsed;
        var wasLoading = loading;
        loading = true;
        DeepLOn.IsChecked = controller.Settings.OnlineTranslation;
        loading = wasLoading;
    }

    private void ShowDeepLStatus(OnlineKeyCheck check)
    {
        DeepLStatus.Visibility = Visibility.Visible;
        DeepLStatus.Text = check.State switch
        {
            OnlineKeyState.Valid => Localizer.Current.Format("This month: %1$@ of %2$@ characters used.",
                check.Used.ToString("N0"), check.Limit.ToString("N0")),
            OnlineKeyState.QuotaExceeded when !controller.ModelInstalled => "DeepL kotası doldu. Çeviriye devam etmek için yerel modeli indir.",
            OnlineKeyState.QuotaExceeded => Localizer.Current["This month's DeepL limit is used up. Until it renews, the translation model on this computer translates."],
            OnlineKeyState.Invalid => Localizer.Current["DeepL did not accept this key. Copy it again from your DeepL account page."],
            _ => Localizer.Current["DeepL could not be reached. Check your internet connection."],
        };
    }

    private async Task ShowDeepLUsageAsync() => ShowDeepLStatus(await controller.CheckDeepLKeyAsync());

    private async void OnDeepLSave(object sender, RoutedEventArgs e)
    {
        DeepLSave.IsEnabled = false;
        try
        {
            var check = await controller.SetDeepLKeyAsync(DeepLKey.Password);
            ShowDeepLStatus(check);
            if (controller.HasDeepLKey) DeepLKey.Clear();
            ShowDeepL();
        }
        finally
        {
            DeepLSave.IsEnabled = true;
        }
    }

    private void OnAutoWorldText(object sender, RoutedEventArgs e) =>
        Update(s => s with { AutoWorldText = AutoWorldText.IsChecked == true });

    private void OnPcPerformanceProfile(object sender, RoutedEventArgs e) =>
        Update(s => s with { PcPerformanceProfile = PcPerformanceProfile.IsChecked == true });

    private void OnDeepLToggle(object sender, RoutedEventArgs e) => Update(s => s with { OnlineTranslation = DeepLOn.IsChecked == true });

    private void OnDeepLRemove(object sender, RoutedEventArgs e)
    {
        controller.RemoveDeepLKey();
        DeepLStatus.Visibility = Visibility.Collapsed;
        ShowDeepL();
    }

    private void OnLink(object sender, RequestNavigateEventArgs e) =>
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });

    public static void Open(Window? owner, AppController controller) =>
        new SettingsWindow(controller) { Owner = owner }.ShowDialog();

    private void Update(Func<UserSettings, UserSettings> change)
    {
        if (!loading) controller.Settings = change(controller.Settings);
    }

    private void OnTextSize(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (loading) return;
        var size = (int)Math.Round(e.NewValue);
        TextSizeValue.Text = size.ToString();
        Update(s => s with { Style = s.Style with { FontSize = size } });
    }

    private void OnFreeTarget(object sender, RoutedEventArgs e)
    {
        if (loading || sender is not RadioButton { Tag: string tag }) return;
        var target = Enum.Parse<ResultTarget>(tag);
        Update(s => s with { FreeAreaTarget = target });
    }

    /// <summary>Önizlemeyi oyunun şu anki görüntüsüyle yeniler (çerçeve olduğu gibi kalır).</summary>
    private async void OnRefresh(object sender, RoutedEventArgs e) => await RefreshPictureAsync();

    private void OnSnapshot() => Dispatcher.BeginInvoke(new Action(async () => await RefreshPictureAsync()));

    private async Task RefreshPictureAsync()
    {
        var frame = await controller.CaptureSnapshotAsync();
        if (IsLoaded) Region.Frame = frame;
    }

    private void OnPosition(object sender, RoutedPropertyChangedEventArgs<double> e) =>
        Update(s => s with { Style = s.Style with { BottomPercent = (int)Math.Round(e.NewValue) } });

    private void OnPositionStart(object sender, System.Windows.Input.MouseButtonEventArgs e) => controller.SendTestSubtitle();

    private void OnPlacement(object sender, SelectionChangedEventArgs e)
    {
        if (Placement.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        var placement = Enum.Parse<SubtitlePlacement>(tag);
        ShowPlacement(placement);
        Update(s => s with { Style = s.Style with { Placement = placement } });
    }

    /// <summary>Elle ayarlanan yükseklik yalnız sabit yerleşimde anlamlıdır.</summary>
    private void ShowPlacement(SubtitlePlacement placement)
    {
        var isFixed = placement == SubtitlePlacement.Fixed;
        FixedPanel.Visibility = isFixed ? Visibility.Visible : Visibility.Collapsed;
        FollowsHint.Visibility = isFixed ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnMatchGameBackground(object sender, RoutedEventArgs e) =>
        Update(s => s with { Style = s.Style with { MatchGameBackground = MatchGameBackground.IsChecked == true } });

    private void OnBackground(object sender, RoutedPropertyChangedEventArgs<double> e) =>
        Update(s => s with { Style = s.Style with { Background = (int)Math.Round(e.NewValue) } });

    private void OnSubtitleColor(object sender, SelectionChangedEventArgs e)
    {
        if (loading || SubtitleColor.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        Update(s => s with { Style = s.Style with { TextColor = Enum.Parse<SubtitleTextColor>(tag) } });
    }

    private void OnSubtitleTiming(object sender, SelectionChangedEventArgs e)
    {
        if (loading || SubtitleTiming.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        Update(s => s with { Style = s.Style with { Timing = Enum.Parse<SubtitleTimingMode>(tag) } });
    }

    private void OnBold(object sender, RoutedEventArgs e) =>
        Update(s => s with { Style = s.Style with { Bold = Bold.IsChecked == true } });

    private void OnLanguage(object sender, SelectionChangedEventArgs e)
    {
        if (GameLanguage.SelectedItem is ComboBoxItem { Tag: string code }) Update(s => s with { SourceLanguage = code });
    }

    private void OnRegion(object? sender, CropRegion region)
    {
        var slot = area;
        Update(s => slot == 0 ? s with { Region = region } : s.WithExtraRegion(slot, region));
    }

    private void OnArea(object sender, RoutedEventArgs e)
    {
        if (!loading && sender is RadioButton { Tag: string tag }) ShowArea(int.Parse(tag));
    }

    /// <summary>Seçilen bölgenin çerçevesini gösterir; ek bölge kapalıysa çerçeve düzenlenemez.</summary>
    private void ShowArea(int slot)
    {
        area = slot;
        var wasLoading = loading;
        loading = true;
        var text = Localizer.Current;
        var settings = controller.Settings;
        if (slot == 0)
        {
            UseArea.Visibility = Visibility.Collapsed;
            ExtraTargetPanel.Visibility = Visibility.Collapsed;
            Region.IsEnabled = true;
            Region.DefaultRegion = new CropRegion();
            Region.ShowRegion(settings.Region);
            AreaHint.Text = text["Drag on the picture to draw the area where the game shows its subtitles. Drag the edges to resize it, or the inside to move it."];
        }
        else
        {
            var extra = settings.ExtraRegion(slot);
            UseArea.Visibility = Visibility.Visible;
            UseArea.IsChecked = extra is not null;
            ExtraTargetPanel.Visibility = Visibility.Visible;
            (settings.ExtraTarget(slot) switch { ResultTarget.Pc => ExtraPc, ResultTarget.Both => ExtraBoth, _ => ExtraTv }).IsChecked = true;
            Region.IsEnabled = extra is not null;
            Region.DefaultRegion = ExtraDefaults[slot - 1];
            Region.ShowRegion(extra ?? ExtraDefaults[slot - 1]);
            AreaHint.Text = text["Draw the area to translate, for example a quest panel. While you play, press the key you assigned in Keyboard Shortcuts to read and translate it once. Choose where the result shows. It works even when CouchSubs is in the background."];
        }
        loading = wasLoading;
    }

    private void OnExtraTarget(object sender, RoutedEventArgs e)
    {
        if (loading || area == 0 || sender is not RadioButton { Tag: string tag }) return;
        var slot = area;
        var target = Enum.Parse<ResultTarget>(tag);
        Update(s => s.WithExtraTarget(slot, target));
    }

    private void OnUseArea(object sender, RoutedEventArgs e)
    {
        if (loading || area == 0) return;
        var on = UseArea.IsChecked == true;
        Region.IsEnabled = on;
        var slot = area;
        var region = Region.Region;
        Update(s => s.WithExtraRegion(slot, on ? region : null));
    }

    private async void OnUpdatePrivateFirewall(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button) return;
        button.IsEnabled = false;
        PrivateFirewallStatus.Text = "Windows onayı bekleniyor.";
        var updated = await controller.AllowThroughFirewallAsync();
        PrivateFirewallStatus.Text = updated
            ? "Özel yerel ağ izni doğrulandı."
            : "Özel ağ izni doğrulanamadı. Windows güvenlik duvarı ayarlarını kontrol et.";
        button.IsEnabled = true;
    }

    private void OnTest(object sender, RoutedEventArgs e) => controller.SendTestSubtitle();

    private void OnAbout(object sender, RoutedEventArgs e) => AboutWindow.Open(this);

    private void OnReset(object sender, RoutedEventArgs e)
    {
        var text = Localizer.Current;
        var answer = MessageBox.Show(this, text["The saved PS5, account and TV connection will be removed."], text["Set up again?"],
            MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.OK) return;
        controller.ResetSetup();
        Close();
    }

    private void OnReferenceVideo(object sender, RoutedEventArgs e) =>
        new ReferenceVideoWindow { Owner = this }.ShowDialog();

    private void OnDone(object sender, RoutedEventArgs e) => Close();

    private void OnObsCopy(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(ObsAddress.Text);
            ObsCopy.Content = Localizer.Current["Copied"];
        }
        catch (System.Runtime.InteropServices.COMException) { }
    }
}
