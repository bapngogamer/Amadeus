using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AmadeusStandalone;

// ============================================================================
// The VN textbox: the game's bitmap font, word wrap, pages, typewriter timing.
// Files live in the amadeus_ui folder next to amadeus_sprites (font.png, font.json, textbox.png).
// They come from the user's own copy of the game: keep them on this PC.
// ============================================================================

internal sealed class GameFontFile
{
    [JsonPropertyName("cellHeight")] public double CellHeight { get; set; } = 48;
    [JsonPropertyName("space")] public double Space { get; set; } = 13;
    [JsonPropertyName("tracking")] public double Tracking { get; set; } = 1;
    [JsonPropertyName("lineHeight")] public double LineHeight { get; set; } = 56;
    [JsonPropertyName("baseline")] public double Baseline { get; set; } = 42;
    [JsonPropertyName("glyphs")] public List<GameFontGlyph> Glyphs { get; set; } = new();
}

internal sealed class GameFontGlyph
{
    [JsonPropertyName("c")] public string C { get; set; } = "";
    [JsonPropertyName("x")] public int X { get; set; }
    [JsonPropertyName("y")] public int Y { get; set; }
    [JsonPropertyName("w")] public int W { get; set; }
}

/// <summary>
/// The game's font sheet. Every size is in "cell units" (the sheet's pixels); multiply by a scale to get screen size.
/// Characters the sheet doesn't have (Japanese, emoji...) are drawn with a Windows font sized to match.
/// </summary>
public sealed class GameFont
{
    private static readonly Typeface FallbackFace = new(
        new FontFamily("Segoe UI, Yu Gothic UI, Meiryo, Segoe UI Symbol, Segoe UI Emoji"),
        FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private readonly Dictionary<string, (ImageSource Image, double Width)> _glyphs = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _fallbackWidths = new(StringComparer.Ordinal);

    public double CellHeight { get; private init; } = 48;
    public double Space { get; private init; } = 13;
    public double Tracking { get; private init; } = 1;
    public double LineHeight { get; private init; } = 56;
    public double Baseline { get; private init; } = 42;
    public bool HasGameGlyphs => _glyphs.Count > 0;

    // The game's capital letters are ~37 of 48 units tall; Segoe UI's are ~0.7 em
    private double FallbackEm => CellHeight * 1.05;

    private GameFont() { }

    /// <summary>Loads font.png + font.json from the folder, or returns a Windows-font-only version when they're missing.</summary>
    public static GameFont Load(string? folder, Action<string> log)
    {
        if (folder is null) return new GameFont();

        string png = Path.Combine(folder, "font.png");
        string json = Path.Combine(folder, "font.json");
        if (!File.Exists(png) || !File.Exists(json))
        {
            log($"Game font not found in {folder} (font.png + font.json). Using a Windows font instead.");
            return new GameFont();
        }

        try
        {
            var file = JsonSerializer.Deserialize<GameFontFile>(File.ReadAllText(json, Encoding.UTF8), AtomicJsonStore.JsonOptions)
                       ?? new GameFontFile();
            var atlas = LoadBitmap(png);

            var font = new GameFont
            {
                CellHeight = file.CellHeight > 0 ? file.CellHeight : 48,
                Space = file.Space,
                Tracking = file.Tracking,
                LineHeight = file.LineHeight > 0 ? file.LineHeight : file.CellHeight * 1.15,
                Baseline = file.Baseline > 0 ? file.Baseline : file.CellHeight * 0.875
            };

            int cell = (int)Math.Round(font.CellHeight);
            foreach (var g in file.Glyphs)
            {
                if (g.C.Length == 0 || g.W <= 0) continue;
                if (g.X < 0 || g.Y < 0 || g.X + g.W > atlas.PixelWidth || g.Y + cell > atlas.PixelHeight) continue;

                var crop = new CroppedBitmap(atlas, new Int32Rect(g.X, g.Y, g.W, cell));
                crop.Freeze();
                font._glyphs[g.C] = (crop, g.W);
            }
            return font;
        }
        catch (Exception ex) when (ex is IOException or JsonException or NotSupportedException or ArgumentException or UnauthorizedAccessException)
        {
            log($"Could not read the game font: {ex.Message}. Using a Windows font instead.");
            return new GameFont();
        }
    }

    internal static BitmapSource LoadBitmap(string path)
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.UriSource = new Uri(path, UriKind.Absolute);
        bitmap.CacheOption = BitmapCacheOption.OnLoad;   // Read now, so the file isn't kept open
        bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>How far the pen moves after this character, in cell units.</summary>
    public double Advance(string unit)
    {
        if (unit == " ") return Space;
        if (_glyphs.TryGetValue(unit, out var glyph)) return glyph.Width + Tracking;
        if (_fallbackWidths.TryGetValue(unit, out double width)) return width;

        var text = new FormattedText(unit, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            FallbackFace, FallbackEm, Brushes.White, 1.0);
        width = text.WidthIncludingTrailingWhitespace + Tracking;
        _fallbackWidths[unit] = width;
        return width;
    }

    public double Measure(string text)
    {
        double width = 0;
        var e = StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext()) width += Advance(e.GetTextElement());
        return width;
    }

