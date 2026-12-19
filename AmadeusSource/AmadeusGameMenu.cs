using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AmadeusStandalone;

// ============================================================================
// The game's own menus around her window, drawn with pictures from the user's copy of the game.
// They live in amadeus_ui next to the font and the textbox (keep them on this PC, never share them):
//   sysmenu.png                         the right-click system menu (from DATA01.DDS)
//   config_bg.jpg, config_page.png      the CONFIG screen and its notebook page (from OPTION.DDS)
//   config_on.png, config_off.png       ON / OFF, the red pen circle around the chosen one,
//   config_circle.png, config_marker.png    the orange highlighter under the mouse,
//   config_redline.png, config_reddot.png   and the red pen line and dot of the sliders
//   backlog_bg.png, backlog_thumb.png       the BACKLOG panel and its scroll thumb (from BACKLOG.DDS)
//   backlog_mask.png                        where the backlog text shows, fading at the top and bottom (BACKLOG_MASK.DDS)
//   menu_strip.png                          the rounded strip of the right-click menu (from DATA01.DDS)
//   nameplate.png                           the lines left and right of the speaker's name in the textbox (DATA01.DDS)
//   guide.png                               the game's key guide bars, "SELECT  ENTER  BACK" and so on (GUIDE.DDS)
// Right-click her: BACKLOG, CONFIG, HIDE, HELP, CLOSE MENU, EXIT GAME.
// Without sysmenu.png, right-click shows the plain Windows menu as before. Without backlog_bg.png the BACKLOG is plain navy.
// Without guide.png, CONFIG and BACKLOG have a CLOSE MENU button instead of the key guide.
// ============================================================================

/// <summary>One of the game's key guide bars, put together from guide.png: the picture and where each key sits in it.</summary>
internal sealed class GuideBar
{
    public const double Height = 40;

    public GuideBar(BitmapSource image, Dictionary<string, Rect> keys)
    {
        Image = image;
        Keys = keys;
    }

    public BitmapSource Image { get; }
    public IReadOnlyDictionary<string, Rect> Keys { get; }
    public double Width => Image.PixelWidth;
}

internal sealed class GameMenuArt
{
    // sysmenu.png: one 66 px row per game menu entry: [dark icon | gray icon | pink icon | label]
    public const int RowHeight = 66;
    public const int IconWidth = 66;
    public const int LabelLeft = 198;
    public const int LabelWidth = 232;

    // Rows of sysmenu.png, in the game's order
    public const int Backlog = 0, QuickSave = 1, QuickLoad = 2, Save = 3, LoadGame = 4, Config = 5, TipsList = 6,
        MailList = 7, FullScreen = 8, Help = 9, TitleMenu = 10, CloseMenu = 11, ExitGame = 12;

    private readonly Dictionary<(int Row, int Column), ImageSource> _cells = new();

    public BitmapSource? MenuSheet { get; private init; }
    public BitmapSource? ConfigBackground { get; private init; }
    public BitmapSource? ConfigPage { get; private init; }
    public BitmapSource? On { get; private init; }
    public BitmapSource? Off { get; private init; }
    public BitmapSource? Circle { get; private init; }
    public BitmapSource? Marker { get; private init; }
    public BitmapSource? RedLine { get; private init; }
    public BitmapSource? RedDot { get; private init; }
    public BitmapSource? Panel { get; private init; }   // The blue textbox, at the bottom of the plain backlog
    public BitmapSource? MenuStrip { get; private init; }        // menu_strip.png: the rounded strip behind the icons
    public BitmapSource? NamePlateLeft { get; private init; }    // nameplate.png left of PlateSplit: line and tab before the name
    public BitmapSource? NamePlateRight { get; private init; }   // ... and the tab and line after it
    public BitmapSource? Guide { get; private init; }            // guide.png: the game's key guide bars (GUIDE.DDS)

    public const int PlateSplit = 299;
    public bool HasStrip => MenuSheet is not null && MenuStrip is not null;

    // The game's BACKLOG pictures, read the first time the backlog opens (LoadBacklog)
    public BitmapSource? BacklogPanel { get; private set; }   // backlog_bg.png, 1920 x 1080: the panel covers x 87..1823
    public BitmapSource? BacklogThumb { get; private set; }   // backlog_thumb.png: the white scroll thumb
    public BitmapSource? BacklogMask { get; private set; }    // backlog_mask.png: its alpha says where the text shows

    private string? _folder;
    private Action<string>? _log;
    private bool _backlogRead;

    public bool HasMenu => MenuSheet is not null;
    public bool HasConfig => ConfigBackground is not null && ConfigPage is not null && On is not null && Off is not null;

    public static GameMenuArt Load(string? folder, Action<string> log)
    {
        if (folder is null || !Directory.Exists(folder)) return new GameMenuArt();

        BitmapSource? Read(string name) => ReadImage(folder, name, log);
        var plate = Read("nameplate.png");

        return new GameMenuArt
        {
            _folder = folder,
            _log = log,
            MenuSheet = Read("sysmenu.png"),
            ConfigBackground = Read("config_bg.jpg"),
            ConfigPage = Read("config_page.png"),
            On = Read("config_on.png"),
            Off = Read("config_off.png"),
            Circle = Read("config_circle.png"),
            Marker = Read("config_marker.png"),
            RedLine = Read("config_redline.png"),
            RedDot = Read("config_reddot.png"),
            Panel = Read("textbox_blue.png"),
            MenuStrip = Read("menu_strip.png"),
            Guide = Read("guide.png"),
            NamePlateLeft = PlateHalf(plate, left: true),
            NamePlateRight = PlateHalf(plate, left: false)
        };
    }

    private static BitmapSource? PlateHalf(BitmapSource? plate, bool left)
    {
        if (plate is null || plate.PixelWidth <= PlateSplit) return null;
        var rect = left
            ? new Int32Rect(0, 0, PlateSplit, plate.PixelHeight)
            : new Int32Rect(PlateSplit, 0, plate.PixelWidth - PlateSplit, plate.PixelHeight);
        var half = new CroppedBitmap(plate, rect);
        half.Freeze();
        return half;
    }

    /// <summary>Reads the BACKLOG pictures once, the first time the backlog opens. False when backlog_bg.png isn't there.</summary>
    public bool LoadBacklog()
    {
        if (!_backlogRead && _folder is not null)
        {
            _backlogRead = true;
            Action<string> log = _log ?? (_ => { });
            BacklogPanel = ReadImage(_folder, "backlog_bg.png", log);
            BacklogThumb = ReadImage(_folder, "backlog_thumb.png", log);
            BacklogMask = ReadImage(_folder, "backlog_mask.png", log);
        }
        return BacklogPanel is not null;
    }

    private static BitmapSource? ReadImage(string folder, string name, Action<string> log)
    {
        string path = Path.Combine(folder, name);
        if (!File.Exists(path)) return null;
        try
        {
            return GameFont.LoadBitmap(path);
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FormatException or ArgumentException
                                       or UnauthorizedAccessException or InvalidOperationException)
        {
            log($"Could not load {name}: {ex.Message}");
            return null;
        }
    }

    // ---- The game's key guide (guide.png) ----
    // GUIDE.DDS holds fourteen ready-made bars such as "SELECT  ENTER  BACK": 40 px tall, one every 60 px from y 10,
    // each starting at x 29 with a round end. A bar with any of these keys is put together from pieces of them.

    private const int GuideTop = 10, GuideStep = 60;
    private const int GuideHeadFrom = 29, GuideHeadTo = 64;    // The first bar's round left end, up to its first key
    private const int GuideTailFrom = 472, GuideTailTo = 502;  // The first bar after BACK, with its round right end
    private const int GuideFillX = 198;                        // A column of plain bar in the first bar
    private const int GuideGap = 35;                           // Plain bar between two keys

    // Each key with its word: the bar it is taken from (0 = the first one) and its first and last column
    private static readonly Dictionary<string, (int Row, int X0, int X1)> GuidePieces = new()
    {
        ["select"] = (0, 64, 190),     // Arrow keys  SELECT
        ["enter"] = (0, 224, 332),     // Enter  ENTER
        ["back"] = (0, 368, 471),      // BS  BACK
        ["page"] = (3, 384, 508),      // Q E  PAGE
        ["scroll"] = (4, 64, 191),     // Arrow keys  SCROLL
        ["default"] = (13, 392, 546)   // DEL  DEFAULT
    };

    private readonly Dictionary<string, GuideBar?> _guideBars = new();

    /// <summary>The game's key guide with these keys, left to right (select, enter, back, page, scroll, default). Null without guide.png.</summary>
    public GuideBar? KeyGuide(params string[] keys)
    {
        if (Guide is null) return null;
        string name = string.Join(" ", keys);
        if (_guideBars.TryGetValue(name, out var known)) return known;

        GuideBar? bar = null;
        try
        {
            BitmapSource sheet = Guide.Format == PixelFormats.Bgra32 ? Guide : new FormatConvertedBitmap(Guide, PixelFormats.Bgra32, null, 0);
            int sheetWidth = sheet.PixelWidth, sheetHeight = sheet.PixelHeight, sheetStride = sheetWidth * 4;
            var source = new byte[sheetStride * sheetHeight];
            sheet.CopyPixels(source, sheetStride, 0);

            // Which column of guide.png each column of the new bar comes from: its x and the top of its bar
            var columns = new List<(int X, int Top)>();
            var rects = new Dictionary<string, Rect>();
            void Copy(int from, int to, int top)
            {
                for (int x = from; x < to; x++) columns.Add((x, top));
            }

            Copy(GuideHeadFrom, GuideHeadTo, GuideTop);
            foreach (string key in keys)
            {
                if (!GuidePieces.TryGetValue(key, out var piece) || rects.ContainsKey(key)) continue;
                if (rects.Count > 0)
                    for (int i = 0; i < GuideGap; i++) columns.Add((GuideFillX, GuideTop));
                int start = columns.Count;
                Copy(piece.X0, piece.X1 + 1, GuideTop + piece.Row * GuideStep);
                rects[key] = new Rect(start, 0, columns.Count - start, GuideBar.Height);
            }
            Copy(GuideTailFrom, GuideTailTo, GuideTop);

            int height = (int)GuideBar.Height, width = columns.Count, stride = width * 4;
            var pixels = new byte[stride * height];
            for (int c = 0; c < width; c++)
            {
                var (x, top) = columns[c];
                if (x < 0 || x >= sheetWidth || top < 0 || top + height > sheetHeight) continue;   // Not in this picture: left clear
                for (int y = 0; y < height; y++)
                    Buffer.BlockCopy(source, (top + y) * sheetStride + x * 4, pixels, y * stride + c * 4, 4);
            }

            var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
            image.Freeze();
            bar = new GuideBar(image, rects);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException or OverflowException)
        {
            _log?.Invoke($"Could not use guide.png: {ex.Message}");
        }
        _guideBars[name] = bar;
        return bar;
    }

