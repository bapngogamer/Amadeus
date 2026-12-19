using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AmadeusStandalone;

/// <summary>A look at the user's screen: a JPEG of the active monitor, or why she didn't look.</summary>
public sealed record ScreenLook(bool Ok, byte[]? Jpeg, string Title, string Reason)
{
    public static ScreenLook Skip(string reason) => new(false, null, "", reason);
}

/// <summary>
/// Takes a screenshot of the monitor the user is working on, for her screen glances.
/// Nothing is saved to disk; the picture only lives in memory for the one AI request.
/// </summary>
public static class ScreenCapture
{
    private const int MaxWidth = 1280;                       // Plenty to recognise what's going on, small to send
    private static readonly TimeSpan AwayAfter = TimeSpan.FromMinutes(3);

    public static Task<ScreenLook> CaptureAsync(IReadOnlyList<string>? skipTitles, bool requireUserPresent)
    {
        if (!OperatingSystem.IsWindows())
            return Task.FromResult(ScreenLook.Skip("screen glances only work on Windows"));

        // Its own short-lived STA thread: the WPF image encoder and per-thread DPI setting stay contained
        var done = new TaskCompletionSource<ScreenLook>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                done.SetResult(Capture(skipTitles ?? Array.Empty<string>(), requireUserPresent));
            }
            catch (Exception ex)
            {
                done.SetResult(ScreenLook.Skip($"the screenshot failed ({ex.Message})"));
            }
        })
        {
            IsBackground = true,
            Name = "Amadeus screen glance"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static ScreenLook Capture(IReadOnlyList<string> skipTitles, bool requireUserPresent)
    {
        if (requireUserPresent && UserIdleTime() > AwayAfter)
            return ScreenLook.Skip("you seem to be away from the PC");

        // Locked screen, the sign-in screen or a UAC prompt: the input desktop can't be opened
        IntPtr desktop = OpenInputDesktop(0, false, DesktopReadObjects);
        if (desktop == IntPtr.Zero) return ScreenLook.Skip("the screen is locked");
        CloseDesktop(desktop);

        IntPtr window = GetForegroundWindow();
        if (window == IntPtr.Zero) return ScreenLook.Skip("there's no active window");

        GetWindowThreadProcessId(window, out uint pid);
        if (pid == (uint)Environment.ProcessId) return ScreenLook.Skip("you're looking at her window");
        if (ProcessName(pid) is "LockApp" or "LogonUI") return ScreenLook.Skip("the screen is locked");

        string title = WindowTitle(window);
        foreach (string word in skipTitles)
        {
            if (!string.IsNullOrWhiteSpace(word) && title.Contains(word.Trim(), StringComparison.OrdinalIgnoreCase))
                return ScreenLook.Skip($"the active window looks private (its title contains \"{word.Trim()}\")");
        }

        // Real pixels on high-DPI screens (Windows 10 1607+; older versions just skip this)
        IntPtr previousDpi = IntPtr.Zero;
        try { previousDpi = SetThreadDpiAwarenessContext(DpiAwarenessPerMonitorV2); }
        catch (EntryPointNotFoundException) { }

        try
        {
            IntPtr monitor = MonitorFromWindow(window, MonitorDefaultToNearest);
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(monitor, ref info)) return ScreenLook.Skip("couldn't find the monitor");

            byte[]? jpeg = Grab(info.rcMonitor);
            return jpeg is null
                ? ScreenLook.Skip("the screenshot failed")
                : new ScreenLook(true, jpeg, title, "");
        }
        finally
        {
            if (previousDpi != IntPtr.Zero)
            {
                try { SetThreadDpiAwarenessContext(previousDpi); }
                catch (EntryPointNotFoundException) { }
            }
        }
    }

    private static byte[]? Grab(RECT area)
    {
        int width = area.Right - area.Left;
        int height = area.Bottom - area.Top;
        if (width <= 0 || height <= 0) return null;

        double scale = Math.Min(1.0, (double)MaxWidth / width);
        int outWidth = Math.Max(1, (int)Math.Round(width * scale));
        int outHeight = Math.Max(1, (int)Math.Round(height * scale));

        IntPtr screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) return null;
        IntPtr memoryDc = IntPtr.Zero, bitmap = IntPtr.Zero;
        try
        {
            memoryDc = CreateCompatibleDC(screenDc);
            bitmap = CreateCompatibleBitmap(screenDc, outWidth, outHeight);
            if (memoryDc == IntPtr.Zero || bitmap == IntPtr.Zero) return null;

            IntPtr old = SelectObject(memoryDc, bitmap);
            SetStretchBltMode(memoryDc, Halftone);
            SetBrushOrgEx(memoryDc, 0, 0, IntPtr.Zero);
            bool copied = StretchBlt(memoryDc, 0, 0, outWidth, outHeight,
                screenDc, area.Left, area.Top, width, height, SrcCopy | CaptureBlt);
            SelectObject(memoryDc, old);
            if (!copied) return null;

            var header = new BITMAPINFO
            {
                biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = outWidth,
                biHeight = -outHeight,   // Top-down rows
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0        // BI_RGB
            };
            int stride = outWidth * 4;
            var pixels = new byte[stride * outHeight];
            if (GetDIBits(memoryDc, bitmap, 0, (uint)outHeight, pixels, ref header, 0) == 0) return null;

            var source = BitmapSource.Create(outWidth, outHeight, 96, 96, PixelFormats.Bgr32, null, pixels, stride);
            var encoder = new JpegBitmapEncoder { QualityLevel = 72 };
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.ToArray();
        }
        finally
        {
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (memoryDc != IntPtr.Zero) DeleteDC(memoryDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    /// <summary>How long since the last keyboard or mouse input anywhere on the PC.</summary>
    private static TimeSpan UserIdleTime()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return TimeSpan.Zero;
        uint idleMs = unchecked((uint)Environment.TickCount - info.dwTime);
        return TimeSpan.FromMilliseconds(idleMs);
    }

    private static string WindowTitle(IntPtr window)
    {
        int length = GetWindowTextLength(window);
        if (length <= 0) return "";
        var sb = new StringBuilder(length + 1);
        GetWindowText(window, sb, sb.Capacity);
        return sb.ToString().Trim();
    }

    private static string ProcessName(uint pid)
    {
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return "";
        }
    }

    // ------------------------------------------------------------------------
    // Win32
    // ------------------------------------------------------------------------

    private const uint SrcCopy = 0x00CC0020;
    private const uint CaptureBlt = 0x40000000;
    private const int Halftone = 4;
    private const uint MonitorDefaultToNearest = 2;
    private const uint DesktopReadObjects = 0x0001;
    private static readonly IntPtr DpiAwarenessPerMonitorV2 = new(-4);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int biSize; public int biWidth; public int biHeight; public short biPlanes; public short biBitCount;
        public int biCompression; public int biSizeImage; public int biXPelsPerMeter; public int biYPelsPerMeter;
        public int biClrUsed; public int biClrImportant;
    }

    // Header plus room for the colour masks GetDIBits may write
    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public int biSize; public int biWidth; public int biHeight; public short biPlanes; public short biBitCount;
        public int biCompression; public int biSizeImage; public int biXPelsPerMeter; public int biYPelsPerMeter;
        public int biClrUsed; public int biClrImportant;
        public uint mask0, mask1, mask2, mask3;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
    [DllImport("user32.dll")] private static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int width, int height);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr hdc, int mode);
    [DllImport("gdi32.dll")] private static extern bool SetBrushOrgEx(IntPtr hdc, int x, int y, IntPtr previous);
    [DllImport("gdi32.dll")] private static extern bool StretchBlt(IntPtr dest, int x, int y, int width, int height,
        IntPtr src, int srcX, int srcY, int srcWidth, int srcHeight, uint rop);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr hdc, IntPtr bitmap, uint start, uint lines,
        byte[] bits, ref BITMAPINFO info, uint usage);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
}