    /// <summary>Draws one character with its cell's top-left at (x, top).</summary>
    public void Draw(DrawingContext dc, string unit, double x, double top, double scale, double pixelsPerDip)
    {
        if (unit == " " || unit.Length == 0) return;

        if (_glyphs.TryGetValue(unit, out var glyph))
        {
            dc.DrawImage(glyph.Image, new Rect(x, top, glyph.Width * scale, CellHeight * scale));
            return;
        }

        var text = new FormattedText(unit, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            FallbackFace, FallbackEm * scale, Brushes.White, pixelsPerDip);
        dc.DrawText(text, new Point(x, top + Baseline * scale - text.Baseline));
    }

    public void DrawString(DrawingContext dc, string text, double x, double top, double scale, double pixelsPerDip)
    {
        var e = StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext())
        {
            string unit = e.GetTextElement();
            Draw(dc, unit, x, top, scale, pixelsPerDip);
            x += Advance(unit) * scale;
        }
    }
}

/// <summary>One line in the textbox: its characters and where each starts (DIPs from the text's left edge).</summary>
public sealed record VnLine(List<string> Units, List<double> X);

public static class VnLayout
{
    /// <summary>Typographic quotes like the game's script, and tidy line breaks.</summary>
    public static string Prettify(string text)
    {
        text = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Replace('\t', ' ').Trim();

        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '"')
            {
                char prev = i > 0 ? text[i - 1] : ' ';
                bool opening = char.IsWhiteSpace(prev) || prev is '(' or '[' or '{' or '—' or '-' or '“' or '‘';
                sb.Append(opening ? '“' : '”');
            }
            else
            {
                sb.Append(c);
            }
        }
        return sb.ToString();
    }

    /// <summary>Word-wraps to maxWidth (DIPs). Long words and Japanese text break between characters.</summary>
    public static List<VnLine> Wrap(string text, GameFont font, double scale, double maxWidth)
    {
        var lines = new List<VnLine>();
        var units = new List<string>();
        var xs = new List<double>();
        double x = 0;
        int breakAfter = -1;   // Index in units after which the line may break

        void Push()
        {
            int n = units.Count;
            while (n > 0 && units[n - 1] == " ") n--;   // Trailing spaces take no room
            lines.Add(new VnLine(units.GetRange(0, n), xs.GetRange(0, n)));
            units = new List<string>();
            xs = new List<double>();
            x = 0;
            breakAfter = -1;
        }

        void Add(string unit)
        {
            if (IsCjk(unit) && units.Count > 0) breakAfter = units.Count - 1;   // May break before it...
            xs.Add(x);
            units.Add(unit);
            x += font.Advance(unit) * scale;
            if (IsBreakAfter(unit)) breakAfter = units.Count - 1;                  // ...and after it
        }

        var e = StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext())
        {
            string unit = e.GetTextElement();
            if (unit == "\n") { Push(); continue; }
            if (unit == " " && units.Count == 0 && lines.Count > 0) continue;   // No space at the start of a wrapped line

            double width = font.Advance(unit) * scale;
            if (unit != " " && units.Count > 0 && x + width > maxWidth)
            {
                if (breakAfter >= 0 && breakAfter < units.Count - 1)
                {
                    // Move the unfinished word down to the next line
                    var tail = units.GetRange(breakAfter + 1, units.Count - breakAfter - 1);
                    units.RemoveRange(breakAfter + 1, tail.Count);
                    xs.RemoveRange(breakAfter + 1, tail.Count);
                    Push();
                    foreach (string t in tail)
                    {
                        if (t == " " && units.Count == 0) continue;
                        Add(t);
                    }
                }
                else
                {
                    Push();
                }
            }

            Add(unit);
        }

        if (units.Count > 0 || lines.Count == 0) Push();
        return lines;
    }

    public static List<List<VnLine>> Paginate(List<VnLine> lines, int linesPerPage)
    {
        linesPerPage = Math.Max(1, linesPerPage);
        var pages = new List<List<VnLine>>();
        for (int i = 0; i < lines.Count; i += linesPerPage)
            pages.Add(lines.GetRange(i, Math.Min(linesPerPage, lines.Count - i)));
        if (pages.Count == 0) pages.Add(new List<VnLine>());
        return pages;
    }

    private static bool IsBreakAfter(string unit) => unit is " " or "-" or "—" or "/" || IsCjk(unit);

    // Kana, kanji and hangul can wrap between any two characters
    internal static bool IsCjk(string unit)
    {
        if (unit.Length == 0) return false;
        char c = unit[0];
        return c is >= '぀' and <= 'ヿ'
            or >= '㐀' and <= '䶿'
            or >= '一' and <= '鿿'
            or >= '가' and <= '힯';
    }
}

