using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace AmadeusStandalone;

// ============================================================================
// Sprite settings (amadeus_data/sprite_settings.json, editable)
// ============================================================================

public sealed class SpriteSettings
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    // Empty = use the amadeus_sprites folder found next to the app (e.g. D:\AmadeusClaude\amadeus_sprites)
    [JsonPropertyName("spriteFolder")]
    public string SpriteFolder { get; set; } = "";

    // Sprite folders are named <prefix><distance><pose>, e.g. CRS_J + M + D = CRS_JMD
    [JsonPropertyName("filePrefix")]
    public string FilePrefix { get; set; } = "CRS_J";

    // S = full body (far), M = waist up, L = close up
    [JsonPropertyName("distance")]
    public string Distance { get; set; } = "M";

    [JsonPropertyName("alwaysOnTop")]
    public bool AlwaysOnTop { get; set; } = false;

    // Right-click menu: "strip" = the game's icon strip (default), "list" = icons with their names. /sprite menu switches.
    [JsonPropertyName("menuStyle")]
    public string MenuStyle { get; set; } = "strip";

    // Her height as a percentage of the screen's usable height
    [JsonPropertyName("heightPercent")]
    public int HeightPercent { get; set; } = 70;

    // How much lower she stands behind the textbox, in percent of her height, like in the game
    // (0 = her picture ends at the bottom of the textbox, as before). Shift + mouse wheel on her or /sprite lower changes it.
    [JsonPropertyName("lowerPercent")]
    public int LowerPercent { get; set; } = 15;

    [JsonPropertyName("windowLeft")]
    public double? WindowLeft { get; set; }

    [JsonPropertyName("windowTop")]
    public double? WindowTop { get; set; }

    // The window's bottom edge, so the textbox stays put when she gets taller, shorter or lower
    [JsonPropertyName("windowBottom")]
    public double? WindowBottom { get; set; }

    [JsonPropertyName("textbox")]
    public TextboxSettings Textbox { get; set; } = new();

    [JsonPropertyName("speech")]
    public SpeechSettings Speech { get; set; } = new();

    // Her Live2D model instead of the sprites (/sprite live2d on). See AmadeusLive2D.cs.
    [JsonPropertyName("live2d")]
    public Live2DSettings Live2D { get; set; } = new();

    // Full screen on the game's Amadeus screen (F11 or Alt+Enter, /sprite full). See AmadeusFullScreen.cs.
    [JsonPropertyName("fullScreen")]
    public FullScreenSettings FullScreen { get; set; } = new();

    // Emotion -> one or more expressions. "D6" = pose D (standing), expression starting at image 6.
    // Each expression has 3 images (mouth closed, half open, open), used to move her mouth while she talks.
    // Pose E = arms crossed, pose F = turned away (single image, written as "F").
    // When an emotion lists several, one is picked at random each time the emotion changes.
    [JsonPropertyName("emotions")]
    public Dictionary<string, List<string>> Emotions { get; set; } = DefaultEmotions();

    public static Dictionary<string, List<string>> DefaultEmotions() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["neutral"] = new() { "D0", "E0" },
        ["annoyed"] = new() { "E9", "D9", "D33" },
        ["flustered"] = new() { "E3", "D21" },
        ["smug"] = new() { "E6" },
        ["thinking"] = new() { "E18", "E15" },
        ["amused"] = new() { "D3" },
        ["sad"] = new() { "D27" },
        ["surprised"] = new() { "D30" },
        ["confused"] = new() { "D12" },
        ["happy"] = new() { "D15" },
        ["angry"] = new() { "D24" },
        ["anxious"] = new() { "D18", "E12" },
        ["worried"] = new() { "D6" }
    };
}

public sealed class TextboxSettings
{
    // The VN textbox under her, with her lines typed out in the game font
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    // An input line under the textbox, so you can talk to her in this window. The console keeps working too.
    [JsonPropertyName("inputInWindow")]
    public bool InputInWindow { get; set; } = true;

    // Empty = the amadeus_ui folder next to amadeus_sprites (font.png, font.json, textbox.png)
    [JsonPropertyName("uiFolder")]
    public string UiFolder { get; set; } = "";

    // Textbox width as a percentage of the screen's usable width
    [JsonPropertyName("widthPercent")]
    public int WidthPercent { get; set; } = 45;

    [JsonPropertyName("textSize")]
    public double TextSize { get; set; } = 26;

    [JsonPropertyName("linesPerPage")]
    public int LinesPerPage { get; set; } = 3;

    [JsonPropertyName("speakerName")]
    public string SpeakerName { get; set; } = "Kurisu";

    [JsonPropertyName("userName")]
    public string UserName { get; set; } = "You";

    // Long lines are split into pages. Turn the page by itself after a reading pause (click or Enter turns it sooner).
    [JsonPropertyName("autoAdvance")]
    public bool AutoAdvance { get; set; } = true;

    // Her actions ("crosses her arms") typed after her line like the game's narration: dimmed, in parentheses,
    // with her mouth closed. /sprite actions turns this on or off.
    [JsonPropertyName("showActions")]
    public bool ShowActions { get; set; } = true;

    // The textbox picture in the amadeus_ui folder. textbox_blue.png is the game's blue text window,
    // textbox.png the older dark panel. A missing file falls back to textbox.png, then to a plain panel.
    [JsonPropertyName("image")]
    public string BoxImage { get; set; } = "textbox_blue.png";

    // Auto mode pace (right-click > CONFIG > AUTOMODE SPEED): 0 = slow (twice the reading time), 50 = normal, 100 = fast (half)
    [JsonPropertyName("autoSpeed")]
    public int AutoSpeed { get; set; } = 50;
}

public sealed class SpeechSettings
{
    // Time per character as her line is typed out
    [JsonPropertyName("charMs")]
    public int CharMs { get; set; } = 30;

    // Pause (mouth closed) at the end of a sentence or quote
    [JsonPropertyName("sentencePauseMs")]
    public int SentencePauseMs { get; set; } = 450;

    // Shorter pause at commas, semicolons and dashes
    [JsonPropertyName("commaPauseMs")]
    public int CommaPauseMs { get; set; } = 180;

    // Time per mouth image: closed -> half -> open -> half -> closed ...
    [JsonPropertyName("mouthFrameMs")]
    public int MouthFrameMs { get; set; } = 80;

    internal SpeechSettings Clamped() => new()
    {
        CharMs = Math.Clamp(CharMs, 5, 200),
        SentencePauseMs = Math.Clamp(SentencePauseMs, 0, 3000),
        CommaPauseMs = Math.Clamp(CommaPauseMs, 0, 2000),
        MouthFrameMs = Math.Clamp(MouthFrameMs, 30, 300)
    };
}

// ============================================================================
// A borderless, transparent window where Kurisu stands on the desktop, VN style:
// her sprite, the textbox with her lines, and (optionally) an input line to talk to her.
// Runs its own WPF UI thread so the console keeps working as before.
// ============================================================================

public sealed partial class SpriteStage : IDisposable
{
    private const int MaxCachedImages = 30;
    private const int MaxQueuedLines = 24;   // She can send several messages in a row (each with its action)
    private const double InputBarHeight = 40;
    public const int MaxLowerPercent = 50;
    private const int ScreenHotkeyId = 0xA5E1;   // Ctrl+Alt+K: pause or resume screen glances

    private readonly string _settingsPath;
    private readonly string _folder;
    private readonly Action<string> _log;
    private readonly Thread _uiThread;
    private readonly ManualResetEventSlim _ready = new(false);
    private readonly Random _random = new();
    private readonly Dictionary<string, BitmapSource> _cache = new(StringComparer.OrdinalIgnoreCase);

