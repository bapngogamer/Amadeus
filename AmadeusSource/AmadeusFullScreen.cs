using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace AmadeusStandalone;

// ============================================================================
// Full screen: her window fills the screen like a maximized window: a grey title bar on top (the title in the middle;
// minimize, her desktop window and close on the right), the game's Amadeus screen under it, behind her. The taskbar
// stays in view (fullScreen.showTaskbar). It's how she starts (fullScreen.enabled); F11 or Alt+Enter, or right-click >
// FULL SCREEN, switches to her see-through window on the desktop and back for the session. The pictures are the
// user's own files from the game, in
// amadeus_ui\backgrounds (keep them on this PC, never share them):
//   SG0_IBG006A.png  the Amadeus login screen (AmadeusLogin.cs)
//   SG0_IBG006B.png  "plain": the dark frame
//   SG0_IBG006C.png  the monitor's bezel around the Amadeus.system window, seen from Okabe's side (its middle is
//                    see-through). Only the "grey" background uses it now.
//   SG0_IBG006D.png  the Amadeus.system screen: the dark grid with the game's binary code drawn in. "window" shows it
//                    when amadeusbg.png isn't there.
//   amadeusbg.png    the user's own replica of the Amadeus.system screen, the grid without the binary ("window", the
//                    default): the live binary code runs on it, behind her (AmadeusLiveCode.cs).
// The game's pictures are 1920 x 1080 with the bezel drawn around the screen. The user cut the bezel off 006A and
// 006D (2026-12-11): a picture of another size is the screen alone and fills the area under the title bar whole.
// A picture of the game's size keeps its frame, fitted to any screen shape without being squashed: its corners and its
// title keep their shape and its sides stretch. The picture inside is scaled up evenly to fill (a little of its sides
// may be cut off).
// ============================================================================

public sealed class FullScreenSettings
{
    public const int MinHeightPercent = 30, MaxHeightPercent = 150;
    public const int MinTextboxUpPercent = -20, MaxTextboxUpPercent = 50;
    public const string DefaultTitleBarColor = "#606268";

    // She starts full screen (the default). F11 switches for the session only; /sprite full on|off changes this.
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    // A title bar across the top, like a maximized window's: grey, the title in the middle, and minimize, her desktop
    // window and close on the right. false = no bar: the Amadeus screen goes right up to the top of the screen.
    [JsonPropertyName("titleBar")]
    public bool TitleBar { get; set; } = true;

    // The title bar's grey (a little lighter at the top and darker at the bottom)
    [JsonPropertyName("titleBarColor")]
    public string TitleBarColor { get; set; } = DefaultTitleBarColor;

    // The title in the middle of the bar. Empty = the window's own title (Amadeus [Kurisu]; Amadeus - Login on the login screen)
    [JsonPropertyName("title")]
    public string Title { get; set; } = "";

    // true = the taskbar stays in view under her window, like under a maximized window; false = she covers it too
    [JsonPropertyName("showTaskbar")]
    public bool ShowTaskbar { get; set; } = true;

    // window = the Amadeus.system screen (the user's replica with the live binary code; the game's 006D when it isn't
    // there), grey = the bezel with grey inside, plain = the dark frame; or the name of another picture in
    // amadeus_ui\backgrounds; or a colour ("#202028"). F9 goes to the next one.
    [JsonPropertyName("background")]
    public string Background { get; set; } = "window";

    // The binary code running behind her on the "window" background (AmadeusLiveCode.cs): what the user says types into
    // the left column, what she says into the right one. /sprite full code on|off
    [JsonPropertyName("liveCode")]
    public bool LiveCode { get; set; } = true;

    // How bright the live code is, in % (100 = like the game's binary). /sprite full code <20-300>
    [JsonPropertyName("liveCodeBrightness")]
    public int LiveCodeBrightness { get; set; } = 100;

    public const int MinLiveCodeBrightness = 20, MaxLiveCodeBrightness = 300;

    // The grey inside the bezel in the "grey" background (a little lighter at the top and darker at the bottom)
    [JsonPropertyName("windowColor")]
    public string WindowColor { get; set; } = "#6E7077";

    // fill = the whole screen; letterbox = the game's 16:9 shape, with black bars on screens of another shape
    [JsonPropertyName("fit")]
    public string Fit { get; set; } = "fill";

    // Her height in % of the inside of the frame (Ctrl + mouse wheel), and how much lower she stands, in % of her
    // height (Shift + mouse wheel). The window on the desktop keeps its own heightPercent and lowerPercent.
    [JsonPropertyName("heightPercent")]
    public int HeightPercent { get; set; } = 100;

    [JsonPropertyName("lowerPercent")]
    public int LowerPercent { get; set; } = 0;

    // The textbox across the bottom: its width in % of the screen (100 = edge to edge, like the game)
    [JsonPropertyName("textboxWidthPercent")]
    public int TextboxWidthPercent { get; set; } = 100;

    // How high the textbox (with the input line under it) sits, in % of the screen's height above its usual place: the
    // frame's bottom edge, or the bottom of the screen when the picture has no frame (the user's replica and cut pictures;
    // the user asked for it down there, 2026-12-12). 0 = there; more = higher; less than 0 = lower, down to the bottom of
    // the screen. Ctrl + Shift + mouse wheel, or /sprite full up <n>.
    [JsonPropertyName("textboxUpPercent")]
    public int TextboxUpPercent { get; set; } = 0;

    // Text size in full screen. 0 = the game's size for this screen (never smaller than textbox.textSize)
    [JsonPropertyName("textSize")]
    public double TextSize { get; set; } = 0;

    [JsonIgnore]
    public bool Letterbox => string.Equals(Fit, "letterbox", StringComparison.OrdinalIgnoreCase);

    public void Normalize()
    {
        Background = string.IsNullOrWhiteSpace(Background) ? "window" : Background.Trim();
        TitleBarColor = Backgrounds.TryColour(TitleBarColor, out _) ? TitleBarColor.Trim() : DefaultTitleBarColor;
        Title = (Title ?? "").Trim();
        WindowColor = string.IsNullOrWhiteSpace(WindowColor) ? "#6E7077" : WindowColor.Trim();
        Fit = Letterbox ? "letterbox" : "fill";
        HeightPercent = Math.Clamp(HeightPercent, MinHeightPercent, MaxHeightPercent);
        LowerPercent = Math.Clamp(LowerPercent, 0, SpriteStage.MaxLowerPercent);
        TextboxWidthPercent = Math.Clamp(TextboxWidthPercent, 30, 100);
        TextboxUpPercent = Math.Clamp(TextboxUpPercent, MinTextboxUpPercent, MaxTextboxUpPercent);
        TextSize = TextSize > 0 && double.IsFinite(TextSize) ? Math.Clamp(TextSize, 10, 72) : 0;
        LiveCodeBrightness = Math.Clamp(LiveCodeBrightness, MinLiveCodeBrightness, MaxLiveCodeBrightness);
    }
}

/// <summary>One of the game's Amadeus pictures: its file in amadeus_ui\backgrounds, how wide its frame is on each side
/// (in the pixels of its 1920 x 1080 picture), whether its middle is see-through, the picture that goes behind it
/// (Screen, same frame) when there is one, whether F9 goes to it, the picture shown when File isn't there (Fallback),
/// and whether the live binary code runs on it (LiveCode; not on the fallback).</summary>
internal sealed record BackdropArt(string Key, string File, Thickness Frame, bool SeeThrough, string About, string? Screen = null,
    bool OnF9 = true, string? Fallback = null, bool LiveCode = false);

internal static class Backgrounds
{
    public const string FolderName = "backgrounds";

    // The frame of A, C and D is the same picture (C's is the one without anything inside); B's frame is thinner, with no title
    private static readonly Thickness SystemFrame = new(65, 70, 67, 43);

    public static readonly BackdropArt Login = new("login", "SG0_IBG006A.png", SystemFrame, false, "the login screen");

