using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace AmadeusStandalone;

// ============================================================================
// Live2D in her window (sprite_settings.json -> "live2d"), part 3 of 3: her window's side.
// Her Live2D model is drawn natively: Live2D's Cubism Core (Live2DCubismCore.dll from the free
// Cubism SDK for Native) moves her, OpenGL draws her on a thread of its own, and each frame is
// shown in her window as a picture, so her window stays see-through like with the sprites.
// No browser, no WebView2. Off until "/sprite live2d on". The model and the Core are found inside
// amadeus_live2d on their own. If anything is missing or fails, she falls back to her sprites.
// Parts 1 and 2: AmadeusLive2DNative.cs (model, physics, blinking...) and AmadeusLive2DRenderer.cs (drawing).
// ============================================================================

public sealed class Live2DSettings
{
    // /sprite live2d on|off switches it
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = false;

    // Empty = the amadeus_live2d folder next to amadeus_sprites (e.g. D:\AmadeusClaude\amadeus_live2d)
    [JsonPropertyName("folder")]
    public string Folder { get; set; } = "";

    // Her model (.model3.json), relative to that folder. Empty = the first one found in it (it's remembered here).
    [JsonPropertyName("model")]
    public string Model { get; set; } = "";

    // Live2D's Cubism Core (Live2DCubismCore.dll from the Cubism SDK for Native), relative to that folder.
    // Empty = found on its own (the SDK unzipped anywhere inside the folder is enough).
    [JsonPropertyName("core")]
    public string Core { get; set; } = "";

    // Frames per second (10-60). 30 is smooth and easy on the battery.
    [JsonPropertyName("fps")]
    public int Fps { get; set; } = 30;

    // Smooth edges: 0 = off, 2, 4 or 8 samples per pixel. More is smoother and costs the graphics chip more.
    [JsonPropertyName("antialias")]
    public int Antialias { get; set; } = 4;

    // How much of her model shows, from the top of her head down, at each distance (/sprite far, mid, near).
    // 1 = all of it. Her model goes down to her knees, so 0.5 is about waist up.
    [JsonPropertyName("viewFar")]
    public double ViewFar { get; set; } = 1.0;

    [JsonPropertyName("viewMid")]
    public double ViewMid { get; set; } = 0.5;

    [JsonPropertyName("viewNear")]
    public double ViewNear { get; set; } = 0.3;

    // Extra size (1 = fits her picture) and how far down she sits (fraction of her picture's height, -1 to 1)
    [JsonPropertyName("scale")]
    public double Scale { get; set; } = 1.0;

    [JsonPropertyName("offsetY")]
    public double OffsetY { get; set; } = 0;

    // Empty = see-through (only she is drawn). Or a colour ("#0b1630", "navy") or a picture inside
    // amadeus_live2d ("bg.png"), which fills her picture.
    [JsonPropertyName("background")]
    public string Background { get; set; } = "";

    // Her eyes follow the mouse pointer a little. Off unless this is true. (A new name, so the old
    // "followMouse": true from earlier versions doesn't switch it back on.)
    [JsonPropertyName("eyesFollowMouse")]
    public bool FollowMouse { get; set; } = false;

    // Her "thinking" pose (the "thinking" entry below) while she works on a reply
    [JsonPropertyName("thinkingPose")]
    public bool ThinkingPose { get; set; } = true;

    // Writes the graphics chip's name and her drawing times to the log every 10 seconds
    [JsonPropertyName("debug")]
    public bool Debug { get; set; } = false;

    // Her emotion -> model parameters (parameter ID -> value). Emotions that aren't listed use "neutral".
    // Parameters a pose doesn't list go back to the model's default; values are kept inside the model's ranges.
    // Eye-blink parameters (the model's EyeBlink group, ParamEyeROpen in her model) scale her blinking eyes: 0 = shut, 1 = open.
    // Her model (amadeusV1): ParamMouthForm -1 (down) to 1 (smile), Param9 blush 0-1, ParamEyeRSmile 0-1 (with eyes shut),
    // Param8 thinking face 0-1, Param6 thinking arm 0-10.
    [JsonPropertyName("poses")]
    public Dictionary<string, Dictionary<string, double>> Poses { get; set; } = DefaultPoses();

