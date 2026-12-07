using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace PortalAIHost.App.Services;

/// <summary>
/// Captures a PNG image of Portal AI Host's own window ONLY using Win32 <c>PrintWindow</c>.
/// Never captures the desktop, other windows, or the full screen.
/// </summary>
public sealed class WindowScreenshotCapture : IWindowScreenshotCapturer
{
    private const uint PW_RENDERFULLCONTENT = 0x00000002;
    private const uint DIB_RGB_COLORS = 0;
    private const uint BI_RGB = 0;

    private readonly Func<nint> _hwndProvider;

    public WindowScreenshotCapture(Func<nint> hwndProvider)
    {
        _hwndProvider = hwndProvider;
    }

    public async Task<FeedbackScreenshot?> CaptureOwnWindowAsync(CancellationToken ct = default)
    {
        var hwnd = _hwndProvider();
        if (hwnd == 0 || !IsWindow(hwnd) || !GetWindowRect(hwnd, out var rect))
        {
            return null;
        }

        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        var pixels = CaptureWindowBgra(hwnd, width, height);
        if (pixels is null)
        {
            return null;
        }

        ct.ThrowIfCancellationRequested();
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(
            BitmapPixelFormat.Bgra8,
            BitmapAlphaMode.Ignore,
            (uint)width,
            (uint)height,
            96,
            96,
            pixels);
        await encoder.FlushAsync();

        var png = new byte[stream.Size];
        stream.Seek(0);
        await stream.ReadAsync(png.AsBuffer(), (uint)png.Length, InputStreamOptions.None);
        return new FeedbackScreenshot(png, width, height);
    }

    private static byte[]? CaptureWindowBgra(nint hwnd, int width, int height)
    {
        nint windowDc = 0;
        nint memDc = 0;
        nint bitmap = 0;
        nint prevObj = 0;
        try
        {
            windowDc = GetWindowDC(hwnd);
            if (windowDc == 0) return null;

            memDc = CreateCompatibleDC(windowDc);
            if (memDc == 0) return null;

            bitmap = CreateCompatibleBitmap(windowDc, width, height);
            if (bitmap == 0) return null;

            prevObj = SelectObject(memDc, bitmap);
            if (!PrintWindow(hwnd, memDc, PW_RENDERFULLCONTENT) && !PrintWindow(hwnd, memDc, 0))
            {
                return null;
            }

            var bmi = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height, // top-down DIB
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = BI_RGB,
                },
            };

            var buffer = new byte[width * height * 4];
            var lines = GetDIBits(memDc, bitmap, 0, (uint)height, buffer, ref bmi, DIB_RGB_COLORS);
            return lines > 0 ? buffer : null;
        }
        finally
        {
            if (prevObj != 0 && memDc != 0) SelectObject(memDc, prevObj);
            if (bitmap != 0) DeleteObject(bitmap);
            if (memDc != 0) DeleteDC(memDc);
            if (windowDc != 0) ReleaseDC(hwnd, windowDc);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(nint hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern nint GetWindowDC(nint hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint hWnd, nint hDC);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PrintWindow(nint hwnd, nint hdcBlt, uint nFlags);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint hdc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(nint hdc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleBitmap(nint hdc, int cx, int cy);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint hdc, nint h);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(nint ho);

    [DllImport("gdi32.dll", SetLastError = false)]
    private static extern int GetDIBits(
        nint hdc,
        nint hbm,
        uint start,
        uint cLines,
        [Out] byte[] lpvBits,
        ref BITMAPINFO lpbmi,
        uint usage);
}