    public static readonly BackdropArt[] Choices =
    {
        new("window", "amadeusbg.png", SystemFrame, false, "the Amadeus.system screen with the live binary code",
            Fallback: "SG0_IBG006D.png", LiveCode: true),
        new("grey", "SG0_IBG006C.png", SystemFrame, true, "the monitor's bezel with grey inside", OnF9: false),
        new("plain", "SG0_IBG006B.png", new Thickness(55, 33, 56, 33), false, "the plain dark frame")
    };

    public static BackdropArt? Find(string? name)
    {
        string n = (name ?? "").Trim();
        if (n.Length == 0) return null;
        var byKey = Choices.FirstOrDefault(c => c.Key.Equals(n, StringComparison.OrdinalIgnoreCase));
        if (byKey is not null) return byKey;
        if (n.Equals("grid", StringComparison.OrdinalIgnoreCase) || n.Equals("screen", StringComparison.OrdinalIgnoreCase))
            return Choices[0];   // "grid" was the name of 006D's look before it went behind the bezel
        if (n.Equals("gray", StringComparison.OrdinalIgnoreCase)) return Choices[1];

        bool Same(string? file) => file is not null && (file.Equals(n, StringComparison.OrdinalIgnoreCase)
                                                        || Path.GetFileNameWithoutExtension(file).Equals(n, StringComparison.OrdinalIgnoreCase));
        return Choices.FirstOrDefault(c => Same(c.Screen)) ?? Choices.FirstOrDefault(c => Same(c.File));
    }

    // The game's pictures are 1920 x 1080 with the bezel drawn around the screen. A copy of another size is the screen
    // alone, with the bezel cut off (the user's 006A and 006D): no frame, the whole picture fills the screen.
    public static bool IsGameSize(BitmapSource picture) => picture.PixelWidth == 1920 && picture.PixelHeight == 1080;

    public static Thickness FrameOf(BackdropArt art, BitmapSource? picture) =>
        picture is not null && IsGameSize(picture) ? art.Frame : new Thickness(0);

    // The login boxes are measured on the game's 1920 x 1080 picture. In a copy with the bezel cut off they move by what
    // was cut off at the left and top: found from the USER ID box's top edge (a thin bright line 576 px long with the
    // black inside of the box under it), else taken to be cut evenly around the screen (found = false).
    private const int LoginEdgeX = 675, LoginEdgeY = 627, LoginEdgeLength = 576;

    public static Vector LoginShift(BitmapSource picture, out bool found)
    {
        found = true;
        if (IsGameSize(picture)) return default;
        if (FindLoginEdge(picture) is { } edge) return new Vector(edge.X - LoginEdgeX, edge.Y - LoginEdgeY);

        found = false;
        double insideWidth = 1920 - SystemFrame.Left - SystemFrame.Right, insideHeight = 1080 - SystemFrame.Top - SystemFrame.Bottom;
        return new Vector(-(SystemFrame.Left + (insideWidth - picture.PixelWidth) / 2),
                          -(SystemFrame.Top + (insideHeight - picture.PixelHeight) / 2));
    }

    private static Point? FindLoginEdge(BitmapSource picture)
    {
        try
        {
            var gray = new FormatConvertedBitmap(picture, PixelFormats.Gray8, null, 0);
            int w = gray.PixelWidth, h = gray.PixelHeight;
            if (w < LoginEdgeLength || h < 2) return null;
            var px = new byte[w * h];
            gray.CopyPixels(px, w, 0);
            for (int y = 0; y + 1 < h; y++)
            {
                int run = 0;   // Bright here, dark just under
                for (int x = 0; x <= w; x++)
                {
                    if (x < w && px[y * w + x] >= 100 && px[(y + 1) * w + x] <= 40)
                    {
                        run++;
                        continue;
                    }
                    if (Math.Abs(run - LoginEdgeLength) <= 24) return new Point(x - run, y);
                    run = 0;
                }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException
                                       or ExternalException)
        {
            // Not readable this way: cut evenly
        }
        return null;
    }

    public static bool TryColour(string? text, out Color colour)
    {
        colour = default;
        string t = (text ?? "").Trim();
        if (t.Length == 0 || t.Contains('.') || t.Contains('\\') || t.Contains('/')) return false;   // A file name
        try
        {
            if (ColorConverter.ConvertFromString(t) is Color c)
            {
                colour = c;
                return true;
            }
        }
        catch (FormatException)
        {
        }
        catch (NotSupportedException)
        {
        }
        return false;
    }

    /// <summary>The grey behind her in the "window" background: a little lighter at the top, darker at the bottom.</summary>
    public static Brush WindowGrey(string colourText)
    {
        var c = TryColour(colourText, out var parsed) ? parsed : Color.FromRgb(0x6E, 0x70, 0x77);
        c.A = 0xFF;
        var brush = new LinearGradientBrush(new GradientStopCollection
        {
            new GradientStop(Shade(c, 1.16), 0.0),
            new GradientStop(c, 0.5),
            new GradientStop(Shade(c, 0.74), 1.0)
        }, new Point(0, 0), new Point(0, 1));
        brush.Freeze();
        return brush;
    }

    private static Color Shade(Color c, double factor)
    {
        byte Part(byte v) => (byte)Math.Clamp(Math.Round(factor >= 1 ? v + (255 - v) * (factor - 1) : v * factor), 0, 255);
        return Color.FromRgb(Part(c.R), Part(c.G), Part(c.B));
    }
}

/// <summary>Where things go on a background of a given size: the frame's whole area (the stage), the inside of the frame,
/// and where the picture's middle is drawn (as big as or bigger than the inside; it's cut to the inside).</summary>
internal readonly record struct BackdropLayout(Rect Stage, Rect Inner, Rect Middle, double FrameScale, double MiddleScale);

/// <summary>
/// One of the game's Amadeus pictures as the background of a whole screen. It's put together once per size, at the
/// screen's own pixels, and then shown as a single picture (cheap to draw while she moves in front of it).
/// </summary>
internal sealed class FrameBackdrop : FrameworkElement
{
    private const double DesignWidth = 1920, DesignHeight = 1080;
    private const double TitleLeft = 700, TitleRight = 1230;   // "Amadeus.system - Login" in the top bar keeps its shape

    private BitmapSource? _picture;
    private BitmapSource? _screen;   // Drawn whole behind the picture (006D behind 006C), with the same frame
    private Thickness _frame;        // In the pixels of a 1920 x 1080 picture
    private bool _seeThrough;
    private Brush? _behind;
    private bool _letterbox;
    private BitmapSource? _composed;
    private int _composedWidth, _composedHeight;

    public FrameBackdrop()
    {
        SnapsToDevicePixels = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);   // The picture is made at the screen's pixels
    }

    public bool HasPicture => _picture is not null;

    /// <summary>picture: null for a plain colour (behind). frame: the frame's width on each side (0 = no frame).
    /// seeThrough: the middle is see-through, and behind (or screen) shows there.
    /// screen: a picture with the same frame, drawn whole behind this one (the game's screen behind its bezel).</summary>
    public void SetArt(BitmapSource? picture, Thickness frame, bool seeThrough, Brush? behind, bool letterbox, BitmapSource? screen = null)
    {
        _picture = picture;
        _screen = picture is null ? null : screen;
        _frame = frame;
        _seeThrough = seeThrough;
        _behind = behind;
        _letterbox = letterbox;
        _composed = null;
        InvalidateVisual();
    }

    // The frame in a picture's own pixels (the numbers are for 1920 x 1080)
    private Thickness FramePixels() => FramePixels(_picture);

    private Thickness FramePixels(BitmapSource? picture)
    {
        if (picture is null) return default;
        double sx = picture.PixelWidth / DesignWidth, sy = picture.PixelHeight / DesignHeight;
        return new Thickness(_frame.Left * sx, _frame.Top * sy, _frame.Right * sx, _frame.Bottom * sy);
    }

