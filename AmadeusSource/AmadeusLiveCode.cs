using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace AmadeusStandalone;

// ============================================================================
// Live code: the Amadeus.system screen's binary code, running behind her in full screen on the user's replica of that
// screen (amadeus_ui\backgrounds\amadeusbg.png: the grid without the game's binary). Two columns on the right, where
// the game's 006D has them. What the user says types into the left one, what she says (and does) into the right one:
// the bits of the text's UTF-8 bytes, cut into lines that start with "/" like the game's. While she works on a reply
// her column runs fast with her "thinking" (SHA-256 of what the user said, step after step). With nothing new it goes
// on slowly through what was said last. /sprite full code on|off; /sprite full code <20-300> = brightness in %.
// The login screen (on the same replica) has it too: the user ID on the left, the system's answer on the right.
// Light on the PC: 2 columns x 18 rows of small drawings; a tick every 60 ms redraws only the row being typed (and the
// few rows above it when a new line starts, since they dim a step), and it stops when full screen isn't showing.
// It can never take her window down: any error in it turns it off until she starts again, and says where it happened.
// ============================================================================

/// <summary>Text as the Amadeus screen's binary.</summary>
internal static class LiveCodeText
{
    public const int MinBits = 14, MaxBits = 29;   // A line: "/" and 14 to 29 bits, like the game's
    public const int Widest = MaxBits + 1;          // Letters in the longest line
    public static readonly string Separator = new('-', Widest);

    /// <summary>The bits of the text's UTF-8 bytes, in lines of 14 to 29 (how long each line is comes from its own
    /// first four bits, so the same text always looks the same), at most maxLines of them.</summary>
    public static List<string> Lines(string text, int maxLines)
    {
        var lines = new List<string>();
        byte[] bytes = Encoding.UTF8.GetBytes(text ?? "");
        int total = bytes.Length * 8, at = 0;
        while (at < total && lines.Count < maxLines)
        {
            int left = total - at;
            int length = Math.Min(MinBits + Value(bytes, at, 4), left);
            int after = left - length;
            if (after > 0 && after < MinBits) length = left <= MaxBits ? left : left - MinBits;   // No short line at the end
            lines.Add(Line(bytes, at, length));
            at += length;
        }
        return lines;
    }

    /// <summary>One line of her thinking: bits of SHA-256 of what the user said and the step.</summary>
    public static string ThinkingLine(string seed, int step)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{step}:{seed}"));
        return Line(hash, 8, MinBits + (hash[0] & 15));
    }

    /// <summary>Some lines are a little brighter, like in the game (the same line always is).</summary>
    public static bool IsBright(string line)
    {
        if (line.Length < 2 || line[0] != '/') return false;
        int ones = 0;
        foreach (char c in line)
            if (c == '1') ones++;
        return ones % 5 == 0;
    }

    private static string Line(byte[] bytes, int at, int count)
    {
        var line = new StringBuilder(count + 1).Append('/');
        for (int i = 0; i < count; i++) line.Append(Bit(bytes, at + i) ? '1' : '0');
        return line.ToString();
    }

    private static bool Bit(byte[] bytes, int index) => (bytes[index >> 3] & (0x80 >> (index & 7))) != 0;

    private static int Value(byte[] bytes, int at, int count)
    {
        int value = 0;
        for (int i = 0; i < count; i++)
            value = (value << 1) | (at + i < bytes.Length * 8 && Bit(bytes, at + i) ? 1 : 0);
        return value;
    }
}

internal enum LiveCodeKind { Live, Thinking, Idle }

/// <summary>One column of live code: its rows, the row being typed (the head; the row under it stays blank, so it's
/// clear where it writes), and the lines still to type.</summary>
internal sealed class LiveCodeColumn
{
    public const int RowCount = 18;
    public const int FreshLines = 4;                 // The lines just typed are brighter, dimming a step per new line
    private const int MaxLinesPerText = 48;          // About 170 letters of a line; the rest isn't typed
    private const int MaxPending = 192;
    private const int MaxHistory = 8;
    private const int IdleTicksBeforeReplay = 50;    // About 3 s with nothing new: it goes on through what was said, slowly

    private readonly record struct Pending(string Line, LiveCodeKind Kind);

