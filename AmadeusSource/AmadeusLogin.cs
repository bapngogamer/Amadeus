using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace AmadeusStandalone;

// ============================================================================
// The Amadeus login screen before she wakes up, with a working USER ID and PASSWORD. It's made on the user's replica of
// the Amadeus screen (amadeus_ui\backgrounds\amadeusbg.png, the same as behind her) with the live binary code running
// (fullScreen.liveCode), the user's Amadeus logo (amadeus_ui\Amadeuslogo.png) and the boxes drawn where the game's
// login picture has them. Without the replica it's the game's login picture (SG0_IBG006A.png in amadeus_ui\backgrounds).
// All of these are the user's own files: keep them on this PC.
// login.json in the data folder holds the user ID and the password as a salted PBKDF2-SHA256 hash, never the
// password itself. The first login chooses them (an empty password = none). /login on|off|reset|user <name>.
// It's a front door, not a safe: her memory files aren't encrypted, and deleting login.json removes the password.
// ============================================================================

public sealed class LoginSettings
{
    public const int DefaultIterations = 600_000;   // PBKDF2-HMAC-SHA256 rounds (OWASP's figure)

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("userId")]
    public string UserId { get; set; } = "Salieri";

    // False until the first login has chosen the user ID and password (an empty password = none)
    [JsonPropertyName("passwordSet")]
    public bool PasswordSet { get; set; }

    [JsonPropertyName("passwordHash")]
    public string PasswordHash { get; set; } = "";

    [JsonPropertyName("salt")]
    public string Salt { get; set; } = "";

    [JsonPropertyName("iterations")]
    public int Iterations { get; set; } = DefaultIterations;

    [JsonIgnore]
    public bool HasPassword => PasswordHash.Length > 0 && Salt.Length > 0;

    public void Normalize()
    {
        UserId = string.IsNullOrWhiteSpace(UserId) ? "Salieri" : UserId.Trim();
        PasswordHash = (PasswordHash ?? "").Trim();
        Salt = (Salt ?? "").Trim();
        if (Iterations < 100_000 || Iterations > 10_000_000) Iterations = DefaultIterations;
    }

    public LoginSettings Copy() => new()
    {
        Enabled = Enabled,
        UserId = UserId,
        PasswordSet = PasswordSet,
        PasswordHash = PasswordHash,
        Salt = Salt,
        Iterations = Iterations
    };
}

internal static class LoginHash
{
    private const int SaltBytes = 16, HashBytes = 32;

    /// <summary>A new random salt and the password's hash with it (both Base64).</summary>
    public static (string Hash, string Salt) Make(string password, int iterations)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltBytes);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, HashBytes);
        return (Convert.ToBase64String(hash), Convert.ToBase64String(salt));
    }

    public static bool Check(string password, string hashText, string saltText, int iterations)
    {
        try
        {
            byte[] salt = Convert.FromBase64String(saltText);
            byte[] expected = Convert.FromBase64String(hashText);
            if (salt.Length == 0 || expected.Length == 0) return false;
            byte[] actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;   // A damaged login.json never lets anyone in
        }
    }
}

public sealed partial class SpriteStage
{
    // Where things are on the login picture, in its own pixels (1920 x 1080)
    private static readonly Rect LoginUserBox = new(676, 628, 574, 51);       // The black inside of the USER ID box
    private static readonly Rect LoginPasswordBox = new(676, 695, 574, 51);   // ... and of the PASSWORD box
    private static readonly Rect LoginStatusArea = new(676, 758, 640, 80);    // Under them: AUTHENTICATING..., ACCESS DENIED
    private static readonly Point LoginArrowCentre = new(1280, 719.5);        // The orange arrow
    private const double LoginArrowRadius = 23;
    private const double LoginTextInset = 16;                                 // Where "Salieri" starts in its box
    private const double LoginStatusSize = 22;
    private const string CapsLockOn = "CAPS LOCK IS ON.";

    // On the user's replica, which has no boxes or logo: what the game's login picture has, drawn where it has it (in
    // its 1920 x 1080 pixels, put on the screen the way the live code is: LiveCodeView.GamePoint)
    private const string LoginLogoFile = "Amadeuslogo.png";                  // The user's Amadeus logo, in amadeus_ui
    private static readonly Point LoginLogoCentre = new(958.7, 356.4);       // The middle of the game's logo ...
    private const double LoginLogoWidth = 648.8;                             // ... and its width (the height follows)
    private static readonly Rect LoginUserFrame = new(674, 627, 578, 53);    // The USER ID box with its grey edge
    private static readonly Rect LoginPasswordFrame = new(674, 694, 578, 53);
    private const double LoginEdgeWidth = 1.5;
    private const double LoginLabelRight = 660;                              // Where "USER ID" and "PASSWORD" end
    private const double LoginArrowArtSize = 46;                             // The drawn button (its round part: 43)