    public BackdropLayout LayoutFor(Size size)
    {
        double w = Math.Max(1, size.Width), h = Math.Max(1, size.Height);
        var whole = new Rect(0, 0, w, h);
        if (_picture is null) return new BackdropLayout(whole, whole, whole, 1, 1);

        double pw = _picture.PixelWidth, ph = _picture.PixelHeight;
        var stage = whole;
        if (_letterbox)
        {
            double fit = Math.Min(w / pw, h / ph);
            stage = new Rect((w - pw * fit) / 2, (h - ph * fit) / 2, pw * fit, ph * fit);
        }

        // The frame keeps its own shape: scaled to fit the screen's narrower way
        double s = stage.Width / stage.Height <= pw / ph ? stage.Width / pw : stage.Height / ph;
        var f = FramePixels();
        var inner = new Rect(stage.X + f.Left * s, stage.Y + f.Top * s,
            Math.Max(1, stage.Width - (f.Left + f.Right) * s), Math.Max(1, stage.Height - (f.Top + f.Bottom) * s));

        // The picture's middle, scaled evenly to cover the inside
        double mw = Math.Max(1, pw - f.Left - f.Right), mh = Math.Max(1, ph - f.Top - f.Bottom);
        double k = Math.Max(inner.Width / mw, inner.Height / mh);
        var middle = new Rect(inner.X + (inner.Width - mw * k) / 2, inner.Y + (inner.Height - mh * k) / 2, mw * k, mh * k);
        return new BackdropLayout(stage, inner, middle, s, k);
    }

    /// <summary>A point of the picture (in its pixels, inside the frame) on this background, e.g. the login boxes.</summary>
    public Point MapMiddle(BackdropLayout layout, Point picturePoint)
    {
        var f = FramePixels();
        return new Point(layout.Middle.X + (picturePoint.X - f.Left) * layout.MiddleScale,
                         layout.Middle.Y + (picturePoint.Y - f.Top) * layout.MiddleScale);
    }

    public Rect MapMiddle(BackdropLayout layout, Rect pictureRect) =>
        new(MapMiddle(layout, pictureRect.TopLeft), MapMiddle(layout, pictureRect.BottomRight));

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        InvalidateVisual();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        _composed = null;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var size = RenderSize;
        if (size.Width < 1 || size.Height < 1) return;

        var dpi = VisualTreeHelper.GetDpi(this);
        int pxW = (int)Math.Round(size.Width * dpi.DpiScaleX), pxH = (int)Math.Round(size.Height * dpi.DpiScaleY);
        if (_composed is null || _composedWidth != pxW || _composedHeight != pxH)
        {
            _composed = Compose(pxW, pxH);
            _composedWidth = pxW;
            _composedHeight = pxH;
        }

        if (_composed is not null) dc.DrawImage(_composed, new Rect(0, 0, size.Width, size.Height));
        else dc.DrawRectangle(_behind ?? Brushes.Black, null, new Rect(0, 0, size.Width, size.Height));
    }

    // The whole background at the screen's pixel size, as one picture
    private BitmapSource? Compose(int pxW, int pxH)
    {
        if (pxW < 1 || pxH < 1 || pxW > 8192 || pxH > 8192) return null;
        try
        {
            var layout = LayoutFor(new Size(pxW, pxH));
            var visual = new DrawingVisual();
            RenderOptions.SetEdgeMode(visual, EdgeMode.Aliased);   // Pieces meet on whole pixels, without seams
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, pxW, pxH));
                if (_picture is null)
                {
                    if (_behind is not null) dc.DrawRectangle(_behind, null, new Rect(0, 0, pxW, pxH));
                }
                else
                {
                    if (_behind is not null)
                    {
                        // Under the see-through middle (a little under the frame too: its inner edge is half see-through)
                        var under = layout.Inner;
                        under.Inflate(3 * layout.FrameScale, 3 * layout.FrameScale);
                        dc.DrawRectangle(_behind, null, under);
                    }
                    if (_screen is not null) DrawFrame(dc, layout, _screen, middle: true);   // 006D behind 006C
                    DrawFrame(dc, layout, _picture, middle: !_seeThrough);
                }
            }

            var bitmap = new RenderTargetBitmap(pxW, pxH, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex) when (ex is OutOfMemoryException or ArgumentException or InvalidOperationException
                                       or System.Runtime.InteropServices.COMException)
        {
            return null;   // A plain background instead
        }
    }

    // One picture's frame (and its middle, when asked), fitted to the screen. Where the frame goes comes from the main
    // picture; what's drawn there comes from this one (the screen behind has the same frame).
    private void DrawFrame(DrawingContext dc, BackdropLayout l, BitmapSource picture, bool middle)
    {
        double pw = picture.PixelWidth, ph = picture.PixelHeight;
        var f = FramePixels(picture);
        var main = FramePixels(_picture);
        double s = l.FrameScale;                                          // Screen pixels per main-picture pixel
        double ps = _picture is null ? s : s * _picture.PixelWidth / pw;   // ... per pixel of this picture
        var st = l.Stage;

        // Edges on the screen (whole pixels) and in the picture
        double x0 = Math.Round(st.Left), x1 = Math.Round(st.Left + main.Left * s), x2 = Math.Round(st.Right - main.Right * s), x3 = Math.Round(st.Right);
        double y0 = Math.Round(st.Top), y1 = Math.Round(st.Top + main.Top * s), y2 = Math.Round(st.Bottom - main.Bottom * s), y3 = Math.Round(st.Bottom);
        double sx1 = f.Left, sx2 = pw - f.Right, sy1 = f.Top, sy2 = ph - f.Bottom;

        // The middle first, scaled evenly to cover the inside of the frame
        if (middle)
        {
            double kx = l.Middle.Width / Math.Max(1, sx2 - sx1), ky = l.Middle.Height / Math.Max(1, sy2 - sy1);
            Piece(dc, picture, Box(x1, y1, x2, y2), l.Middle.X - sx1 * kx, l.Middle.Y - sy1 * ky, kx, ky);
        }

        // Corners as they are; the sides stretch along their length
        Map(dc, picture, Box(0, 0, sx1, sy1), Box(x0, y0, x1, y1));
        Map(dc, picture, Box(sx2, 0, pw, sy1), Box(x2, y0, x3, y1));
        Map(dc, picture, Box(0, sy2, sx1, ph), Box(x0, y2, x1, y3));
        Map(dc, picture, Box(sx2, sy2, pw, ph), Box(x2, y2, x3, y3));
        Map(dc, picture, Box(0, sy1, sx1, sy2), Box(x0, y1, x1, y2));
        Map(dc, picture, Box(sx2, sy1, pw, sy2), Box(x2, y1, x3, y2));
        Map(dc, picture, Box(sx1, sy2, sx2, ph), Box(x1, y2, x2, y3));

        // The top bar: on a screen wider than the picture, its title keeps its shape and the bar beside it stretches
        double tl = TitleLeft * pw / DesignWidth, tr = TitleRight * pw / DesignWidth;
        if (x2 - x1 <= (sx2 - sx1) * ps + 1 || tl <= sx1 || tr >= sx2)
        {
            Map(dc, picture, Box(sx1, 0, sx2, sy1), Box(x1, y0, x2, y1));
        }
        else
        {
            double centre = (x1 + x2) / 2 + ((tl + tr) / 2 - (sx1 + sx2) / 2) * ps;
            double t1 = Math.Round(centre - (tr - tl) * ps / 2), t2 = Math.Round(centre + (tr - tl) * ps / 2);
            Map(dc, picture, Box(sx1, 0, tl, sy1), Box(x1, y0, t1, y1));
            Map(dc, picture, Box(tl, 0, tr, sy1), Box(t1, y0, t2, y1));
            Map(dc, picture, Box(tr, 0, sx2, sy1), Box(t2, y0, x2, y1));
        }
    }

    private static Rect Box(double left, double top, double right, double bottom) =>
        new(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));

    // That part of the picture, stretched into that part of the screen
    private static void Map(DrawingContext dc, BitmapSource picture, Rect source, Rect target)
    {
        if (source.Width <= 0 || source.Height <= 0 || target.Width <= 0 || target.Height <= 0) return;
        double kx = target.Width / source.Width, ky = target.Height / source.Height;
        Piece(dc, picture, target, target.X - source.X * kx, target.Y - source.Y * ky, kx, ky);
    }

    // The whole picture, scaled by (kx, ky) with its corner at (x, y), seen only through the clip. Around each piece
    // are the picture's own pixels, so the pieces meet without dark seams.
    private static void Piece(DrawingContext dc, BitmapSource picture, Rect clip, double x, double y, double kx, double ky)
    {
        if (clip.Width <= 0 || clip.Height <= 0) return;
        dc.PushClip(new RectangleGeometry(clip));
        dc.DrawImage(picture, new Rect(x, y, picture.PixelWidth * kx, picture.PixelHeight * ky));
        dc.Pop();
    }
}