/// <summary>
/// How long to wait after showing each character. Her mouth moves while characters appear
/// and rests (closed) at the end of every sentence or quote, and briefly at commas.
/// </summary>
public static class SpeechTiming
{
    public static (int Ms, bool MouthRests) After(IReadOnlyList<string> units, ISet<int> lineEnds, int index, SpeechSettings s)
    {
        string unit = units[index];
        string next = lineEnds.Contains(index) ? " " : index + 1 < units.Count ? units[index + 1] : "";
        bool gapNext = next is "" or " " or "\n";

        if (IsCloser(unit))
        {
            // The pause comes after the closing quote: ...right?”  ← here
            int k = index - 1;
            while (k >= 0 && IsCloser(units[k])) k--;
            string before = k >= 0 ? units[k] : "";
            if (gapNext && IsSentenceEnd(before)) return (s.SentencePauseMs, true);
            if (gapNext && IsClauseEnd(before)) return (s.CommaPauseMs, true);
            return (s.CharMs, false);
        }

        if (IsSentenceEnd(unit))
        {
            if (gapNext) return (s.SentencePauseMs, true);
            // Japanese full stops end a sentence even without a space, unless more punctuation follows
            if (unit is "。" or "！" or "？" && !IsSentenceEnd(next) && !IsCloser(next)) return (s.SentencePauseMs, true);
            return (s.CharMs, false);   // "...", "?!", "3.14", "e.g."
        }

        if (IsClauseEnd(unit) && (gapNext || unit is "—" or "、" or "，"))
            return (s.CommaPauseMs, true);

        return (s.CharMs, false);
    }

    private static bool IsSentenceEnd(string u) => u is "." or "!" or "?" or "…" or "。" or "！" or "？";
    private static bool IsClauseEnd(string u) => u is "," or ";" or ":" or "—" or "、" or "，";
    private static bool IsCloser(string u) => u is "”" or "’" or "\"" or "'" or ")" or "]" or "」" or "』" or "）";
}

/// <summary>Draws the speaker's name and the current page, up to the characters revealed so far.</summary>
public sealed class VnTextView : FrameworkElement
{
    private GameFont _font;
    private List<VnLine> _lines = new();
    private string _speaker = "";
    private int _visible;
    private IndicatorKind _indicator;
    private int _indicatorPhase;

    public enum IndicatorKind { None, Next, Thinking }

    public VnTextView(GameFont font)
    {
        _font = font;
        IsHitTestVisible = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        SnapsToDevicePixels = true;
    }

    public double TextScale { get; set; } = 0.55;
    public double NameScale { get; set; } = 0.5;

    private double _textOpacity = 1.0;

    /// <summary>How bright the page text is drawn: 1 for her lines, less for narration (her actions).</summary>
    public double TextOpacity
    {
        get => _textOpacity;
        set
        {
            double v = Math.Clamp(value, 0.1, 1.0);
            if (Math.Abs(v - _textOpacity) < 0.001) return;
            _textOpacity = v;
            InvalidateVisual();
        }
    }
    public Thickness Padding { get; set; } = new(36, 12, 36, 14);
    public double NameGap { get; set; } = 6;   // Between the last line of text and the name under it

    // The speaker's name sits at the bottom centre between two lines, like the game's name plate.
    // These are the two halves of nameplate.png (from DATA01.DDS); without them, thin plain lines are drawn.
    public BitmapSource? PlateLeft { get; set; }
    public BitmapSource? PlateRight { get; set; }

    // The game's art is made for its 1920 x 1080 screen, where its text is drawn at 0.743 of the font's size.
    // Row 12 of nameplate.png is its long line, which goes on the name's baseline.
    private const double GameTextScale = 0.743;
    private const double PlateLineRow = 12;
    private static readonly Pen PlainPlatePen = MakePlainPlatePen();