    private readonly string _greeting;
    private readonly string[] _rows = new string[RowCount];
    private readonly bool[] _changed = new bool[RowCount];
    private readonly Queue<Pending> _pending = new();
    private readonly List<string> _history = new();
    private int _pendingLetters;
    private string? _current;
    private LiveCodeKind _kind;
    private double _typed;
    private int _idle, _replay, _thinkingStep;
    private string? _thinkingSeed;

    public LiveCodeColumn(string greeting)
    {
        _greeting = greeting;
        Array.Fill(_rows, "");
    }

    /// <summary>The row being typed (or the next one to be).</summary>
    public int Head { get; private set; }

    public string Row(int row) => _rows[row];

    public IReadOnlyList<string> History => _history;

    public bool Typing => _current is not null;

    public int Waiting => _pending.Count;

    /// <summary>How many lines ago the row was written: 0 = the row being typed, 1 = the line before it, ...</summary>
    public int AgeOf(int row) => (Head - row + RowCount) % RowCount;

    /// <summary>Kept for later (it goes over these when nothing new comes), not typed now.</summary>
    public void Remember(string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) return;
        _history.Add(text);
        if (_history.Count > MaxHistory) _history.RemoveRange(0, _history.Count - MaxHistory);
    }

    /// <summary>Something new: typed right away, fast. What only filled the time (old lines, her thinking) makes way.</summary>
    public void Feed(string text)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) return;
        Remember(text);
        Drop(kind => kind != LiveCodeKind.Live);
        if (_current is not null) _kind = LiveCodeKind.Live;   // The line being typed finishes quickly
        Enqueue(LiveCodeText.Separator, LiveCodeKind.Live);
        foreach (string line in LiveCodeText.Lines(text, MaxLinesPerText)) Enqueue(line, LiveCodeKind.Live);
        _idle = 0;
    }

    /// <summary>Fills the column as if it had been running for a while (with what was said, else its greeting); head:
    /// the row it goes on from.</summary>
    public void Fill(int head)
    {
        const int filled = RowCount - 2;   // The head row and the blank row under it stay empty
        var lines = new List<string>();
        foreach (string text in _history.Count > 0 ? _history : new List<string> { _greeting })
        {
            lines.Add(LiveCodeText.Separator);
            lines.AddRange(LiveCodeText.Lines(text, MaxLinesPerText));
        }
        while (lines.Count < filled)
        {
            var older = new List<string> { LiveCodeText.Separator };
            older.AddRange(LiveCodeText.Lines(_greeting, MaxLinesPerText));
            lines.InsertRange(0, older);
        }

        Head = (head % RowCount + RowCount) % RowCount;
        Array.Fill(_rows, "");
        for (int i = 0; i < filled; i++) _rows[(Head + 2 + i) % RowCount] = lines[lines.Count - filled + i];
        _current = null;
        _pending.Clear();
        _pendingLetters = 0;
        _idle = 0;
        MarkAll();
    }

    /// <summary>One step (about 60 ms). thinkingSeed: what the user said, while she works on a reply; else null.</summary>
    public void Tick(string? thinkingSeed)
    {
        if (thinkingSeed is not null)
        {
            // She's thinking: old lines make way, and the one being typed finishes quickly
            _idle = 0;
            if (_current is not null && _kind == LiveCodeKind.Idle) _kind = LiveCodeKind.Thinking;
            Drop(kind => kind == LiveCodeKind.Idle);
        }
        if (_current is null && !StartLine(thinkingSeed)) return;
        string line = _current!;
        _typed += Speed();
        int shown = Math.Min(line.Length, (int)_typed);
        if (shown != _rows[Head].Length)
        {
            _rows[Head] = line[..shown];
            _changed[Head] = true;
        }
        if (shown < line.Length) return;

        // Done: the next line goes on the next row, and the lines above it dim a step
        _current = null;
        Head = (Head + 1) % RowCount;
        for (int age = 0; age <= FreshLines; age++) _changed[(Head - age + RowCount) % RowCount] = true;
    }

    /// <summary>Calls draw for each row that changed since the last call.</summary>
    public void TakeChanges(Action<int> draw)
    {
        for (int row = 0; row < RowCount; row++)
        {
            if (!_changed[row]) continue;
            _changed[row] = false;
            draw(row);
        }
    }

    public void MarkAll() => Array.Fill(_changed, true);

    private bool StartLine(string? thinkingSeed)
    {
        if (_pending.Count == 0)
        {
            if (thinkingSeed is not null)
            {
                if (thinkingSeed != _thinkingSeed)
                {
                    _thinkingSeed = thinkingSeed;
                    _thinkingStep = 0;
                }
                Enqueue(LiveCodeText.ThinkingLine(thinkingSeed, _thinkingStep++), LiveCodeKind.Thinking);
            }
            else if (++_idle >= IdleTicksBeforeReplay)
            {
                string text = _history.Count > 0 ? _history[_replay++ % _history.Count] : _greeting;
                Enqueue(LiveCodeText.Separator, LiveCodeKind.Idle);
                foreach (string line in LiveCodeText.Lines(text, MaxLinesPerText)) Enqueue(line, LiveCodeKind.Idle);
            }
            if (_pending.Count == 0) return false;
        }

        var next = _pending.Dequeue();
        _pendingLetters -= next.Line.Length;
        _current = next.Line;
        _kind = next.Kind;
        _typed = 0;
        int below = (Head + 1) % RowCount;   // Kept blank: where it writes next
        foreach (int row in new[] { Head, below })
        {
            if (_rows[row].Length == 0) continue;
            _rows[row] = "";
            _changed[row] = true;
        }
        return true;
    }

    // Letters per tick: something new goes fast (faster the more is waiting), her thinking quick, old lines slowly
    private double Speed() => _kind switch
    {
        LiveCodeKind.Live => Math.Clamp(2 + _pendingLetters / 40.0, 2, 10),
        LiveCodeKind.Thinking => 3,
        _ => 0.5
    };

    private void Enqueue(string line, LiveCodeKind kind)
    {
        _pending.Enqueue(new Pending(line, kind));
        _pendingLetters += line.Length;
        while (_pending.Count > MaxPending) _pendingLetters -= _pending.Dequeue().Line.Length;
    }

    private void Drop(Func<LiveCodeKind, bool> which)
    {
        if (!_pending.Any(p => which(p.Kind))) return;
        var keep = _pending.Where(p => !which(p.Kind)).ToList();
        _pending.Clear();
        _pendingLetters = 0;
        foreach (var p in keep) Enqueue(p.Line, p.Kind);
    }
}