// ============================================================================
// Her window's side of full screen
// ============================================================================

public sealed partial class SpriteStage
{
    private const double GameTextSize = 36;   // The game's text at 1920 x 1080 (0.743 of its font's 48 px cells)

    private Window? _overlayWindow;   // The see-through window where she stands on the desktop
    private Window? _fullWindow;      // Full screen, made the first time it's needed
    private Border? _fullHost;        // In the full-screen window, under its title bar: holds what _root holds
    private Border? _fullTitleBar;    // The full-screen window's title bar
    private TextBlock? _fullTitleText;
    private FrameBackdrop? _backdrop;
    private Grid? _herLayer;          // Her sprite and her Live2D picture; cut to the inside of the frame in full screen
    private StackPanel? _bottomPanel; // The textbox and the input line
    private volatile bool _fullScreen;   // Full screen now (read by the console too)
    private Rect _fullBounds;         // The screen it covers (WPF units)
    private Rect _fullInner;          // The inside of the frame on that screen
    private string? _backdropKey;     // What the background was made from, so it's only read again when that changes
    private LiveCodeView? _liveCode;  // The binary code running behind her (AmadeusLiveCode.cs), made the first time it shows
    private bool _liveCodeHere;       // The background is the one it runs on (the user's replica, not the game's 006D)
    private bool _liveCodeFailed;     // It had an error: off until she starts again
    private bool _liveCodeQueued;     // An update is on its way (see QueueLiveCodeUpdate)
    private Rect? _liveCodeArea;      // The Amadeus screen's place under the title bar, from ApplyFullScreenSize

    /// <summary>Full screen now (on the Amadeus screen), or her see-through window on the desktop.</summary>
    public bool IsFullScreen => _fullScreen;

    /// <summary>She starts full screen (the default).</summary>
    public bool StartsFullScreen => _settings.FullScreen.Enabled;

    public string FullScreenBackground => _settings.FullScreen.Background;

    /// <summary>Full screen or her desktop window now, and she starts that way from now on.</summary>
    public void SetFullScreen(bool on) => Post(() =>
    {
        _settings.FullScreen.Enabled = on;
        if (on) EnterFullScreen(activate: true);
        else ExitFullScreen();
        Save();
    });

    /// <summary>Like F11: switches for now; she still starts the way fullScreen.enabled says.</summary>
    public void ToggleFullScreenNow() => Post(ToggleFullScreen);

    /// <summary>window, grey, plain, a picture in amadeus_ui\backgrounds, or a colour.</summary>
    public void SetFullScreenBackground(string background) => Post(() =>
    {
        var known = Backgrounds.Find(background);
        _settings.FullScreen.Background = known?.Key ?? background.Trim();
        _settings.FullScreen.Normalize();
        RefreshBackdrop();
        Save();
    });

    /// <summary>The grey inside the bezel in the "grey" background, e.g. "#6E7077" or "gray".</summary>
    public void SetWindowColor(string colour) => Post(() =>
    {
        _settings.FullScreen.WindowColor = colour.Trim();
        _settings.FullScreen.Normalize();
        RefreshBackdrop();
        Save();
    });

    public void SetFullScreenFit(bool letterbox) => Post(() =>
    {
        _settings.FullScreen.Fit = letterbox ? "letterbox" : "fill";
        RefreshBackdrop();
        Save();
    });

    /// <summary>Text size in full screen; 0 = the game's size for the screen.</summary>
    public void SetFullScreenTextSize(double size) => Post(() =>
    {
        _settings.FullScreen.TextSize = size;
        _settings.FullScreen.Normalize();
        ApplySize();
        Save();
    });

    public void SetFullScreenTextboxWidth(int percent) => Post(() =>
    {
        _settings.FullScreen.TextboxWidthPercent = percent;
        _settings.FullScreen.Normalize();
        ApplySize();
        Save();
    });

    public void SetFullScreenTextboxUp(int percent) => Post(() =>
    {
        _settings.FullScreen.TextboxUpPercent = percent;
        _settings.FullScreen.Normalize();
        ApplySize();
        Save();
    });

    /// <summary>The title bar on top in full screen, with the taskbar in view like a maximized window (on), or the
    /// Amadeus screen over the whole screen, taskbar too (off).</summary>
    public void SetFullScreenTitleBar(bool on) => Post(() =>
    {
        _settings.FullScreen.TitleBar = on;
        _settings.FullScreen.ShowTaskbar = on;
        RefreshFullWindow();
        Save();
    });

    public void SetFullScreenTaskbar(bool show) => Post(() =>
    {
        _settings.FullScreen.ShowTaskbar = show;
        RefreshFullWindow();
        Save();
    });

    /// <summary>The title bar's grey, e.g. "#606268" or "dimgray".</summary>
    public void SetTitleBarColor(string colour) => Post(() =>
    {
        _settings.FullScreen.TitleBarColor = colour.Trim();
        _settings.FullScreen.Normalize();
        RefreshFullWindow();
        Save();
    });

    /// <summary>The title in the middle of the bar; empty = the window's own title.</summary>
    public void SetFullScreenTitle(string title) => Post(() =>
    {
        _settings.FullScreen.Title = title;
        _settings.FullScreen.Normalize();
        RefreshFullWindow();
        Save();
    });

    /// <summary>The live binary code behind her on or off (null = as it is), and its brightness in % (null = as it is).</summary>
    public void SetLiveCode(bool? on, int? brightness = null) => Post(() =>
    {
        if (on is { } show) _settings.FullScreen.LiveCode = show;
        if (brightness is { } percent) _settings.FullScreen.LiveCodeBrightness = percent;
        _settings.FullScreen.Normalize();
        QueueLiveCodeUpdate();
        Save();
    });

    /// <summary>"" when the live code can show now; else why not, with a space in front. Safe from any thread.</summary>
    public string LiveCodeNote()
    {
        if (_liveCodeFailed)
            return " It had an error and is off until she starts again (amadeus_data\\sprite_log.txt says what happened).";
        var window = Backgrounds.Choices[0];
        if (Backgrounds.Find(_settings.FullScreen.Background) != window)
            return " It runs on the window background: /sprite full bg window.";
        if (FindBackgroundFile(window.File) is null)
            return $" It needs {window.File} in {BackgroundFolder()} (without it the background is the game's {window.Fallback}, which has its own code drawn in).";
        return _fullScreen ? "" : " It shows in full screen (F11).";
    }

    // The title bar's look, and where the full-screen window goes, again
    private void RefreshFullWindow()
    {
        if (_fullTitleBar is not null) _fullTitleBar.Background = TitleBarBrush();
        if (_fullTitleText is not null && _fullWindow is not null) ShowTitle(_fullTitleText, _fullWindow);
        if (!_fullScreen || _fullWindow is null) return;
        _fullBounds = FullScreenArea(_fullWindow);
        ApplySize();
    }

    /// <summary>Null when the background can be used; otherwise what's missing. Safe from any thread.</summary>
    public string? CheckBackground(string background)
    {
        var known = Backgrounds.Find(background);
        if (known is null && Backgrounds.TryColour(background, out _)) return null;
        if (known is { SeeThrough: true }) return null;   // Without its pictures it's still the grey
        string file = known?.File ?? background.Trim();
        if (FindBackgroundFile(file) is not null) return null;
        if (known?.Fallback is { } fallback && FindBackgroundFile(fallback) is not null) return null;   // That one instead
        return $"{file} isn't in {BackgroundFolder()}.";
    }

