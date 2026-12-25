using System;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace WiiPointer;

internal sealed class CursorLens : IDisposable
{
    private const int Diameter = 360, Zoom = 2;
    private const int SourceSize = Diameter / Zoom;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private Window? _window;
    private System.Windows.Controls.Image? _image;
    private Bitmap? _capture;
    private Graphics? _graphics;
    private nint _handle;
    public event System.Action<string>? Failed;

    public CursorLens() => _timer.Tick += (_, _) =>
    {
        try { UpdateView(); }
        catch (Win32Exception ex) { Dispose(); Failed?.Invoke(ex.Message); }
    };

    public void Toggle()
    {
        if (_window is not null) { Dispose(); return; }
        try
        {
            _capture = new Bitmap(SourceSize, SourceSize);
            _graphics = Graphics.FromImage(_capture);
            _image = new System.Windows.Controls.Image { Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
            _window = new Window
            {
                Width = Diameter, Height = Diameter, WindowStyle = WindowStyle.None,
                AllowsTransparency = true, ShowInTaskbar = false, ShowActivated = false,
                Topmost = true, ResizeMode = ResizeMode.NoResize,
                Background = System.Windows.Media.Brushes.Transparent,
                Content = CreateCircularView(_image)
            };
            _handle = new WindowInteropHelper(_window).EnsureHandle();
            int flags = GetWindowLong(_handle, -20);
            SetWindowLong(_handle, -20, flags | 0x08000020); // No activate, click through.
            if (!SetWindowDisplayAffinity(_handle, 0x11)) // WDA_EXCLUDEFROMCAPTURE
                throw new Win32Exception("Windows could not exclude the magnifier from screen capture.");
            _window.Show();
            UpdateView();
            _timer.Start();
        }
        catch { Dispose(); throw; }
    }

    private static Grid CreateCircularView(System.Windows.Controls.Image image)
    {
        var view = new Grid();
        view.Children.Add(image);
        view.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Stroke = System.Windows.Media.Brushes.DodgerBlue,
            StrokeThickness = 4,
            IsHitTestVisible = false
        });
        view.SizeChanged += (_, e) =>
        {
            double x = e.NewSize.Width / 2, y = e.NewSize.Height / 2;
            view.Clip = new EllipseGeometry(new System.Windows.Point(x, y), x, y);
        };
        return view;
    }

    private void UpdateView()
    {
        var cursor = Forms.Cursor.Position;
        var screen = Forms.Screen.FromPoint(cursor).Bounds;
        int sx = cursor.X - SourceSize / 2, sy = cursor.Y - SourceSize / 2;
        var area = Rectangle.Intersect(screen, new Rectangle(sx, sy, SourceSize, SourceSize));
        _graphics!.Clear(System.Drawing.Color.FromArgb(25, 25, 25));
        if (area.Width > 0 && area.Height > 0)
            CaptureScreen(_graphics, area, sx, sy);
        DrawCursor(sx, sy);
        nint bitmap = _capture!.GetHbitmap();
        try { _image!.Source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); }
        finally { DeleteObject(bitmap); }

        int x = cursor.X + 24 + Diameter <= screen.Right ? cursor.X + 24 : cursor.X - Diameter - 24;
        int y = cursor.Y + 24 + Diameter <= screen.Bottom ? cursor.Y + 24 : cursor.Y - Diameter - 24;
        x = Math.Clamp(x, screen.Left, Math.Max(screen.Left, screen.Right - Diameter));
        y = Math.Clamp(y, screen.Top, Math.Max(screen.Top, screen.Bottom - Diameter));
        if (!SetWindowPos(_handle, -1, x, y, Diameter, Diameter, 0x0010))
            throw new Win32Exception("Windows could not position the magnifier.");
    }

    private static void CaptureScreen(Graphics graphics, Rectangle area, int sourceX, int sourceY)
    {
        // Graphics.CopyFromScreen rejects combined flags. BitBlt accepts CAPTUREBLT with SRCCOPY.
        const uint operation = (uint)(CopyPixelOperation.SourceCopy | CopyPixelOperation.CaptureBlt);
        nint screenDc = GetDC(0);
        if (screenDc == 0)
            throw new Win32Exception("Windows could not open the screen for magnification.");
        try
        {
            nint targetDc = graphics.GetHdc();
            try
            {
                if (!BitBlt(targetDc, area.X - sourceX, area.Y - sourceY, area.Width, area.Height,
                    screenDc, area.X, area.Y, operation))
                    throw new Win32Exception("Windows could not capture the screen for magnification.");
            }
            finally { graphics.ReleaseHdc(targetDc); }
        }
        finally { ReleaseDC(0, screenDc); }
    }

    private void DrawCursor(int sourceX, int sourceY)
    {
        var cursor = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        if (!GetCursorInfo(ref cursor) || (cursor.Flags & 1) == 0 ||
            !GetIconInfo(cursor.Handle, out var icon)) return;
        try
        {
            nint dc = _graphics!.GetHdc();
            try { DrawIconEx(dc, cursor.X - sourceX - icon.HotspotX, cursor.Y - sourceY - icon.HotspotY,
                cursor.Handle, 0, 0, 0, 0, 3); }
            finally { _graphics.ReleaseHdc(dc); }
        }
        finally
        {
            if (icon.Mask != 0) DeleteObject(icon.Mask);
            if (icon.Color != 0) DeleteObject(icon.Color);
        }
    }

    public void Dispose()
    {
        _timer.Stop();
        _window?.Close();
        _window = null;
        _image = null;
        _handle = 0;
        _graphics?.Dispose();
        _graphics = null;
        _capture?.Dispose();
        _capture = null;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(nint window, int index, int flags);
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")]
    private static extern nint GetDC(nint window);
    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(nint target, int x, int y, int width, int height,
        nint source, int sourceX, int sourceY, uint operation);
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint handle);
    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo { public int Size, Flags; public nint Handle; public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo { public int IsIcon, HotspotX, HotspotY; public nint Mask, Color; }
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(nint window, uint affinity);
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] private static extern bool GetIconInfo(nint icon, out IconInfo info);
    [DllImport("user32.dll")] private static extern bool DrawIconEx(
        nint dc, int x, int y, nint icon, int width, int height, uint step, nint brush, uint flags);
}
