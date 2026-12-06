// SPDX-License-Identifier: AGPL-3.0-only

using System.Windows;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using CouchSubs.App.Services;
using CouchSubs.Core;
using CouchSubs.Core.Dubbing;
using System.Windows.Documents;
using System.Windows.Media.Effects;
using System.Windows.Controls;
using TextBox = CouchSubs.Core.TextBox;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace CouchSubs.App.Views;

/// <summary>
/// Ek bölgenin çevirisini bilgisayarda gösteren küçük kutu: ekranın altında ortada, her pencerenin üstünde durur,
/// odağı almaz. Süre dolunca ya da tıklanınca kapanır.
/// </summary>
public sealed class PcResultWindow : Window
{
    private static PcResultWindow? current;
    private readonly DispatcherTimer timer;
    private readonly System.Drawing.Rectangle? monitorBounds;
    private readonly bool isSubtitle;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowDisplayAffinity(nint hwnd, uint affinity);

    // Windows 10 2004+: bu pencere ekran görüntüsü alırken görünmez, oyuncuya görünür.
    private const uint WdaExcludeFromCapture = 0x11;

    internal static void KeepAboveGameVideo()
    {
        if (current is not { } window) return;
        window.Topmost = false;
        window.Topmost = true;
    }

    /// <summary>Çeviriyi gösterir; önceki kutu varsa yerine geçer.</summary>
    public static void Display(string text, int milliseconds)
    {
        current?.Close();
        current = new PcResultWindow(text, milliseconds);
        current.Show();
    }

    /// <summary>PC oyun çevirisini seçilen laptop/Agon ekranında göster.</summary>
    public static void DisplayOnMonitor(string text, int milliseconds, string displayId, TextBox? sourceBox,
        IReadOnlyList<SubtitleDisplayLine>? lines, SubtitleStyle? style = null)
    {
        current?.Close();
        System.Drawing.Rectangle? bounds;
        try { bounds = WindowsGameScreenCapture.BoundsFor(displayId); }
        catch (InvalidOperationException) { bounds = null; }
        current = new PcResultWindow(text, milliseconds, bounds, isSubtitle: true, sourceBox: sourceBox, lines: lines, style: style);
        current.Show();
    }

    public static void ClearSubtitle()
    {
        if (current is { isSubtitle: true } window) window.Close();
    }

    private static Color SampleBackdrop(System.Drawing.Rectangle screen, TextBox? box)
    {
        // Sample just outside the English text so bright glyphs do not bias the estimate.
        var y = screen.Top + Math.Clamp((int)(screen.Height * (box?.Top ?? .88)) - 6, 0, screen.Height - 1);
        try
        {
            using var sample = new System.Drawing.Bitmap(48, 1);
            using var graphics = System.Drawing.Graphics.FromImage(sample);
            graphics.CopyFromScreen(screen.Left + (screen.Width - 48) / 2, y, 0, 0, sample.Size);
            var luminance = Enumerable.Range(0, sample.Width)
                .Select(x => sample.GetPixel(x, 0))
                .Average(c => .21 * c.R + .72 * c.G + .07 * c.B);
            return Color.FromArgb(luminance >= 160 ? (byte)160 : luminance >= 80 ? (byte)142 : (byte)132, 22, 21, 19);
        }
        catch (System.ComponentModel.Win32Exception) { return Color.FromArgb(142, 22, 21, 19); }
    }