    public string FullScreenStatus()
    {
        var fs = _settings.FullScreen;
        var known = Backgrounds.Find(fs.Background);
        string what = known is not null ? $"{known.Key} ({known.About})" : fs.Background;
        var gone = new List<string>();
        foreach (var art in Backgrounds.Choices.Append(Backgrounds.Login))
            foreach (string file in new[] { art.File, art.Screen }.OfType<string>())
            {
                if (FindBackgroundFile(file) is not null || gone.Any(g => g.StartsWith(file, StringComparison.OrdinalIgnoreCase))) continue;
                gone.Add(file == art.File && art.Fallback is { } older && FindBackgroundFile(older) is not null
                    ? $"{file} ({art.Key} shows {older} instead)" : file);
            }
        string missing = string.Join(", ", gone);
        return $"{(_fullScreen ? "Full screen now" : "Her desktop window now")}; she starts {(fs.Enabled ? "full screen" : "on the desktop")}. " +
               $"Background: {what}; grey: {fs.WindowColor}; fit: {fs.Fit}; " +
               $"her height {fs.HeightPercent}%, {fs.LowerPercent}% lower; textbox {fs.TextboxWidthPercent}% wide, " +
               $"{(fs.TextboxUpPercent == 0 ? "in its usual place" : $"{fs.TextboxUpPercent:+0;-0}% from its usual place")}, " +
               $"title bar {(fs.TitleBar ? $"on ({fs.TitleBarColor}, title: {(fs.Title.Length > 0 ? fs.Title : "the window's")})" : "off")}, " +
               $"taskbar {(fs.ShowTaskbar ? "in view" : "covered")}, " +
               $"live code {(!fs.LiveCode ? "off" : _liveCodeFailed ? "off after an error (back when she starts again)" : $"on ({fs.LiveCodeBrightness}%{(_fullScreen && !_liveCodeHere ? ", not on this background" : "")})")}, " +
               $"text {(fs.TextSize > 0 ? fs.TextSize.ToString("0") : "auto")}." +
               (missing.Length > 0 ? $" Missing in {BackgroundFolder()}: {missing}." : "");
    }

    private string BackgroundFolder() => Path.Combine(UiFolder(), Backgrounds.FolderName);

