// SPDX-License-Identifier: AGPL-3.0-only

using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using CouchSubs.Core;
using CouchSubs.Shell;

namespace CouchSubs.App.Services;

/// <summary>
/// Win32 EnumDisplayMonitors üzerinden bağlı ekranları tespit eder. Windows Forms referansı yok:
/// WPF arayüzüne UserControl / Application isim çakışması getirmez.
/// </summary>
internal sealed class WindowsGameScreenCapture : IGameScreenCapture, IDisposable
{
    private const uint PrimaryFlag = 1;
    private readonly object captureGate = new();
    private readonly CaptureSurface full = new();
    private readonly CaptureSurface subtitle = new();
    private bool disposed;

    private sealed class CaptureSurface : IDisposable
    {
        private Bitmap? bitmap;
        private Graphics? graphics;

        public Frame Capture(Rectangle bounds)
        {
            if (bitmap?.Size != bounds.Size)
            {
                Dispose();
                bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
                try { graphics = Graphics.FromImage(bitmap); }
                catch
                {
                    Dispose();
                    throw;
                }
            }

            graphics!.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size, CopyPixelOperation.SourceCopy);
            var locked = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size),
                ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try { return Frame.Copy(locked.Scan0, bitmap.Width, bitmap.Height, locked.Stride); }
            finally { bitmap.UnlockBits(locked); }
        }

        public void Dispose()
        {
            graphics?.Dispose();
            graphics = null;
            bitmap?.Dispose();
            bitmap = null;
        }
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Device;
    }

    private delegate bool EnumMonitor(nint hMonitor, nint hdc, nint bounds, nint data);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(nint hdc, nint rect, EnumMonitor callback, nint data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);

    private sealed record FoundDisplay(string Id, Rectangle Bounds, bool Primary);

    private static List<FoundDisplay> Enumerate()
    {
        var screens = new List<FoundDisplay>();
        EnumMonitor callback = (monitor, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>(), Device = "" };
            if (!GetMonitorInfo(monitor, ref info)) return true;
            var rect = info.Monitor;
            var width = rect.Right - rect.Left;
            var height = rect.Bottom - rect.Top;
            if (width > 0 && height > 0)
                screens.Add(new FoundDisplay(info.Device,
                    new Rectangle(rect.Left, rect.Top, width, height), (info.Flags & PrimaryFlag) != 0));
            return true;
        };
        if (!EnumDisplayMonitors(0, 0, callback, 0) || screens.Count == 0)
            throw new InvalidOperationException("Windows ekranları tespit edilemedi.");
        return screens;
    }

    internal static Rectangle BoundsFor(string id)
    {
        var screens = Enumerate();
        var screen = screens.FirstOrDefault(s => s.Id == id)
            ?? screens.FirstOrDefault(s => s.Primary) ?? screens[0];
        return screen.Bounds;
    }

    internal static void PlaceOverlay(nint handle, string displayId)
    {
        var bounds = BoundsFor(displayId);
        const uint noActivateOrReorder = 0x0014;
        SetWindowPos(handle, 0, bounds.Left, bounds.Top, bounds.Width, bounds.Height, noActivateOrReorder);
    }

    public IReadOnlyList<GameDisplay> Displays() =>
        Enumerate().Select((screen, index) => new GameDisplay(
            screen.Id,
            $"{(screen.Primary ? "Birincil ekran" : "Bağlı monitör")} {index + 1} — {screen.Bounds.Width}×{screen.Bounds.Height} ({screen.Id})",
            screen.Primary)).ToArray();

    public Frame Capture(string displayId)
    {
        var frame = CaptureBounds(full, BoundsFor(displayId));
        if (frame.IsBlack())
            throw new InvalidOperationException("Oyun ekranı siyah. PXPlay’i pencereli veya kenarlıksız modda dene.");
        return frame;
    }

    public Frame CaptureSubtitle(string displayId, CropRegion region)
    {
        var bounds = BoundsFor(displayId);
        var left = bounds.Left + Math.Clamp((int)Math.Floor(bounds.Width * region.Left), 0, bounds.Width - 1);
        var top = bounds.Top + Math.Clamp((int)Math.Floor(bounds.Height * region.Top), 0, bounds.Height - 1);
        var right = bounds.Left + Math.Clamp((int)Math.Ceiling(bounds.Width * region.Right), left - bounds.Left + 1, bounds.Width);
        var bottom = bounds.Top + Math.Clamp((int)Math.Ceiling(bounds.Height * region.Bottom), top - bounds.Top + 1, bounds.Height);
        return CaptureBounds(subtitle, Rectangle.FromLTRB(left, top, right, bottom));
    }

    private Frame CaptureBounds(CaptureSurface surface, Rectangle bounds)
    {
        lock (captureGate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return surface.Capture(bounds);
        }
    }

    public void Dispose()
    {
        lock (captureGate)
        {
            disposed = true;
            full.Dispose();
            subtitle.Dispose();
        }
    }
}