    public static Dictionary<string, Dictionary<string, double>> DefaultPoses() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["neutral"] = new(),
        ["annoyed"] = new() { ["ParamMouthForm"] = -0.6, ["ParamEyeROpen"] = 0.8 },
        ["flustered"] = new() { ["Param9"] = 1, ["ParamMouthForm"] = -0.3 },
        ["smug"] = new() { ["ParamMouthForm"] = 0.7, ["ParamEyeROpen"] = 0.75 },
        ["thinking"] = new() { ["Param6"] = 10, ["Param8"] = 1 },
        ["amused"] = new() { ["ParamMouthForm"] = 0.8 },
        ["sad"] = new() { ["ParamMouthForm"] = -0.8, ["ParamEyeROpen"] = 0.7 },
        ["surprised"] = new() { ["ParamMouthForm"] = -0.2 },
        ["confused"] = new() { ["Param8"] = 0.6, ["ParamMouthForm"] = -0.3 },
        ["happy"] = new() { ["ParamMouthForm"] = 1, ["ParamEyeROpen"] = 0, ["ParamEyeRSmile"] = 1 },
        ["angry"] = new() { ["ParamMouthForm"] = -1, ["ParamEyeROpen"] = 0.85 },
        ["anxious"] = new() { ["ParamMouthForm"] = -0.5, ["Param9"] = 0.3 },
        ["worried"] = new() { ["ParamMouthForm"] = -0.7 }
    };

    /// <summary>How much of her shows at a distance: S = far (full), M = mid (waist up), L = near (close up).</summary>
    public double ViewFor(string? distance) => (distance ?? "").Trim().ToUpperInvariant() switch
    {
        "S" => ViewFar,
        "L" => ViewNear,
        _ => ViewMid
    };

    public void Normalize()
    {
        Folder = Folder?.Trim() ?? "";
        Model = (Model ?? "").Trim().Replace('\\', '/');
        Core = (Core ?? "").Trim().Replace('\\', '/');
        if (Core.EndsWith(".js", StringComparison.OrdinalIgnoreCase)) Core = "";   // The web player's core (before the native version)
        Fps = Math.Clamp(Fps, 10, 60);
        Antialias = Antialias switch { <= 1 => 0, 2 or 3 => 2, >= 8 => 8, _ => 4 };
        ViewFar = ViewFar is >= 0.1 and <= 1 ? ViewFar : 1.0;
        ViewMid = ViewMid is >= 0.1 and <= 1 ? ViewMid : 0.5;
        ViewNear = ViewNear is >= 0.1 and <= 1 ? ViewNear : 0.3;
        Scale = Scale is > 0.2 and < 3 ? Scale : 1.0;
        OffsetY = Math.Clamp(double.IsFinite(OffsetY) ? OffsetY : 0, -1, 1);
        Background = (Background ?? "").Trim();
        if (Background.Equals("off", StringComparison.OrdinalIgnoreCase) || Background.Equals("none", StringComparison.OrdinalIgnoreCase))
            Background = "";

        var poses = new Dictionary<string, Dictionary<string, double>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (emotion, pose) in Poses ?? new())
        {
            if (string.IsNullOrWhiteSpace(emotion)) continue;
            var clean = new Dictionary<string, double>(StringComparer.Ordinal);   // Live2D IDs are case-sensitive
            foreach (var (id, value) in pose ?? new())
                if (!string.IsNullOrWhiteSpace(id) && double.IsFinite(value)) clean[id.Trim()] = value;
            poses[emotion.Trim()] = clean;
        }
        Poses = poses.Count > 0 ? poses : DefaultPoses();
    }
}

/// <summary>The files Live2D needs (paths relative to amadeus_live2d), or what's missing.</summary>
internal sealed record Live2DFiles(string Model, string Core, string? Problem);

/// <summary>
/// The Live2D picture in her window. A thread of its own loads her model, moves and draws her (OpenGL, offscreen)
/// and hands each frame to the UI thread, which shows it in an Image. Public members are for the UI thread,
/// except FindFiles and ResolveFolder.
/// </summary>
internal sealed class Live2DView : IDisposable
{
    public const string FolderName = "amadeus_live2d";
    public const string CoreFile = "Live2DCubismCore.dll";

    private readonly Live2DSettings _settings;
    private readonly string _folder;
    private readonly Live2DFiles _files;
    private readonly Action<string> _log;
    private readonly Action<Live2DView> _onReady;
    private readonly Action<Live2DView, string> _onFailed;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _lookTimer;
    private readonly DispatcherTimer _loadTimer;
    private readonly Border _border;
    private readonly System.Windows.Controls.Image _image;
    private WriteableBitmap? _bitmap;

    private string _emotion = "neutral";
    private bool _thinking;
    private string? _sentPose;
    private double _lookX, _lookY;
    private bool _paused;
    private bool _disposed;
    private bool _loaded;   // The render thread has her model and OpenGL (UI thread's copy)

    // Shared with the render thread, under _gate
    private readonly object _gate = new();
    private readonly AutoResetEvent _wake = new(false);
    private Thread? _thread;
    private bool _stop;
    private Dictionary<string, double>? _pose;    // New pose for the render thread (null = no change)
    private float _mouth;
    private float _targetLookX, _targetLookY;
    private int _pixelWidth, _pixelHeight;
    private double _view;
    private bool _renderPaused;
    private byte[] _front = Array.Empty<byte>();   // The frame the UI shows next
    private int _frontWidth, _frontHeight;
    private bool _inFlight;                         // A frame is waiting for the UI