    // amadeus_ui\backgrounds, then amadeus_ui itself; a full path works too
    private string? FindBackgroundFile(string file)
    {
        if (string.IsNullOrWhiteSpace(file)) return null;
        try
        {
            if (Path.IsPathRooted(file)) return File.Exists(file) ? file : null;
            foreach (string folder in new[] { BackgroundFolder(), UiFolder() })
            {
                string path = Path.Combine(folder, file);
                if (File.Exists(path)) return path;
                if (!Path.HasExtension(file) && File.Exists(path + ".png")) return path + ".png";
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // Not a usable name
        }
        return null;
    }

    private BitmapSource? LoadBackgroundPicture(string file)
    {
        string? path = FindBackgroundFile(file);
        if (path is null) return null;
        try
        {
            return GameFont.LoadBitmap(path);
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FormatException or ArgumentException
                                       or UnauthorizedAccessException or InvalidOperationException or UriFormatException)
        {
            _log($"Could not load {Path.GetFileName(path)}: {ex.Message}");
            return null;
        }
    }

    private static readonly Brush PlainDark = Frozen(new SolidColorBrush(Color.FromRgb(0x0E, 0x0E, 0x12)));

    // Reads the chosen background (only when it changed)
    private void LoadBackdrop()
    {
        if (_backdrop is null) return;
        if (_kurisuLook is not null)   // Kurisu mode: the Future Gadget Lab (AmadeusKurisuMode.cs)
        {
            LoadLabBackdrop();
            return;
        }
        var fs = _settings.FullScreen;
        string key = $"{fs.Background}|{fs.WindowColor}|{fs.Fit}";
        if (key == _backdropKey && _backdrop.HasPicture) return;
        _backdropKey = key;
        _liveCodeHere = false;

        var known = Backgrounds.Find(fs.Background);
        if (known is null && Backgrounds.TryColour(fs.Background, out var colour))
        {
            _backdrop.SetArt(null, default, false, Frozen(new SolidColorBrush(colour)), fs.Letterbox);
            return;
        }

        string file = known?.File ?? fs.Background;
        var picture = LoadBackgroundPicture(file);
        if (picture is not null) _liveCodeHere = known is { LiveCode: true };
        else if (known?.Fallback is { } fallback && LoadBackgroundPicture(fallback) is { } older)
        {
            // The user's replica isn't there: the game's screen, which has its own binary drawn in
            _log($"Full screen: {file} isn't in {BackgroundFolder()}, so it shows {fallback} (without the live binary code).");
            picture = older;
        }
        var screen = known?.Screen is { } screenFile ? LoadBackgroundPicture(screenFile) : null;
        bool seeThrough = known?.SeeThrough ?? false;

        if (picture is null && screen is not null)
        {
            // No bezel picture: the screen picture has the same bezel drawn in
            _log($"Full screen: {file} isn't in {BackgroundFolder()}, so it shows {known!.Screen} alone.");
            picture = screen;
            screen = null;
            seeThrough = false;
        }
        if (picture is null)
        {
            _log(seeThrough
                ? $"Full screen: {file} isn't in {BackgroundFolder()}, so she stands on plain grey."
                : $"Full screen: {file} isn't in {BackgroundFolder()}, so the background is plain.");
            _backdrop.SetArt(null, default, false, seeThrough ? Backgrounds.WindowGrey(fs.WindowColor) : PlainDark, fs.Letterbox);
            return;
        }
        if (known?.Screen is { } wanted && screen is null && seeThrough)
            _log($"Full screen: {wanted} isn't in {BackgroundFolder()}, so the screen inside the bezel is grey.");

        // Where the picture is see-through and nothing is behind it: the grey
        bool hasAlpha = picture.Format == PixelFormats.Bgra32 || picture.Format == PixelFormats.Pbgra32;
        Brush? behind = screen is null && (seeThrough || hasAlpha) ? Backgrounds.WindowGrey(fs.WindowColor) : null;
        _backdrop.SetArt(picture, known is null ? default : Backgrounds.FrameOf(known, picture), seeThrough, behind, fs.Letterbox, screen);
    }

    private void RefreshBackdrop()
    {
        _backdropKey = null;
        if (_fullScreen)
        {
            LoadBackdrop();
            ApplySize();
        }
    }

    // F9 in full screen: window -> plain -> window (each only when its picture is there; "grey", the bezel, isn't on it)
    private void NextBackground()
    {
        if (_kurisuLook is not null)   // Kurisu mode: the lab's other pictures
        {
            NextLabBackground();
            return;
        }
        var all = Backgrounds.Choices.Where(c => c.OnF9 && (c.SeeThrough || FindBackgroundFile(c.File) is not null
                                                            || (c.Fallback is not null && FindBackgroundFile(c.Fallback) is not null))).ToList();
        if (all.Count == 0) return;
        var current = Backgrounds.Find(_settings.FullScreen.Background);
        int i = current is null ? -1 : all.FindIndex(c => c.Key == current.Key);
        var next = all[(i + 1) % all.Count];
        _settings.FullScreen.Background = next.Key;
        RefreshBackdrop();
        Save();
        _log($"Background: {next.Key} ({next.About}). F9 changes it again.");
    }

    // F11, Alt+Enter, right-click > FULL SCREEN: for the session (she still starts the way fullScreen.enabled says)
    private void ToggleFullScreen()
    {
        if (_fullScreen)
        {
            ExitFullScreen();
            _log(_settings.FullScreen.Enabled
                ? "Her window on the desktop, for now: she still starts full screen (/sprite full off changes that). F11 or Alt+Enter goes back."
                : "Back to her window on the desktop. F11 or Alt+Enter goes full screen again.");
        }
        else
        {
            EnterFullScreen(activate: true);
            _log("Full screen. F11 or Alt+Enter goes back to her window on the desktop; F9 changes the background.");
        }
    }

    private void EnterFullScreen(bool activate)
    {
        if (_overlayWindow is null || _root is null || _backdrop is null) return;
        CloseMenus();

        if (!_fullScreen)
        {
            if (_window == _overlayWindow && _overlayWindow.IsVisible) RememberPosition();   // Where she stood on the desktop
            _fullWindow ??= CreateFullWindow();
            _fullBounds = FullScreenArea(_overlayWindow.IsVisible || _window != _fullWindow ? _overlayWindow : _fullWindow);
            MoveContent(_fullWindow);
            _fullScreen = true;
            _window = _fullWindow;
            ResetMenus();
        }

        LoadBackdrop();
        _backdrop.Visibility = Visibility.Visible;
        ApplySize();

        var full = _fullWindow!;
        if (full.WindowState != WindowState.Normal) full.WindowState = WindowState.Normal;   // Not left minimized
        full.ShowActivated = activate;
        full.Topmost = _settings.AlwaysOnTop;
        full.Show();
        IsVisible = true;
        WriteSessionLog($"Full screen: her window is up ({_fullBounds.Width:0} x {_fullBounds.Height:0}, background " +
                        $"{_settings.FullScreen.Background}{(_liveCodeHere ? ", live code" : "")}).");
        _overlayWindow.Hide();
        if (activate) FocusInput(activate: true);
        ReownScreens();
        Save();
        RefreshScreens();
    }

    private void ExitFullScreen()
    {
        if (_overlayWindow is null || _root is null) return;
        CloseMenus();
        if (!_fullScreen) return;

        _fullScreen = false;
        MoveContent(_overlayWindow);
        _window = _overlayWindow;
        if (_backdrop is not null) _backdrop.Visibility = Visibility.Collapsed;
        HideLiveCodeNow();
        ResetMenus();
        ApplySize();   // Her desktop window, where she stood before

        _overlayWindow.Show();
        IsVisible = true;
        _fullWindow?.Hide();
        FocusInput(activate: true);
        ReownScreens();
        Save();
        RefreshScreens();
    }

    // CONFIG and BACKLOG stay in front of whichever of her windows is showing
    private void ReownScreens()
    {
        if (_window is not { IsVisible: true }) return;
        foreach (var screen in new[] { _configWindow, _backlogWindow })
            if (screen is not null && !ReferenceEquals(screen.Owner, _window))
                screen.Owner = _window;
    }

    // Her picture, the textbox and the input line live in one window at a time (in full screen: under its title bar)
    private void MoveContent(Window to)
    {
        if (_root is null) return;
        bool full = ReferenceEquals(to, _fullWindow) && _fullHost is not null;
        if (full ? ReferenceEquals(_fullHost!.Child, _root) : ReferenceEquals(to.Content, _root)) return;
        if (_overlayWindow is not null && ReferenceEquals(_overlayWindow.Content, _root)) _overlayWindow.Content = null;
        if (_fullHost is not null && ReferenceEquals(_fullHost.Child, _root)) _fullHost.Child = null;
        if (full) _fullHost!.Child = _root;
        else to.Content = _root;
    }

    // The right-click menu's FULL SCREEN entry reads WINDOW in full screen: build the menus again next time
    private void ResetMenus()
    {
        CloseMenus();
        _stripPopup = null;
        _stripView = null;
        _menuPopup = null;
        _menuView = null;
    }

    private Window CreateFullWindow()
    {
        var window = new Window
        {
            Title = _kurisuLook is { Title.Length: > 0 } look ? look.Title : AmadeusTitle,
            Icon = _overlayWindow?.Icon,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.CanMinimize,   // Its taskbar button minimizes it and brings it back
            AllowsTransparency = false,   // Not see-through: lighter on the PC than a see-through window this big
            Background = Brushes.Black,
            ShowInTaskbar = true,
            Topmost = _settings.AlwaysOnTop,
            WindowStartupLocation = WindowStartupLocation.Manual
        };

        // The title bar on top (close = EXIT GAME), her and the Amadeus screen under it
        _fullHost = new Border();
        _fullTitleBar = BuildTitleBar(window, forHer: true, close: () => RaiseInput("/exit"), out var title);
        _fullTitleText = title;
        window.Content = Framed(_fullTitleBar, _fullHost);
        WireWindow(window, full: true);

        // Minimized: her Live2D picture and the live code stop until she's back
        window.StateChanged += (_, _) =>
        {
            if (ReferenceEquals(_window, window))
                _live2d?.Pause(window.WindowState == WindowState.Minimized || !window.IsVisible);
            QueueLiveCodeUpdate();
        };
        window.IsVisibleChanged += (_, _) => QueueLiveCodeUpdate();

        // Ctrl + Shift + mouse wheel: the textbox up or down (Ctrl alone: her size; Shift alone: how low she stands)
        window.PreviewMouseWheel += (_, e) =>
        {
            const ModifierKeys both = ModifierKeys.Control | ModifierKeys.Shift;
            if ((Keyboard.Modifiers & both) != both || e.Delta == 0) return;
            e.Handled = true;
            var fs = _settings.FullScreen;
            fs.TextboxUpPercent = Math.Clamp(fs.TextboxUpPercent + (e.Delta > 0 ? 1 : -1),
                FullScreenSettings.MinTextboxUpPercent, FullScreenSettings.MaxTextboxUpPercent);
            ApplySize();
            Save();
        };
        return window;
    }

    // Lays her out on the whole screen: the background, her standing in the frame, the textbox across the bottom
    private void ApplyFullScreenSize()
    {
        if (_fullWindow is null || _backdrop is null || _herLayer is null || _bottomPanel is null || _image is null
            || _textbox is null || _inputBar is null || _text is null || _font is null) return;

        var fs = _settings.FullScreen;
        var tb = _settings.Textbox;
        var b = _fullBounds;
        if (b.Width < 100 || b.Height < 100) b = _fullBounds = FullScreenArea(_fullWindow);
        _fullWindow.Left = b.Left;
        _fullWindow.Top = b.Top;
        _fullWindow.Width = b.Width;
        _fullWindow.Height = b.Height;

        // The title bar on top, like a maximized window's; the Amadeus screen fills the rest
        double bar = fs.TitleBar ? TitleBarHeight : 0;
        if (_fullTitleBar is not null) _fullTitleBar.Visibility = fs.TitleBar ? Visibility.Visible : Visibility.Collapsed;
        double areaWidth = b.Width, areaHeight = Math.Max(100, b.Height - bar);

        var layout = _backdrop.LayoutFor(new Size(areaWidth, areaHeight));
        var stage = layout.Stage;
        var inner = layout.Inner;
        _fullInner = inner;
        bool boxOn = tb.Enabled;
        bool inputOn = tb.InputInWindow;

        // The textbox: across the screen like the game's, a little above the bottom (textboxUpPercent higher or lower),
        // with the game's text size for this screen
        double game = Math.Min(stage.Width / 1920.0, stage.Height / 1080.0);
        double size = fs.TextSize > 0 ? fs.TextSize : Math.Max(Math.Round(GameTextSize * game), tb.TextSize);
        _boxWidth = stage.Width * Math.Clamp(fs.TextboxWidthPercent, 30, 100) / 100.0;
        _text.TextScale = Math.Clamp(size, 10, 72) / _font.CellHeight;
        _text.NameScale = _text.TextScale * 0.64;
        double column = Math.Min(_boxWidth - 72, Math.Max(480, stage.Width * 0.72));   // Lines about as long as the game's
        double side = Math.Max(36, (_boxWidth - column) / 2);
        _text.Padding = new Thickness(side, 14, side, 16);

        _textbox.Visibility = boxOn ? Visibility.Visible : Visibility.Collapsed;
        _textbox.Width = _boxWidth;
        _textbox.Height = _text.HeightFor(Math.Clamp(tb.LinesPerPage, 1, 8));
        _inputBar.Visibility = inputOn ? Visibility.Visible : Visibility.Collapsed;
        _inputBar.Width = _boxWidth;
        // Its bottom (the input line's, when that's on) on the frame's bottom edge, or at the bottom of the screen when the
        // picture has no frame; then textboxUpPercent of the screen up or down; never below the screen (letterbox: its
        // black bar), never above the top
        double panelHeight = (boxOn ? _textbox.Height : 0) + (inputOn ? InputBarHeight : 0);
        double edge = inner.Bottom < stage.Bottom - 0.5 ? inner.Bottom : stage.Bottom;
        double up = (areaHeight - edge) + areaHeight * Math.Clamp(fs.TextboxUpPercent,
            FullScreenSettings.MinTextboxUpPercent, FullScreenSettings.MaxTextboxUpPercent) / 100.0;
        double lowest = Math.Max(0, areaHeight - stage.Bottom);
        _bottomPanel.Margin = new Thickness(0, 0, 0, Math.Clamp(up, lowest, Math.Max(lowest, areaHeight - panelHeight)));

        // Her: in the middle of the frame, standing on its bottom edge (lowerPercent lower), cut to the inside of the frame
        double spriteHeight = Math.Max(50, inner.Height * Math.Clamp(FullHeightPercent(fs.HeightPercent), FullScreenSettings.MinHeightPercent,
            FullScreenSettings.MaxHeightPercent) / 100.0);
        double live2dView = _settings.Live2D.ViewFor(_settings.Distance);
        double spriteWidth = spriteHeight * HerAspect(live2dView);
        double lower = spriteHeight * Math.Clamp(fs.LowerPercent, 0, MaxLowerPercent) / 100.0;
        double left = inner.Left + (inner.Width - spriteWidth) / 2;
        double top = inner.Bottom + lower - spriteHeight;

        PlaceHer(new Thickness(left, top, 0, 0), HorizontalAlignment.Left, VerticalAlignment.Top, spriteWidth, spriteHeight, live2dView);
        _herLayer.Clip = _backdrop.HasPicture ? new RectangleGeometry(inner) : null;

        // The live binary code behind her, over the Amadeus screen (a moment later, once this is done)
        _liveCodeArea = stage;
        QueueLiveCodeUpdate();
    }

    // The live code follows her window a moment later, never in the middle of opening or laying it out: whatever
    // happens in it can't get in the way of her window showing
    private void QueueLiveCodeUpdate()
    {
        if (_liveCodeQueued || _dispatcher is null || _dispatcher.HasShutdownStarted) return;
        _liveCodeQueued = true;
        _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            _liveCodeQueued = false;
            UpdateLiveCode();
        }));
    }

    // The live code shows only in full screen on the user's Amadeus screen (fullScreen.liveCode), and runs only while
    // that can be seen (not minimized). It's made the first time her full-screen window is up.
    private void UpdateLiveCode()
    {
        try
        {
            bool wanted = _fullScreen && _liveCodeHere && _settings.FullScreen.LiveCode && !_liveCodeFailed;
            bool showing = _fullWindow is { IsVisible: true } full && full.WindowState != WindowState.Minimized;
            if (wanted && showing && _liveCode is null && _root is not null && _backdrop is not null)
            {
                _liveCode = new LiveCodeView(() => _thinking, OnLiveCodeFailed) { Visibility = Visibility.Collapsed };
                _root.Children.Insert(_root.Children.IndexOf(_backdrop) + 1, _liveCode);   // Over the screen, behind her
                foreach (var entry in _backlog.TakeLast(16))   // What was said so far: it starts with that
                    _liveCode.Feed(entry.Text, user: IsUserLine(entry.Speaker, entry.Narration));
                WriteSessionLog("Live code: started.");
            }
            if (_liveCode is null || _liveCode.Broken) return;

            if (_liveCodeArea is { } area) _liveCode.SetArea(area);
            _liveCode.Brightness = _settings.FullScreen.LiveCodeBrightness / 100.0;
            _liveCode.Visibility = wanted ? Visibility.Visible : Visibility.Collapsed;
            _liveCode.Running = wanted && showing;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            OnLiveCodeFailed(ex);
        }
    }

    // Leaving full screen: hidden and stopped right away (it would show on the desktop otherwise)
    private void HideLiveCodeNow()
    {
        if (_liveCode is null) return;
        try
        {
            _liveCode.Visibility = Visibility.Collapsed;
            _liveCode.Running = false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            OnLiveCodeFailed(ex);
        }
    }

    // Any error in the live code: it's off until she starts again, and the log says what and where
    private void OnLiveCodeFailed(Exception ex)
    {
        WriteSessionLog($"Live code error, in full: {ex}");
        if (_liveCodeFailed) return;
        _liveCodeFailed = true;
        try
        {
            if (_liveCode is not null) _liveCode.Visibility = Visibility.Collapsed;
        }
        catch (Exception again) when (again is not OutOfMemoryException)
        {
            WriteSessionLog($"Live code: couldn't hide it: {again.Message}");
        }
        _log($"Live code: off until she starts again, after an error ({Describe(ex)}). Her window carries on without it.");
    }

    // A line of the backlog is the user's (not hers, not narration)
    private bool IsUserLine(string speaker, bool narration) =>
        !narration && speaker.Length > 0 && speaker == _settings.Textbox.UserName && speaker != _settings.Textbox.SpeakerName;

    // ------------------------------------------------------------------------
    // Errors and her window's log: what it says in the console is also kept in amadeus_data\sprite_log.txt (started
    // fresh each time she starts; the one before is kept as sprite_log.prev.txt), with the full details of any error,
    // so a problem can be read afterwards
    // ------------------------------------------------------------------------

    private const long MaxSessionLog = 512 * 1024;
    private readonly object _sessionLogGate = new();
    private string? _sessionLogPath;
    private string? _lastUiError;
    private DateTime _lastUiErrorAt;

    private void StartSessionLog(string dataDir)
    {
        try
        {
            string path = Path.Combine(dataDir, "sprite_log.txt");
            // The last start's log is kept beside it, so two starts in a row don't lose what went wrong the first time
            if (File.Exists(path)) File.Copy(path, Path.Combine(dataDir, "sprite_log.prev.txt"), overwrite: true);
            File.WriteAllText(path, $"Amadeus: her window's log, started {DateTime.Now:yyyy-MM-dd HH:mm:ss}{Environment.NewLine}");
            _sessionLogPath = path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _sessionLogPath = null;   // No log file this time; the console still says everything
        }
    }

    // Safe from any thread
    private void WriteSessionLog(string message)
    {
        string? path = _sessionLogPath;
        if (path is null) return;
        lock (_sessionLogGate)
        {
            try
            {
                if (new FileInfo(path).Length > MaxSessionLog) return;
                File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The log is a help, never a reason to stop
            }
        }
    }

    // An error on her window's thread that nothing else caught: said once with where it happened (not again for every
    // frame it repeats), with the full details in the log file
    private void ReportUiError(Exception ex)
    {
        string text = Describe(ex);
        WriteSessionLog($"Sprite window error, in full: {ex}");
        var now = DateTime.UtcNow;
        if (text == _lastUiError && now - _lastUiErrorAt < TimeSpan.FromSeconds(30)) return;
        _lastUiError = text;
        _lastUiErrorAt = now;
        _log($"Sprite window error: {text}");
    }

    /// <summary>"Type: message (at Class.Method in File:line)": the innermost exception, and where in this app it
    /// happened (else where it happened at all).</summary>
    internal static string Describe(Exception ex)
    {
        var inner = ex;
        while (inner.InnerException is not null) inner = inner.InnerException;
        var frames = (inner.StackTrace ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("at ", StringComparison.Ordinal)).ToList();
        string? where = frames.FirstOrDefault(l => l.Contains("AmadeusStandalone.", StringComparison.Ordinal)) ?? frames.FirstOrDefault();
        return $"{inner.GetType().Name}: {inner.Message}{(where is null ? "" : $" ({where})")}";
    }

    // Her sprite and her Live2D picture: same place, same size
    private void PlaceHer(Thickness margin, HorizontalAlignment across, VerticalAlignment down, double width, double height, double live2dView)
    {
        if (_image is null) return;
        _image.HorizontalAlignment = across;
        _image.VerticalAlignment = down;
        _image.Width = width;
        _image.Height = height;
        _image.Margin = margin;
        if (_live2d is not null)
        {
            var control = _live2d.Control;
            control.HorizontalAlignment = across;
            control.VerticalAlignment = down;
            control.Width = width;
            control.Height = height;
            control.Margin = margin;
            _live2d.SetView(live2dView);
        }
    }

    // Her picture's shape (width / height): her Live2D model's once it's ready, else her sprite's
    private double HerAspect(double live2dView)
    {
        double live2dAspect = _live2d is { IsReady: true } ? _live2d.AspectFor(live2dView) : 0;
        if (live2dAspect > 0) return live2dAspect;
        var sample = LoadFrame(_expression, 0) ?? LoadFrame("D0", 0);
        return sample is { PixelHeight: > 0 } ? (double)sample.PixelWidth / sample.PixelHeight : 0.5;
    }

    // What her full-screen window and the login screen cover: the screen without its taskbar, like a maximized window,
    // or the whole screen (fullScreen.showTaskbar false)
    private Rect FullScreenArea(Window? reference) => ScreenBounds(reference, work: _settings.FullScreen.ShowTaskbar);

    // The screen she stands on, in WPF units (the main screen if that can't be found out); work: without its taskbar
    private static Rect ScreenBounds(Window? reference, bool work = false)
    {
        var fallback = work ? SystemParameters.WorkArea
            : new Rect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);
        if (reference is null) return fallback;
        try
        {
            IntPtr hwnd = new WindowInteropHelper(reference).EnsureHandle();
            IntPtr monitor = hwnd == IntPtr.Zero ? IntPtr.Zero : MonitorFromWindow(hwnd, MonitorDefaultToNearest);
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info)) return fallback;

            var fromDevice = HwndSource.FromHwnd(hwnd)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
            var area = work ? info.Work : info.Monitor;
            var rect = new Rect(fromDevice.Transform(new Point(area.Left, area.Top)),
                                fromDevice.Transform(new Point(area.Right, area.Bottom)));
            return rect.Width >= 200 && rect.Height >= 200 ? rect : fallback;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ExternalException or ArgumentException)
        {
            return fallback;
        }
    }

    // The screen changed (resolution, scaling, a monitor plugged in or out): fit it again
    private void OnSystemParametersChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(SystemParameters.WorkArea) or nameof(SystemParameters.PrimaryScreenWidth)
            or nameof(SystemParameters.PrimaryScreenHeight) or nameof(SystemParameters.VirtualScreenWidth)
            or nameof(SystemParameters.VirtualScreenHeight))) return;
        Post(() =>
        {
            if (!_fullScreen || _fullWindow is null) return;
            _fullBounds = FullScreenArea(_fullWindow);   // The taskbar moved or hides itself now, too
            ApplySize();
        });
    }

    // ------------------------------------------------------------------------
    // The title bar: like a maximized window's, in grey, with the title in the middle
    // ------------------------------------------------------------------------

    private const double TitleBarHeight = 32, CaptionButtonWidth = 46;   // Windows' own sizes

    private static readonly FontFamily CaptionGlyphs = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly Brush TitleForeground = Frozen(new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF2)));
    private static readonly Brush TitleBarEdge = Frozen(new SolidColorBrush(Color.FromRgb(0x1C, 0x1D, 0x20)));
    private static readonly Brush CaptionHover = Frozen(new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush CaptionPressed = Frozen(new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush CloseHover = Frozen(new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C)));   // Windows' red
    private static readonly Brush ClosePressed = Frozen(new SolidColorBrush(Color.FromRgb(0x94, 0x23, 0x18)));

    // forHer: her full-screen window (minimize, her desktop window, close); else the login screen (minimize, close).
    // A double-click on her bar goes to her desktop window, like restoring a maximized window.
    private Border BuildTitleBar(Window window, bool forHer, Action close, out TextBlock titleText)
    {
        var title = new TextBlock
        {
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 13,
            Foreground = TitleForeground,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            IsHitTestVisible = false
        };
        ShowTitle(title, window);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(CaptionButton("\uE921", "Minimize", isClose: false, () => window.WindowState = WindowState.Minimized));
        if (forHer) buttons.Children.Add(CaptionButton("\uE923", "Her window on the desktop (F11)", isClose: false, ToggleFullScreen));
        buttons.Children.Add(CaptionButton("\uE8BB", forHer ? "Exit Amadeus" : "Close (she stays asleep)", isClose: true, close));

        // The title stays in the middle of the whole bar: as much room on its left as the buttons take on the right
        double side = buttons.Children.Count * CaptionButtonWidth + 8;
        title.Margin = new Thickness(side, 0, side, 0);

        var grid = new Grid();
        grid.Children.Add(title);
        grid.Children.Add(buttons);

        var bar = new Border
        {
            Height = TitleBarHeight,
            Background = TitleBarBrush(),
            BorderBrush = TitleBarEdge,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = grid
        };
        bar.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;   // A click on the bar doesn't read on
            if (forHer && e.ClickCount == 2) ToggleFullScreen();
        };
        titleText = title;
        return bar;
    }

    // A button like Windows' own: a glyph, lit when the mouse is on it (close: red), works when released on it
    private static Border CaptionButton(string glyph, string tip, bool isClose, Action onClick)
    {
        var button = new Border
        {
            Width = CaptionButtonWidth,
            Background = Brushes.Transparent,   // Not null: the whole button takes the mouse
            ToolTip = tip,
            Child = new TextBlock
            {
                Text = glyph,
                FontFamily = CaptionGlyphs,
                FontSize = 10,
                Foreground = TitleForeground,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        bool Inside(MouseEventArgs e)
        {
            var p = e.GetPosition(button);
            return p.X >= 0 && p.Y >= 0 && p.X < button.ActualWidth && p.Y < button.ActualHeight;
        }
        void Paint(bool over, bool down) => button.Background =
            !over ? Brushes.Transparent : down ? (isClose ? ClosePressed : CaptionPressed) : (isClose ? CloseHover : CaptionHover);

        button.MouseEnter += (_, _) => Paint(true, button.IsMouseCaptured);
        button.MouseLeave += (_, _) => { if (!button.IsMouseCaptured) Paint(false, false); };
        button.MouseMove += (_, e) => { if (button.IsMouseCaptured) Paint(Inside(e), true); };
        button.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            button.CaptureMouse();
            Paint(true, true);
        };
        button.MouseLeftButtonUp += (_, e) =>
        {
            if (!button.IsMouseCaptured) return;
            e.Handled = true;
            bool inside = Inside(e);
            button.ReleaseMouseCapture();
            Paint(false, false);
            if (inside) onClick();
        };
        return button;
    }

    // The bar's grey, a little lighter at the top and darker at the bottom
    private Brush TitleBarBrush()
    {
        if (!Backgrounds.TryColour(_settings.FullScreen.TitleBarColor, out var grey))
            Backgrounds.TryColour(FullScreenSettings.DefaultTitleBarColor, out grey);
        static Color Mix(Color a, Color b, double t) => Color.FromRgb((byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));
        return Frozen(new LinearGradientBrush(Mix(grey, Colors.White, 0.10), Mix(grey, Colors.Black, 0.14), 90));
    }

    // fullScreen.title, else the window's own title
    private void ShowTitle(TextBlock text, Window window)
    {
        if (_kurisuLook is { Title.Length: > 0 } look && ReferenceEquals(window, _fullWindow))   // Kurisu mode's own title
        {
            BindingOperations.ClearBinding(text, TextBlock.TextProperty);
            text.Text = look.Title;
            return;
        }
        if (_settings.FullScreen.Title.Length > 0)
        {
            BindingOperations.ClearBinding(text, TextBlock.TextProperty);
            text.Text = _settings.FullScreen.Title;
        }
        else
        {
            text.SetBinding(TextBlock.TextProperty, new Binding(nameof(Window.Title)) { Source = window });
        }
    }

    // The bar on top, the window's content under it
    private static DockPanel Framed(Border bar, UIElement content)
    {
        var frame = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(bar, Dock.Top);
        frame.Children.Add(bar);
        frame.Children.Add(content);
        return frame;
    }

    // Keys on both of her windows: F11 or Alt+Enter switches full screen, F9 changes its background
    private void OnWindowKey(KeyEventArgs e, bool full)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
        if (key == Key.F11 || (key == Key.Enter && alt))
        {
            e.Handled = true;
            if (!e.IsRepeat) ToggleFullScreen();
        }
        else if (key == Key.F9 && full)
        {
            e.Handled = true;
            if (!e.IsRepeat) NextBackground();
        }
    }

    // ------------------------------------------------------------------------
    // Win32: which screen she's on
    // ------------------------------------------------------------------------

    private const uint MonitorDefaultToNearest = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
