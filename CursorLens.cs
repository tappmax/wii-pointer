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
    private const int Width = 440, Height = 280, Zoom = 2;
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
            _capture = new Bitmap(Width / Zoom, Height / Zoom);
            _graphics = Graphics.FromImage(_capture);
            _image = new System.Windows.Controls.Image { Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
            _window = new Window
            {
                Width = Width, Height = Height, WindowStyle = WindowStyle.None,
                AllowsTransparency = true, ShowInTaskbar = false, ShowActivated = false,
                Topmost = true, ResizeMode = ResizeMode.NoResize,
                Background = System.Windows.Media.Brushes.Transparent,
                Content = new Border { Child = _image, BorderThickness = new Thickness(2),
                    BorderBrush = System.Windows.Media.Brushes.DodgerBlue }
            };
            _handle = new WindowInteropHelper(_window).EnsureHandle();
            int flags = GetWindowLong(_handle, -20);
            SetWindowLong(_handle, -20, flags | 0x08000020); // No activate, click through.
            UpdateView();
            _window.Show();
            UpdateView();
            _timer.Start();
        }
        catch { Dispose(); throw; }
    }

    private void UpdateView()
    {
        var cursor = Forms.Cursor.Position;
        var desktop = Forms.SystemInformation.VirtualScreen;
        var screen = Forms.Screen.FromPoint(cursor).Bounds;
        int sourceWidth = Width / Zoom, sourceHeight = Height / Zoom;
        int sx = Math.Clamp(cursor.X - sourceWidth / 2, desktop.Left, desktop.Right - sourceWidth);
        int sy = Math.Clamp(cursor.Y - sourceHeight / 2, desktop.Top, desktop.Bottom - sourceHeight);

        // SourceCopy omits layered windows, including our own lens.
        _graphics!.CopyFromScreen(sx, sy, 0, 0, new System.Drawing.Size(sourceWidth, sourceHeight), CopyPixelOperation.SourceCopy);
        nint bitmap = _capture!.GetHbitmap();
        try { _image!.Source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()); }
        finally { DeleteObject(bitmap); }

        int x = cursor.X + 24 + Width <= screen.Right ? cursor.X + 24 : cursor.X - Width - 24;
        int y = cursor.Y + 24 + Height <= screen.Bottom ? cursor.Y + 24 : cursor.Y - Height - 24;
        x = Math.Clamp(x, screen.Left, Math.Max(screen.Left, screen.Right - Width));
        y = Math.Clamp(y, screen.Top, Math.Max(screen.Top, screen.Bottom - Height));
        if (!SetWindowPos(_handle, -1, x, y, Width, Height, 0x0010))
            throw new Win32Exception("Windows could not position the magnifier.");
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
    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint handle);
}