// ============================================================================
// Drawing it
// ============================================================================

/// <summary>The two columns of live code, behind her. It takes no clicks: they go to her window as before.</summary>
internal sealed class LiveCodeView : FrameworkElement
{
    // The game's Amadeus screen in its 1920 x 1080 pictures (006A, 006D): the part the user's cut 006D keeps starts at
    // 74, 74 and is 1778 x 961. The live code goes on it as shares of the screen, and so does what the login screen draws
    // over it (GamePoint), so the two always line up.
    public const double GameScreenLeft = 74, GameScreenTop = 74, GameScreenWidth = 1778, GameScreenHeight = 961;

    // Where the game's 006D (the user's cut, 1778 x 961) has its binary: two columns on the right, 18 rows
    private static readonly double[] ColumnLeft = { 743 / 1778.0, 1278 / 1778.0 };
    private const double FirstRowMiddle = 94 / 961.0, RowStep = 48 / 961.0;
    private const double EmShare = 0.0269;   // The letters' size as a share of the screen's height (14 px wide there)
    private const int TickMs = 60;

    // A monospaced font with a slashed zero, like the game's binary (Consolas is in Windows)
    private static readonly Typeface Face = new(new FontFamily("Consolas, Lucida Console, Courier New"),
        FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private readonly Func<bool> _thinking;
    private readonly Action<Exception> _failed;
    private readonly LiveCodeColumn[] _columns;
    private readonly VisualCollection _visuals;
    private readonly DrawingVisual[][] _rows = new DrawingVisual[2][];
    private readonly DispatcherTimer _timer;
    private readonly Dictionary<(int Level, bool Solid), Brush> _brushes = new();
    private readonly double[] _left = new double[2];
    private readonly double[] _top = new double[LiveCodeColumn.RowCount];
    private Rect _area = Rect.Empty;
    private double _em, _pixelsPerDip = 1, _brightness = 1;
    private bool _filled, _broken;

    /// <summary>thinking: whether she's working on a reply now (her column runs fast then). failed: called once if
    /// anything here goes wrong; it has stopped and hidden itself by then. The greetings fill each column before
    /// anything has been said.</summary>
    public LiveCodeView(Func<bool> thinking, Action<Exception> failed,
        string leftGreeting = "AMADEUS // USER SESSION // INPUT", string rightGreeting = "AMADEUS SYSTEM // MAKISE KURISU // ONLINE")
    {
        _thinking = thinking;
        _failed = failed;
        _columns = new[] { new LiveCodeColumn(leftGreeting), new LiveCodeColumn(rightGreeting) };

        // Its rows first: setting any property below makes WPF go through them (v29 set IsHitTestVisible before they
        // existed, and that stopped it on the user's PC)
        _visuals = new VisualCollection(this);
        for (int c = 0; c < 2; c++)
        {
            _rows[c] = new DrawingVisual[LiveCodeColumn.RowCount];
            for (int r = 0; r < LiveCodeColumn.RowCount; r++)
            {
                _rows[c][r] = new DrawingVisual();
                _visuals.Add(_rows[c][r]);
            }
        }
        IsHitTestVisible = false;
        Focusable = false;

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(TickMs) };
        _timer.Tick += (_, _) => Guard(Step);
    }