    private SpriteSettings _settings;
    private Dispatcher? _dispatcher;
    private Window? _window;
    private Image? _image;
    private Grid? _root;
    private Live2DView? _live2d;   // Her Live2D picture (live2d.enabled), drawn over the hidden sprite once it has loaded
    private Border? _textbox;
    private VnTextView? _text;
    private Border? _inputBar;
    private TextBox? _input;
    private Key _lastKeyDownInInput;   // Its last fresh key press, so a held key that began elsewhere can be ignored
    private TextBlock? _screenBadge;
    private bool _screenOn;
    private IntPtr _hotkeyWindow;
    private GameFont? _font;
    private DispatcherTimer? _clock;
    private bool _closing;
    private bool _stageShown;   // Her window has been shown (after the login, when there is one)
    private Task _lastSave = Task.CompletedTask;
    private double _boxWidth = 600;
    private double _shorterBy;   // How much shorter her window is than it was before lowerPercent existed

    private string _emotion = "neutral";
    private string _expression = "D0";     // Current entry from the emotion map

    // What she's saying now, and what's waiting to be said
    private readonly Queue<SpokenLine> _queue = new();
    private SpokenLine? _line;
    private readonly List<string> _units = new();      // Characters on the current page
    private readonly HashSet<int> _lineEnds = new();   // Indexes in _units that end a line
    private int _shown;                                 // How many of them are visible
    private DateTime _nextUnitAt;
    private bool _mouthRests;                           // Pausing at a full stop or comma
    private bool _pageDone;
    private DateTime _pageDoneAt;
    private bool _thinking;
    private DateTime _indicatorEpoch = DateTime.UtcNow;
    private volatile bool _speaking;     // Read from other threads: she's still saying something in the window
    private volatile bool _hasDraft;     // Read from other threads: the user has typed something and not sent it

    // Mouth: 0 closed, 1 half open, 2 open. Talking goes 0 1 2 1 0 1 2 ...; it settles back on 0 at every pause.
    private int _mouthFrame;
    private int _mouthStep = 1;
    private DateTime _nextMouthAt;

    private readonly List<string> _history = new();
    private int _historyIndex;

    // Her voice (phase 3). Null = she's silent and the mouth follows the text as before.
    private VoiceService? _voice;

    /// <summary>Gives her window her voice: lines with Japanese text are spoken, and her mouth follows the sound.</summary>
    public void AttachVoice(VoiceService voice) => Post(() => _voice = voice);

    /// <summary>Stops her voice now (the user moved on).</summary>
    public void StopVoice() => Post(() => _voice?.StopAll());

    private sealed class SpokenLine
    {
        public required string Text { get; init; }
        public required string Speaker { get; init; }
        public string? Emotion { get; init; }
        public bool Instant { get; init; }              // The user's own line: shown at once, no mouth movement
        public bool Narration { get; init; }            // Her action, not speech: no quotes, dimmed, mouth stays closed
        public long VoiceId { get; init; }              // Her spoken voice for this line (0 = none), see AmadeusVoice.cs
        public DateTime StartedAt { get; set; }
        public List<List<VnLine>> Pages { get; set; } = new();
        public int Page { get; set; }
        public bool HasMorePages => Page < Pages.Count - 1;
    }

    /// <summary>Raised (on the window's thread) when the user types a line in the window and presses Enter.</summary>
    public event Action<string>? InputSubmitted;

    /// <summary>Raised by Ctrl+Alt+K or the menu: switch screen glances on or off.</summary>
    public event Action? ScreenWatchToggleRequested;

    /// <summary>Enter on an empty line with nothing left to show: the user wants her to go on.</summary>
    public event Action? ContinueRequested;

    public bool IsVisible { get; private set; }

    /// <summary>True while her window is still typing out one of her lines, or has more of them to show.</summary>
    public bool IsSpeaking => _speaking;

    /// <summary>True while the user has typed something in her window and not sent it yet.</summary>
    public bool HasDraft => _hasDraft && IsVisible && InputInWindow;

    public bool AlwaysOnTop => _settings.AlwaysOnTop;
    public bool TextboxEnabled => _settings.Textbox.Enabled;
    public bool InputInWindow => _settings.Textbox.InputInWindow;
    public bool ShowActions => _settings.Textbox.ShowActions;
    public int LowerPercent => _settings.LowerPercent;

    private SpriteStage(SpriteSettings settings, string settingsPath, string folder, Action<string> log)
    {
        _settings = settings;
        _settingsPath = settingsPath;
        _folder = folder;
        _log = message =>   // The console, and amadeus_data\sprite_log.txt (AmadeusFullScreen.cs)
        {
            log(message);
            WriteSessionLog(message);
        };

        _uiThread = new Thread(RunUiThread) { IsBackground = true, Name = "Amadeus sprite window" };
        _uiThread.SetApartmentState(ApartmentState.STA);   // WPF requires it
    }

    /// <summary>
    /// Opens the sprite window, or returns null (with a message) when sprites are off or can't be found.
    /// </summary>
    public static async Task<SpriteStage?> StartAsync(string dataDir, Action<string> log, CancellationToken ct = default)
    {
        string settingsPath = Path.Combine(dataDir, "sprite_settings.json");
        var settings = await AtomicJsonStore.LoadOrCreateAsync(settingsPath, () => new SpriteSettings(), ct);
        settings.Emotions = settings.Emotions is { Count: > 0 }
            ? new Dictionary<string, List<string>>(settings.Emotions, StringComparer.OrdinalIgnoreCase)
            : SpriteSettings.DefaultEmotions();
        settings.Textbox ??= new TextboxSettings();   // Older files don't have these yet
        settings.Speech ??= new SpeechSettings();
        settings.Live2D ??= new Live2DSettings();
        settings.Live2D.Normalize();
        settings.FullScreen ??= new FullScreenSettings();
        settings.FullScreen.Normalize();
        settings.Textbox.SpeakerName = string.IsNullOrWhiteSpace(settings.Textbox.SpeakerName) ? "Kurisu" : settings.Textbox.SpeakerName.Trim();
        settings.Textbox.UserName = string.IsNullOrWhiteSpace(settings.Textbox.UserName) ? "You" : settings.Textbox.UserName.Trim();
        settings.FilePrefix = string.IsNullOrWhiteSpace(settings.FilePrefix) ? "CRS_J" : settings.FilePrefix.Trim();
        settings.Distance = string.IsNullOrWhiteSpace(settings.Distance) ? "M" : settings.Distance.Trim();

        if (!settings.Enabled) return null;

        string? folder = !string.IsNullOrWhiteSpace(settings.SpriteFolder)
            ? settings.SpriteFolder.Trim()
            : AmadeusPaths.FindHome() is { } home ? Path.Combine(home, AmadeusPaths.SpritesFolderName) : null;

        if (folder is null || !Directory.Exists(folder))
        {
            log($"No sprite folder found. Put amadeus_sprites next to the app, or set spriteFolder in {settingsPath}.");
            return null;
        }

        var stage = new SpriteStage(settings, settingsPath, folder, log);
        stage.StartSessionLog(dataDir);            // sprite_log.txt: what her window says this time, errors in full
        await stage.LoadLoginAsync(dataDir, ct);   // The Amadeus login screen before she appears (AmadeusLogin.cs)
        stage._uiThread.Start();
        if (!stage._ready.Wait(TimeSpan.FromSeconds(10)) || stage._window is null)
        {
            log("The sprite window could not be opened. The chat keeps working without it.");
            stage.Dispose();
            return null;
        }
        return stage;
    }

    // ------------------------------------------------------------------------
    // Public API (safe to call from any thread)
    // ------------------------------------------------------------------------