    /// <summary>One cell of the menu sheet. Column 0 = dark, 1 = gray, 2 = pink (under the mouse), 3 = the label.</summary>
    public ImageSource? MenuCell(int row, int column)
    {
        if (MenuSheet is null || row < 0 || column is < 0 or > 3) return null;
        if (_cells.TryGetValue((row, column), out var cached)) return cached;

        var rect = column < 3
            ? new Int32Rect(column * IconWidth, row * RowHeight, IconWidth, RowHeight)
            : new Int32Rect(LabelLeft, row * RowHeight, LabelWidth, RowHeight);
        if (rect.X + rect.Width > MenuSheet.PixelWidth || rect.Y + rect.Height > MenuSheet.PixelHeight) return null;

        var crop = new CroppedBitmap(MenuSheet, rect);
        crop.Freeze();
        _cells[(row, column)] = crop;
        return crop;
    }
}

public sealed partial class SpriteStage
{
    private const int MaxBacklog = 200;

    private GameMenuArt? _art;
    private Popup? _menuPopup;
    private SystemMenuView? _menuView;
    private Popup? _stripPopup;
    private SystemStripView? _stripView;
    private readonly HashSet<Window> _menuKeysHooked = new();   // Her desktop window and full screen each get the keys once
    private Window? _configWindow;
    private ConfigScreen? _configScreen;
    private Window? _backlogWindow;
    private BacklogScreen? _backlogScreen;
    private readonly List<BacklogEntry> _backlog = new();

    private sealed record BacklogEntry(string Speaker, string Text, bool Narration);

    /// <summary>Opens the game's CONFIG page with her window settings (same as right-click > CONFIG).</summary>
    public void OpenConfigScreen() => Post(() => OpenConfig(fromMenu: false));

    /// <summary>Opens the BACKLOG: what was said in her window since it opened (same as right-click > BACKLOG).</summary>
    public void OpenBacklogScreen() => Post(() => OpenBacklog(fromMenu: false));

    /// <summary>The right-click menu: "strip" (the game's icon strip) or "list" (icons with their names).</summary>
    public string MenuStyle => UseStrip ? "strip" : "list";

    private bool UseStrip => !string.Equals(_settings.MenuStyle, "list", StringComparison.OrdinalIgnoreCase);

    public void SetMenuStyle(string style) => Post(() =>
    {
        _settings.MenuStyle = string.Equals(style, "list", StringComparison.OrdinalIgnoreCase) ? "list" : "strip";
        CloseMenus();
        Save();
    });

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    // Where the game shows its key guide on its 1920 x 1080 screen: bottom left
    private const double GuideX = 29, GuideY = 988;

