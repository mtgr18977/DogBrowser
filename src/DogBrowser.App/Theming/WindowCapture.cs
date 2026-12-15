using System.Runtime.InteropServices;
using Windows.Graphics.Imaging;

namespace DogBrowser.App.Theming;

/// <summary>
/// Saves a picture of a window as PNG. Used by the screenshot tour (--screenshots) that
/// CI runs, so the real app's look can be checked without a Windows machine at hand.
/// Two ways: PrintWindow asks the window to draw itself (works when covered or partly off
/// screen); a screen copy grabs exactly what is visible (includes popups and web content
/// in every case). The tour saves both.
/// </summary>
internal static class WindowCapture
{
    public static async Task SaveAsync(nint hwnd, string pathWithoutExtension)
    {
        var r = Bounds(hwnd);
        int w = r.Right - r.Left, h = r.Bottom - r.Top;
        if (w <= 0 || h <= 0)
            return;

        if (Capture(hwnd, r, fromScreen: false) is { } own)
            await SavePngAsync(pathWithoutExtension + ".png", own, w, h);
        if (Capture(hwnd, r, fromScreen: true) is { } screen)
            await SavePngAsync(pathWithoutExtension + "-tela.png", screen, w, h);
    }

    private static RECT Bounds(nint hwnd)
    {
        // The visible frame, without the invisible resize borders and shadow.
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out var frame, Marshal.SizeOf<RECT>()) == 0)
            return frame;
        GetWindowRect(hwnd, out var r);
        return r;
    }

    private static byte[]? Capture(nint hwnd, RECT r, bool fromScreen)
    {
        int w = r.Right - r.Left, h = r.Bottom - r.Top;
        var screenDc = GetDC(0);
        var memDc = CreateCompatibleDC(screenDc);
        var bmp = CreateCompatibleBitmap(screenDc, w, h);
        var old = SelectObject(memDc, bmp);
        try
        {
            bool ok;
            if (fromScreen)
            {
                ok = BitBlt(memDc, 0, 0, w, h, screenDc, r.Left, r.Top, SRCCOPY | CAPTUREBLT);
            }
            else
            {
                // PrintWindow draws the whole window including the invisible borders: draw it
                // into a larger bitmap, then keep the visible frame only.
                GetWindowRect(hwnd, out var outer);
                int ow = outer.Right - outer.Left, oh = outer.Bottom - outer.Top;
                var fullDc = CreateCompatibleDC(screenDc);
                var full = CreateCompatibleBitmap(screenDc, ow, oh);
                var oldFull = SelectObject(fullDc, full);
                ok = PrintWindow(hwnd, fullDc, PW_RENDERFULLCONTENT)
                     && BitBlt(memDc, 0, 0, w, h, fullDc, r.Left - outer.Left, r.Top - outer.Top, SRCCOPY);
                SelectObject(fullDc, oldFull);
                DeleteObject(full);
                DeleteDC(fullDc);
            }
            if (!ok)
                return null;

            var info = new BITMAPINFOHEADER
            {
                biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = w,
                biHeight = -h, // top-down rows
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0, // BI_RGB
            };
            var pixels = new byte[w * h * 4];
            SelectObject(memDc, old);
            if (GetDIBits(memDc, bmp, 0, (uint)h, pixels, ref info, 0) == 0)
                return null;
            for (var i = 3; i < pixels.Length; i += 4)
                pixels[i] = 255; // GDI leaves alpha undefined
            return pixels;
        }
        finally
        {
            SelectObject(memDc, old);
            DeleteObject(bmp);
            DeleteDC(memDc);
            ReleaseDC(0, screenDc);
        }
    }

    private static async Task SavePngAsync(string path, byte[] bgra, int w, int h)
    {
        await using var file = File.Create(path);
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, file.AsRandomAccessStream());
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)w, (uint)h, 96, 96, bgra);
        await encoder.FlushAsync();
    }

    // ---- Win32 ----

    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private const uint PW_RENDERFULLCONTENT = 2;
    private const int SRCCOPY = 0x00CC0020;
    private const int CAPTUREBLT = 0x40000000;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int biSize;
        public int biWidth;
        public int biHeight;
        public short biPlanes;
        public short biBitCount;
        public int biCompression;
        public int biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public int biClrUsed;
        public int biClrImportant;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out RECT value, int size);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hwnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(nint hwnd, nint hdc, uint flags);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint hwnd, nint hdc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint hdc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleBitmap(nint hdc, int w, int h);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint hdc, nint obj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint obj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(nint hdc);

    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(nint dest, int x, int y, int w, int h, nint src, int sx, int sy, int rop);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(nint hdc, nint bmp, uint start, uint lines, [Out] byte[] bits, ref BITMAPINFOHEADER info, uint usage);
}