    /// <summary>
    /// Her line: shows the face for her emotion, types the line into the textbox and moves her mouth
    /// in step with it. If she's still talking, the line waits its turn.
    /// </summary>
    public void Show(string emotion, string dialogue, string? action = null, string? japanese = null) => Post(() =>
    {
        bool spoken = !string.IsNullOrWhiteSpace(dialogue);
        if (spoken)
        {
            long voiceId = _voice?.Prepare(japanese) ?? 0;   // Starts making her voice now, while earlier lines still show
            Enqueue(new SpokenLine { Text = dialogue, Speaker = CurrentSpeaker, Emotion = emotion, VoiceId = voiceId });
            RecordBacklog(CurrentSpeaker, dialogue, narration: false);
        }

        // What she does comes after what she says, like narration in the game: her mouth doesn't move for it
        string act = (action ?? "").Trim().Trim('[', ']', '(', ')', '*', ' ');
        if (act.Length > 0 && _settings.Textbox.ShowActions && _settings.Textbox.Enabled)
        {
            Enqueue(new SpokenLine { Text = $"({act})", Speaker = "", Emotion = spoken ? null : emotion, Narration = true });
            RecordBacklog("", $"({act})", narration: true);
        }
    });

    /// <summary>A line whose voice was made beforehand (/voice compare). It isn't kept in the backlog.</summary>
    public void ShowVoiced(string emotion, string dialogue, long voiceId) => Post(() =>
        Enqueue(new SpokenLine { Text = dialogue, Speaker = CurrentSpeaker, Emotion = emotion, VoiceId = voiceId }));

    /// <summary>The user's message, shown in the textbox under their name while she thinks of a reply.</summary>
    public void ShowUserLine(string text) => Post(() =>
    {
        _queue.Clear();   // They've moved on; her older lines are still in the console (and in the backlog)
        _voice?.StopAll();
        StartLine(new SpokenLine { Text = text, Speaker = _settings.Textbox.UserName, Instant = true });
        RecordBacklog(_settings.Textbox.UserName, text, narration: false);
        _thinking = true;
        _live2d?.SetThinking(true);   // Live2D: her thinking pose while she works on a reply
        EnsureClock();
    });

    /// <summary>The "..." while she's working on a reply.</summary>
    public void SetThinking(bool thinking) => Post(() =>
    {
        _thinking = thinking;
        _live2d?.SetThinking(thinking);
        if (thinking && _line is null)
            _text?.SetPage(CurrentSpeaker, new List<VnLine>(), 0);
        EnsureClock();
    });

    public void SetVisible(bool visible) => Post(() =>
    {
        if (_window is null) return;
        if (visible) _window.Show();
        else _window.Hide();
        IsVisible = visible;
    });

    public void SetDistance(string distance) => Post(() =>
    {
        _settings.Distance = distance;
        _cache.Clear();
        ApplySize();
        Save();
        RefreshScreens();
    });

    /// <summary>How much lower she stands behind the textbox, in percent of her height (0 = as before).</summary>
    public void SetLowerPercent(int percent) => Post(() =>
    {
        _settings.LowerPercent = Math.Clamp(percent, 0, MaxLowerPercent);
        ApplySize();
        Save();
    });

    public void SetAlwaysOnTop(bool onTop) => Post(() =>
    {
        _settings.AlwaysOnTop = onTop;
        if (_overlayWindow is not null) _overlayWindow.Topmost = onTop;
        if (_fullWindow is not null) _fullWindow.Topmost = onTop;
        Save();
        RefreshScreens();
    });

    public void SetTextboxEnabled(bool enabled) => Post(() =>
    {
        _settings.Textbox.Enabled = enabled;
        ApplySize();
        Save();
        RefreshScreens();
    });

    /// <summary>Shows the ● SCREEN badge while she may glance at the screen.</summary>
    public void SetScreenWatchState(bool on) => Post(() =>
    {
        _screenOn = on;
        if (_screenBadge is not null) _screenBadge.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        RefreshScreens();
    });

    public void SetShowActions(bool enabled) => Post(() =>
    {
        _settings.Textbox.ShowActions = enabled;
        Save();
        RefreshScreens();
    });

    public void SetInputInWindow(bool enabled) => Post(() =>
    {
        _settings.Textbox.InputInWindow = enabled;
        ApplySize();
        if (enabled) FocusInput(activate: true);
        Save();
        RefreshScreens();
    });

    // ------------------------------------------------------------------------
    // Live2D (see AmadeusLive2D.cs). Public methods are safe to call from any thread.
    // ------------------------------------------------------------------------

    public bool Live2DEnabled => _settings.Live2D.Enabled;

    public void SetLive2D(bool enabled) => Post(() =>
    {
        _settings.Live2D.Enabled = enabled;
        if (enabled) { StopLive2D(); StartLive2D(); }
        else StopLive2D();
        Save();
    });

    public void SetLive2DModel(string model) => Post(() =>
    {
        _settings.Live2D.Model = model;
        _settings.Live2D.Normalize();
        Save();
        if (_settings.Live2D.Enabled) { StopLive2D(); StartLive2D(); }
    });

    // Empty or "off" = see-through; else a colour (e.g. "#0b1630") or a picture inside amadeus_live2d for behind her
    public void SetLive2DBackground(string background) => Post(() =>
    {
        _settings.Live2D.Background = background;
        _settings.Live2D.Normalize();
        Save();
        if (_settings.Live2D.Enabled) { StopLive2D(); StartLive2D(); }
    });

    public void ReloadLive2D() => Post(() =>
    {
        StopLive2D();
        StartLive2D();
    });

    public string Live2DStatus()
    {
        var s = _settings.Live2D;
        var view = _live2d;
        var files = Live2DView.FindFiles(s, Live2DView.ResolveFolder(s, _folder));
        string model = view?.ModelPath ?? (files.Model.Length > 0 ? files.Model : s.Model);
        string state = !s.Enabled ? "off (she uses her sprites)"
            : view is { IsReady: true } ? $"on, showing {model}"
            : view is { HasFailed: false } ? $"on, loading {model}"
            : "on, but not running (she uses her sprites)";
        return files.Problem is null ? $"Live2D is {state}." : $"Live2D is {state}. {files.Problem}";
    }

    private void StartLive2D()
    {
        if (_herLayer is null || _image is null || _live2d is not null || !_settings.Live2D.Enabled) return;
        if (!_stageShown) return;   // Not before the login: her model loads once her window is up
        if (_kurisuLook is not null) return;   // Kurisu mode: the Live2D model is Amadeus's; she's in her sprites (AmadeusKurisuMode.cs)

        var s = _settings.Live2D;
        string folder = Live2DView.ResolveFolder(s, _folder);
        var files = Live2DView.FindFiles(s, folder);
        if (files.Problem is not null)
        {
            _log($"Live2D: {files.Problem} She uses her sprites for now.");
            return;
        }
        if (!files.Model.Equals(s.Model, StringComparison.OrdinalIgnoreCase))
        {
            _log(s.Model.Length == 0 ? $"Live2D: found her model, {files.Model}." : $"Live2D: {s.Model} isn't there, so she uses {files.Model}.");
            s.Model = files.Model;   // Remembered, so the same model loads next time
            Save();
        }

        _live2d = Live2DView.Start(s, folder, files, _log, OnLive2DReady, OnLive2DFailed);
        _herLayer.Children.Insert(_herLayer.Children.IndexOf(_image) + 1, _live2d.Control);   // Over the sprite, under the textbox
        _live2d.SetEmotion(_emotion);
        _live2d.SetThinking(_thinking);
        ApplySize();
    }

    private void OnLive2DReady(Live2DView view)
    {
        if (view != _live2d || _image is null) return;
        _image.Visibility = Visibility.Hidden;   // Keeps its place, so the sprite can come back if Live2D stops
        view.SetMouth(_mouthFrame / 2.0);
        if (_window is { IsVisible: false }) view.Pause(true);
        ApplySize();   // Her picture takes the model's shape
    }

    // Called from inside Live2D's own callbacks: take it down a moment later
    private void OnLive2DFailed(Live2DView view, string message) => Post(() =>
    {
        if (view == _live2d) StopLive2D();
    });

    private void StopLive2D()
    {
        if (_live2d is null) return;
        _herLayer?.Children.Remove(_live2d.Control);
        _live2d.Dispose();
        _live2d = null;
        if (_image is not null) _image.Visibility = Visibility.Visible;
        ApplySize();
    }