    private static readonly Brush GuideLight = Frozen(new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)));

    // A key guide at (x, y), with a soft light over the key the mouse is on
    private static void DrawGuide(DrawingContext dc, GuideBar bar, double x, double y, string? hot)
    {
        dc.DrawImage(bar.Image, new Rect(x, y, bar.Width, GuideBar.Height));
        if (hot is not null && bar.Keys.TryGetValue(hot, out var key))
            dc.DrawRoundedRectangle(GuideLight, null, new Rect(x + key.X - 7, y + 4, key.Width + 14, GuideBar.Height - 8), 16, 16);
    }

    // Which of these keys of a guide at (x, y) the point is on
    private static string? GuideKeyAt(GuideBar bar, double x, double y, Point point, params string[] keys)
    {
        if (point.Y < y || point.Y > y + GuideBar.Height) return null;
        foreach (string name in keys)
            if (bar.Keys.TryGetValue(name, out var key) && point.X >= x + key.Left - 7 && point.X <= x + key.Right + 7)
                return name;
        return null;
    }

    // ------------------------------------------------------------------------
    // Right-click: the system menu
    // ------------------------------------------------------------------------

    private static double MenuScale() => Math.Clamp(SystemParameters.WorkArea.Height / 1080.0 * 0.8, 0.45, 1.0);

    private List<SystemMenuView.Entry> MenuItems() => new()
    {
        new("backlog", GameMenuArt.Backlog),
        new("config", GameMenuArt.Config),
        new("fullscreen", GameMenuArt.FullScreen, _fullScreen ? "WINDOW" : null),   // The game's FULL SCREEN; in full screen it goes back
        new("hide", GameMenuArt.TitleMenu, "HIDE"),   // Not in the game: its label is drawn to match
        new("help", GameMenuArt.Help),
        new("close", GameMenuArt.CloseMenu),
        new("exit", GameMenuArt.ExitGame)
    };

    // select: the entry to start on, when it comes back from BACKLOG or CONFIG
    private void OpenSystemMenu(string? select = null)
    {
        if (_window is null || _art is not { HasMenu: true }) return;
        HookMenuKeys(_window);
        CloseMenus();
        if (UseStrip && _art.HasStrip) OpenStripMenu(select);
        else OpenListMenu();
    }

    // The game's strip: at her left, just above the textbox, like the strip at the left of the game's screen
    private void OpenStripMenu(string? select)
    {
        if (_window is null || _art is null) return;

        if (_stripPopup is null || _stripView is null)
        {
            _stripView = new SystemStripView(_art, _font, MenuItems());
            _stripView.Chosen += OnSystemMenuItem;
            _stripPopup = new Popup
            {
                AllowsTransparency = true,
                StaysOpen = false,                      // A click anywhere else closes it
                Placement = PlacementMode.Relative,
                PlacementTarget = _window,
                PopupAnimation = PopupAnimation.Fade,
                Child = _stripView
            };
        }

        _stripPopup.PlacementTarget = _window;   // Her desktop window or full screen, whichever she's in now
        _stripView.Scale = MenuScale();
        _stripView.Reset(select);
        double bottom = _window.ActualHeight
                        - (_bottomPanel?.Margin.Bottom ?? 0)
                        - (_settings.Textbox.InputInWindow ? InputBarHeight : 0)
                        - (_settings.Textbox.Enabled && _textbox is not null ? _textbox.ActualHeight : 0);
        _stripPopup.HorizontalOffset = _fullScreen ? _fullInner.Left + 12 : 10;   // Full screen: inside the frame
        _stripPopup.VerticalOffset = bottom - 4 - _stripView.ScaledHeight;
        _stripPopup.IsOpen = true;
    }

    // Icons with their names, where the mouse is
    private void OpenListMenu()
    {
        if (_window is null || _art is null) return;

        if (_menuPopup is null || _menuView is null)
        {
            _menuView = new SystemMenuView(_art, MenuItems());
            _menuView.Chosen += OnSystemMenuItem;

            _menuPopup = new Popup
            {
                AllowsTransparency = true,
                StaysOpen = false,                      // A click anywhere else closes it
                Placement = PlacementMode.MousePoint,
                PlacementTarget = _window,
                PopupAnimation = PopupAnimation.Fade,
                Child = new Border
                {
                    Background = new LinearGradientBrush(Color.FromArgb(0xEC, 0x0C, 0x18, 0x34), Color.FromArgb(0xEC, 0x03, 0x07, 0x14), 90),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 0x9F, 0xC8, 0xFF)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(8, 6, 16, 6),
                    Child = _menuView
                }
            };
        }

        _menuPopup.PlacementTarget = _window;
        _menuView.Scale = MenuScale();
        _menuView.ClearHover();
        _menuPopup.IsOpen = true;   // Closed just before, so it opens where the mouse is now
    }

    private void CloseMenus()
    {
        if (_menuPopup is not null) _menuPopup.IsOpen = false;
        if (_stripPopup is not null) _stripPopup.IsOpen = false;
    }

    // While a menu is open: Up / Down choose, Enter opens, Backspace or Esc closes (the keys never reach the input line)
    private void HookMenuKeys(Window window)
    {
        if (!_menuKeysHooked.Add(window)) return;
        window.PreviewKeyDown += (_, e) =>
        {
            IMenuKeys? menu = null;
            if (_stripPopup is { IsOpen: true }) menu = _stripView;
            else if (_menuPopup is { IsOpen: true }) menu = _menuView;
            if (menu is null) return;

            switch (e.Key)
            {
                case Key.Up:
                case Key.Left:
                    menu.Move(-1);
                    break;
                case Key.Down:
                case Key.Right:
                    menu.Move(1);
                    break;
                case Key.Enter:
                case Key.Space:
                    menu.Activate();
                    break;
                case Key.Back:
                case Key.Escape:
                    // Only a fresh press: a held key that just went back from BACKLOG or CONFIG keeps the menu open
                    if (!e.IsRepeat) CloseMenus();
                    _lastKeyDownInInput = Key.None;   // If the key is held, its repeats must not reach the input line
                    break;
                default:
                    return;
            }
            e.Handled = true;
        };
    }

    private interface IMenuKeys
    {
        void Move(int delta);
        void Activate();
    }

    private void OnSystemMenuItem(string id)
    {
        CloseMenus();

        switch (id)
        {
            case "backlog":
                OpenBacklog(fromMenu: true);
                break;
            case "config":
                OpenConfig(fromMenu: true);
                break;
            case "fullscreen":
                ToggleFullScreen();
                break;
            case "hide":
                _window?.Hide();
                IsVisible = false;
                _log("Kurisu is hidden. Type /sprite show to bring her back.");
                break;
            case "help":
                ShowHelp();
                break;
            case "exit":
                RaiseInput("/exit");
                break;
            // "close": the menu is closed already
        }
    }

    private void ShowHelp()
    {
        const string help =
            "(Drag her with the left mouse button. Ctrl + mouse wheel changes her size, Shift + mouse wheel moves her down or up. " +
            "Click the textbox or press Enter to read on. Right-click her for this menu (Up / Down and Enter work there too). " +
            "F11 or Alt+Enter switches between full screen on the Amadeus screen and her window on the desktop; in full screen F9 changes the background, Ctrl + Shift + mouse wheel moves the textbox up or down, and a click reads on. " +
            "Backspace, Esc or a right-click goes back: from the Backlog or Config to this menu, from this menu to her. " +
            "On Config the arrow keys and Enter change the settings and Del restores the defaults. " +
            "Ctrl+Alt+K switches screen glances on or off. Every command is listed in the console.)";
        if (_settings.Textbox.Enabled)
            Enqueue(new SpokenLine { Text = help, Speaker = "", Narration = true });
        RaiseInput("/help");
    }

    // ------------------------------------------------------------------------
    // CONFIG and BACKLOG screens
    // ------------------------------------------------------------------------

    private void OpenConfig(bool fromMenu)
    {
        if (_window is null || _art is null) return;

        if (!_art.HasConfig)
        {
            if (!fromMenu)
            {
                _log("The config page needs config_bg.jpg, config_page.png, config_on.png and config_off.png in the amadeus_ui folder.");
                return;
            }
            // No CONFIG art: the plain menu has the same switches
            var menu = BuildMenu();
            menu.PlacementTarget = _window;
            menu.Placement = PlacementMode.MousePoint;
            menu.IsOpen = true;
            return;
        }

        if (_configWindow is not null)
        {
            _configWindow.Activate();
            return;
        }

        var screen = new ConfigScreen(this, _art);
        _configScreen = screen;
        _configWindow = MakeScreenWindow("Amadeus - Config", screen, menuItem: fromMenu ? "config" : null);
        _configWindow.PreviewKeyDown += (_, e) =>
        {
            if (screen.HandleKey(e.Key, e.IsRepeat)) e.Handled = true;
        };
        _configWindow.Closed += (_, _) =>
        {
            _configWindow = null;
            _configScreen = null;
        };
        _configWindow.Show();
    }

    // fromMenu: BACK goes back to the right-click menu, like the game
    private void OpenBacklog(bool fromMenu)
    {
        if (_window is null || _art is null || _font is null) return;
        if (_backlogWindow is not null)
        {
            _backlogWindow.Activate();
            return;
        }

        bool gamePanel = _art.LoadBacklog();
        var screen = new BacklogScreen(this, _art, _font, gamePanel);
        _backlogScreen = screen;
        _backlogWindow = MakeScreenWindow("Amadeus - Backlog", screen, transparent: gamePanel, menuItem: fromMenu ? "backlog" : null);
        _backlogWindow.PreviewKeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Up: screen.ScrollBy(-120); break;
                case Key.Down: screen.ScrollBy(120); break;
                case Key.PageUp:
                case Key.Q:   // The game's PAGE keys
                    screen.ScrollBy(-600);
                    break;
                case Key.PageDown:
                case Key.E:
                    screen.ScrollBy(600);
                    break;
                case Key.Home: screen.ScrollBy(double.NegativeInfinity); break;
                case Key.End: screen.ScrollBy(double.PositiveInfinity); break;
                default: return;
            }
            e.Handled = true;
        };
        _backlogWindow.Closed += (_, _) =>
        {
            _backlogWindow = null;
            _backlogScreen = null;
        };
        screen.Refresh(toEnd: true);
        _backlogWindow.Show();
    }

    // 16:9 like the game, sized to the screen. Backspace (the game's BACK key), Esc, right-click or BACK on its key guide
    // (CLOSE MENU without guide.png) goes back (CloseScreen); drag an empty spot to move it.
    // transparent: only what the screen draws shows (the backlog panel over the desktop, like the game's over its scene); it fades in.
    // menuItem: the right-click menu entry it was opened from, or null (opened by a command)
    private Window MakeScreenWindow(string title, FrameworkElement screen, bool transparent = false, string? menuItem = null)
    {
        var area = SystemParameters.WorkArea;
        double width = Math.Min(area.Width * 0.85, area.Height * 0.85 * 16.0 / 9.0);
        var window = new Window
        {
            Title = title,
            Icon = _window?.Icon,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Width = width,
            Height = width * 9.0 / 16.0,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            AllowsTransparency = transparent,
            Background = transparent ? Brushes.Transparent : Brushes.Black,
            Topmost = _settings.AlwaysOnTop,
            Content = new Viewbox { Stretch = Stretch.Uniform, Child = screen }
        };
        if (_window is { IsVisible: true }) window.Owner = _window;
        window.Tag = menuItem;
        if (transparent)
        {
            window.Opacity = 0;
            window.ContentRendered += (_, _) => window.BeginAnimation(UIElement.OpacityProperty,
                new System.Windows.Media.Animation.DoubleAnimation(1.0, new Duration(TimeSpan.FromMilliseconds(180))));
        }

        window.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Back or Key.Escape)) return;
            e.Handled = true;
            if (e.IsRepeat) return;           // Only a fresh press closes it (a held key may have just answered a question)
            _lastKeyDownInInput = Key.None;   // If the key is held, its repeats must not reach her input line
            CloseScreen(window);
        };
        window.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            CloseScreen(window);
        };
        return window;
    }

    // BACK on BACKLOG or CONFIG: like the game, back to the right-click menu when it was opened from there
    // (with that entry chosen), otherwise back to her
    private void CloseScreen(Window? window)
    {
        if (window is null) return;
        string? menuItem = window.Tag as string;
        window.Close();
        if (menuItem is null || _window is not { IsVisible: true }) return;
        // Once her window is active again, or the menu would close as soon as it opens
        _window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,
            new Action(() => OpenSystemMenu(menuItem)));
    }

    private void RecordBacklog(string speaker, string text, bool narration)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        _backlog.Add(new BacklogEntry(speaker, text.Trim(), narration));
        if (_backlog.Count > MaxBacklog) _backlog.RemoveRange(0, _backlog.Count - MaxBacklog);
        _backlogScreen?.Refresh(toEnd: true);
        _liveCode?.Feed(text, user: IsUserLine(speaker, narration));   // Into the binary running behind her (AmadeusLiveCode.cs)
    }

    // A setting changed (from CONFIG, a /sprite command or the plain menu): redraw CONFIG to match
    private void RefreshScreens()
    {
        _configScreen?.InvalidateVisual();
        bool top = _settings.AlwaysOnTop;
        if (_configWindow is not null) _configWindow.Topmost = top;
        if (_backlogWindow is not null) _backlogWindow.Topmost = top;
    }

    // ------------------------------------------------------------------------
    // The system menu: icons and labels from sysmenu.png, pink under the mouse like the game
    // ------------------------------------------------------------------------

    private sealed class SystemMenuView : FrameworkElement, IMenuKeys
    {
        public sealed record Entry(string Id, int ArtRow, string? Label = null);   // Label: drawn when the art has none

        private const double RowWidth = GameMenuArt.IconWidth + 8 + GameMenuArt.LabelWidth;

        private static readonly Brush HoverBrush = Frozen(new LinearGradientBrush(
            Color.FromArgb(0x55, 0xFF, 0x7A, 0xD2), Color.FromArgb(0x00, 0xFF, 0x7A, 0xD2), 0));

        // For a label the game doesn't have: heavy slanted capitals, white to gray, with a dark shadow like the others
        private static readonly Typeface LabelFace = new(new FontFamily("Impact, Arial Black"), FontStyles.Oblique,
            FontWeights.Normal, FontStretches.Normal);
        private static readonly Brush LabelFill = Frozen(new LinearGradientBrush(new GradientStopCollection
        {
            new GradientStop(Color.FromRgb(0xFF, 0xFF, 0xFF), 0.0),
            new GradientStop(Color.FromRgb(0xEE, 0xEE, 0xEE), 0.48),
            new GradientStop(Color.FromRgb(0xC9, 0xC9, 0xC9), 0.52),
            new GradientStop(Color.FromRgb(0xE4, 0xE4, 0xE4), 1.0)
        }, new Point(0, 0), new Point(0, 1)));
        private static readonly Brush LabelShadow = Frozen(new SolidColorBrush(Color.FromArgb(0xB4, 0x10, 0x10, 0x14)));
        private static readonly Pen LabelEdge = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0x70, 0x30, 0x30, 0x30)), 0.8));

        private readonly GameMenuArt _art;
        private readonly List<Entry> _entries;
        private double _scale = 0.7;
        private int _hover = -1;

        public event Action<string>? Chosen;

        public SystemMenuView(GameMenuArt art, List<Entry> entries)
        {
            _art = art;
            _entries = entries;
            Cursor = Cursors.Hand;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        }

        public double Scale
        {
            get => _scale;
            set
            {
                _scale = Math.Clamp(value, 0.3, 2.0);
                InvalidateMeasure();
                InvalidateVisual();
            }
        }

        public void ClearHover()
        {
            _hover = -1;
            InvalidateVisual();
        }

        public void Move(int delta)
        {
            if (_entries.Count == 0) return;
            _hover = _hover < 0
                ? (delta > 0 ? 0 : _entries.Count - 1)
                : ((_hover + delta) % _entries.Count + _entries.Count) % _entries.Count;
            InvalidateVisual();
        }

        public void Activate()
        {
            if (_hover >= 0 && _hover < _entries.Count) Chosen?.Invoke(_entries[_hover].Id);
        }

        protected override Size MeasureOverride(Size availableSize) =>
            new(RowWidth * _scale, _entries.Count * GameMenuArt.RowHeight * _scale);

        private int IndexAt(Point p)
        {
            if (p.X < 0 || p.X > RowWidth * _scale || p.Y < 0) return -1;
            int i = (int)(p.Y / (GameMenuArt.RowHeight * _scale));
            return i < _entries.Count ? i : -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int i = IndexAt(e.GetPosition(this));
            if (i == _hover) return;
            _hover = i;
            InvalidateVisual();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hover < 0) return;
            _hover = -1;
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            int i = IndexAt(e.GetPosition(this));
            if (i < 0) return;
            e.Handled = true;
            Chosen?.Invoke(_entries[i].Id);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double rowHeight = GameMenuArt.RowHeight;
            // The whole menu takes the mouse, not just the drawn pixels
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, RowWidth * _scale, _entries.Count * rowHeight * _scale));

            dc.PushTransform(new ScaleTransform(_scale, _scale));
            for (int i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                bool hot = i == _hover;
                double top = i * rowHeight;

                if (hot) dc.DrawRectangle(HoverBrush, null, new Rect(0, top + 8, RowWidth, rowHeight - 16));

                if (_art.MenuCell(entry.ArtRow, hot ? 2 : 1) is { } icon)
                    dc.DrawImage(icon, new Rect(0, top, GameMenuArt.IconWidth, rowHeight));

                double labelX = GameMenuArt.IconWidth + 8 + (hot ? 5 : 0);
                dc.PushOpacity(hot ? 1.0 : 0.9);
                if (entry.Label is { } text)
                    DrawLabel(dc, text, labelX + 6, top, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                else if (_art.MenuCell(entry.ArtRow, 3) is { } label)
                    dc.DrawImage(label, new Rect(labelX, top, GameMenuArt.LabelWidth, rowHeight));
                dc.Pop();
            }
            dc.Pop();
        }

        public static void DrawLabel(DrawingContext dc, string text, double x, double top, double ppd)
        {
            var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                LabelFace, 34, LabelFill, ppd);
            var shape = formatted.BuildGeometry(new Point(0, 0));

            // A little wider than Impact, with the baseline where the game's labels have theirs (45 px down the row)
            var place = new TransformGroup();
            place.Children.Add(new ScaleTransform(1.15, 1.0));
            place.Children.Add(new TranslateTransform(x, top + 45 - formatted.Baseline));
            place.Freeze();

            dc.PushTransform(new TranslateTransform(2, 2.5));
            dc.PushTransform(place);
            dc.DrawGeometry(LabelShadow, null, shape);
            dc.Pop();
            dc.Pop();

            dc.PushTransform(place);
            dc.DrawGeometry(LabelFill, LabelEdge, shape);
            dc.Pop();
        }
    }

    // ------------------------------------------------------------------------
    // The game's right-click menu: a rounded strip of icons (menu_strip.png) at her left, the chosen icon pink with
    // its name beside it, and the SELECT / ENTER / BACK keys under it. Laid out in the game's pixels, then scaled.
    // ------------------------------------------------------------------------

    private sealed class SystemStripView : FrameworkElement, IMenuKeys
    {
        private const double StripWidth = 65, Step = 56, FirstCentre = 36;
        private const int Ends = 32;                                   // The rounded top and bottom of menu_strip.png
        private const double LabelLeft = StripWidth + 10, LabelBackWidth = 244;
        private const double HintGap = 8, HintHeight = 40, HintPad = 18, HintIconGap = 7, HintItemGap = 24;
        private const double HintTextScale = 22.0 / 37;                // 22 px capitals (the font's are 37 of 48)
        private static readonly string[] HintWords = { "SELECT", "ENTER", "BACK" };
        private static readonly double[] HintIconWidths = { 25, 24, 30 };

        private static readonly Brush LabelBack = Frozen(new SolidColorBrush(Color.FromArgb(0x80, 0x00, 0x00, 0x00)));
        private static readonly Brush HintBack = Frozen(new SolidColorBrush(Color.FromArgb(0xA6, 0x00, 0x00, 0x00)));
        private static readonly Pen KeyPen = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF)), 2));

        private readonly GameMenuArt _art;
        private readonly GameFont? _font;
        private readonly List<SystemMenuView.Entry> _entries;
        private readonly BitmapSource? _strip;
        private readonly GuideBar? _guide;      // The game's own SELECT / ENTER / BACK bar (guide.png)
        private double _scale = 0.7;
        private int _selected;
        private bool _backHot;

        public event Action<string>? Chosen;

        public SystemStripView(GameMenuArt art, GameFont? font, List<SystemMenuView.Entry> entries)
        {
            _art = art;
            _font = font;
            _entries = entries;
            _strip = BuildStrip(art.MenuStrip, (int)StripHeight);
            _guide = art.KeyGuide("select", "enter", "back");
            Cursor = Cursors.Hand;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        }

        public double Scale
        {
            get => _scale;
            set
            {
                _scale = Math.Clamp(value, 0.3, 2.0);
                InvalidateMeasure();
                InvalidateVisual();
            }
        }

        private double StripHeight => _entries.Count * Step + 20;
        private double HintTop => StripHeight + HintGap;
        private double DesignWidth => Math.Max(LabelLeft + LabelBackWidth, HintWidth());
        private double DesignHeight => HintTop + HintHeight;

        /// <summary>Its height on screen, to place it above the textbox.</summary>
        public double ScaledHeight => DesignHeight * _scale;

        /// <summary>Opens with the first entry chosen, like the game (or the one it came back from).</summary>
        public void Reset(string? select = null)
        {
            int index = select is null ? -1 : _entries.FindIndex(entry => entry.Id == select);
            _selected = index >= 0 ? index : 0;
            _backHot = false;
            InvalidateVisual();
        }

        public void Move(int delta)
        {
            if (_entries.Count == 0) return;
            _selected = ((_selected + delta) % _entries.Count + _entries.Count) % _entries.Count;
            InvalidateVisual();
        }

        public void Activate()
        {
            if (_selected >= 0 && _selected < _entries.Count) Chosen?.Invoke(_entries[_selected].Id);
        }

        protected override Size MeasureOverride(Size availableSize) => new(DesignWidth * _scale, DesignHeight * _scale);

        // The entry under the mouse: its icon, or the name beside the chosen one
        private int IndexAt(Point p)
        {
            double x = p.X / _scale, y = p.Y / _scale;
            if (y < 0 || y >= StripHeight) return -1;
            int i = (int)Math.Floor((y - (FirstCentre - Step / 2)) / Step);
            if (i < 0 || i >= _entries.Count) return -1;
            if (x >= 0 && x <= StripWidth) return i;
            return i == _selected && x <= LabelLeft + LabelBackWidth ? i : -1;
        }

        // BACK on the key guide under the strip
        private bool OnBack(Point point) =>
            _guide is not null && GuideKeyAt(_guide, 0, HintTop, new Point(point.X / _scale, point.Y / _scale), "back") is not null;

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var point = e.GetPosition(this);
            bool back = OnBack(point);
            if (back != _backHot)
            {
                _backHot = back;
                InvalidateVisual();
            }
            int i = IndexAt(point);
            if (i < 0 || i == _selected) return;
            _selected = i;
            InvalidateVisual();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            if (!_backHot) return;
            _backHot = false;
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            var point = e.GetPosition(this);
            if (OnBack(point))
            {
                e.Handled = true;
                Chosen?.Invoke("close");
                return;
            }
            int i = IndexAt(point);
            if (i < 0) return;
            e.Handled = true;
            Chosen?.Invoke(_entries[i].Id);
        }

        protected override void OnRender(DrawingContext dc)
        {
            double ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            dc.PushTransform(new ScaleTransform(_scale, _scale));

            if (_strip is not null) dc.DrawImage(_strip, new Rect(0, 0, StripWidth, StripHeight));
            for (int i = 0; i < _entries.Count; i++)
            {
                double centre = FirstCentre + i * Step;
                if (_art.MenuCell(_entries[i].ArtRow, i == _selected ? 2 : 1) is { } icon)
                    dc.DrawImage(icon, new Rect((StripWidth - GameMenuArt.IconWidth) / 2, centre - GameMenuArt.RowHeight / 2.0,
                        GameMenuArt.IconWidth, GameMenuArt.RowHeight));
            }

            if (_selected >= 0 && _selected < _entries.Count)
            {
                var entry = _entries[_selected];
                double centre = FirstCentre + _selected * Step;
                double top = centre - GameMenuArt.RowHeight / 2.0;
                dc.DrawRoundedRectangle(LabelBack, null, new Rect(LabelLeft, centre - 27, LabelBackWidth, 54), 27, 27);
                if (entry.Label is { } text)
                    SystemMenuView.DrawLabel(dc, text, LabelLeft + 12, top, ppd);
                else if (_art.MenuCell(entry.ArtRow, 3) is { } label)
                    dc.DrawImage(label, new Rect(LabelLeft + 6, top, GameMenuArt.LabelWidth, GameMenuArt.RowHeight));
            }

            DrawHints(dc, ppd);
            dc.Pop();
        }

        private double WordWidth(string word) => _font is null ? word.Length * 14 : _font.Measure(word) * HintTextScale;

        private double HintWidth()
        {
            if (_guide is not null) return _guide.Width;
            double width = 2 * HintPad;
            for (int i = 0; i < HintWords.Length; i++)
                width += HintIconWidths[i] + HintIconGap + WordWidth(HintWords[i]) + (i < HintWords.Length - 1 ? HintItemGap : 0);
            return width;
        }

        // SELECT / ENTER / BACK: the game's own bar from guide.png, or one drawn like it with little key pictures
        private void DrawHints(DrawingContext dc, double ppd)
        {
            if (_guide is not null)
            {
                DrawGuide(dc, _guide, 0, HintTop, _backHot ? "back" : null);
                return;
            }

            double top = HintTop;
            double middle = top + HintHeight / 2;
            dc.DrawRoundedRectangle(HintBack, null, new Rect(0, top, HintWidth(), HintHeight), HintHeight / 2, HintHeight / 2);

            double x = HintPad;
            for (int i = 0; i < HintWords.Length; i++)
            {
                DrawKey(dc, i, x, middle, ppd);
                x += HintIconWidths[i] + HintIconGap;
                _font?.DrawString(dc, HintWords[i], x, middle - 23 * HintTextScale, HintTextScale, ppd);   // Capitals centred
                x += WordWidth(HintWords[i]) + HintItemGap;
            }
        }

        private void DrawKey(DrawingContext dc, int which, double x, double middle, double ppd)
        {
            switch (which)
            {
                case 0:   // Arrow keys: one key on top, three below
                    dc.DrawRectangle(null, KeyPen, new Rect(x + 8.5, middle - 10, 8, 8));
                    for (int k = 0; k < 3; k++) dc.DrawRectangle(null, KeyPen, new Rect(x + k * 8.5, middle + 1, 8, 8));
                    break;
                case 1:   // Enter: a key with a return arrow
                    dc.DrawRoundedRectangle(null, KeyPen, new Rect(x, middle - 11, 24, 22), 4, 4);
                    dc.DrawLine(KeyPen, new Point(x + 17, middle - 6), new Point(x + 17, middle + 4));
                    dc.DrawLine(KeyPen, new Point(x + 17, middle + 4), new Point(x + 7, middle + 4));
                    dc.DrawLine(KeyPen, new Point(x + 7, middle + 4), new Point(x + 10.5, middle + 0.5));
                    dc.DrawLine(KeyPen, new Point(x + 7, middle + 4), new Point(x + 10.5, middle + 7.5));
                    break;
                default:  // Backspace
                    dc.DrawRoundedRectangle(null, KeyPen, new Rect(x, middle - 11, 30, 22), 4, 4);
                    if (_font is not null)
                    {
                        const double small = 0.3;
                        double width = _font.Measure("BS") * small;
                        _font.DrawString(dc, "BS", x + (30 - width) / 2, middle - 23 * small, small, ppd);
                    }
                    break;
            }
        }

        // menu_strip.png's rounded ends with as much of its straight middle as the icons need, as one picture (no seams)
        private static BitmapSource? BuildStrip(BitmapSource? art, int height)
        {
            if (art is null || art.PixelHeight <= 2 * Ends || height <= 2 * Ends) return null;
            BitmapSource source = art.Format == PixelFormats.Bgra32 ? art : new FormatConvertedBitmap(art, PixelFormats.Bgra32, null, 0);
            int width = source.PixelWidth, artHeight = source.PixelHeight, stride = width * 4;
            var pixels = new byte[stride * artHeight];
            source.CopyPixels(pixels, stride, 0);

            var result = new byte[stride * height];
            int middle = artHeight - 2 * Ends;
            for (int y = 0; y < height; y++)
            {
                int from = y < Ends ? y
                    : y >= height - Ends ? artHeight - (height - y)
                    : Ends + (y - Ends) % middle;
                Buffer.BlockCopy(pixels, from * stride, result, y * stride, stride);
            }

            var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, result, stride);
            bitmap.Freeze();
            return bitmap;
        }
    }

    // ------------------------------------------------------------------------
    // CONFIG: the game's notebook page (OPTION.DDS) with her window settings.
    // Everything is laid out in the game's 1920 x 1080 screen; a Viewbox scales it to the window.
    // Page coordinates are pixels of config_page.png.
    // ------------------------------------------------------------------------

    private sealed class ConfigScreen : FrameworkElement
    {
        private const double PageX = 90, PageY = 103;          // Where the page sits on the 1920 x 1080 screen (as in the game)
        private const double LabelX = 92;                      // Just right of the page's margin line
        private const double OnX = 683, OffX = 815;            // ON / OFF line up with the slider circles
        private const double DistanceY = 439;                  // Centre of the three circles printed on the page
        private static readonly double[] DistanceX = { 555, 683, 815 };
        private static readonly string[] DistanceCodes = { "L", "M", "S" };
        private static readonly string[] DistanceNames = { "CLOSE UP", "WAIST UP", "FULL BODY" };
        private const double SpeedY = 616, SpeedX0 = 458, SpeedX1 = 822;   // The "slow ---- fast" lines on the page
        private const double AutoY = 688, AutoX0 = 455, AutoX1 = 824;
        private static readonly Rect CloseRect = new(1600, 990, 300, 66);   // CLOSE MENU, bottom right of the screen

        private enum Kind { Toggle, Distance, Slider }

        private sealed record Row(string Id, Kind Kind, string? Label, double Baseline, string? Note = null);

        // "basic" rows sit where the game printed its own; MESSAGE SPEED and AUTOMODE SPEED are printed on the page
        private static readonly Row[] Rows =
        {
            new("textbox", Kind.Toggle, "TEXTBOX", 222),
            new("input", Kind.Toggle, "TYPE IN HER WINDOW", 279),
            new("top", Kind.Toggle, "ALWAYS ON TOP", 336),
            new("screen", Kind.Toggle, "SCREEN GLANCES", 393, "Ctrl+Alt+K"),
            new("distance", Kind.Distance, "DISTANCE", 452),
            new("speed", Kind.Slider, null, 626),
            new("auto", Kind.Slider, null, 696),
            new("autoadvance", Kind.Toggle, "AUTO MODE", 764),
            new("actions", Kind.Toggle, "SHOW ACTIONS", 833)
        };

        private static readonly Brush Ink = Frozen(new SolidColorBrush(Color.FromArgb(0xF0, 0x22, 0x1E, 0x1B)));
        private static readonly Brush Pencil = Frozen(new SolidColorBrush(Color.FromArgb(0xA0, 0x22, 0x1E, 0x1B)));
        private static (Typeface Face, double CapsHeight)? _serif;

        private readonly SpriteStage _stage;
        private readonly GameMenuArt _art;
        private readonly GuideBar? _guide;          // SELECT  ENTER  DEFAULT  BACK, the game's key guide
        private readonly GuideBar? _askGuide;       // ENTER  BACK, while it asks about the defaults
        private (string Id, int Option)? _hover;    // Option: 0 = ON or the first circle, 1 = OFF ..., -1 = a slider
        private string? _dragging;
        private bool _asking;                       // "Restore the default settings?" is up
        private int _row = -1;                      // The row chosen with the keys (or last under the mouse)
        private Point? _lastMouse;

        public ConfigScreen(SpriteStage stage, GameMenuArt art)
        {
            _stage = stage;
            _art = art;
            _guide = art.KeyGuide("select", "enter", "default", "back");
            _askGuide = art.KeyGuide("enter", "back");
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        }

        // The game prints its options in a Century-like serif; use the closest one installed
        private static (Typeface Face, double CapsHeight) Serif()
        {
            if (_serif is { } known) return known;

            var installed = new HashSet<string>(Fonts.SystemFontFamilies.Select(f => f.Source), StringComparer.OrdinalIgnoreCase);
            foreach (string name in new[] { "Century Schoolbook", "Century", "Georgia", "Times New Roman" })
            {
                if (!installed.Contains(name)) continue;
                var face = new Typeface(new FontFamily(name), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
                double caps = face.TryGetGlyphTypeface(out var glyphs) && glyphs.CapsHeight > 0.3 ? glyphs.CapsHeight : 0.7;
                _serif = (face, caps);
                return (face, caps);
            }

            var fallback = new Typeface("Georgia");
            _serif = (fallback, 0.69);
            return (fallback, 0.69);
        }

        protected override Size MeasureOverride(Size availableSize) => new(1920, 1080);

        // ---- Values ----

        private bool ToggleValue(string id) => id switch
        {
            "textbox" => _stage._settings.Textbox.Enabled,
            "input" => _stage._settings.Textbox.InputInWindow,
            "top" => _stage._settings.AlwaysOnTop,
            "screen" => _stage._screenOn,
            "autoadvance" => _stage._settings.Textbox.AutoAdvance,
            "actions" => _stage._settings.Textbox.ShowActions,
            _ => false
        };

        private void SetToggle(string id, bool on)
        {
            var tb = _stage._settings.Textbox;
            switch (id)
            {
                case "textbox":
                    _stage.SetTextboxEnabled(on);
                    break;
                case "input":
                    // Not SetInputInWindow: that brings her window to the front, over this page
                    tb.InputInWindow = on;
                    _stage.ApplySize();
                    _stage.Save();
                    break;
                case "top":
                    _stage.SetAlwaysOnTop(on);
                    break;
                case "screen":
                    if (on != _stage._screenOn) _stage.RaiseScreenToggle();   // The page updates when the switch is done
                    break;
                case "autoadvance":
                    tb.AutoAdvance = on;
                    _stage.Save();
                    break;
                case "actions":
                    _stage.SetShowActions(on);
                    break;
            }
            InvalidateVisual();
        }

        private int DistanceIndex()
        {
            int i = Array.IndexOf(DistanceCodes, (_stage._settings.Distance ?? "M").Trim().ToUpperInvariant());
            return i >= 0 ? i : 1;
        }

        private static (double X0, double X1, double Y) SliderLine(string id) =>
            id == "speed" ? (SpeedX0, SpeedX1, SpeedY) : (AutoX0, AutoX1, AutoY);

        // MESSAGE SPEED: 80 ms per character at "slow" ... 10 ms at "fast" (30, the default, is near the middle)
        private double SliderValue(string id) => id == "speed"
            ? Math.Clamp(Math.Log(80.0 / Math.Clamp(_stage._settings.Speech.CharMs, 10, 80)) / Math.Log(8.0), 0, 1)
            : Math.Clamp(_stage._settings.Textbox.AutoSpeed, 0, 100) / 100.0;

        private void SetSlider(string id, double pageX)
        {
            var (x0, x1, _) = SliderLine(id);
            SetSliderValue(id, (pageX - x0) / (x1 - x0));
        }

        private void SetSliderValue(string id, double value)
        {
            double p = Math.Clamp(value, 0, 1);
            if (id == "speed") _stage._settings.Speech.CharMs = (int)Math.Round(80.0 / Math.Pow(8.0, p));
            else _stage._settings.Textbox.AutoSpeed = (int)Math.Round(p * 100);
            InvalidateVisual();
        }

        // ---- Keys: SELECT / ENTER / DEFAULT, like the game ----

        /// <summary>Up / Down choose a row, Left / Right change it, Enter switches it, Del asks to restore the defaults.
        /// While it asks: Enter restores them, Backspace or Esc keeps everything. False for keys it doesn't use.</summary>
        public bool HandleKey(Key key, bool repeat)
        {
            if (_asking)
            {
                if (repeat) return true;
                if (key is Key.Enter or Key.Space) RestoreDefaults();
                else if (key is Key.Back or Key.Escape) StopAsking();
                return true;   // Nothing else while the question is up
            }

            switch (key)
            {
                case Key.Up:
                    Select(_row < 0 ? 0 : _row - 1);
                    return true;
                case Key.Down:
                    Select(_row < 0 ? 0 : _row + 1);
                    return true;
                case Key.Left:
                    Change(-1, repeat);
                    return true;
                case Key.Right:
                    Change(1, repeat);
                    return true;
                case Key.Enter:
                case Key.Space:
                    if (!repeat) Change(0, repeat);
                    return true;
                case Key.Delete:
                    if (!repeat && _guide is not null) Ask();
                    return true;
                default:
                    return false;
            }
        }

        private void Select(int index)
        {
            _row = (index % Rows.Length + Rows.Length) % Rows.Length;
            _hover = (Rows[_row].Id, CurrentOption(Rows[_row]));
            InvalidateVisual();
        }

        private int CurrentOption(Row row) => row.Kind switch
        {
            Kind.Toggle => ToggleValue(row.Id) ? 0 : 1,
            Kind.Distance => DistanceIndex(),
            _ => -1
        };

        // Left (-1) / Right (+1) change the chosen row, Enter (0) switches it: ON <-> OFF, the next distance
        private void Change(int direction, bool repeat)
        {
            if (_row < 0)
            {
                Select(0);
                return;
            }

            var row = Rows[_row];
            switch (row.Kind)
            {
                case Kind.Toggle when !repeat:
                    bool on = direction == 0 ? !ToggleValue(row.Id) : direction < 0;   // ON is the left one
                    if (on != ToggleValue(row.Id)) SetToggle(row.Id, on);
                    _hover = (row.Id, on ? 0 : 1);
                    break;
                case Kind.Distance when !repeat:
                    int current = DistanceIndex();
                    int next = direction == 0
                        ? (current + 1) % DistanceCodes.Length
                        : Math.Clamp(current + direction, 0, DistanceCodes.Length - 1);
                    if (next != current) _stage.SetDistance(DistanceCodes[next]);   // Redraws this page once it's applied
                    _hover = (row.Id, next);
                    break;
                case Kind.Slider when direction != 0:
                    SetSliderValue(row.Id, SliderValue(row.Id) + direction * 0.05);
                    _stage.Save();
                    _hover = (row.Id, -1);
                    break;
            }
            InvalidateVisual();
        }

        // ---- DEFAULT: asks first, like the game ----

        private void Ask()
        {
            _asking = true;
            _hover = null;
            InvalidateVisual();
        }

        private void StopAsking()
        {
            _asking = false;
            _hover = _row >= 0 ? (Rows[_row].Id, CurrentOption(Rows[_row])) : null;
            InvalidateVisual();
        }

        // Everything on this page as a new sprite_settings.json has it
        private void RestoreDefaults()
        {
            var defaults = new SpriteSettings();
            var settings = _stage._settings;
            var tb = settings.Textbox;

            tb.InputInWindow = defaults.Textbox.InputInWindow;
            tb.AutoAdvance = defaults.Textbox.AutoAdvance;
            tb.AutoSpeed = defaults.Textbox.AutoSpeed;
            settings.Speech.CharMs = defaults.Speech.CharMs;
            _stage.ApplySize();
            _stage.Save();

            // These are applied a moment later, and then redraw this page
            if (tb.Enabled != defaults.Textbox.Enabled) _stage.SetTextboxEnabled(defaults.Textbox.Enabled);
            if (settings.AlwaysOnTop != defaults.AlwaysOnTop) _stage.SetAlwaysOnTop(defaults.AlwaysOnTop);
            if (tb.ShowActions != defaults.Textbox.ShowActions) _stage.SetShowActions(defaults.Textbox.ShowActions);
            if (!string.Equals(settings.Distance, defaults.Distance, StringComparison.OrdinalIgnoreCase))
                _stage.SetDistance(defaults.Distance);
            if (_stage._screenOn) _stage.RaiseScreenToggle();   // Screen glances start off

            _asking = false;
            _hover = null;
            _row = -1;
            InvalidateVisual();
        }

        // ---- Mouse ----

        private (string Id, int Option)? HitTest(Point screen)
        {
            if (_guide is not null)
            {
                // The key guide: DEFAULT and BACK can be clicked (ENTER and BACK while it asks)
                string? key = _asking
                    ? GuideKeyAt(_askGuide ?? _guide, GuideX, GuideY, screen, "enter", "back")
                    : GuideKeyAt(_guide, GuideX, GuideY, screen, "default", "back");
                if (key is not null) return ("guide:" + key, 0);
                if (_asking) return null;
            }
            else if (CloseRect.Contains(screen))
            {
                return ("close", 0);
            }

            var p = new Point(screen.X - PageX, screen.Y - PageY);
            foreach (var row in Rows)
            {
                switch (row.Kind)
                {
                    case Kind.Toggle:
                        if (Math.Abs(p.Y - (row.Baseline - 12)) > 24) continue;
                        if (Math.Abs(p.X - OnX) <= 50) return (row.Id, 0);
                        if (Math.Abs(p.X - OffX) <= 55) return (row.Id, 1);
                        break;
                    case Kind.Distance:
                        if (p.Y < DistanceY - 26 || p.Y > DistanceY + 34) continue;
                        for (int i = 0; i < DistanceX.Length; i++)
                            if (Math.Abs(p.X - DistanceX[i]) <= 56) return (row.Id, i);
                        break;
                    case Kind.Slider:
                        var (x0, x1, y) = SliderLine(row.Id);
                        if (Math.Abs(p.Y - y) <= 22 && p.X >= x0 - 24 && p.X <= x1 + 24) return (row.Id, -1);
                        break;
                }
            }
            return null;
        }

        private bool IsHot(string id, int option) => _hover is { } h && h.Id == id && h.Option == option;

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var pos = e.GetPosition(this);
            if (_dragging is not null)
            {
                SetSlider(_dragging, pos.X - PageX);
                return;
            }

            if (_lastMouse == pos) return;   // Not moved (WPF also sends this when the page changes under a still mouse)
            _lastMouse = pos;
            var hit = HitTest(pos);
            if (Nullable.Equals(hit, _hover)) return;
            _hover = hit;
            if (hit is { } over)
            {
                int row = Array.FindIndex(Rows, r => r.Id == over.Id);
                if (row >= 0) _row = row;    // The keys go on from the row under the mouse
            }
            Cursor = hit is null ? null : Cursors.Hand;
            InvalidateVisual();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hover is null || _dragging is not null) return;
            _hover = null;
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            e.Handled = true;
            var pos = e.GetPosition(this);
            var target = HitTest(pos);
            if (_asking)
            {
                // ENTER restores the defaults; a click anywhere else keeps everything
                if (target?.Id == "guide:enter") RestoreDefaults();
                else StopAsking();
                return;
            }
            if (target is not { } hit)
            {
                // An empty spot: move the whole screen
                if (e.ButtonState == MouseButtonState.Pressed) Window.GetWindow(this)?.DragMove();
                return;
            }

            switch (hit.Id)
            {
                case "close":
                case "guide:back":
                    _stage.CloseScreen(Window.GetWindow(this));
                    break;
                case "guide:default":
                    Ask();
                    break;
                case "distance":
                    _stage.SetDistance(DistanceCodes[hit.Option]);   // Redraws this page once it's applied
                    break;
                case "speed" or "auto":
                    _dragging = hit.Id;
                    CaptureMouse();
                    SetSlider(hit.Id, pos.X - PageX);
                    break;
                default:
                    SetToggle(hit.Id, hit.Option == 0);
                    break;
            }
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (_dragging is null) return;
            e.Handled = true;
            _dragging = null;
            ReleaseMouseCapture();
            _stage.Save();
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            if (_dragging is null) return;
            _dragging = null;
            _stage.Save();
        }

        // A right-click closes the page, as everywhere, but while it asks it only means "no"
        protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonUp(e);
            if (!_asking) return;
            e.Handled = true;
            StopAsking();
        }

        // ---- Drawing ----

        protected override void OnRender(DrawingContext dc)
        {
            double ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var (face, caps) = Serif();
            double labelSize = 23.5 / caps;     // Cap height of the game's printed labels
            double smallSize = 13.5 / caps;

            if (_art.ConfigBackground is { } background) dc.DrawImage(background, new Rect(0, 0, 1920, 1080));

            dc.PushTransform(new TranslateTransform(PageX, PageY));
            if (_art.ConfigPage is { } page) dc.DrawImage(page, new Rect(0, 0, page.PixelWidth, page.PixelHeight));

            foreach (var row in Rows)
            {
                if (row.Label is not null)
                {
                    double width = DrawText(dc, row.Label, LabelX, row.Baseline, face, labelSize, Ink, ppd);
                    if (row.Note is not null)
                        DrawText(dc, row.Note, LabelX + width + 16, row.Baseline, face, smallSize, Pencil, ppd);
                }

                switch (row.Kind)
                {
                    case Kind.Toggle:
                        bool on = ToggleValue(row.Id);
                        DrawValue(dc, _art.On, OnX, row.Baseline, selected: on, hot: IsHot(row.Id, 0));
                        DrawValue(dc, _art.Off, OffX, row.Baseline, selected: !on, hot: IsHot(row.Id, 1));
                        break;

                    case Kind.Distance:
                        int chosen = DistanceIndex();
                        for (int i = 0; i < DistanceX.Length; i++)
                        {
                            if (IsHot(row.Id, i)) DrawMarker(dc, new Rect(DistanceX[i] - 64, DistanceY + 12, 128, 32));
                            DrawCentredText(dc, DistanceNames[i], DistanceX[i], DistanceY + 30, face, smallSize, Ink, ppd);
                            if (i == chosen && _art.RedDot is { } dot)
                                dc.DrawImage(dot, new Rect(DistanceX[i] - 12, DistanceY - 12, 24, 24));
                        }
                        break;

                    case Kind.Slider:
                        DrawSlider(dc, row.Id, IsHot(row.Id, -1) || _dragging == row.Id);
                        break;
                }
            }
            dc.Pop();

            if (_guide is not null)
            {
                // The game's key guide, bottom left; DEFAULT puts its question over the page first
                if (_asking) DrawQuestion(dc, face, labelSize, ppd);
                string? hot = _hover is { } h && h.Id.StartsWith("guide:", StringComparison.Ordinal) ? h.Id["guide:".Length..] : null;
                DrawGuide(dc, _asking ? _askGuide ?? _guide : _guide, GuideX, GuideY, hot);
                return;
            }

            // Without guide.png: CLOSE MENU, like the menu entry
            bool closeHot = IsHot("close", 0);
            if (_art.MenuCell(GameMenuArt.CloseMenu, closeHot ? 2 : 1) is { } icon)
                dc.DrawImage(icon, new Rect(CloseRect.X, CloseRect.Y, GameMenuArt.IconWidth, GameMenuArt.RowHeight));
            if (_art.MenuCell(GameMenuArt.CloseMenu, 3) is { } label)
                dc.DrawImage(label, new Rect(CloseRect.X + GameMenuArt.IconWidth + 6, CloseRect.Y, GameMenuArt.LabelWidth, GameMenuArt.RowHeight));
        }

        private static readonly Brush Dim = Frozen(new SolidColorBrush(Color.FromArgb(0x80, 0x00, 0x00, 0x00)));
        private static readonly Brush QuestionBack = Frozen(new SolidColorBrush(Color.FromArgb(0xD9, 0x00, 0x00, 0x00)));
        private static readonly Pen QuestionEdge = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF)), 1.5));
        private static readonly Brush QuestionNote = Frozen(new SolidColorBrush(Color.FromArgb(0xC8, 0xFF, 0xFF, 0xFF)));

        // "Restore the default settings?" over the page, with ENTER and BACK in the key guide below it
        private static void DrawQuestion(DrawingContext dc, Typeface face, double size, double ppd)
        {
            dc.DrawRectangle(Dim, null, new Rect(0, 0, 1920, 1080));
            var box = new Rect(PageX + 465 - 360, 440, 720, 180);
            dc.DrawRoundedRectangle(QuestionBack, QuestionEdge, box, 14, 14);
            double middle = box.X + box.Width / 2;
            DrawCentredText(dc, "RESTORE THE DEFAULT SETTINGS?", middle, box.Y + 80, face, size, Brushes.White, ppd);
            DrawCentredText(dc, "Enter: yes      Backspace: no", middle, box.Y + 136, face, size * 0.7, QuestionNote, ppd);
        }

        private void DrawValue(DrawingContext dc, BitmapSource? image, double centreX, double baseline, bool selected, bool hot)
        {
            if (image is null) return;
            double w = image.PixelWidth, h = image.PixelHeight;
            var rect = new Rect(centreX - w / 2, baseline - h + 1, w, h);
            if (hot) DrawMarker(dc, new Rect(rect.X - 22, rect.Y - 7, w + 44, h + 14));
            dc.DrawImage(image, rect);
            if (selected && _art.Circle is { } circle)
                dc.DrawImage(circle, new Rect(rect.X - 16, rect.Y - 11, w + 32, h + 21));
        }

        private void DrawMarker(DrawingContext dc, Rect rect)
        {
            if (_art.Marker is not { } marker) return;
            dc.PushOpacity(0.75);
            dc.DrawImage(marker, rect);
            dc.Pop();
        }

        private void DrawSlider(DrawingContext dc, string id, bool hot)
        {
            var (x0, x1, y) = SliderLine(id);
            double x = x0 + (x1 - x0) * SliderValue(id);

            // Red pen over the pencil line, up to the value
            if (_art.RedLine is { } line && x > x0 + 1)
            {
                dc.PushClip(new RectangleGeometry(new Rect(x0, y - 8, x - x0, 16)));
                dc.DrawImage(line, new Rect(x0, y - 6, x1 - x0, 12));
                dc.Pop();
            }
            if (hot) DrawMarker(dc, new Rect(x - 28, y - 18, 56, 36));
            if (_art.RedDot is { } dot) dc.DrawImage(dot, new Rect(x - 12, y - 12, 24, 24));
        }

        private static double DrawText(DrawingContext dc, string text, double x, double baseline, Typeface face,
            double size, Brush brush, double ppd)
        {
            var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush, ppd);
            dc.DrawText(formatted, new Point(x, baseline - formatted.Baseline));
            return formatted.WidthIncludingTrailingWhitespace;
        }

        private static void DrawCentredText(DrawingContext dc, string text, double centreX, double baseline, Typeface face,
            double size, Brush brush, double ppd)
        {
            var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush, ppd);
            dc.DrawText(formatted, new Point(centreX - formatted.Width / 2, baseline - formatted.Baseline));
        }
    }

    // ------------------------------------------------------------------------
    // BACKLOG: what was said in her window since it opened, in the game font. Mouse wheel, arrow keys, Q / E (the game's PAGE
    // keys) or the scroll bar scroll it.
    // With backlog_bg.png it is the game's own panel over the desktop; without it, the plain navy screen.
    // ------------------------------------------------------------------------

    private sealed class BacklogScreen : FrameworkElement
    {
        private const double AreaX = 170, AreaY = 150, AreaWidth = 1540;
        private const double TextSize = 36, NameSize = 28, Indent = 34, NameGap = 8, EntryGap = 26;

        // The game's panel (backlog_bg.png) covers x 87..1823. Its scroll track is part of the picture: x 1790..1823,
        // centre line 1806, ends near y 5 and 1075. backlog_mask.png shows the text from y 121 to 988, fully from 144 to 965.
        private const double PanelLeft = 87, PanelRight = 1824, PanelMiddle = 938;
        private const double TrackCentre = 1806.5, TrackTop = 8, TrackBottom = 1072;
        private const double FadeTop = 121, FullTop = 144, FullBottom = 965, FadeBottom = 988;

        private static readonly Brush Backdrop = Frozen(new LinearGradientBrush(
            Color.FromRgb(0x08, 0x12, 0x2A), Color.FromRgb(0x02, 0x05, 0x10), 90));
        // Behind the see-through panel, so a bright desktop doesn't drown the text
        private static readonly Brush Backing = Frozen(new SolidColorBrush(Color.FromArgb(0xA6, 0x00, 0x00, 0x00)));
        private static readonly Brush Track = Frozen(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)));
        private static readonly Brush Thumb = Frozen(new SolidColorBrush(Color.FromArgb(0xB0, 0x9F, 0xC8, 0xFF)));

        private readonly SpriteStage _stage;
        private readonly GameMenuArt _art;
        private readonly GameFont _font;
        private readonly bool _gamePanel;
        private readonly double _areaHeight;
        private readonly Rect _closeRect;            // CLOSE MENU, without guide.png
        private readonly GuideBar? _guide;           // SCROLL  PAGE  BACK, the game's key guide
        private readonly Brush? _textMask;
        private readonly List<(BacklogEntry Entry, List<VnLine> Lines, double Top)> _layout = new();
        private double _contentHeight;
        private double _offset;
        private bool _closeHot;
        private bool _dragging;

        public BacklogScreen(SpriteStage stage, GameMenuArt art, GameFont font, bool gamePanel)
        {
            _stage = stage;
            _art = art;
            _font = font;
            _gamePanel = gamePanel && art.BacklogPanel is not null;
            _areaHeight = _gamePanel ? 836 : 800;   // On the game's panel the last line ends near y 960, just above the fade
            _closeRect = _gamePanel ? new Rect(1469, 1004, 304, 66) : new Rect(1600, 990, 300, 66);
            _guide = art.KeyGuide("scroll", "page", "back");
            _textMask = _gamePanel ? MakeTextMask(art.BacklogMask) : null;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        }

        // The key guide sits as far into the game's panel as the game's sits into its screen (the panel starts at x 87)
        private double GuideLeft => _gamePanel ? PanelLeft + GuideX : GuideX;

        // BACK on the key guide (CLOSE MENU without guide.png)
        private bool OnClose(Point point) =>
            _guide is not null ? GuideKeyAt(_guide, GuideLeft, GuideY, point, "back") is not null : _closeRect.Contains(point);

        private double TextScale => TextSize / _font.CellHeight;
        private double NameScale => NameSize / _font.CellHeight;
        private double LineStep => _font.LineHeight * TextScale;
        private double MaxOffset => Math.Max(0, _contentHeight - _areaHeight);

        // Where text may show: the mask's band on the game's panel, the text area on the plain screen
        private double ShowTop => _gamePanel ? FadeTop : AreaY - 10;
        private double ShowBottom => _gamePanel ? FadeBottom : AreaY + _areaHeight + 10;

        protected override Size MeasureOverride(Size availableSize) => new(1920, 1080);

        // backlog_mask.png's alpha, or the same fade as a gradient when that file is missing
        private static Brush MakeTextMask(BitmapSource? mask)
        {
            if (mask is not null)
            {
                return Frozen(new ImageBrush(mask)
                {
                    Stretch = Stretch.Fill,
                    ViewportUnits = BrushMappingMode.Absolute,
                    Viewport = new Rect(0, 0, 1920, 1080)
                });
            }

            double span = FadeBottom - FadeTop;
            var fade = new LinearGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute,
                StartPoint = new Point(0, FadeTop),
                EndPoint = new Point(0, FadeBottom)
            };
            fade.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
            fade.GradientStops.Add(new GradientStop(Colors.White, (FullTop - FadeTop) / span));
            fade.GradientStops.Add(new GradientStop(Colors.White, (FullBottom - FadeTop) / span));
            fade.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
            return Frozen(fade);
        }

        public void Refresh(bool toEnd)
        {
            _layout.Clear();
            double y = 0;
            foreach (var entry in _stage._backlog)
            {
                var lines = VnLayout.Wrap(DisplayText(entry.Text, entry.Narration), _font, TextScale, AreaWidth - Indent - 20);
                _layout.Add((entry, lines, y));
                y += (entry.Speaker.Length > 0 ? NameSize + NameGap : 0) + lines.Count * LineStep + EntryGap;
            }
            _contentHeight = y;
            _offset = toEnd ? MaxOffset : Math.Clamp(_offset, 0, MaxOffset);
            InvalidateVisual();
        }

        public void ScrollBy(double delta)
        {
            _offset = Math.Clamp(_offset + delta, 0, MaxOffset);
            InvalidateVisual();
        }

        // The scroll bar: where it can be grabbed, the thumb's height and its top now
        private (Rect Track, double ThumbHeight, double ThumbTop) ScrollBarLayout()
        {
            double fraction = MaxOffset > 0 ? _offset / MaxOffset : 1;
            if (_gamePanel)
            {
                double height = _art.BacklogThumb?.PixelHeight ?? 102;
                var track = new Rect(TrackCentre - 23, TrackTop, 46, TrackBottom - TrackTop);
                return (track, height, track.Top + (track.Height - height) * fraction);
            }

            double thumb = Math.Max(48, _areaHeight * _areaHeight / Math.Max(_contentHeight, _areaHeight));
            var plain = new Rect(AreaX + AreaWidth + 28, AreaY, 28, _areaHeight);
            return (plain, thumb, plain.Top + (plain.Height - thumb) * fraction);
        }

        // Puts the middle of the thumb at y (the mouse), like dragging it in the game
        private void ScrollToThumb(double y)
        {
            var (track, thumbHeight, _) = ScrollBarLayout();
            double travel = track.Height - thumbHeight;
            if (travel <= 0 || MaxOffset <= 0) return;
            _offset = Math.Clamp((y - track.Top - thumbHeight / 2) / travel, 0, 1) * MaxOffset;
            InvalidateVisual();
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            ScrollBy(-e.Delta);
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var point = e.GetPosition(this);
            if (_dragging)
            {
                ScrollToThumb(point.Y);
                return;
            }

            bool hot = OnClose(point);
            if (hot == _closeHot) return;
            _closeHot = hot;
            Cursor = hot ? Cursors.Hand : null;
            InvalidateVisual();
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            e.Handled = true;
            var point = e.GetPosition(this);
            var window = Window.GetWindow(this);
            if (OnClose(point))
            {
                _stage.CloseScreen(window);
            }
            else if (MaxOffset > 0 && ScrollBarLayout().Track.Contains(point))
            {
                _dragging = CaptureMouse();
                ScrollToThumb(point.Y);
            }
            else if (e.ButtonState == MouseButtonState.Pressed)
            {
                window?.DragMove();
            }
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (!_dragging) return;
            _dragging = false;
            ReleaseMouseCapture();
            e.Handled = true;
        }

        protected override void OnLostMouseCapture(MouseEventArgs e)
        {
            base.OnLostMouseCapture(e);
            _dragging = false;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double ppd = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            if (_gamePanel && _art.BacklogPanel is { } panel)
            {
                dc.DrawRectangle(Backing, null, new Rect(PanelLeft, 0, PanelRight - PanelLeft, 1080));
                dc.DrawImage(panel, new Rect(0, 0, 1920, 1080));   // BACKLOG is written in its header
            }
            else
            {
                DrawPlainBackground(dc);
            }

            dc.PushClip(new RectangleGeometry(new Rect(AreaX - 10, ShowTop, AreaWidth + 20, ShowBottom - ShowTop)));
            if (_textMask is not null) dc.PushOpacityMask(_textMask);
            foreach (var (entry, lines, top) in _layout)
            {
                double y = AreaY + top - _offset;
                double height = (entry.Speaker.Length > 0 ? NameSize + NameGap : 0) + lines.Count * LineStep;
                if (y + height < ShowTop || y > ShowBottom) continue;

                if (entry.Speaker.Length > 0)
                {
                    _font.DrawString(dc, entry.Speaker, AreaX, y, NameScale, ppd);
                    y += NameSize + NameGap;
                }
                if (entry.Narration) dc.PushOpacity(0.65);
                foreach (var line in lines)
                {
                    for (int j = 0; j < line.Units.Count; j++)
                        _font.Draw(dc, line.Units[j], AreaX + Indent + line.X[j], y, TextScale, ppd);
                    y += LineStep;
                }
                if (entry.Narration) dc.Pop();
            }
            if (_textMask is not null) dc.Pop();
            dc.Pop();

            if (_layout.Count == 0)
            {
                const string empty = "Nothing has been said in her window yet.";
                double width = _font.Measure(empty) * TextScale;
                double middle = _gamePanel ? PanelMiddle : 960;
                dc.PushOpacity(0.6);
                _font.DrawString(dc, empty, middle - width / 2, 480, TextScale, ppd);
                dc.Pop();
            }

            DrawScrollBar(dc);

            if (_guide is not null)
            {
                DrawGuide(dc, _guide, GuideLeft, GuideY, _closeHot ? "back" : null);   // The game's key guide, bottom left
                return;
            }
            if (_art.MenuCell(GameMenuArt.CloseMenu, _closeHot ? 2 : 1) is { } closeIcon)
                dc.DrawImage(closeIcon, new Rect(_closeRect.X, _closeRect.Y, GameMenuArt.IconWidth, GameMenuArt.RowHeight));
            if (_art.MenuCell(GameMenuArt.CloseMenu, 3) is { } closeLabel)
                dc.DrawImage(closeLabel, new Rect(_closeRect.X + GameMenuArt.IconWidth + 6, _closeRect.Y, GameMenuArt.LabelWidth, GameMenuArt.RowHeight));
        }

        private void DrawPlainBackground(DrawingContext dc)
        {
            dc.DrawRectangle(Backdrop, null, new Rect(0, 0, 1920, 1080));
            if (_art.Panel is { PixelWidth: > 0 } panel)
            {
                double h = 1920.0 * panel.PixelHeight / panel.PixelWidth;
                dc.PushOpacity(0.6);
                dc.DrawImage(panel, new Rect(0, 1080 - h, 1920, h));
                dc.Pop();
            }

            // BACKLOG, like the menu entry
            if (_art.MenuCell(GameMenuArt.Backlog, 2) is { } icon)
                dc.DrawImage(icon, new Rect(70, 46, GameMenuArt.IconWidth, GameMenuArt.RowHeight));
            if (_art.MenuCell(GameMenuArt.Backlog, 3) is { } title)
                dc.DrawImage(title, new Rect(142, 46, GameMenuArt.LabelWidth, GameMenuArt.RowHeight));
        }

        private void DrawScrollBar(DrawingContext dc)
        {
            var (_, thumbHeight, thumbTop) = ScrollBarLayout();
            if (_gamePanel)
            {
                // The track is part of the panel. Its thumb always shows, resting at the bottom while everything fits.
                if (_art.BacklogThumb is { } thumb)
                    dc.DrawImage(thumb, new Rect(TrackCentre - thumb.PixelWidth / 2.0, thumbTop, thumb.PixelWidth, thumbHeight));
                else
                    dc.DrawRectangle(Thumb, null, new Rect(TrackCentre - 5, thumbTop, 10, thumbHeight));
                return;
            }

            if (MaxOffset <= 0) return;
            double x = AreaX + AreaWidth + 40;
            dc.DrawRectangle(Track, null, new Rect(x, AreaY, 4, _areaHeight));
            dc.DrawRectangle(Thumb, null, new Rect(x - 3, thumbTop, 10, thumbHeight));
        }
    }
}