    public FrameworkElement Control => _border;
    public bool IsReady { get; private set; }
    public bool HasFailed { get; private set; }
    public string ModelPath => _files.Model;

    // Her model's size when it stands still (canvas pixels), known once it has loaded
    public double ContentWidth { get; private set; }
    public double ContentHeight { get; private set; }

    private Live2DView(Live2DSettings settings, string folder, Live2DFiles files, Action<string> log,
                       Action<Live2DView> onReady, Action<Live2DView, string> onFailed)
    {
        _settings = settings;
        _folder = folder;
        _files = files;
        _log = log;
        _onReady = onReady;
        _onFailed = onFailed;
        _dispatcher = Dispatcher.CurrentDispatcher;
        _view = settings.ViewMid;

        _image = new System.Windows.Controls.Image
        {
            Stretch = Stretch.Fill,
            IsHitTestVisible = false,
            Focusable = false,
            SnapsToDevicePixels = true
        };
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.Linear);
        _border = new Border
        {
            Child = _image,
            Background = MakeBackground(),
            IsHitTestVisible = false,   // Clicks, dragging and the right-click menu stay with her window
            Focusable = false,
            UseLayoutRounding = true,
            VerticalAlignment = VerticalAlignment.Bottom,
            HorizontalAlignment = HorizontalAlignment.Center,
            Visibility = Visibility.Hidden   // Shown with her first frame; the sprite stays until then
        };
        // Her picture's size comes from the Border, which her window sizes like the sprite. (The Image itself
        // measures 0 x 0 until it has a picture, so it can't be asked.)
        _border.SizeChanged += (_, _) => UpdatePixelSize();
        _image.DpiChanged += (_, _) => UpdatePixelSize();

        // Her eyes follow the mouse (10 times a second while she's shown)
        _lookTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
        _lookTimer.Tick += (_, _) => FollowCursor();