    public void Dispose()
    {
        var dispatcher = _dispatcher;
        if (dispatcher is not null && !dispatcher.HasShutdownStarted)
        {
            try
            {
                dispatcher.Invoke(() =>
                {
                    if (_hotkeyWindow != IntPtr.Zero) UnregisterHotKey(_hotkeyWindow, ScreenHotkeyId);
                    SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
                    _clock?.Stop();
                    _labClock?.Stop();
                    EndGlitch();
                    RememberPosition();
                    Save();
                    _closing = true;
                    _loginDone.TrySetResult(false);   // Closing during the login
                    _live2d?.Dispose();
                    _live2d = null;
                    _loginWindow?.Close();
                    _fullWindow?.Close();
                    _overlayWindow?.Close();
                }, DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromSeconds(3));
            }
            catch (Exception ex) when (ex is TaskCanceledException or InvalidOperationException or TimeoutException)
            {
                // Window already gone
            }
            dispatcher.InvokeShutdown();
        }

        if (_uiThread.IsAlive) _uiThread.Join(TimeSpan.FromSeconds(3));
        _loginDone.TrySetResult(false);

        // Let the last settings write (window position) finish before the app exits
        try { _lastSave.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
        try { _lastLoginSave.Wait(TimeSpan.FromSeconds(2)); } catch (AggregateException) { }
        _ready.Dispose();
    }

    // ------------------------------------------------------------------------
    // UI thread: window
    // ------------------------------------------------------------------------

    private void Post(Action action)
    {
        var dispatcher = _dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted) return;
        dispatcher.BeginInvoke(action);
    }

    private void RunUiThread()
    {
        try
        {
            _dispatcher = Dispatcher.CurrentDispatcher;
            _dispatcher.UnhandledException += (_, e) =>
            {
                // A sprite problem must never take the chat down with it (what and where: AmadeusFullScreen.cs)
                ReportUiError(e.Exception);
                e.Handled = true;
            };

            BuildWindow();
            _ready.Set();
            Dispatcher.Run();
        }
        catch (Exception ex)
        {
            _log($"Sprite window error: {Describe(ex)}");
            WriteSessionLog($"Sprite window error, in full: {ex}");
            _window = null;
            _ready.Set();
        }
    }

    private string UiFolder()
    {
        string custom = _settings.Textbox.UiFolder?.Trim() ?? "";
        if (custom.Length > 0) return custom;
        string parent = Path.GetDirectoryName(Path.GetFullPath(_folder).TrimEnd('\\', '/')) ?? _folder;
        return Path.Combine(parent, "amadeus_ui");
    }

    private void BuildWindow()
    {
        string uiFolder = UiFolder();
        _font = GameFont.Load(Directory.Exists(uiFolder) ? uiFolder : null, _log);
        _art = GameMenuArt.Load(Directory.Exists(uiFolder) ? uiFolder : null, _log);
        if (!Directory.Exists(uiFolder))
            _log($"No amadeus_ui folder at {uiFolder}. The textbox uses a plain look and a Windows font.");

        _image = new Image
        {
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Bottom,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);

        _text = new VnTextView(_font)
        {
            Effect = new DropShadowEffect { Color = Colors.Black, ShadowDepth = 2, BlurRadius = 4, Opacity = 0.85 },
            PlateLeft = _art?.NamePlateLeft,     // The game's name plate under her lines
            PlateRight = _art?.NamePlateRight
        };
        _textbox = new Border
        {
            Background = LoadTextboxBrush(uiFolder),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = _text
        };
        // Click the textbox: show the whole page at once, or go to the next page / next line
        _textbox.MouseLeftButtonDown += (_, e) =>
        {
            Advance();
            FocusInput(activate: false);
            e.Handled = true;
        };

        _inputBar = BuildInputBar();

        var bottom = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center };
        bottom.Children.Add(_textbox);
        bottom.Children.Add(_inputBar);
        _bottomPanel = bottom;

        // Behind her in full screen: the game's Amadeus screen (hidden in her see-through window on the desktop)
        _backdrop = new FrameBackdrop { Visibility = Visibility.Collapsed };

        // Her sprite, and her Live2D picture over it once it's ready
        _herLayer = new Grid();
        _herLayer.Children.Add(_image);

        var root = new Grid();
        root.Children.Add(_backdrop);
        root.Children.Add(_herLayer);
        root.Children.Add(bottom);
        _root = root;

        _overlayWindow = new Window
        {
            Title = "Amadeus [Kurisu]",
            Icon = LoadAppIcon(),               // The Amadeus icon on her taskbar button and in Alt+Tab
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,          // Only Kurisu and the textbox are drawn; the rest is see-through
            Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = true,
            ShowActivated = _settings.Textbox.InputInWindow,   // Without the input line, leave the keyboard to the console
            Topmost = _settings.AlwaysOnTop,
            Content = root,
            WindowStartupLocation = WindowStartupLocation.Manual
        };
        _window = _overlayWindow;
        WireWindow(_overlayWindow, full: false);

        _clock = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
        _clock.Tick += (_, _) => Tick();

        SetEmotionOnUi("neutral");
        ApplySize();
        PlaceWindow();
        RegisterScreenHotkey();
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;   // Full screen follows screen changes

        // The Amadeus login screen first, when it's on (AmadeusLogin.cs); her window comes after it
        if (_login.Enabled) ShowLogin();
        else
        {
            _loginDone.TrySetResult(true);
            ShowStage(activate: true);
        }