    private static Pen MakePlainPlatePen()
    {
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)), 1);
        pen.Freeze();
        return pen;
    }

    public GameFont Font
    {
        get => _font;
        set { _font = value; InvalidateVisual(); }
    }

    public double TextLeft => Padding.Left;
    public double TextWidth => Math.Max(50, ActualWidth - Padding.Left - Padding.Right);
    private double NameHeight => _font.CellHeight * NameScale;
    private double TextTop => Padding.Top;
    private double TextBottom => ActualHeight - Padding.Bottom - NameHeight - NameGap;

    /// <summary>Total height for a textbox showing this many lines.</summary>
    public double HeightFor(int lines) =>
        Padding.Top + NameHeight + NameGap + lines * _font.LineHeight * TextScale
        + (_font.CellHeight - _font.LineHeight) * TextScale + Padding.Bottom;

    private string? _nameOverride;

    /// <summary>
    /// Drawn on the name plate instead of the speaker's name while set (Kurisu mode's glitch scrambles it).
    /// "" hides the name; null = the speaker's name as usual.
    /// </summary>
    public string? NameOverride
    {
        get => _nameOverride;
        set
        {
            if (_nameOverride == value) return;
            _nameOverride = value;
            InvalidateVisual();
        }
    }

    private string PlateName => _nameOverride ?? _speaker;

    public void SetPage(string speaker, List<VnLine> lines, int visible)
    {
        _speaker = speaker;
        _lines = lines;
        _visible = visible;
        InvalidateVisual();
    }

    public void SetVisibleCount(int visible)
    {
        if (visible == _visible) return;
        _visible = visible;
        InvalidateVisual();
    }

    public void SetIndicator(IndicatorKind kind, int phase)
    {
        if (kind == _indicator && phase == _indicatorPhase) return;
        _indicator = kind;
        _indicatorPhase = phase;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        if (PlateName is { Length: > 0 } plateName) DrawNamePlate(dc, ppd, plateName);

        int remaining = _visible;
        double lineStep = _font.LineHeight * TextScale;
        bool dimmed = _textOpacity < 0.999;
        if (dimmed) dc.PushOpacity(_textOpacity);
        for (int i = 0; i < _lines.Count && remaining > 0; i++)
        {
            var line = _lines[i];
            double top = TextTop + i * lineStep;
            for (int j = 0; j < line.Units.Count && remaining > 0; j++, remaining--)
                _font.Draw(dc, line.Units[j], Padding.Left + line.X[j], top, TextScale, ppd);
        }
        if (dimmed) dc.Pop();

        double right = ActualWidth - Padding.Right + 14;
        double bottom = TextBottom;
        switch (_indicator)
        {
            case IndicatorKind.Next when _indicatorPhase % 2 == 0:
            {
                // Small ▼: more to read (click the textbox or press Enter)
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    g.BeginFigure(new Point(right - 14, bottom - 10), true, true);
                    g.LineTo(new Point(right, bottom - 10), true, false);
                    g.LineTo(new Point(right - 7, bottom - 1), true, false);
                }
                geometry.Freeze();
                dc.DrawGeometry(Brushes.White, null, geometry);
                break;
            }
            case IndicatorKind.Thinking:
            {
                // "." ".." "..." while she's thinking
                string dots = new('.', _indicatorPhase % 3 + 1);
                double width = _font.Measure("...") * TextScale;
                _font.DrawString(dc, dots, right - width, bottom - _font.CellHeight * TextScale, TextScale, ppd);
                break;
            }
        }
    }

    // "—— Kurisu ——" at the bottom centre, with the game's lines and tabs on both sides of the name
    private void DrawNamePlate(DrawingContext dc, double ppd, string name)
    {
        double nameWidth = _font.Measure(name) * NameScale;
        double top = ActualHeight - Padding.Bottom - NameHeight;
        double baseline = top + _font.Baseline * NameScale;
        double centre = ActualWidth / 2;
        double scale = TextScale / GameTextScale;
        double gap = 7.5 * scale;
        double leftEnd = centre - nameWidth / 2 - gap;
        double rightStart = centre + nameWidth / 2 + gap;

        dc.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight)));
        if (PlateLeft is { PixelWidth: > 0 } left && PlateRight is { PixelWidth: > 0 } right)
        {
            double y = baseline - PlateLineRow * scale;
            dc.DrawImage(left, new Rect(leftEnd - left.PixelWidth * scale, y, left.PixelWidth * scale, left.PixelHeight * scale));
            dc.DrawImage(right, new Rect(rightStart, y, right.PixelWidth * scale, right.PixelHeight * scale));
        }
        else
        {
            double length = 200 * scale;
            dc.DrawLine(PlainPlatePen, new Point(leftEnd - length, baseline), new Point(leftEnd, baseline));
            dc.DrawLine(PlainPlatePen, new Point(rightStart, baseline), new Point(rightStart + length, baseline));
        }
        _font.DrawString(dc, name, centre - nameWidth / 2, top, NameScale, ppd);
        dc.Pop();
    }
}