        // A model that never finishes loading counts as a failure, so she isn't left without a picture
        _loadTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(45) };
        _loadTimer.Tick += (_, _) =>
        {
            _loadTimer.Stop();
            if (IsReady) return;
            int w, h;
            lock (_gate)
            {
                w = _pixelWidth;
                h = _pixelHeight;
            }
            Fail(!_loaded ? "her model took too long to load."
                : w < 1 || h < 1 ? "her picture never got a size in her window."
                : $"the graphics driver didn't hand back a picture of her ({w}x{h}).");
        };
    }

    /// <summary>The amadeus_live2d folder: the setting, or next to the sprite folder.</summary>
    public static string ResolveFolder(Live2DSettings settings, string spriteFolder)
    {
        if (settings.Folder.Length > 0) return settings.Folder;
        string parent = Path.GetDirectoryName(Path.GetFullPath(spriteFolder).TrimEnd('\\', '/')) ?? spriteFolder;
        return Path.Combine(parent, FolderName);
    }

    /// <summary>Finds her model and the Cubism Core in the folder (settings first), or says what's missing.</summary>
    public static Live2DFiles FindFiles(Live2DSettings settings, string folder)
    {
        if (!Directory.Exists(folder))
            return new Live2DFiles("", "", $"No {FolderName} folder at {folder}.");

        string model = settings.Model.Length > 0 && File.Exists(FullPath(folder, settings.Model))
            ? settings.Model
            : FindModel(folder) ?? "";
        if (model.Length == 0)
            return new Live2DFiles("", "", $"There's no Live2D model (.model3.json) in {folder} yet.");

        string core = settings.Core.Length > 0 && File.Exists(FullPath(folder, settings.Core))
            ? settings.Core
            : FindCore(folder) ?? "";
        if (core.Length == 0)
            return new Live2DFiles(model, "",
                $"Live2D's Cubism Core ({CoreFile}) is missing. It comes with the free Cubism SDK for Native " +
                $"(Core\\dll\\windows\\x86_64): unzip the SDK anywhere inside {folder}.");

        return new Live2DFiles(model, core, null);
    }

    private static string FullPath(string folder, string relative) =>
        Path.GetFullPath(Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar)));

    // Folders never searched: the SDK's sample models and sources (thousands of files), and tool folders
    private static readonly string[] SkipFolders = { "Samples", "Framework", ".git", "node_modules" };

    // Matching files, least deeply nested first, as paths relative to the folder with / between parts
    private static List<string> FindAll(string folder, string pattern, int maxDepth)
    {
        var found = new List<string>();
        var files = new EnumerationOptions { IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive };
        var folders = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System
        };
        var queue = new Queue<(string Path, int Depth)>();
        queue.Enqueue((folder, 0));
        int visited = 0;
        while (queue.Count > 0 && visited++ < 4000)
        {
            var (dir, depth) = queue.Dequeue();
            try
            {
                foreach (string f in Directory.EnumerateFiles(dir, pattern, files))
                    found.Add(Path.GetRelativePath(folder, f).Replace('\\', '/'));
                if (depth >= maxDepth) continue;
                foreach (string d in Directory.EnumerateDirectories(dir, "*", folders))
                    if (!SkipFolders.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)) queue.Enqueue((d, depth + 1));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Skip that folder
            }
        }
        return found;
    }

    private static int Depth(string relative) => relative.Count(c => c == '/');

    // Her model: the least deeply nested one (the SDK's sample models are never picked)
    private static string? FindModel(string folder) =>
        FindAll(folder, "*.model3.json", 8)
            .OrderBy(Depth)
            .ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();

    // The Core for this app's processor (the SDK has windows\x86, windows\x86_64 and windows\arm64)
    private static string? FindCore(string folder)
    {
        string arch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X86 => "/x86/",
            Architecture.Arm64 => "/arm64/",
            _ => "/x86_64/"
        };
        return FindAll(folder, CoreFile, 12)
            .OrderBy(f => ("/" + f).Contains(arch, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(Depth)
            .ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }

    public static Live2DView Start(Live2DSettings settings, string folder, Live2DFiles files, Action<string> log,
                                   Action<Live2DView> onReady, Action<Live2DView, string> onFailed)
    {
        var view = new Live2DView(settings, folder, files, log, onReady, onFailed);
        view._loadTimer.Start();
        view._thread = new Thread(view.RenderLoop)
        {
            IsBackground = true,
            Name = "Amadeus Live2D",
            Priority = ThreadPriority.AboveNormal   // Smooth, but it sleeps between frames
        };
        view._thread.SetApartmentState(ApartmentState.STA);   // For WPF's picture decoder (her textures)
        view._thread.Start();
        return view;
    }

    // Empty = see-through; else a colour or a picture inside amadeus_live2d
    private Brush? MakeBackground()
    {
        string bg = _settings.Background;
        if (bg.Length == 0) return null;
        try
        {
            string path = Path.IsPathRooted(bg) ? bg : FullPath(_folder, bg);
            if (File.Exists(path))
            {
                var picture = new BitmapImage();
                picture.BeginInit();
                picture.UriSource = new Uri(path);
                picture.CacheOption = BitmapCacheOption.OnLoad;
                picture.EndInit();
                picture.Freeze();
                var brush = new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
                brush.Freeze();
                return brush;
            }
            if (ColorConverter.ConvertFromString(bg) is Color color)
            {
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                return brush;
            }
        }
        catch (Exception ex) when (ex is FormatException or NotSupportedException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Below
        }
        _log($"Live2D: \"{bg}\" isn't a colour or a picture in {FolderName}, so her picture stays see-through.");
        return null;
    }

    // ------------------------------------------------------------------------
    // UI thread: what she does
    // ------------------------------------------------------------------------

    /// <summary>Her picture's shape (width / height) when this much of her shows (1 = all), or 0 before the model is ready.</summary>
    public double AspectFor(double view) =>
        ContentWidth > 0 && ContentHeight > 0
            ? ContentWidth * Live2DCharacter.SideRoom / (ContentHeight * (Math.Clamp(view, 0.1, 1) + Live2DCharacter.HeadRoom))
            : 0;

    /// <summary>Her emotion (neutral, annoyed, ...) -> her pose.</summary>
    public void SetEmotion(string emotion)
    {
        _emotion = string.IsNullOrWhiteSpace(emotion) ? "neutral" : emotion.Trim();
        SendPose();
    }

    /// <summary>While she works on a reply: her thinking pose (live2d.thinkingPose).</summary>
    public void SetThinking(bool thinking)
    {
        _thinking = thinking;
        SendPose();
    }

    private void SendPose()
    {
        var poses = _settings.Poses;
        string key = _thinking && _settings.ThinkingPose && poses.ContainsKey("thinking") ? "thinking"
            : poses.ContainsKey(_emotion) ? _emotion
            : "neutral";
        if (key == _sentPose) return;
        _sentPose = key;
        var pose = poses.TryGetValue(key, out var p) ? new Dictionary<string, double>(p, StringComparer.Ordinal) : new Dictionary<string, double>();
        lock (_gate) _pose = pose;
        _wake.Set();
    }

    /// <summary>How much of her shows, from the top of her head (1 = all of her model).</summary>
    public void SetView(double view)
    {
        lock (_gate) _view = Math.Clamp(view, 0.1, 1);
        _wake.Set();
    }

    /// <summary>How far her mouth is open, 0 to 1. She eases between values.</summary>
    public void SetMouth(double value)
    {
        lock (_gate) _mouth = (float)Math.Clamp(value, 0, 1);
    }

    /// <summary>No drawing (and no mouse following) while her window is hidden.</summary>
    public void Pause(bool paused)
    {
        _paused = paused;
        if (paused || !_settings.FollowMouse) _lookTimer.Stop();
        else if (IsReady) _lookTimer.Start();
        lock (_gate) _renderPaused = paused;
        _wake.Set();
    }

    private void UpdatePixelSize()
    {
        if (_disposed) return;
        var dpi = VisualTreeHelper.GetDpi(_border);
        int w = (int)Math.Round(_border.ActualWidth * dpi.DpiScaleX);
        int h = (int)Math.Round(_border.ActualHeight * dpi.DpiScaleY);
        lock (_gate)
        {
            _pixelWidth = Math.Clamp(w, 0, 4096);
            _pixelHeight = Math.Clamp(h, 0, 4096);
        }
        _wake.Set();
    }

    // Her eyes turn toward the mouse pointer: fully when it's about a picture-width away
    private void FollowCursor()
    {
        if (!IsReady || _paused || !_border.IsVisible || _border.ActualWidth < 1) return;
        if (!GetCursorPos(out var cursor)) return;

        Point p;
        try { p = _border.PointFromScreen(new Point(cursor.X, cursor.Y)); }
        catch (InvalidOperationException) { return; }

        double view;
        lock (_gate) view = _view;
        double w = _border.ActualWidth, h = _border.ActualHeight;
        double eyesY = h * Math.Clamp(0.1 / view, 0.06, 0.5);   // Her eyes are near the top of her picture
        double x = Math.Clamp((p.X - w / 2) / (w * 1.2), -1, 1);
        double y = Math.Clamp((eyesY - p.Y) / (h * 1.2), -1, 1);
        if (Math.Abs(x - _lookX) < 0.02 && Math.Abs(y - _lookY) < 0.02) return;
        _lookX = x;
        _lookY = y;
        lock (_gate)
        {
            _targetLookX = (float)x;
            _targetLookY = (float)y;
        }
    }

    // A new frame from the render thread
    private void Present()
    {
        byte[] pixels;
        int w, h;
        lock (_gate)
        {
            pixels = _front;
            w = _frontWidth;
            h = _frontHeight;
        }
        try
        {
            if (_disposed || HasFailed || w < 1 || h < 1) return;
            if (_bitmap is null || _bitmap.PixelWidth != w || _bitmap.PixelHeight != h)
            {
                var dpi = VisualTreeHelper.GetDpi(_border);
                _bitmap = new WriteableBitmap(w, h, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32, null);
                _image.Source = _bitmap;
            }
            _bitmap.WritePixels(new Int32Rect(0, 0, w, h), pixels, w * 4, 0);

            if (!IsReady)
            {
                IsReady = true;
                _loadTimer.Stop();
                _border.Visibility = Visibility.Visible;
                if (!_paused && _settings.FollowMouse) _lookTimer.Start();
                _onReady(this);
            }
        }
        finally
        {
            lock (_gate) _inFlight = false;
        }
    }

    private void Fail(string message)
    {
        if (HasFailed || _disposed) return;
        HasFailed = true;
        IsReady = false;
        _lookTimer.Stop();
        _loadTimer.Stop();
        _border.Visibility = Visibility.Collapsed;
        _log($"Live2D: {message} Showing her sprites instead.");
        _onFailed(this, message);
    }

    // From the render thread: log on the UI thread
    private void Log(string message) => Post(() => _log(message));

    private void Post(Action action)
    {
        try
        {
            _dispatcher.BeginInvoke(DispatcherPriority.Normal, action);
        }
        catch (Exception ex) when (ex is InvalidOperationException or TaskCanceledException)
        {
            // The app is closing
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _lookTimer.Stop();
        _loadTimer.Stop();
        lock (_gate) _stop = true;
        _wake.Set();
        // The render thread frees its OpenGL objects and the model itself; give it a moment
        if (_thread is { IsAlive: true } && _thread != Thread.CurrentThread) _thread.Join(3000);
        _image.Source = null;
        _bitmap = null;
    }

    // ------------------------------------------------------------------------
    // Render thread
    // ------------------------------------------------------------------------

    private void RenderLoop()
    {
        WglContext? context = null;
        Live2DCharacter? character = null;
        Live2DRenderer? renderer = null;
        IntPtr timer = IntPtr.Zero;
        try
        {
            string corePath = FullPath(_folder, _files.Core);
            string modelPath = FullPath(_folder, _files.Model);
            var clock = Stopwatch.StartNew();

            CubismCore.Load(corePath);
            character = Live2DCharacter.Load(modelPath);
            var textures = character.File.Textures.Select(LoadTexture).ToList();

            context = WglContext.Create();
            GL.Load(context.GetProc);
            renderer = new Live2DRenderer(character, textures, _settings.Antialias);
            textures.Clear();

            var poseIds = _settings.Poses.Values.SelectMany(p => p.Keys).ToList();
            string missing = string.Join(", ", character.MissingIds(poseIds));
            double loadMs = clock.Elapsed.TotalMilliseconds;
            double bw = character.BoundsWidth, bh = character.BoundsHeight;
            var m = character.Model;
            string summary = $"Live2D: loaded {_files.Model} in {loadMs:0} ms ({m.ParameterCount} parameters, {m.DrawableCount} meshes" +
                             (character.HasPhysics ? ", physics" : "") + $"; drawn by {renderer.GpuName}).";
            string gpu = $"Live2D: Cubism Core {CubismCore.Version} ({_files.Core}); {renderer.Info}; " +
                         $"{_settings.Antialias}x smooth edges asked, {renderer.MaxSize} px largest picture.";
            var warnings = renderer.Warnings.ToList();
            Post(() =>
            {
                ContentWidth = bw;
                ContentHeight = bh;
                _loaded = true;
                _log(summary);
                if (_settings.Debug) _log(gpu);
                if (missing.Length > 0) _log($"Live2D: this model has no {missing}; her poses skip those.");
                foreach (string w in warnings) _log($"Live2D: {w}");
            });

            timer = CreateTimer();
            IntPtr wake = _wake.SafeWaitHandle.DangerousGetHandle();
            byte[] back = Array.Empty<byte>();
            int lastW = 0, lastH = 0, samplesShown = renderer.Samples;
            double last = clock.Elapsed.TotalSeconds;
            double nextFrame = last;
            double statsStart = last, updateMs = 0, drawMs = 0, readMs = 0;
            int frames = 0;

            while (true)
            {
                PumpMessages();
                Dictionary<string, double>? pose;
                float mouth, lookX, lookY;
                int w, h;
                double view;
                bool paused, busy;
                lock (_gate)
                {
                    if (_stop) break;
                    pose = _pose;
                    _pose = null;
                    mouth = _mouth;
                    lookX = _targetLookX;
                    lookY = _targetLookY;
                    w = _pixelWidth;
                    h = _pixelHeight;
                    view = _view;
                    paused = _renderPaused;
                    busy = _inFlight;
                }
                if (pose is not null) character.SetPose(pose);

                if (paused || w < 1 || h < 1)
                {
                    Wait(wake, IntPtr.Zero, 0.25);
                    last = clock.Elapsed.TotalSeconds;   // No jump in her movements after a pause
                    nextFrame = last;
                    continue;
                }
                if (busy)   // The UI hasn't shown the last frame yet: no point drawing another
                {
                    Wait(wake, IntPtr.Zero, 0.004);
                    continue;
                }

                double now = clock.Elapsed.TotalSeconds;
                float dt = (float)(now - last);
                last = now;

                var t = Stopwatch.StartNew();
                character.SetMouth(mouth);
                if (_settings.FollowMouse) character.SetLook(lookX, lookY);
                character.Update(dt);
                updateMs += t.Elapsed.TotalMilliseconds;

                t.Restart();
                renderer.Resize(w, h);
                renderer.Render(character.Matrix(renderer.Width, renderer.Height, view, _settings.Scale, _settings.OffsetY));
                drawMs += t.Elapsed.TotalMilliseconds;

                t.Restart();
                int bytes = renderer.Width * renderer.Height * 4;
                if (back.Length != bytes) back = new byte[bytes];
                bool sizeChanged = renderer.Width != lastW || renderer.Height != lastH;
                bool got = renderer.Read(back, wait: sizeChanged);   // Same size: last frame's picture, without waiting on the GPU
                lastW = renderer.Width;
                lastH = renderer.Height;
                readMs += t.Elapsed.TotalMilliseconds;
                frames++;

                if (got)
                {
                    lock (_gate)
                    {
                        (back, _front) = (_front, back);
                        _frontWidth = renderer.Width;
                        _frontHeight = renderer.Height;
                        _inFlight = true;
                    }
                    _dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(Present));
                }

                if (renderer.Samples != samplesShown)
                {
                    samplesShown = renderer.Samples;
                    foreach (string warning in renderer.Warnings.Except(warnings).ToList())
                    {
                        warnings.Add(warning);
                        Log($"Live2D: {warning}");
                    }
                }
                if (_settings.Debug && now - statsStart >= 10 && frames > 0)
                {
                    string stats = $"Live2D: {frames / (now - statsStart):0.0} fps at {renderer.Width}x{renderer.Height}; per frame " +
                                   $"moving {updateMs / frames:0.00} ms, drawing {drawMs / frames:0.00} ms, reading {readMs / frames:0.00} ms.";
                    Log(stats);
                    statsStart = now;
                    frames = 0;
                    updateMs = drawMs = readMs = 0;
                }

                // Sleep until the next frame (waking for her window's messages and for changes)
                int fps = Math.Clamp(_settings.Fps, 10, 60);
                nextFrame = Math.Max(nextFrame + 1.0 / fps, now);
                while (true)
                {
                    double left = nextFrame - clock.Elapsed.TotalSeconds;
                    if (left <= 0.0005) break;
                    Wait(IntPtr.Zero, timer, left);
                    PumpMessages();
                    lock (_gate)
                        if (_stop) break;
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            string message = ex is InvalidOperationException or InvalidDataException or FileNotFoundException or IOException
                ? ex.Message
                : $"{ex.GetType().Name}: {ex.Message}";
            Post(() => Fail(message.TrimEnd('.') + "."));
        }
        finally
        {
            try
            {
                renderer?.Dispose();
            }
            catch (Exception)
            {
                // The driver is going away with the context anyway
            }
            character?.Dispose();
            context?.Dispose();
            if (timer != IntPtr.Zero) CloseHandle(timer);
            // WPF's picture decoder gave this thread a dispatcher; close it with the thread
            Dispatcher.FromThread(Thread.CurrentThread)?.InvokeShutdown();
        }
    }

    // Her texture as premultiplied BGRA (what Live2D's renderer expects), decoded by WPF
    private static Live2DTexture LoadTexture(string path)
    {
        using var stream = File.OpenRead(path);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,
                                           BitmapCacheOption.OnLoad);
        BitmapSource frame = decoder.Frames[0];
        if (frame.Format != PixelFormats.Pbgra32) frame = new FormatConvertedBitmap(frame, PixelFormats.Pbgra32, null, 0);
        int w = frame.PixelWidth, h = frame.PixelHeight;
        var pixels = new byte[w * h * 4];
        frame.CopyPixels(pixels, w * 4, 0);
        return new Live2DTexture(w, h, pixels, true);
    }

    // ------------------------------------------------------------------------
    // Windows: waiting, messages, the OpenGL context
    // ------------------------------------------------------------------------

    private static IntPtr CreateTimer()
    {
        const uint HighResolution = 0x2;      // CREATE_WAITABLE_TIMER_HIGH_RESOLUTION (Windows 10 1803+)
        const uint AllAccess = 0x1F0003;      // TIMER_ALL_ACCESS
        IntPtr timer = CreateWaitableTimerExW(IntPtr.Zero, IntPtr.Zero, HighResolution, AllAccess);
        if (timer == IntPtr.Zero) timer = CreateWaitableTimerExW(IntPtr.Zero, IntPtr.Zero, 0, AllAccess);
        return timer;
    }

    // Waits for the event, the timer (after `seconds`) or a window message, whichever comes first
    private static void Wait(IntPtr wakeEvent, IntPtr timer, double seconds)
    {
        const uint QsAllInput = 0x04FF;
        var handles = new List<IntPtr>(2);
        if (wakeEvent != IntPtr.Zero) handles.Add(wakeEvent);
        uint ms = (uint)Math.Clamp(Math.Ceiling(seconds * 1000), 1, 1000);
        if (timer != IntPtr.Zero)
        {
            long due = -(long)(seconds * 10_000_000);   // Relative, in 100 ns steps
            if (SetWaitableTimer(timer, in due, 0, IntPtr.Zero, IntPtr.Zero, false))
            {
                handles.Add(timer);
                ms = (uint)Math.Clamp(Math.Ceiling(seconds * 1000) + 20, 1, 1000);   // Fallback only
            }
        }
        MsgWaitForMultipleObjects((uint)handles.Count, handles.ToArray(), false, ms, QsAllInput);
    }

    private static void PumpMessages()
    {
        while (PeekMessageW(out var msg, IntPtr.Zero, 0, 0, 1))   // PM_REMOVE
        {
            TranslateMessage(in msg);
            DispatchMessageW(in msg);
        }
    }

    /// <summary>An OpenGL context on a hidden window of the render thread (never shown; she's drawn offscreen).</summary>
    private sealed class WglContext : IDisposable
    {
        private const string ClassName = "AmadeusLive2DGL";
        private IntPtr _window, _dc, _context;
        private readonly IntPtr _opengl32;

        private WglContext()
        {
            _opengl32 = NativeLibrary.Load("opengl32.dll");
        }

        public static WglContext Create()
        {
            var c = new WglContext();
            try
            {
                IntPtr instance = GetModuleHandleW(IntPtr.Zero);
                var wc = new WNDCLASSEXW
                {
                    cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                    style = 0x0020,   // CS_OWNDC
                    lpfnWndProc = NativeLibrary.GetExport(NativeLibrary.Load("user32.dll"), "DefWindowProcW"),
                    hInstance = instance,
                    lpszClassName = ClassName
                };
                if (RegisterClassExW(ref wc) == 0 && Marshal.GetLastWin32Error() != 1410)   // 1410 = already registered
                    throw new InvalidOperationException($"could not set up her drawing window (error {Marshal.GetLastWin32Error()}).");

                c._window = CreateWindowExW(0x00000080 /* WS_EX_TOOLWINDOW */, ClassName, "Amadeus Live2D",
                    0x80000000 | 0x04000000 | 0x02000000 /* WS_POPUP | WS_CLIPSIBLINGS | WS_CLIPCHILDREN */,
                    0, 0, 16, 16, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
                if (c._window == IntPtr.Zero)
                    throw new InvalidOperationException($"could not make her drawing window (error {Marshal.GetLastWin32Error()}).");
                c._dc = GetDC(c._window);

                var pfd = new PIXELFORMATDESCRIPTOR
                {
                    nSize = (ushort)Marshal.SizeOf<PIXELFORMATDESCRIPTOR>(),
                    nVersion = 1,
                    dwFlags = 0x4 | 0x20 | 0x1,   // PFD_DRAW_TO_WINDOW | PFD_SUPPORT_OPENGL | PFD_DOUBLEBUFFER
                    iPixelType = 0,               // PFD_TYPE_RGBA
                    cColorBits = 32,
                    cAlphaBits = 8,
                    iLayerType = 0                // PFD_MAIN_PLANE
                };
                int format = ChoosePixelFormat(c._dc, ref pfd);
                if (format == 0 || !SetPixelFormat(c._dc, format, ref pfd))
                    throw new InvalidOperationException("this PC's graphics driver has no OpenGL (is it a remote desktop session?).");

                c._context = wglCreateContext(c._dc);
                if (c._context == IntPtr.Zero || !wglMakeCurrent(c._dc, c._context))
                    throw new InvalidOperationException($"could not start OpenGL (error {Marshal.GetLastWin32Error()}).");
                return c;
            }
            catch
            {
                c.Dispose();
                throw;
            }
        }

        public IntPtr GetProc(string name)
        {
            IntPtr p = wglGetProcAddress(name);
            long v = p.ToInt64();
            if (v is 0 or 1 or 2 or 3 or -1)   // OpenGL 1.1 functions come from opengl32.dll itself
                p = NativeLibrary.TryGetExport(_opengl32, name, out var e) ? e : IntPtr.Zero;
            return p;
        }

        public void Dispose()
        {
            if (_context != IntPtr.Zero)
            {
                wglMakeCurrent(IntPtr.Zero, IntPtr.Zero);
                wglDeleteContext(_context);
                _context = IntPtr.Zero;
            }
            if (_dc != IntPtr.Zero)
            {
                ReleaseDC(_window, _dc);
                _dc = IntPtr.Zero;
            }
            if (_window != IntPtr.Zero)
            {
                DestroyWindow(_window);
                _window = IntPtr.Zero;
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMessage
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public NativePoint pt;
        public uint lPrivate;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PIXELFORMATDESCRIPTOR
    {
        public ushort nSize;
        public ushort nVersion;
        public uint dwFlags;
        public byte iPixelType;
        public byte cColorBits;
        public byte cRedBits;
        public byte cRedShift;
        public byte cGreenBits;
        public byte cGreenShift;
        public byte cBlueBits;
        public byte cBlueShift;
        public byte cAlphaBits;
        public byte cAlphaShift;
        public byte cAccumBits;
        public byte cAccumRedBits;
        public byte cAccumGreenBits;
        public byte cAccumBlueBits;
        public byte cAccumAlphaBits;
        public byte cDepthBits;
        public byte cStencilBits;
        public byte cAuxBuffers;
        public byte iLayerType;
        public byte bReserved;
        public uint dwLayerMask;
        public uint dwVisibleMask;
        public uint dwDamageMask;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    private static extern bool PeekMessageW(out NativeMessage msg, IntPtr hwnd, uint filterMin, uint filterMax, uint remove);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(in NativeMessage msg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessageW(in NativeMessage msg);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint MsgWaitForMultipleObjects(uint count, IntPtr[] handles, bool waitAll, uint milliseconds, uint wakeMask);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEXW wc);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(uint exStyle, string className, string windowName, uint style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr window);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr window, IntPtr dc);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetModuleHandleW(IntPtr name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateWaitableTimerExW(IntPtr attributes, IntPtr name, uint flags, uint access);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetWaitableTimer(IntPtr timer, in long dueTime, int period, IntPtr routine, IntPtr arg, bool resume);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int ChoosePixelFormat(IntPtr dc, ref PIXELFORMATDESCRIPTOR pfd);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool SetPixelFormat(IntPtr dc, int format, ref PIXELFORMATDESCRIPTOR pfd);

    [DllImport("opengl32.dll", SetLastError = true)]
    private static extern IntPtr wglCreateContext(IntPtr dc);

    [DllImport("opengl32.dll", SetLastError = true)]
    private static extern bool wglMakeCurrent(IntPtr dc, IntPtr context);

    [DllImport("opengl32.dll")]
    private static extern bool wglDeleteContext(IntPtr context);

    [DllImport("opengl32.dll", CharSet = CharSet.Ansi)]
    private static extern IntPtr wglGetProcAddress(string name);
}