        Save();   // Writes any new settings (textbox, speech, full screen) into an older sprite_settings.json
    }

    // Her window appears: full screen when it was last time, else on the desktop where she stood.
    // activate false: behind the login screen, which fades away over her.
    private void ShowStage(bool activate)
    {
        if (_overlayWindow is null) return;
        _stageShown = true;
        StartLive2D();   // When live2d.enabled: her model loads behind the textbox; the sprite shows until it's ready

        if (_settings.FullScreen.Enabled)
        {
            EnterFullScreen(activate);
            return;
        }

        ApplySize();
        _overlayWindow.ShowActivated = activate && _settings.Textbox.InputInWindow;
        _overlayWindow.Show();
        _overlayWindow.ShowActivated = _settings.Textbox.InputInWindow;
        IsVisible = true;
        if (activate) FocusInput(activate: true);
    }

    // Mouse and keys, the same on her desktop window and on full screen
    private void WireWindow(Window window, bool full)
    {
        // Desktop: drag her anywhere with the left mouse button. Full screen: a click reads on, like the game.
        window.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState != MouseButtonState.Pressed) return;
            if (full)
            {
                Advance();
                FocusInput(activate: false);
                return;
            }
            window.DragMove();   // Returns when the mouse button is released
            RememberPosition();
            Save();
            FocusInput(activate: false);
        };

        // Ctrl + mouse wheel resizes her, Shift + mouse wheel moves her down or up (full screen keeps its own sizes)
        window.MouseWheel += (_, e) =>
        {
            var keys = Keyboard.Modifiers;
            bool ctrl = (keys & ModifierKeys.Control) != 0, shift = (keys & ModifierKeys.Shift) != 0;
            if (!ctrl && !shift) return;
            int step = e.Delta > 0 ? 1 : -1;
            if (full)
            {
                var fs = _settings.FullScreen;
                if (ctrl) fs.HeightPercent = Math.Clamp(fs.HeightPercent + 5 * step, FullScreenSettings.MinHeightPercent, FullScreenSettings.MaxHeightPercent);
                else fs.LowerPercent = Math.Clamp(fs.LowerPercent - 2 * step, 0, MaxLowerPercent);
            }
            else if (ctrl)
            {
                _settings.HeightPercent = Math.Clamp(_settings.HeightPercent + 5 * step, 20, 100);
            }
            else   // Wheel down: she stands lower behind the textbox. Wheel up: higher.
            {
                _settings.LowerPercent = Math.Clamp(_settings.LowerPercent - 2 * step, 0, MaxLowerPercent);
            }
            ApplySize();
            Save();
        };
        window.Activated += (_, _) => FocusInput(activate: false);
        window.IsVisibleChanged += (_, _) => _live2d?.Pause(_window?.IsVisible != true);   // No drawing while she's hidden
        window.PreviewKeyDown += (_, e) => OnWindowKey(e, full);

        // Closing the window only hides it; /sprite show brings her back
        window.Closing += (_, e) =>
        {
            if (_closing) return;
            e.Cancel = true;
            window.Hide();
            IsVisible = false;
        };

        // Right-click: the game's system menu (BACKLOG, CONFIG, ...) when its art is in amadeus_ui, else the plain menu
        if (_art is { HasMenu: true })
        {
            window.MouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                OpenSystemMenu();
            };
            HookMenuKeys(window);
        }
        else
        {
            window.ContextMenu = BuildMenu();
        }
    }

    // amadeus.ico is built into the exe (see the csproj). Null (the plain Windows icon) if it's missing.
    private ImageSource? LoadAppIcon()
    {
        try
        {
            using Stream? stream = typeof(SpriteStage).Assembly.GetManifestResourceStream("Amadeus.app.ico");
            if (stream is null) return null;

            // Kept in memory: WPF reads the icon's frames later and picks the right size for the taskbar and title
            var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            bytes.Position = 0;
            var decoder = new IconBitmapDecoder(bytes, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            return decoder.Frames.OrderByDescending(f => f.PixelWidth).FirstOrDefault();
        }
        catch (Exception ex)   // Only an icon: never let it keep her window from opening
        {
            _log($"Could not load the app icon: {ex.Message}");
            return null;
        }
    }

    private Brush LoadTextboxBrush(string uiFolder)
    {
        // The "image" setting (sprite_settings.json, under "textbox"; default: the game's blue text window), then textbox.png
        var names = new List<string>();
        string chosen = (_settings.Textbox.BoxImage ?? "").Trim();
        if (chosen.Length > 0) names.Add(chosen);
        if (!names.Contains("textbox.png", StringComparer.OrdinalIgnoreCase)) names.Add("textbox.png");

        foreach (string name in names)
        {
            string path = Path.Combine(uiFolder, name);
            if (!File.Exists(path)) continue;
            try
            {
                var bitmap = GameFont.LoadBitmap(path);
                var brush = new ImageBrush(bitmap);
                if (bitmap.PixelHeight > 0 && (double)bitmap.PixelWidth / bitmap.PixelHeight >= 4.0)
                {
                    // A wide strip made for a full-width box (the game's own): keep its proportions, show its top edge
                    // and its right end with the clock drawing, and crop the rest
                    brush.Stretch = Stretch.UniformToFill;
                    brush.AlignmentX = AlignmentX.Right;
                    brush.AlignmentY = AlignmentY.Top;
                }
                else
                {
                    brush.Stretch = Stretch.Fill;
                }
                brush.Freeze();
                return brush;
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or FormatException or ArgumentException
                                           or UnauthorizedAccessException or InvalidOperationException)
            {
                _log($"Could not load {name}: {ex.Message}");
            }
        }

        // Plain dark see-through panel
        var plain = new LinearGradientBrush(Color.FromArgb(0xB4, 0x22, 0x20, 0x2A), Color.FromArgb(0xDC, 0x0E, 0x0E, 0x12), 90);
        plain.Freeze();
        return plain;
    }

    private Border BuildInputBar()
    {
        var uiFont = new FontFamily("Segoe UI, Yu Gothic UI, Meiryo");

        _input = new TextBox
        {
            Background = Brushes.Transparent,
            Foreground = Brushes.White,
            CaretBrush = Brushes.White,
            SelectionBrush = new SolidColorBrush(Color.FromRgb(0x5A, 0x8C, 0xC8)),
            BorderThickness = new Thickness(0),
            FontFamily = uiFont,
            FontSize = 16,
            VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(2, 0, 8, 0)
        };

        var placeholder = new TextBlock
        {
            Text = $"Talk to {_settings.Textbox.SpeakerName}...  (Enter to send, Enter on an empty line to let her go on)",
            Foreground = new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF)),
            FontFamily = uiFont,
            FontSize = 15,
            IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(5, 0, 0, 0)
        };
        _input.TextChanged += (_, _) =>
        {
            placeholder.Visibility = _input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _hasDraft = !string.IsNullOrWhiteSpace(_input.Text);
        };
        _input.PreviewKeyDown += OnInputKey;

        var prompt = new TextBlock
        {
            Text = "▶",
            Foreground = new SolidColorBrush(Color.FromRgb(0x8F, 0xC8, 0xFF)),
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(14, 0, 6, 0)
        };

        var field = new Grid();
        field.Children.Add(placeholder);
        field.Children.Add(_input);

        // Like a REC light: shown while she may glance at the screen
        _screenBadge = new TextBlock
        {
            Text = "● SCREEN",
            Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x6B)),
            FontFamily = uiFont,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 14, 0),
            ToolTip = "She can glance at your screen now and then. Ctrl+Alt+K or /screen off to pause.",
            Visibility = _screenOn ? Visibility.Visible : Visibility.Collapsed
        };

        // Her ears are always on and show nothing here (AmadeusSpriteMic.cs)
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(prompt, 0);
        Grid.SetColumn(field, 1);
        Grid.SetColumn(_screenBadge, 2);
        grid.Children.Add(prompt);
        grid.Children.Add(field);
        grid.Children.Add(_screenBadge);

        return new Border
        {
            Height = InputBarHeight,
            HorizontalAlignment = HorizontalAlignment.Center,
            Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x04, 0x0E, 0x24)),   // The blue textbox's navy
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, 0x9F, 0xC8, 0xFF)),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = grid
        };
    }

    private void OnInputKey(object sender, KeyEventArgs e)
    {
        if (_input is null) return;

        // A held Backspace or Esc that just closed the Backlog, CONFIG or the menu keeps repeating here:
        // ignore those repeats, so they don't eat (or clear) what you typed
        if (e.IsRepeat && e.Key is (Key.Back or Key.Escape) && e.Key != _lastKeyDownInInput)
        {
            e.Handled = true;
            return;
        }
        if (!e.IsRepeat) _lastKeyDownInInput = e.Key;

        switch (e.Key)
        {
            case Key.Enter:
                e.Handled = true;
                string text = _input.Text.Trim();
                if (text.Length == 0)
                {
                    // Like clicking the textbox; once everything is shown, it asks her to go on
                    if (!Advance() && !_thinking) RaiseContinue();
                    return;
                }
                _input.Clear();
                if (_history.Count == 0 || _history[^1] != text) _history.Add(text);
                if (_history.Count > 50) _history.RemoveAt(0);
                _historyIndex = _history.Count;
                RaiseInput(text);
                break;

            case Key.Up when _history.Count > 0:
                e.Handled = true;
                _historyIndex = Math.Max(0, _historyIndex - 1);
                _input.Text = _history[_historyIndex];
                _input.CaretIndex = _input.Text.Length;
                break;

            case Key.Down when _history.Count > 0:
                e.Handled = true;
                _historyIndex = Math.Min(_history.Count, _historyIndex + 1);
                _input.Text = _historyIndex < _history.Count ? _history[_historyIndex] : "";
                _input.CaretIndex = _input.Text.Length;
                break;

            case Key.Escape:
                e.Handled = true;
                _input.Clear();
                break;
        }
    }

    private void RaiseInput(string text)
    {
        try
        {
            InputSubmitted?.Invoke(text);
        }
        catch (Exception ex)
        {
            _log($"Could not send that line: {ex.Message}");
        }
    }

    private void RaiseContinue()
    {
        try
        {
            ContinueRequested?.Invoke();
        }
        catch (Exception ex)
        {
            _log($"Could not ask her to go on: {ex.Message}");
        }
    }

    private void RaiseScreenToggle()
    {
        try
        {
            ScreenWatchToggleRequested?.Invoke();
        }
        catch (Exception ex)
        {
            _log($"Could not switch screen glances: {ex.Message}");
        }
    }

    // A system-wide shortcut, so screen glances can be paused from any app
    private void RegisterScreenHotkey()
    {
        if (_overlayWindow is null) return;
        // On her desktop window, which exists even while she's full screen or behind the login (then it's just hidden)
        IntPtr handle = new WindowInteropHelper(_overlayWindow).EnsureHandle();
        var source = HwndSource.FromHwnd(handle);
        if (handle == IntPtr.Zero || source is null) return;

        source.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (msg == WmHotkey && wParam.ToInt32() == ScreenHotkeyId)
            {
                handled = true;
                RaiseScreenToggle();
            }
            return IntPtr.Zero;
        });

        if (RegisterHotKey(handle, ScreenHotkeyId, ModAlt | ModControl | ModNoRepeat, VkK))
            _hotkeyWindow = handle;
        else
            _log("Ctrl+Alt+K is already used by another app, so it can't pause screen glances. Use /screen off or the right-click menu.");
    }

    private void FocusInput(bool activate)
    {
        if (_window is null || _input is null || !_settings.Textbox.InputInWindow || !_window.IsVisible) return;
        if (activate) _window.Activate();
        if (_window.IsActive) Keyboard.Focus(_input);
    }

    private ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();

        MenuItem Item(string header, Action onClick)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => onClick();
            return item;
        }

        menu.Items.Add(Item("Close up", () => SetDistance("L")));
        menu.Items.Add(Item("Waist up", () => SetDistance("M")));
        menu.Items.Add(Item("Full body", () => SetDistance("S")));
        menu.Items.Add(new Separator());

        var textbox = new MenuItem { Header = "Textbox", IsCheckable = true };
        textbox.Click += (_, _) => SetTextboxEnabled(textbox.IsChecked);
        menu.Items.Add(textbox);

        var input = new MenuItem { Header = "Type here (input line)", IsCheckable = true };
        input.Click += (_, _) => SetInputInWindow(input.IsChecked);
        menu.Items.Add(input);

        var top = new MenuItem { Header = "Always on top", IsCheckable = true };
        top.Click += (_, _) => SetAlwaysOnTop(top.IsChecked);
        menu.Items.Add(top);

        var full = new MenuItem { Header = "Full screen (F11)", IsCheckable = true };
        full.Click += (_, _) =>
        {
            if (full.IsChecked != _fullScreen) ToggleFullScreen();   // Like F11: for the session
        };
        menu.Items.Add(full);

        var screen = new MenuItem { Header = "Let her glance at my screen (Ctrl+Alt+K)", IsCheckable = true };
        screen.Click += (_, _) => RaiseScreenToggle();
        menu.Items.Add(screen);

        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Hide (type /sprite show to bring her back)", () => SetVisible(false)));
        menu.Items.Add(Item("Exit Amadeus", () => RaiseInput("/exit")));

        // Settings can also change through /sprite commands, so refresh the ticks every time it opens
        menu.Opened += (_, _) =>
        {
            textbox.IsChecked = _settings.Textbox.Enabled;
            input.IsChecked = _settings.Textbox.InputInWindow;
            top.IsChecked = _settings.AlwaysOnTop;
            full.IsChecked = _fullScreen;
            screen.IsChecked = _screenOn;
        };
        return menu;
    }

    // ------------------------------------------------------------------------
    // UI thread: speaking (textbox typewriter + mouth)
    // ------------------------------------------------------------------------

    private void Enqueue(SpokenLine line)
    {
        bool finished = _line is null || _line.Instant || (_pageDone && !_line.HasMorePages && !VoiceHolds(_line));
        if (finished)
        {
            StartLine(line);
            return;
        }

        _queue.Enqueue(line);
        while (_queue.Count > MaxQueuedLines) _queue.Dequeue();
        EnsureClock();
    }

    private void StartLine(SpokenLine line)
    {
        if (!line.Instant)
        {
            _thinking = false;
            _live2d?.SetThinking(false);
            if (line.Emotion is not null) SetEmotionOnUi(line.Emotion);

            // Her voice for this line starts (as soon as it's ready); a new spoken line without one cuts the old voice
            if (line.VoiceId != 0) _voice?.Play(line.VoiceId);
            else if (!line.Narration) _voice?.StopAll();
        }
        line.StartedAt = DateTime.UtcNow;
        LayOutLine(line);
    }

    // Wraps the line for the textbox as it is now and shows its first page.
    // Also used when the textbox changes size: her voice and her face stay as they are.
    private void LayOutLine(SpokenLine line)
    {
        string text = DisplayText(line.Text, line.Narration);

        var tb = _settings.Textbox;
        var lines = _font is not null && _text is not null
            ? VnLayout.Wrap(text, _font, _text.TextScale, TextAreaWidth())
            : new List<VnLine>();
        var pages = VnLayout.Paginate(lines, Math.Clamp(tb.LinesPerPage, 1, 8));

        line.Pages = pages;
        line.Page = line.Instant ? pages.Count - 1 : 0;   // A long message of theirs: show its end
        _line = line;
        StartPage();
    }

    private void StartPage()
    {
        if (_line is null) return;
        var page = _line.Pages[_line.Page];

        _units.Clear();
        _lineEnds.Clear();
        foreach (var l in page)
        {
            _units.AddRange(l.Units);
            if (_units.Count > 0) _lineEnds.Add(_units.Count - 1);
        }

        var now = DateTime.UtcNow;
        _shown = _line.Instant ? _units.Count : 0;
        _pageDone = _line.Instant || _units.Count == 0;
        _pageDoneAt = now;
        _mouthRests = false;
        _nextUnitAt = now;
        _indicatorEpoch = now;

        if (_text is not null) _text.TextOpacity = _line.Narration ? 0.65 : 1.0;
        _text?.SetPage(_line.Speaker, page, _shown);
        EnsureClock();
    }

    // Spoken lines are in quotes, like the game's script; her actions (narration) are not
    private static string DisplayText(string raw, bool narration)
    {
        string text = VnLayout.Prettify(raw);
        if (!narration && text.Length > 0 && text[0] is not ('“' or '"' or '「' or '『' or '('))
            text = $"“{text}”";
        return text;
    }

    private void NextPage()
    {
        if (_line is null || !_line.HasMorePages) return;
        _line.Page++;
        StartPage();
    }

    /// <summary>Click / Enter: finish the page now, or turn to the next page or line. False when nothing was left to show.</summary>
    private bool Advance()
    {
        if (_line is null) return false;

        if (!_pageDone)
        {
            _shown = _units.Count;
            _pageDone = true;
            _pageDoneAt = DateTime.UtcNow;
            _mouthRests = false;
            _text?.SetVisibleCount(_shown);
        }
        else if (_line.HasMorePages)
        {
            NextPage();
        }
        else if (_queue.Count > 0)
        {
            StartLine(_queue.Dequeue());
        }
        else
        {
            return false;
        }

        EnsureClock();
        return true;
    }

    private void EnsureClock()
    {
        if (_clock is null || _clock.IsEnabled) return;
        _nextMouthAt = DateTime.UtcNow;
        _clock.Start();
    }

    private void Tick()
    {
        var now = DateTime.UtcNow;
        var speech = _settings.Speech.Clamped();
        bool boxShown = _settings.Textbox.Enabled && _window is { IsVisible: true };

        // 1. Typewriter (it waits a little for her voice, so the text and the voice start together)
        bool waitingForVoice = _line is not null && !_pageDone && _line.Page == 0 && _shown == 0 && VoiceStarting(_line, now);
        if (waitingForVoice)
        {
            _nextUnitAt = now;
        }
        else if (_line is not null && !_pageDone)
        {
            while (_shown < _units.Count && now >= _nextUnitAt)
            {
                _shown++;
                if (_shown >= _units.Count)
                {
                    _pageDone = true;
                    _pageDoneAt = now;
                    _mouthRests = false;
                    break;
                }

                var (ms, rests) = SpeechTiming.After(_units, _lineEnds, _shown - 1, speech);
                if (_line.Narration) ms = Math.Max(5, ms / 2);   // Narration reads quicker than speech
                _mouthRests = rests;
                _nextUnitAt = _nextUnitAt.AddMilliseconds(ms);
                if (_nextUnitAt < now.AddMilliseconds(-200)) _nextUnitAt = now;   // Don't race to catch up after a stall
            }
            _text?.SetVisibleCount(_shown);
        }
        else if (_line is not null)
        {
            // 2. Page finished: turn the page, or move on to her next line
            double waited = (now - _pageDoneAt).TotalMilliseconds;
            if (_line.HasMorePages)
            {
                int readMs = (int)(Math.Clamp(1000 + 35 * _units.Count, 1500, 7000) * AutoPace);
                if (!boxShown ? waited >= 250 : _settings.Textbox.AutoAdvance && waited >= readMs)
                    NextPage();
            }
            else if (_queue.Count > 0 && !VoiceHolds(_line))
            {
                // She finishes saying it first. Then her action follows almost at once; her next line waits a reading pause
                if (_voice is not null && _line.VoiceId != 0 && _voice.FinishedAt(_line.VoiceId) is var spokeUntil && spokeUntil > _pageDoneAt)
                    waited = (now - spokeUntil).TotalMilliseconds + 400;   // The voice already gave time to read
                int holdMs = _queue.Peek().Narration ? 350 : (int)(Math.Clamp(800 + 20 * _units.Count, 1200, 4000) * AutoPace);
                if (!boxShown || waited >= holdMs)
                    StartLine(_queue.Dequeue());
            }
        }

        // 3. Mouth: follows her voice when she has one (closed in its pauses and at sentence ends).
        //    Without a voice it moves while characters appear and closes at full stops, commas and the end.
        bool talking;
        var voiceNow = _line is { Instant: false, Narration: false } && _voice is not null && _line.VoiceId != 0
            ? _voice.Status(_line.VoiceId) : VoiceStatus.None;
        if (voiceNow == VoiceStatus.Playing)
            talking = _voice!.IsVoicedNow(_line!.VoiceId);
        else if (voiceNow is VoiceStatus.Done or VoiceStatus.Waiting)
            talking = false;   // Her voice is over, or still on its way: her lips move only with it
        else
            talking = _line is { Instant: false, Narration: false } && !_pageDone && !_mouthRests;
        if (now >= _nextMouthAt)
        {
            _nextMouthAt = now.AddMilliseconds(speech.MouthFrameMs);
            int before = _mouthFrame;
            if (talking)
            {
                _mouthFrame += _mouthStep;
                if (_mouthFrame >= 2) { _mouthFrame = 2; _mouthStep = -1; }
                else if (_mouthFrame <= 0) { _mouthFrame = 0; _mouthStep = 1; }
            }
            else if (_mouthFrame > 0)
            {
                _mouthFrame--;
                _mouthStep = _mouthFrame == 0 ? 1 : -1;
            }
            if (_mouthFrame != before) Render(_mouthFrame);
        }

        // 4. "..." while thinking (or while her voice is on its way), ▼ when there's more to read
        var indicator = _thinking || waitingForVoice
            ? VnTextView.IndicatorKind.Thinking
            : _line is not null && _pageDone && (_line.HasMorePages || _queue.Count > 0)
                ? VnTextView.IndicatorKind.Next
                : VnTextView.IndicatorKind.None;
        int phase = (int)((now - _indicatorEpoch).TotalMilliseconds / (indicator == VnTextView.IndicatorKind.Thinking ? 400 : 500));
        _text?.SetIndicator(indicator, phase);

        // Still saying something (typing, more pages or lines to come): she won't start anything new until it's done
        _speaking = _window is { IsVisible: true } &&
                    (_queue.Count > 0 || (_line is { Instant: false } && (!_pageDone || _line.HasMorePages || VoiceHolds(_line))));

        // Nothing left to animate: stop ticking until the next line
        bool idle = !_thinking && indicator == VnTextView.IndicatorKind.None && _mouthFrame == 0
                    && (_line is null || (_pageDone && !VoiceHolds(_line))) && _queue.Count == 0;
        if (idle) _clock?.Stop();
    }

    // Her voice for this line is still to come (and not too late to wait for): the typewriter holds
    private bool VoiceStarting(SpokenLine line, DateTime now)
    {
        if (_voice is null || line.VoiceId == 0 || line.Instant || line.Narration) return false;
        if (_voice.Status(line.VoiceId) != VoiceStatus.Waiting) return false;
        double waited = (now - line.StartedAt).TotalMilliseconds;
        double limit = Math.Clamp(_voice.Settings.WaitForVoiceMs, 0, 60000);
        // Her voice is clearly going to take much longer than that: the text goes ahead now
        double expected = _voice.ExpectedWaitSeconds(line.VoiceId);
        if (expected >= 0 && waited + expected * 1000 > limit + 3000) return false;
        return waited < limit;
    }

    // She's still saying this line (or her voice is about to come): her next line waits.
    // A voice that's very late is given up on, so a slow PC can't hold her up for ever.
    private bool VoiceHolds(SpokenLine? line)
    {
        if (line is null || _voice is null || line.VoiceId == 0) return false;
        var status = _voice.Status(line.VoiceId);
        if (status == VoiceStatus.Playing) return true;
        if (status != VoiceStatus.Waiting) return false;
        double limit = 2.0 * Math.Clamp(_voice.Settings.WaitForVoiceMs, 1000, 60000) + 10000;
        return (DateTime.UtcNow - line.StartedAt).TotalMilliseconds < limit;
    }

    // CONFIG > AUTOMODE SPEED: how long a page or line stays before auto mode moves on (2x at slow ... 0.5x at fast)
    private double AutoPace => Math.Pow(2.0, (50 - Math.Clamp(_settings.Textbox.AutoSpeed, 0, 100)) / 50.0);

    private double TextAreaWidth()
    {
        var pad = _text?.Padding ?? new Thickness(36, 12, 36, 14);
        return Math.Max(100, _boxWidth - pad.Left - pad.Right);
    }

    // ------------------------------------------------------------------------
    // UI thread: sprite images and layout
    // ------------------------------------------------------------------------

    private void SetEmotionOnUi(string emotion)
    {
        string key = (emotion ?? "").Trim().ToLowerInvariant();
        if (!_settings.Emotions.TryGetValue(key, out var options) || options.Count == 0)
        {
            key = "neutral";
            if (!_settings.Emotions.TryGetValue(key, out options) || options.Count == 0)
                options = new List<string> { "D0" };
        }

        // Same emotion as before: keep the same face instead of flickering between variants
        if (key != _emotion || !options.Contains(_expression, StringComparer.OrdinalIgnoreCase))
        {
            _emotion = key;
            _expression = options[_random.Next(options.Count)];
        }

        _live2d?.SetEmotion(key);
        Render(_mouthFrame);
    }

    private void Render(int frame)
    {
        // Live2D: closed / half open / open -> 0, 0.5, 1 (the player eases between them)
        if (_live2d is { IsReady: true }) _live2d.SetMouth(frame / 2.0);

        if (_image is null) return;
        var bitmap = LoadFrame(_expression, frame) ?? LoadFrame(_expression, 0);
        if (bitmap is not null) _image.Source = bitmap;
    }

    // "D6" + frame 1 -> <folder>\CRS_JMD\CRS_JMD_7.png. A single-image pose ("F") -> CRS_JMF_.png
    private BitmapSource? LoadFrame(string expression, int frame)
    {
        if (string.IsNullOrWhiteSpace(expression)) return null;

        string pose = new string(expression.TakeWhile(char.IsLetter).ToArray()).ToUpperInvariant();
        string number = expression[pose.Length..];
        if (pose.Length == 0) return null;

        string set = $"{_settings.FilePrefix}{_settings.Distance.Trim().ToUpperInvariant()}{pose}";
        string dir = Path.Combine(_folder, set);

        string path = int.TryParse(number, out int baseIndex)
            ? Path.Combine(dir, $"{set}_{baseIndex + frame}.png")
            : Path.Combine(dir, $"{set}_.png");

        if (!File.Exists(path)) return null;
        if (_cache.TryGetValue(path, out var cached)) return cached;

        try
        {
            var bitmap = GameFont.LoadBitmap(path);
            if (_cache.Count >= MaxCachedImages) _cache.Clear();
            _cache[path] = bitmap;
            return bitmap;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException or ArgumentException)
        {
            _log($"Could not load sprite {Path.GetFileName(path)}: {ex.Message}");
            return null;
        }
    }

    private void ApplySize()
    {
        if (_window is null || _image is null || _textbox is null || _inputBar is null || _text is null || _font is null) return;

        double oldWrap = TextAreaWidth();
        double oldScale = _text.TextScale;

        if (_fullScreen) ApplyFullScreenSize();
        else ApplyOverlaySize();

        _text.InvalidateMeasure();
        _text.InvalidateVisual();
        Render(_mouthFrame);

        // Re-wrap what's on screen if the room for the text or its size changed
        if (_line is not null && (Math.Abs(oldWrap - TextAreaWidth()) > 0.5 || Math.Abs(oldScale - _text.TextScale) > 1e-6))
        {
            var line = _line;
            LayOutLine(line);
            if (!line.Instant) Advance();   // Don't retype it from the start
        }
    }

    // Her see-through window on the desktop: just big enough for her, the textbox and the input line
    private void ApplyOverlaySize()
    {
        if (_overlayWindow is null || _image is null || _textbox is null || _inputBar is null || _text is null || _font is null) return;

        var area = SystemParameters.WorkArea;
        var tb = _settings.Textbox;
        bool boxOn = tb.Enabled;
        bool inputOn = tb.InputInWindow;
        double inputHeight = inputOn ? InputBarHeight : 0;

        // Her size
        double spriteHeight = area.Height * Math.Clamp(_settings.HeightPercent, 20, 100) / 100.0;
        spriteHeight = Math.Min(spriteHeight, area.Height - inputHeight);
        double live2dView = _settings.Live2D.ViewFor(_settings.Distance);   // Live2D: how much of her shows at this distance
        double spriteWidth = spriteHeight * HerAspect(live2dView);

        // Textbox size: the text keeps its size when she is resized
        _boxWidth = Math.Clamp(area.Width * Math.Clamp(tb.WidthPercent, 15, 100) / 100.0, Math.Min(320, area.Width), area.Width);
        _text.TextScale = Math.Clamp(tb.TextSize, 10, 72) / _font.CellHeight;
        _text.NameScale = _text.TextScale * 0.64;   // The name under the text is smaller, like the game's
        _text.Padding = new Thickness(36, 12, 36, 14);

        _textbox.Visibility = boxOn ? Visibility.Visible : Visibility.Collapsed;
        _textbox.Width = _boxWidth;
        _textbox.Height = _text.HeightFor(Math.Clamp(tb.LinesPerPage, 1, 8));

        _inputBar.Visibility = inputOn ? Visibility.Visible : Visibility.Collapsed;
        _inputBar.Width = boxOn ? _boxWidth : Math.Max(spriteWidth, Math.Min(420, area.Width));
        if (_bottomPanel is not null) _bottomPanel.Margin = new Thickness(0);

        // The textbox overlaps her lower half, like the game, and she stands lowerPercent of her height lower behind it.
        // What would be below the window is cut off. She never goes so low that the window is shorter than the textbox.
        double boxHeight = boxOn ? _textbox.Height : 0;
        double lower = boxOn ? spriteHeight * Math.Clamp(_settings.LowerPercent, 0, MaxLowerPercent) / 100.0 : 0;
        lower = Math.Min(lower, Math.Max(0, spriteHeight - boxHeight));

        PlaceHer(new Thickness(0, 0, 0, inputHeight - lower), HorizontalAlignment.Center, VerticalAlignment.Bottom,
            spriteWidth, spriteHeight, live2dView);
        if (_herLayer is not null) _herLayer.Clip = null;

        double width = spriteWidth;
        if (boxOn) width = Math.Max(width, _boxWidth);
        if (inputOn) width = Math.Max(width, _inputBar.Width);
        double height = Math.Max(spriteHeight - lower, boxHeight) + inputHeight;
        _shorterBy = spriteHeight + inputHeight - height;

        // Keep her bottom-centre where it was when the size changes
        var window = _overlayWindow;
        bool placed = window.IsLoaded;
        double centre = placed ? window.Left + window.ActualWidth / 2 : 0;
        double bottom = placed ? window.Top + window.ActualHeight : 0;
        window.Width = width;
        window.Height = height;
        if (placed)
        {
            window.Left = centre - width / 2;
            window.Top = bottom - height;
        }
    }

    private void PlaceWindow()
    {
        var window = _overlayWindow;
        if (window is null) return;

        var area = SystemParameters.WorkArea;
        double left = _settings.WindowLeft ?? area.Right - window.Width - 20;
        double top = _settings.WindowBottom is { } bottom ? bottom - window.Height
            : _settings.WindowTop is { } oldTop ? oldTop + _shorterBy   // Saved before windowBottom existed: keep the textbox where it was
            : area.Bottom - window.Height;

        // Keep the whole window on the screens that exist now (e.g. after unplugging a monitor or a size change)
        double minLeft = SystemParameters.VirtualScreenLeft;
        double minTop = SystemParameters.VirtualScreenTop;
        double maxLeft = Math.Max(minLeft, minLeft + SystemParameters.VirtualScreenWidth - window.Width);
        double maxTop = Math.Max(minTop, minTop + SystemParameters.VirtualScreenHeight - window.Height);

        window.Left = Math.Clamp(left, minLeft, maxLeft);
        window.Top = Math.Clamp(top, minTop, maxTop);
    }

    // Where she stands on the desktop (her see-through window; full screen doesn't move it)
    private void RememberPosition()
    {
        var window = _overlayWindow;
        if (window is null || double.IsNaN(window.Left) || double.IsNaN(window.Top)) return;
        _settings.WindowLeft = Math.Round(window.Left);
        _settings.WindowTop = Math.Round(window.Top);
        double height = window.ActualHeight > 0 ? window.ActualHeight : window.Height;
        if (!double.IsNaN(height)) _settings.WindowBottom = Math.Round(window.Top + height);
    }

    private void Save()
    {
        // Copy, so the file write never sees a half-changed object
        SpriteSettings copy;
        try
        {
            string json = JsonSerializer.Serialize(_settings, AtomicJsonStore.JsonOptions);
            copy = JsonSerializer.Deserialize<SpriteSettings>(json, AtomicJsonStore.JsonOptions) ?? _settings;
        }
        catch (JsonException)
        {
            return;
        }

        var previous = _lastSave;
        _lastSave = SaveAsync(previous, copy);
    }

    private async Task SaveAsync(Task previous, SpriteSettings copy)
    {
        try
        {
            await previous;   // Saves land in order
            await AtomicJsonStore.SaveAsync(_settingsPath, copy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log($"Could not save sprite settings: {ex.Message}");
        }
    }

    // ------------------------------------------------------------------------
    // Win32 (global hotkey)
    // ------------------------------------------------------------------------

    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModNoRepeat = 0x4000;
    private const uint VkK = 0x4B;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint key);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