    private static readonly Brush LoginGold = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xE6, 0x78)));
    private static readonly Brush LoginLabelGold = Frozen(new SolidColorBrush(Color.FromRgb(0xEF, 0xCF, 0x5D)));
    private static readonly Brush LoginEdge = Frozen(new SolidColorBrush(Color.FromRgb(0xA9, 0xA9, 0xAB)));
    private static readonly Brush LoginArrowFill = Frozen(new LinearGradientBrush(new GradientStopCollection
    {
        new GradientStop(Color.FromRgb(0xED, 0xB8, 0x48), 0.0),
        new GradientStop(Color.FromRgb(0xE3, 0x9C, 0x3C), 0.45),
        new GradientStop(Color.FromRgb(0xCF, 0x64, 0x2A), 0.72),
        new GradientStop(Color.FromRgb(0xB5, 0x40, 0x1C), 1.0)
    }, new Point(0.5, 0), new Point(0.5, 1)));
    private static readonly Brush LoginArrowRim = Frozen(new SolidColorBrush(Color.FromRgb(0x4A, 0x0A, 0x16)));
    private static readonly Brush LoginArrowDark = Frozen(new SolidColorBrush(Color.FromRgb(0x1A, 0x18, 0x1C)));
    private static readonly Geometry LoginArrowShape =
        Frozen(Geometry.Parse("M 12,18.5 L 26,18.5 L 26,13.5 L 35.5,23 L 26,32.5 L 26,27.5 L 12,27.5 Z"));
    private static readonly Brush LoginRed = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0x5A, 0x4A)));
    private static readonly Brush LoginSelection = Frozen(new SolidColorBrush(Color.FromRgb(0xFF, 0xB0, 0x20)));

    private LoginSettings _login = new() { Enabled = false };
    private string? _loginPath;
    private readonly TaskCompletionSource<bool> _loginDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task _lastLoginSave = Task.CompletedTask;

    private Window? _loginWindow;
    private Grid? _loginContent;          // The picture and the boxes, under the title bar
    private FrameBackdrop? _loginBackdrop;
    private Vector _loginShift;           // Where the boxes are in a login picture with its bezel cut off (Backgrounds.LoginShift)
    private TextBox? _loginUser;
    private PasswordBox? _loginPassword;
    private TextBlock? _loginStatus;
    private System.Windows.Shapes.Ellipse? _loginArrow;
    private Border? _loginUserCover, _loginPasswordCover;
    private double _loginFontSize = 34;   // For a 1920 x 1080 screen
    private bool _loginBusy;              // Checking the password, or already let in
    private int _loginFailures;

    private bool _loginReplica;           // On the user's replica with the live code (else on the game's login picture)
    private BitmapSource? _loginLogoPicture;
    private Image? _loginLogo;
    private Border? _loginUserLabel, _loginPasswordLabel;
    private FrameworkElement? _loginArrowArt;
    private LiveCodeView? _loginCode;
    private Rect? _loginArea;             // The Amadeus screen's place under the title bar
    private bool _loginCodeFailed;
    private bool _loginChecking;          // The password's hash is being worked out: the right column "thinks"

    /// <summary>True while the login screen waits (she isn't up yet).</summary>
    public bool LoginPending => !_loginDone.Task.IsCompleted;

    /// <summary>True once logged in (or when there's no login screen); false if it was closed instead.</summary>
    public Task<bool> WaitForLoginAsync() => _loginDone.Task;

    public bool LoginEnabled => _login.Enabled;

    public string LoginStatus()
    {
        var s = _login;
        string password = !s.PasswordSet ? "chosen at the next login"
            : s.HasPassword ? "set (only its salted hash is kept, in login.json)"
            : "none";
        return $"The login screen is {(s.Enabled ? "on" : "off")}. User ID: {s.UserId}. Password: {password}.";
    }

    /// <summary>The login screen at the next start (or not).</summary>
    public void SetLoginEnabled(bool enabled) => Post(() =>
    {
        _login.Enabled = enabled;
        SaveLogin();
    });

    /// <summary>Forgets the password: the next login chooses a new one.</summary>
    public void ResetLoginPassword() => Post(() =>
    {
        _login.PasswordSet = false;
        _login.PasswordHash = "";
        _login.Salt = "";
        SaveLogin();
    });

    public void SetLoginUser(string userId) => Post(() =>
    {
        _login.UserId = userId;
        _login.Normalize();
        SaveLogin();
    });

    private async Task LoadLoginAsync(string dataDir, CancellationToken ct)
    {
        _loginPath = Path.Combine(dataDir, "login.json");
        try
        {
            _login = await AtomicJsonStore.LoadOrCreateAsync(_loginPath, () => new LoginSettings(), ct);
            _login.Normalize();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log($"Could not read {_loginPath}: {ex.Message} No login screen this time.");
            _login = new LoginSettings { Enabled = false };
        }
    }

    private void SaveLogin()
    {
        if (_loginPath is null) return;
        var previous = _lastLoginSave;
        _lastLoginSave = SaveLoginAsync(previous, _loginPath, _login.Copy());
    }

    private async Task SaveLoginAsync(Task previous, string path, LoginSettings copy)
    {
        try
        {
            await previous;   // Saves land in order
            await AtomicJsonStore.SaveAsync(path, copy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log($"Could not save {Path.GetFileName(path)}: {ex.Message}");
        }
    }

    // ------------------------------------------------------------------------
    // UI thread: the login screen
    // ------------------------------------------------------------------------

    private void ShowLogin()
    {
        // The user's replica of the Amadeus screen when it's there (the logo, the boxes and the live code go on it), else
        // the game's login picture
        var replicaArt = Backgrounds.Find("window");
        var replica = replicaArt is { LiveCode: true } ? LoadBackgroundPicture(replicaArt.File) : null;
        var picture = replica ?? LoadBackgroundPicture(Backgrounds.Login.File);
        if (picture is null || _overlayWindow is null)
        {
            _log($"The login screen needs {replicaArt?.File ?? "amadeusbg.png"} or {Backgrounds.Login.File} in {BackgroundFolder()}. " +
                 "She starts without it this time.");
            _loginDone.TrySetResult(true);
            ShowStage(activate: true);
            return;
        }

        _loginReplica = replica is not null;
        var backdrop = new FrameBackdrop();
        if (_loginReplica)
        {
            bool hasAlpha = picture.Format == PixelFormats.Bgra32 || picture.Format == PixelFormats.Pbgra32;
            backdrop.SetArt(picture, Backgrounds.FrameOf(replicaArt!, picture), seeThrough: false,
                behind: hasAlpha ? Backgrounds.WindowGrey(_settings.FullScreen.WindowColor) : null,
                letterbox: _settings.FullScreen.Letterbox);
            _loginLogoPicture = LoadBackgroundPicture(LoginLogoFile);
            if (_loginLogoPicture is null)
                _log($"Login: {LoginLogoFile} isn't in {UiFolder()}, so the login screen has no logo.");
            WriteSessionLog($"Login: on {replicaArt!.File}{(_loginLogoPicture is null ? "" : $" with {LoginLogoFile}")}.");
        }
        else
        {
            backdrop.SetArt(picture, Backgrounds.FrameOf(Backgrounds.Login, picture), seeThrough: false, behind: null,
                letterbox: _settings.FullScreen.Letterbox);
            _loginShift = Backgrounds.LoginShift(picture, out bool foundBoxes);
            if (!foundBoxes)
                _log($"Login: couldn't find the boxes in {Backgrounds.Login.File}, so they're placed as if its bezel was cut off evenly.");
            WriteSessionLog($"Login: on {Backgrounds.Login.File} ({replicaArt?.File ?? "the replica"} isn't there).");
        }
        _loginBackdrop = backdrop;

        var (family, size) = LoginFont();
        _loginFontSize = size;
        var glow = Frozen(new DropShadowEffect { Color = Color.FromRgb(0xFF, 0xA8, 0x20), ShadowDepth = 0, BlurRadius = 6, Opacity = 0.6 });

        // The boxes: black over the picture's own (it has "Salieri" and a caret drawn in them), or on the replica black
        // with the grey edge the game's have, the labels beside them, the round button and the logo above
        _loginUserCover = new Border { Background = Brushes.Black };
        _loginPasswordCover = new Border { Background = Brushes.Black };
        if (_loginReplica)
        {
            _loginUserCover.BorderBrush = LoginEdge;
            _loginPasswordCover.BorderBrush = LoginEdge;
            _loginUserLabel = LoginLabel("USER ID", family, glow);
            _loginPasswordLabel = LoginLabel("PASSWORD", family, glow);
            _loginArrowArt = LoginArrowArt();
            if (_loginLogoPicture is not null)
            {
                _loginLogo = new Image { Source = _loginLogoPicture, Stretch = Stretch.Fill, IsHitTestVisible = false };
                RenderOptions.SetBitmapScalingMode(_loginLogo, BitmapScalingMode.HighQuality);
            }
        }

        _loginUser = new TextBox
        {
            Text = _login.UserId,
            MaxLength = 32,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = LoginGold,
            CaretBrush = LoginGold,
            SelectionBrush = LoginSelection,
            FontFamily = family,
            VerticalContentAlignment = VerticalAlignment.Center,
            Effect = glow
        };
        _loginPassword = new PasswordBox
        {
            MaxLength = 128,
            PasswordChar = '*',
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = LoginGold,
            CaretBrush = LoginGold,
            SelectionBrush = LoginSelection,
            FontFamily = family,
            VerticalContentAlignment = VerticalAlignment.Center,
            Effect = glow
        };
        _loginStatus = new TextBlock
        {
            Foreground = LoginGold,
            FontFamily = family,
            TextWrapping = TextWrapping.Wrap,
            Effect = glow,
            IsHitTestVisible = false
        };

        // The orange arrow logs in: a ring of light while the mouse is on it
        _loginArrow = new System.Windows.Shapes.Ellipse
        {
            Fill = Brushes.Transparent,   // Not drawn, but it catches the mouse
            Stroke = null,
            Cursor = Cursors.Hand,
            ToolTip = "Log in (Enter)"
        };
        _loginArrow.MouseEnter += (_, _) =>
        {
            if (_loginArrow is null) return;
            _loginArrow.Stroke = LoginGold;
            _loginArrow.Effect = glow;
        };
        _loginArrow.MouseLeave += (_, _) =>
        {
            if (_loginArrow is null) return;
            _loginArrow.Stroke = null;
            _loginArrow.Effect = null;
        };
        _loginArrow.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            SubmitLogin();
        };

        var canvas = new Canvas();
        foreach (var element in new FrameworkElement?[] { _loginLogo, _loginUserCover, _loginPasswordCover, _loginUserLabel,
                     _loginPasswordLabel, _loginUser, _loginPassword, _loginStatus, _loginArrowArt, _loginArrow })
            if (element is not null) canvas.Children.Add(element);

        var content = new Grid();
        content.Children.Add(backdrop);
        content.Children.Add(canvas);
        _loginContent = content;

        var bounds = FullScreenArea(_overlayWindow);   // Where her full-screen window goes, on the screen she stands on
        var window = new Window
        {
            Title = "Amadeus - Login",
            Icon = _overlayWindow.Icon,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.CanMinimize,
            AllowsTransparency = true,   // So it can fade away over her
            Background = Brushes.Black,
            ShowInTaskbar = true,
            Topmost = false,             // The console and other windows can still come in front while it waits
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = bounds.Left,
            Top = bounds.Top,
            Width = bounds.Width,
            Height = bounds.Height
        };
        // The same title bar as her full-screen window: minimize, and close (no login: the app ends, like Alt+F4)
        var bar = BuildTitleBar(window, forHer: false, close: window.Close, out _);
        bar.Visibility = _settings.FullScreen.TitleBar ? Visibility.Visible : Visibility.Collapsed;
        window.Content = Framed(bar, content);
        _loginWindow = window;

        content.SizeChanged += (_, _) => LayOutLogin();
        window.PreviewKeyDown += OnLoginKey;
        window.PreviewTextInput += (_, e) => e.Handled = _loginBusy;   // No typing while it checks
        window.Loaded += (_, _) =>
        {
            LayOutLogin();
            // The user ID is filled in: start on the password
            if (_login.UserId.Length > 0) _loginPassword?.Focus();
            else _loginUser?.Focus();
            // The live code a moment later, once the window is up: nothing in it can hold the login up
            if (_loginReplica) window.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(StartLoginCode));
        };
        window.StateChanged += (_, _) => UpdateLoginCode();   // Stopped while minimized
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_loginWindow, window)) ForgetLoginControls();
            _loginDone.TrySetResult(false);   // Closed before logging in (Alt+F4): she stays asleep and the app ends
        };

        ShowLoginHint();
        window.Show();
    }

    // The field font: the login picture's text looks like MS Mincho (17 px per letter at 1920 x 1080)
    private static (FontFamily Family, double Size) LoginFont()
    {
        static bool Has(string name) => Fonts.SystemFontFamilies.Any(f => f.Source.Equals(name, StringComparison.OrdinalIgnoreCase));
        try
        {
            if (Has("MS Mincho")) return (new FontFamily("MS Mincho"), 34);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Couldn't list the fonts: use the fallback
        }
        return (new FontFamily("Courier New"), 30);
    }

    private void ShowLoginHint()
    {
        if (!_login.PasswordSet)
            ShowLoginStatus("FIRST LOGIN: CHOOSE YOUR USER ID AND PASSWORD. LEAVE THE PASSWORD EMPTY FOR NONE.", error: false);
        else if (!_login.HasPassword)
            ShowLoginStatus("NO PASSWORD SET. PRESS ENTER.", error: false);
        else
            ShowLoginStatus("", error: false);
    }

    private void ShowLoginStatus(string text, bool error)
    {
        if (_loginStatus is null) return;
        _loginStatus.Text = text;
        _loginStatus.Foreground = error ? LoginRed : LoginGold;
    }

    // Puts the boxes over the picture's boxes, wherever the screen's shape puts them
    private void LayOutLogin()
    {
        if (_loginContent is not { } content || _loginBackdrop is null) return;
        if (content.ActualWidth < 10 || content.ActualHeight < 10) return;

        var layout = _loginBackdrop.LayoutFor(new Size(content.ActualWidth, content.ActualHeight));
        if (_loginReplica)
        {
            LayOutReplicaLogin(layout.Stage);
            return;
        }
        double k = layout.MiddleScale;
        var user = _loginBackdrop.MapMiddle(layout, Rect.Offset(LoginUserBox, _loginShift));
        var password = _loginBackdrop.MapMiddle(layout, Rect.Offset(LoginPasswordBox, _loginShift));

        Place(_loginUserCover, user);
        Place(_loginPasswordCover, password);
        Place(_loginUser, user);
        Place(_loginPassword, password);
        var padding = new Thickness(Math.Max(0, LoginTextInset * k - 2), 0, 6 * k, 0);   // The text box adds 2 itself
        foreach (var box in new Control?[] { _loginUser, _loginPassword })
        {
            if (box is null) continue;
            box.FontSize = Math.Max(8, _loginFontSize * k);
            box.Padding = padding;
        }

        if (_loginStatus is not null)
        {
            var status = _loginBackdrop.MapMiddle(layout, Rect.Offset(LoginStatusArea, _loginShift));
            Canvas.SetLeft(_loginStatus, status.X);
            Canvas.SetTop(_loginStatus, status.Y);
            _loginStatus.Width = status.Width;
            _loginStatus.FontSize = Math.Max(8, LoginStatusSize * k);
        }

        if (_loginArrow is not null)
        {
            var centre = _loginBackdrop.MapMiddle(layout, LoginArrowCentre + _loginShift);
            double r = LoginArrowRadius * k;
            Place(_loginArrow, new Rect(centre.X - r, centre.Y - r, 2 * r, 2 * r));
            _loginArrow.StrokeThickness = Math.Max(1, 2 * k);
        }
    }

    // On the replica: everything where the game's login picture has it, lined up with the live code
    private void LayOutReplicaLogin(Rect stage)
    {
        _loginArea = stage;
        double k = LiveCodeView.GameScale(stage);
        if (!(k > 0)) return;
        Rect Map(Rect game) => LiveCodeView.GameRect(stage, game);
        Point MapPoint(Point game) => LiveCodeView.GamePoint(stage, game);

        // The boxes, their grey edges, and the text in them
        double edge = Math.Max(1, LoginEdgeWidth * k);
        var userFrame = Map(LoginUserFrame);
        var passwordFrame = Map(LoginPasswordFrame);
        foreach (var (frame, rect) in new[] { (_loginUserCover, userFrame), (_loginPasswordCover, passwordFrame) })
        {
            if (frame is null) continue;
            Place(frame, rect);
            frame.BorderThickness = new Thickness(edge);
        }
        Place(_loginUser, Inside(userFrame, edge));
        Place(_loginPassword, Inside(passwordFrame, edge));
        var padding = new Thickness(Math.Max(0, LoginTextInset * k - 2), 0, 6 * k, 0);   // The text box adds 2 itself
        double fontSize = Math.Max(8, _loginFontSize * k);
        foreach (var box in new Control?[] { _loginUser, _loginPassword })
        {
            if (box is null) continue;
            box.FontSize = fontSize;
            box.Padding = padding;
        }

        // "USER ID" and "PASSWORD" end where the game's do, each in the middle of its box's height
        double labelRight = MapPoint(new Point(LoginLabelRight, 0)).X;
        double labelWidth = Math.Max(10, labelRight - stage.X);
        foreach (var (label, frame) in new[] { (_loginUserLabel, userFrame), (_loginPasswordLabel, passwordFrame) })
        {
            if (label is null) continue;
            Place(label, new Rect(labelRight - labelWidth, frame.Y, labelWidth, frame.Height));
            if (label.Child is TextBlock text) text.FontSize = fontSize;
        }

        if (_loginStatus is not null)
        {
            var status = Map(LoginStatusArea);
            Canvas.SetLeft(_loginStatus, status.X);
            Canvas.SetTop(_loginStatus, status.Y);
            _loginStatus.Width = status.Width;
            _loginStatus.FontSize = Math.Max(8, LoginStatusSize * k);
        }

        // The round button, drawn, and the circle that takes the click over it
        var centre = MapPoint(LoginArrowCentre);
        double r = LoginArrowRadius * k, a = LoginArrowArtSize / 2 * k;
        if (_loginArrowArt is not null) Place(_loginArrowArt, new Rect(centre.X - a, centre.Y - a, 2 * a, 2 * a));
        if (_loginArrow is not null)
        {
            Place(_loginArrow, new Rect(centre.X - r, centre.Y - r, 2 * r, 2 * r));
            _loginArrow.StrokeThickness = Math.Max(1, 2 * k);
        }

        // The logo where the game's is, keeping its shape
        if (_loginLogo is not null && _loginLogoPicture is { PixelWidth: > 0, PixelHeight: > 0 } logo)
        {
            var middle = MapPoint(LoginLogoCentre);
            double w = LoginLogoWidth * k, h = w * logo.PixelHeight / logo.PixelWidth;
            Place(_loginLogo, new Rect(middle.X - w / 2, middle.Y - h / 2, w, h));
        }

        UpdateLoginCode();
    }

    private static Rect Inside(Rect rect, double by) =>
        new(rect.X + by, rect.Y + by, Math.Max(1, rect.Width - 2 * by), Math.Max(1, rect.Height - 2 * by));

    // "USER ID" / "PASSWORD": right-aligned, in the middle of the box's height (where the box's text is)
    private static Border LoginLabel(string text, FontFamily family, Effect glow) => new()
    {
        IsHitTestVisible = false,
        Child = new TextBlock
        {
            Text = text,
            FontFamily = family,
            Foreground = LoginLabelGold,
            Effect = glow,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        }
    };

    // The round orange button with a dark arrow (the replica has none drawn), 46 x 46 around its middle, scaled to fit
    private static FrameworkElement LoginArrowArt()
    {
        var round = new System.Windows.Shapes.Ellipse
        {
            Width = 43,
            Height = 43,
            Fill = LoginArrowFill,
            Stroke = LoginArrowRim,
            StrokeThickness = 1.5
        };
        Canvas.SetLeft(round, 1.5);
        Canvas.SetTop(round, 1.5);
        var arrow = new System.Windows.Shapes.Path { Data = LoginArrowShape, Fill = LoginArrowDark };
        var art = new Canvas { Width = LoginArrowArtSize, Height = LoginArrowArtSize };
        art.Children.Add(round);
        art.Children.Add(arrow);
        return new Viewbox { Child = art, Stretch = Stretch.Uniform, IsHitTestVisible = false };
    }

    // ------------------------------------------------------------------------
    // The live code on the login screen: the user ID types into the left column when logging in, the system's answer
    // into the right one, which "thinks" (hash-like lines) while the password is checked. The password never goes in.
    // ------------------------------------------------------------------------

    private void StartLoginCode()
    {
        if (!_loginReplica || _loginCode is not null || _loginCodeFailed || !_settings.FullScreen.LiveCode) return;
        if (_loginContent is not { } content || _loginBackdrop is not { } backdrop || _loginWindow is null) return;
        try
        {
            var view = new LiveCodeView(() => _loginChecking, OnLoginCodeFailed, "AMADEUS.SYSTEM // LOGIN", "AMADEUS // AUTHENTICATION");
            content.Children.Insert(content.Children.IndexOf(backdrop) + 1, view);   // Over the screen, under the boxes
            _loginCode = view;
            view.Feed(_login.UserId, user: true);   // What the columns start with
            view.Feed("USER AUTHENTICATION REQUIRED", user: false);
            WriteSessionLog("Login: live code started.");
            UpdateLoginCode();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            OnLoginCodeFailed(ex);
        }
    }

    // Its place, brightness, and running only while the login screen can be seen
    private void UpdateLoginCode()
    {
        if (_loginCode is not { Broken: false } view) return;
        try
        {
            if (_loginArea is { } area) view.SetArea(area);
            view.Brightness = _settings.FullScreen.LiveCodeBrightness / 100.0;
            view.Running = _loginWindow is { IsVisible: true } window && window.WindowState != WindowState.Minimized;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            OnLoginCodeFailed(ex);
        }
    }

    private void FeedLoginCode(string text, bool user)
    {
        if (_loginCode is not { Broken: false } view) return;
        try
        {
            view.Feed(text, user);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            OnLoginCodeFailed(ex);
        }
    }

    // Any error in it: off for this login (the login works the same without it), and the log says what and where
    private void OnLoginCodeFailed(Exception ex)
    {
        WriteSessionLog($"Login live code error, in full: {ex}");
        if (_loginCodeFailed) return;
        _loginCodeFailed = true;
        try
        {
            if (_loginCode is not null) _loginCode.Visibility = Visibility.Collapsed;
        }
        catch (Exception again) when (again is not OutOfMemoryException)
        {
            WriteSessionLog($"Login live code: couldn't hide it: {again.Message}");
        }
        _log($"Login: the live code is off after an error ({Describe(ex)}). The login works without it.");
    }

    private static void Place(FrameworkElement? element, Rect rect)
    {
        if (element is null) return;
        Canvas.SetLeft(element, rect.X);
        Canvas.SetTop(element, rect.Y);
        element.Width = Math.Max(1, rect.Width);
        element.Height = Math.Max(1, rect.Height);
    }

    // Enter: from the user ID to the password, from the password to logging in. Esc empties the password.
    private void OnLoginKey(object sender, KeyEventArgs e)
    {
        if (_loginBusy)
        {
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.Enter:
                e.Handled = true;
                if (e.IsRepeat) return;
                if (_loginUser is { IsKeyboardFocusWithin: true } && _loginUser.Text.Trim().Length > 0) _loginPassword?.Focus();
                else SubmitLogin();
                break;
            case Key.Escape:
                e.Handled = true;
                _loginPassword?.Clear();
                _loginPassword?.Focus();
                break;
            default:
                // Typing the password with Caps Lock on: say so (and stop saying it once it's off)
                if (_loginPassword is { IsKeyboardFocusWithin: true } && _login.HasPassword && _loginStatus is not null)
                {
                    if (Keyboard.IsKeyToggled(Key.CapsLock)) ShowLoginStatus(CapsLockOn, error: false);
                    else if (_loginStatus.Text == CapsLockOn) ShowLoginStatus("", error: false);
                }
                break;
        }
    }

    private async void SubmitLogin()
    {
        if (_loginBusy || _loginUser is null || _loginPassword is null || _loginWindow is null) return;
        string user = _loginUser.Text.Trim();
        string password = _loginPassword.Password;
        if (user.Length == 0)
        {
            ShowLoginStatus("ENTER YOUR USER ID.", error: true);
            _loginUser.Focus();
            return;
        }

        _loginBusy = true;
        ShowLoginStatus("AUTHENTICATING...", error: false);
        FeedLoginCode(user, user: true);   // The user ID only: never the password
        _loginChecking = true;
        var started = DateTime.UtcNow;

        var saved = _login.Copy();
        bool firstLogin = !saved.PasswordSet;
        bool ok;
        string newHash = "", newSalt = "";
        try
        {
            if (firstLogin)
            {
                if (password.Length > 0)
                    (newHash, newSalt) = await Task.Run(() => LoginHash.Make(password, saved.Iterations));
                ok = true;
            }
            else
            {
                bool userOk = string.Equals(user, saved.UserId, StringComparison.OrdinalIgnoreCase);
                bool passwordOk = !saved.HasPassword
                                  || await Task.Run(() => LoginHash.Check(password, saved.PasswordHash, saved.Salt, saved.Iterations));
                ok = !saved.HasPassword || (userOk && passwordOk);   // Without a password it's only the front door
            }
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException or PlatformNotSupportedException)
        {
            _log($"The login check failed: {ex.Message}");
            ok = false;
        }

        // A moment of AUTHENTICATING..., even on a fast PC
        var rest = TimeSpan.FromMilliseconds(700) - (DateTime.UtcNow - started);
        if (rest > TimeSpan.Zero) await Task.Delay(rest);
        _loginChecking = false;
        if (_closing || _loginWindow is null || _loginPassword is null) return;
        FeedLoginCode(!ok ? "ACCESS DENIED" : firstLogin && newHash.Length > 0 ? "PASSWORD REGISTERED // ACCESS GRANTED" : "ACCESS GRANTED",
            user: false);

        if (!ok)
        {
            _loginFailures++;
            ShowLoginStatus("ACCESS DENIED.", error: true);
            _loginPassword.Clear();
            _loginPassword.Focus();
            _loginBusy = false;
            if (_loginFailures == 3)
                _log("Forgot the password? Close Amadeus, delete login.json in the data folder (it only holds the login) and start again: the next login chooses a new one.");
            return;
        }

        if (firstLogin)
        {
            _login.UserId = user;
            _login.PasswordSet = true;
            _login.PasswordHash = newHash;
            _login.Salt = newSalt;
            _login.Normalize();
            SaveLogin();
            ShowLoginStatus(newHash.Length > 0 ? "PASSWORD REGISTERED. ACCESS GRANTED." : "ACCESS GRANTED.", error: false);
            _log(newHash.Length > 0
                ? "Login: saved. Only a salted hash of your password is kept (login.json). /login off turns the login screen off."
                : "Login: no password. /login reset lets the next login choose one; /login off turns the login screen off.");
        }
        else
        {
            ShowLoginStatus("ACCESS GRANTED.", error: false);
        }
        FinishLogin();
    }

    // Her window comes up behind the login screen, which then fades away over her. Whatever goes wrong while her
    // window opens, the login screen still goes away (and the error is in the console and in sprite_log.txt).
    private void FinishLogin()
    {
        var window = _loginWindow;
        _loginDone.TrySetResult(true);
        WriteSessionLog("Login: access granted; her window opens.");
        try
        {
            ShowStage(activate: false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log($"Sprite window error while her window opened: {Describe(ex)}");
            WriteSessionLog($"Her window's opening, in full: {ex}");
        }
        if (window is null) return;

        window.Topmost = true;   // In front of her window while it fades
        window.Activate();
        var started = DateTime.UtcNow;
        DateTime? fadeStarted = null;
        bool closed = false;
        void CloseLogin()
        {
            if (closed) return;
            closed = true;
            if (ReferenceEquals(_loginWindow, window)) window.Close();   // Unless it was closed already
            _window?.Activate();
            FocusInput(activate: true);
        }

        // Normal priority: her window drawing busily can't hold it up
        var timer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) =>
        {
            if (closed || !ReferenceEquals(_loginWindow, window))
            {
                timer.Stop();
                return;
            }
            var now = DateTime.UtcNow;
            if (fadeStarted is { } began)
            {
                // The fade takes 0.6 s: if the screen hasn't drawn it by 2 s, the login screen goes away anyway
                if (now - began < TimeSpan.FromSeconds(2)) return;
                timer.Stop();
                WriteSessionLog("Login: the fade didn't finish, so the login screen was closed.");
                CloseLogin();
                return;
            }

            // ACCESS GRANTED stays a moment, and her Live2D model gets a few seconds to appear, so it fades to her
            var waited = now - started;
            bool herReady = _live2d is null || _live2d.IsReady || _live2d.HasFailed;
            if (waited < TimeSpan.FromMilliseconds(900) || (!herReady && waited < TimeSpan.FromSeconds(4))) return;
            fadeStarted = now;
            var fade = new DoubleAnimation(1.0, 0.0, new Duration(TimeSpan.FromMilliseconds(600)));
            fade.Completed += (_, _) =>
            {
                timer.Stop();
                CloseLogin();
            };
            window.BeginAnimation(UIElement.OpacityProperty, fade);
        };
        timer.Start();
    }

    private void ForgetLoginControls()
    {
        if (_loginCode is not null)
        {
            _loginCode.Running = false;   // Its timer stops (it can't throw: it turns itself off instead)
            _loginCode = null;
        }
        _loginChecking = false;
        _loginLogo = null;
        _loginLogoPicture = null;
        _loginUserLabel = null;
        _loginPasswordLabel = null;
        _loginArrowArt = null;
        _loginArea = null;
        _loginWindow = null;
        _loginContent = null;
        _loginBackdrop = null;
        _loginUser = null;
        _loginPassword = null;
        _loginStatus = null;
        _loginArrow = null;
        _loginUserCover = null;
        _loginPasswordCover = null;
    }
}