    /// <summary>It had an error and is off until she starts again.</summary>
    public bool Broken => _broken;

    /// <summary>A point of the game's 1920 x 1080 picture, on an Amadeus screen shown in area (where the live code
    /// would be next to it).</summary>
    public static Point GamePoint(Rect area, Point game) => new(
        area.X + area.Width * (game.X - GameScreenLeft) / GameScreenWidth,
        area.Y + area.Height * (game.Y - GameScreenTop) / GameScreenHeight);

    public static Rect GameRect(Rect area, Rect game) => new(GamePoint(area, game.TopLeft), GamePoint(area, game.BottomRight));

    /// <summary>The size of one of the game's pixels there, the same both ways (for letters and pictures, which keep
    /// their shape when the screen's is wider or narrower than the game's).</summary>
    public static double GameScale(Rect area) =>
        Math.Sqrt(Math.Max(0, area.Width) / GameScreenWidth * (Math.Max(0, area.Height) / GameScreenHeight));

    /// <summary>Typing, only while it can be seen (full screen showing, not minimized).</summary>
    public bool Running
    {
        get => _timer.IsEnabled;
        set => Guard(() =>
        {
            if (value == _timer.IsEnabled) return;
            if (value && !_filled)
            {
                // It starts full, as if it had been running for a while (the columns a few rows apart)
                _filled = true;
                _columns[0].Fill(head: 11);
                _columns[1].Fill(head: 5);
                DrawAll();
            }
            _timer.IsEnabled = value;
        });
    }

    /// <summary>1 = like the game's binary; more = brighter (0.2 to 3).</summary>
    public double Brightness
    {
        get => _brightness;
        set => Guard(() =>
        {
            double b = Math.Clamp(double.IsFinite(value) ? value : 1, 0.2, 3);
            if (Math.Abs(b - _brightness) < 1e-6) return;
            _brightness = b;
            _brushes.Clear();
            DrawAll();
        });
    }

    /// <summary>A line of the conversation: the user's goes into the left column, hers into the right one. Typed right
    /// away once it has started; before that it's kept, and it starts with it.</summary>
    public void Feed(string text, bool user) => Guard(() =>
    {
        var column = _columns[user ? 0 : 1];
        if (_filled) column.Feed(text);
        else column.Remember(text);
    });

    /// <summary>The Amadeus screen's area in this element (under the title bar; the 16:9 part when letterboxed).</summary>
    public void SetArea(Rect area) => Guard(() =>
    {
        double ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (!(ppd > 0) || !double.IsFinite(ppd)) ppd = 1;
        if (area == _area && Math.Abs(ppd - _pixelsPerDip) < 1e-6) return;
        _area = area;
        _pixelsPerDip = ppd;
        Clip = new RectangleGeometry(area);
        LayOut();
        DrawAll();
    });

    protected override int VisualChildrenCount => _visuals?.Count ?? 0;   // WPF can ask before the constructor is done