    private PcResultWindow(string text, int milliseconds, System.Drawing.Rectangle? screen = null, bool isSubtitle = false,
        TextBox? sourceBox = null, IReadOnlyList<SubtitleDisplayLine>? lines = null, SubtitleStyle? style = null)
    {
        this.isSubtitle = isSubtitle;
        monitorBounds = screen;
        var work = SystemParameters.WorkArea;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        MaxWidth = (monitorBounds?.Width ?? work.Width) * 0.7;
        Cursor = Cursors.Hand;

        var cover = screen.HasValue && SubtitlePresentation.IsReliableBox(sourceBox);
        var label = new TextBlock
        {
            Foreground = Brushes.White, FontSize = 24, TextWrapping = TextWrapping.Wrap,
            TextAlignment = isSubtitle ? TextAlignment.Center : TextAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (lines is not { Count: > 0 }) label.Text = text;
        else foreach (var line in lines)
        {
            if (label.Inlines.Count > 0) label.Inlines.Add(new LineBreak());
            if (line.Speaker is { } speaker && line.Color is { } color)
                label.Inlines.Add(new Run(speaker + ": ")
                {
                    Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color))
                });
            if (line.Parts is { Count: > 0 } parts)
                foreach (var part in parts)
                {
                    var run = new Run(part.Text);
                    if (part.Color is { } partColor)
                        run.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(partColor));
                    label.Inlines.Add(run);
                }
            else label.Inlines.Add(new Run(line.Text));
        }
        var matchBackground = isSubtitle && style?.MatchGameBackground == true;
        var backdrop = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(cover ? (byte)0xF5 : isSubtitle ? (byte)0xCE : (byte)0xEE, 0, 0, 0)),
            CornerRadius = new CornerRadius(isSubtitle ? 6 : 12)
        };
        if (matchBackground)
        {
            backdrop.Background = new SolidColorBrush(Color.FromArgb(142, 22, 21, 19));
            backdrop.CornerRadius = new CornerRadius(4);
        }
        if (cover && !matchBackground) backdrop.Effect = new DropShadowEffect { Color = Colors.Black, ShadowDepth = 0, BlurRadius = 11, Opacity = .8 };
        var panel = new Grid { Margin = cover ? new Thickness(7) : new Thickness(0) };
        label.Margin = isSubtitle ? new Thickness(8, 2, 8, 2) : new Thickness(20, 14, 20, 14);
        panel.Children.Add(backdrop);
        var sourceMask = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(18, 17, 16)),
            CornerRadius = new CornerRadius(3),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed
        };
        if (matchBackground && cover) panel.Children.Add(sourceMask);
        panel.Children.Add(label);
        Content = panel;

        // Boyut ölçüldükten sonra altta ortaya yerleştirilir.
        Loaded += (_, _) =>
        {
            var bounds = monitorBounds;
            if (bounds is null)
            {
                Left = work.Left + ((work.Width - ActualWidth) / 2);
                Top = work.Bottom - ActualHeight - 40;
                return;
            }
            // Windows Forms piksel koordinatları; WPF DPI dönüşümü burada uygulanır.
            var source = PresentationSource.FromVisual(this);
            var dpi = source?.CompositionTarget?.TransformFromDevice ?? System.Windows.Media.Matrix.Identity;
            var topLeft = dpi.Transform(new System.Windows.Point(bounds.Value.Left, bounds.Value.Top));
            var bottomRight = dpi.Transform(new System.Windows.Point(bounds.Value.Right, bounds.Value.Bottom));
            var width = bottomRight.X - topLeft.X;
            var height = bottomRight.Y - topLeft.Y;
            if (matchBackground)
                backdrop.Background = new SolidColorBrush(SampleBackdrop(bounds.Value, cover ? sourceBox : null));
            if (cover && sourceBox is { } box)
            {
                MaxWidth = width;
                MinWidth = Math.Min(width, (box.Right - box.Left) * width + 22);
                MinHeight = Math.Min(height, (box.Bottom - box.Top) * height + 22);
                if (matchBackground)
                {
                    sourceMask.Width = (box.Right - box.Left) * width + 8;
                    sourceMask.Height = (box.Bottom - box.Top) * height + 6;
                    sourceMask.Visibility = Visibility.Visible;
                }
                label.FontSize = Math.Clamp(height * .027, 16, 52);
                UpdateLayout();
                Left = Math.Clamp(topLeft.X + (box.Left + box.Right) * width / 2 - ActualWidth / 2,
                    topLeft.X, Math.Max(topLeft.X, bottomRight.X - ActualWidth));
                Top = Math.Clamp(topLeft.Y + (box.Top + box.Bottom) * height / 2 - ActualHeight / 2,
                    topLeft.Y, Math.Max(topLeft.Y, bottomRight.Y - ActualHeight));
            }
            else
            {
                Left = topLeft.X + (width - ActualWidth) / 2;
                Top = bottomRight.Y - ActualHeight - 40;
            }
            // Overlay'in tekrar OCR'a girip döngü oluşturmasını önle.
            try { SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, WdaExcludeFromCapture); }
            catch (Exception) { /* daha eski Windows'ta desteklenmez */ }
        };
        var rendered = false;
        if (isSubtitle)
            ContentRendered += (_, _) =>
            {
                rendered = true;
                LiveDiagnostics.Record("subtitle.tr.visible", line: LiveDiagnostics.LineKey(text));
            };
        MouseLeftButtonDown += (_, _) => Close();

        timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(1500, milliseconds)) };
        timer.Tick += (_, _) => Close();
        timer.Start();
        Closed += (_, _) =>
        {
            timer.Stop();
            if (rendered) LiveDiagnostics.Record("subtitle.tr.hidden", line: LiveDiagnostics.LineKey(text));
            if (ReferenceEquals(current, this)) current = null;
        };
    }
}