    protected override Visual GetVisualChild(int index) => _visuals[index];

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        Guard(() =>
        {
            if (newDpi.PixelsPerDip > 0) _pixelsPerDip = newDpi.PixelsPerDip;
            LayOut();
            DrawAll();
        });
    }

    // Anything that goes wrong turns it off (stopped, hidden) instead of reaching her window
    private void Guard(Action action)
    {
        if (_broken) return;
        try
        {
            action();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _broken = true;
            _timer.Stop();
            Visibility = Visibility.Collapsed;
            _failed(ex);
        }
    }

    // As big as the game's binary, but a whole line fits between the columns and inside the screen
    private void LayOut()
    {
        _em = 0;
        double w = _area.Width, h = _area.Height;
        if (_area.IsEmpty || !(w >= 100) || !(h >= 100) || double.IsInfinity(w) || double.IsInfinity(h)) return;

        // The font's own measures, at 100 units: a letter's width, and how far its baseline is under the line's top
        var sample = new FormattedText("0", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 100, Brushes.White,
            _pixelsPerDip);
        double advance = sample.WidthIncludingTrailingWhitespace / 100, baseline = sample.Baseline / 100;
        if (!(advance > 0)) advance = 0.55;

        double room = Math.Min(w * (ColumnLeft[1] - ColumnLeft[0] - 0.012), w * (1 - ColumnLeft[1] - 0.01));
        _em = Math.Clamp(Math.Min(h * EmShare, room / (advance * LiveCodeText.Widest)), 4, 200);

        // Each row's digits sit on its middle (digits are about as tall as capitals)
        double caps = Face.CapsHeight > 0 && Face.CapsHeight < 1 ? Face.CapsHeight : 0.65;
        for (int c = 0; c < 2; c++) _left[c] = Snap(_area.X + w * ColumnLeft[c]);
        for (int r = 0; r < LiveCodeColumn.RowCount; r++)
        {
            double baselineY = _area.Y + h * (FirstRowMiddle + r * RowStep) + caps * _em / 2;
            _top[r] = Snap(baselineY) - baseline * _em;
        }
    }

    private double Snap(double v) => Math.Round(v * _pixelsPerDip) / _pixelsPerDip;

    private void Step()
    {
        string? seed = _thinking() ? _columns[0].History.LastOrDefault() ?? "" : null;
        _columns[0].Tick(null);
        _columns[1].Tick(seed);
        Redraw(0);
        Redraw(1);
    }

    private void Redraw(int c) => _columns[c].TakeChanges(row => DrawRow(c, row));

    private void DrawAll()
    {
        for (int c = 0; c < 2; c++)
        {
            _columns[c].MarkAll();
            Redraw(c);
        }
    }

    private void DrawRow(int c, int r)
    {
        string line = _columns[c].Row(r);
        using var dc = _rows[c][r].RenderOpen();
        if (line.Length == 0 || !(_em > 0)) return;
        var text = new FormattedText(line, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, _em,
            BrushFor(_columns[c].AgeOf(r), line), _pixelsPerDip);
        dc.DrawText(text, new Point(_left[c], _top[r]));
    }

    // The row being typed is the brightest, the lines just before it dim a step each; older lines are like the game's
    // (some a little brighter), each fading toward its end
    private Brush BrushFor(int age, string line)
    {
        int level = age switch
        {
            0 => 175,
            1 => 140,
            2 => 118,
            3 => 98,
            _ => LiveCodeText.IsBright(line) ? 96 : 76
        };
        if (line[0] == '-') level = level * 4 / 5;
        level = (int)Math.Clamp(Math.Round(level * _brightness), 6, 255);
        bool solid = age == 0;
        if (_brushes.TryGetValue((level, solid), out var brush)) return brush;

        brush = solid ? new SolidColorBrush(Teal(level))
            : new LinearGradientBrush(Teal(level), Teal(level * 0.5), new Point(0, 0), new Point(1, 0));
        brush.Freeze();
        _brushes[(level, solid)] = brush;
        return brush;
    }

    // The game's binary is a dim grey-teal
    private static Color Teal(double level) => Color.FromRgb(
        (byte)Math.Clamp(level * 0.83, 0, 255), (byte)Math.Clamp(level * 0.97, 0, 255), (byte)Math.Clamp(level, 0, 255));
}
