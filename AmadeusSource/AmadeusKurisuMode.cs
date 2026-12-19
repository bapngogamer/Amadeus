using System.Text;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace AmadeusStandalone;

// ============================================================================
// Kurisu mode: a secret line typed (or said) to her switches Amadeus off. The screen glitches (tearing, a dark
// red/blue split, scrambled binary, the name scrambling; never a white flash), and on the other side it isn't
// Amadeus any more: it's Makise Kurisu herself, in the Future Gadget Lab, with her own memory. The same line (or
// returnLine) brings Amadeus back the same way.
//
// kurisu_mode.json in the data folder holds the lines and the look. The lab pictures are the user's own files from
// the game, in amadeus_ui\backgrounds (BG01* = the window/TV side, BG02* = the sofa/whiteboard side; A = day,
// E = evening, N = night). Keep them on this PC, never share them.
// ============================================================================

/// <summary>kurisu_mode.json: the secret line and what Kurisu mode looks and sounds like.</summary>
public sealed class KurisuModeSettings
{
    public const string FileName = "kurisu_mode.json";

    /// <summary>Typed (or said) as a whole line, it switches to Kurisu mode. Case, spaces and punctuation don't matter.</summary>
    [JsonPropertyName("secretLine")] public string SecretLine { get; set; } = "El Psy Kongroo";

    /// <summary>The line that switches back to Amadeus. Empty = the secret line again.</summary>
    [JsonPropertyName("returnLine")] public string ReturnLine { get; set; } = "";

    [JsonPropertyName("title")] public string Title { get; set; } = "Kurisu";            // Her window's title bar
    [JsonPropertyName("namePlate")] public string NamePlate { get; set; } = "Kurisu";    // Under her lines

    /// <summary>"auto" = the lab by the time of day (backgroundDay / Evening / Night), or one picture's file name.</summary>
    [JsonPropertyName("background")] public string Background { get; set; } = "auto";
    [JsonPropertyName("backgroundDay")] public string BackgroundDay { get; set; } = "BG01A.png";
    [JsonPropertyName("backgroundEvening")] public string BackgroundEvening { get; set; } = "BG01E.png";
    [JsonPropertyName("backgroundNight")] public string BackgroundNight { get; set; } = "BG01N.png";
    [JsonPropertyName("dayFrom")] public int DayFrom { get; set; } = 6;            // Hours, 0-23
    [JsonPropertyName("eveningFrom")] public int EveningFrom { get; set; } = 17;
    [JsonPropertyName("nightFrom")] public int NightFrom { get; set; } = 19;

    /// <summary>Her height in the lab, % of the screen (0 = the same as on the Amadeus screen).</summary>
    [JsonPropertyName("heightPercent")] public int HeightPercent { get; set; } = 0;

    /// <summary>The lab is shown full screen: on her desktop window, the switch goes full screen (and back after).</summary>
    [JsonPropertyName("fullScreen")] public bool FullScreen { get; set; } = true;

    [JsonPropertyName("voice")] public string Voice { get; set; } = "kurisu";            // /voice speaker name
    [JsonPropertyName("voicePreset")] public string VoicePreset { get; set; } = "clean"; // No Amadeus filter on a real voice

    [JsonPropertyName("glitch")] public bool Glitch { get; set; } = true;
    [JsonPropertyName("glitchMs")] public int GlitchMs { get; set; } = 1800;

    /// <summary>She says something after the switch (in the lab, or as Amadeus coming back).</summary>
    [JsonPropertyName("greet")] public bool Greet { get; set; } = true;

    /// <summary>Kurisu's own memory, separate from Amadeus's (a folder in the data folder).</summary>
    [JsonPropertyName("memoryFolder")] public string MemoryFolder { get; set; } = "kurisu_mode";

    // Set while Kurisu mode is on: Amadeus's voice and filter, put back when she returns (or at the next start)
    [JsonPropertyName("restoreVoice")] public string RestoreVoice { get; set; } = "";
    [JsonPropertyName("restorePreset")] public string RestorePreset { get; set; } = "";

    public static string PathIn(string dataDir) => Path.Combine(dataDir, FileName);

    public static async Task<KurisuModeSettings> LoadAsync(string dataDir, CancellationToken ct = default)
    {
        var s = await AtomicJsonStore.LoadOrCreateAsync(PathIn(dataDir), () => new KurisuModeSettings(), ct);
        s.Normalize();
        await AtomicJsonStore.SaveAsync(PathIn(dataDir), s, ct);   // Writes any new settings into an older file
        return s;
    }

    public Task SaveAsync(string dataDir, CancellationToken ct = default) => AtomicJsonStore.SaveAsync(PathIn(dataDir), this, ct);

    public void Normalize()
    {
        SecretLine = (SecretLine ?? "").Trim();
        if (Canon(SecretLine).Length == 0) SecretLine = "El Psy Kongroo";
        ReturnLine = (ReturnLine ?? "").Trim();
        Title = (Title ?? "").Trim();
        NamePlate = (NamePlate ?? "").Trim();
        Background = string.IsNullOrWhiteSpace(Background) ? "auto" : Background.Trim();
        BackgroundDay = (BackgroundDay ?? "").Trim();
        BackgroundEvening = (BackgroundEvening ?? "").Trim();
        BackgroundNight = (BackgroundNight ?? "").Trim();
        DayFrom = Math.Clamp(DayFrom, 0, 23);
        EveningFrom = Math.Clamp(EveningFrom, 0, 23);
        NightFrom = Math.Clamp(NightFrom, 0, 23);
        HeightPercent = HeightPercent <= 0 ? 0 : Math.Clamp(HeightPercent, FullScreenSettings.MinHeightPercent, FullScreenSettings.MaxHeightPercent);
        Voice = (Voice ?? "").Trim();
        VoicePreset = (VoicePreset ?? "").Trim();
        GlitchMs = Math.Clamp(GlitchMs, 400, 6000);
        MemoryFolder = string.IsNullOrWhiteSpace(MemoryFolder) || MemoryFolder.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            ? "kurisu_mode"
            : MemoryFolder.Trim();
        RestoreVoice ??= "";
        RestorePreset ??= "";
    }

    /// <summary>The line that switches to Kurisu mode.</summary>
    public bool IsSecretLine(string text) => Same(text, SecretLine);

    /// <summary>The line that switches back to Amadeus (the secret line again when returnLine is empty).</summary>
    public bool IsReturnLine(string text) => Same(text, ReturnLine.Length > 0 ? ReturnLine : SecretLine);

    private static bool Same(string text, string line)
    {
        string a = Canon(text), b = Canon(line);
        return a.Length > 0 && a == b;
    }

    // Whole line, any case, spaces and punctuation ignored; "c"/"k" and doubled letters count as the same, so
    // "El Psy Kongroo", "el psy congroo!" and "ElPsyCongro" all match
    internal static string Canon(string? text)
    {
        var sb = new StringBuilder();
        foreach (char raw in (text ?? "").Normalize(NormalizationForm.FormKC))
        {
            if (!char.IsLetterOrDigit(raw)) continue;
            char c = char.ToLowerInvariant(raw);
            if (c == 'c') c = 'k';
            if (sb.Length > 0 && sb[^1] == c) continue;
            sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>The lab picture for this hour (background "auto"), or the one picture chosen.</summary>
    public string PictureFor(DateTime local)
    {
        if (!Background.Equals("auto", StringComparison.OrdinalIgnoreCase)) return Background;
        int h = local.Hour;
        bool InRange(int from, int to) => from <= to ? h >= from && h < to : h >= from || h < to;
        if (InRange(DayFrom, EveningFrom)) return BackgroundDay;
        if (InRange(EveningFrom, NightFrom)) return BackgroundEvening;
        return BackgroundNight;
    }

    public KurisuModeSettings Copy() => (KurisuModeSettings)MemberwiseClone();
}

// ============================================================================
// Her window: the look of each mode, and the glitch between them
// ============================================================================
public sealed partial class SpriteStage
{
    private const string AmadeusTitle = "Amadeus [Kurisu]";

    private KurisuModeSettings? _kurisuLook;   // Kurisu mode's look while it's on (null = Amadeus)
    private string? _labPicture;               // F9 in Kurisu mode: another lab picture, for this visit
    private DispatcherTimer? _labClock;        // Day, evening and night in the lab
    private bool _kurisuWentFull;              // Kurisu mode went full screen by itself, so leaving it goes back
    private GlitchRun? _glitch;

    /// <summary>True while Kurisu mode's look is on.</summary>
    public bool KurisuMode => _kurisuLook is not null;

    // The name under her lines: Kurisu mode's, else the textbox setting
    private string CurrentSpeaker =>
        _kurisuLook is { NamePlate.Length: > 0 } look ? look.NamePlate : _settings.Textbox.SpeakerName;

    /// <summary>
    /// Switches her window to Kurisu mode's look (look = its settings) or back to Amadeus (null), through the glitch
    /// when it's on. Completes when the glitch is over. Safe to call from any thread.
    /// </summary>
    public Task SwitchLookAsync(KurisuModeSettings? look)
    {
        var dispatcher = _dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted) return Task.CompletedTask;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var copy = look?.Copy();
        dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                BeginSwitch(copy, done);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                ReportUiError(ex);
                EndGlitch();
                try { ApplyLook(copy); } catch (Exception again) when (again is not OutOfMemoryException) { ReportUiError(again); }
                done.TrySetResult();
            }
        }));
        return done.Task;
    }

    /// <summary>Kurisu mode's settings changed (/secret): her look in the lab follows at once, without the glitch.</summary>
    public void RefreshKurisuLook(KurisuModeSettings look)
    {
        var copy = look.Copy();
        Post(() =>
        {
            if (_kurisuLook is null || _glitch is not null) return;
            ApplyLook(copy);
        });
    }

    private void BeginSwitch(KurisuModeSettings? look, TaskCompletionSource done)
    {
        // A switch while one is still glitching: that one lands at once
        if (_glitch is { } running)
        {
            if (!running.Swapped) ApplyLook(running.Look);
            EndGlitch();
            running.Done.TrySetResult();
        }

        // Her voice and her waiting lines belong to the other side
        _queue.Clear();
        _voice?.StopAll();

        bool entering = look is not null;
        bool glitch = (look ?? _kurisuLook)?.Glitch ?? true;
        int ms = (look ?? _kurisuLook)?.GlitchMs ?? 1800;

        // The lab is a full-screen place: from her desktop window, the screen goes full first
        if (entering && look!.FullScreen && !_fullScreen && _stageShown && !LoginPending)
        {
            EnterFullScreen(activate: true);
            _kurisuWentFull = true;
        }

        if (!glitch || !_stageShown || LoginPending || _root is null || _window is not { IsVisible: true }
            || _window.WindowState == WindowState.Minimized)
        {
            ApplyLook(look);
            if (!entering) LeaveFullIfWeWent();
            done.TrySetResult();
            return;
        }

        _root.UpdateLayout();
        var run = new GlitchRun(this, look, done, ms);
        if (!run.Start())
        {
            ApplyLook(look);
            if (!entering) LeaveFullIfWeWent();
            done.TrySetResult();
            return;
        }
        _glitch = run;
    }

    private void LeaveFullIfWeWent()
    {
        if (!_kurisuWentFull) return;
        _kurisuWentFull = false;
        if (_fullScreen && !_settings.FullScreen.Enabled) ExitFullScreen();
    }

    // The look of the mode, at once: title, name plate, Live2D or sprites, the lab or the Amadeus screen
    private void ApplyLook(KurisuModeSettings? look)
    {
        _kurisuLook = look;
        _labPicture = null;

        string title = look is { Title.Length: > 0 } ? look.Title : AmadeusTitle;
        if (_overlayWindow is not null) _overlayWindow.Title = title;
        if (_fullWindow is not null) _fullWindow.Title = title;
        if (_fullTitleText is not null && _fullWindow is not null) ShowTitle(_fullTitleText, _fullWindow);

        if (look is not null)
        {
            StopLive2D();   // Live2D is Amadeus's; in the lab she's herself, in her sprites
            _labClock ??= MakeLabClock();
            _labClock.Start();
        }
        else
        {
            _labClock?.Stop();
            StartLive2D();   // Amadeus's model again, when live2d.enabled (her sprite shows until it's loaded)
        }

        _backdropKey = null;
        if (_fullScreen) LoadBackdrop();
        if (_line is null && _text is not null) _text.SetPage(CurrentSpeaker, new List<VnLine>(), 0);
        ApplySize();
        QueueLiveCodeUpdate();   // The live code runs only on the Amadeus screen
        WriteSessionLog(look is null ? "Kurisu mode: off (Amadeus)." : $"Kurisu mode: on ({LabPictureNow()}).");
    }

    private DispatcherTimer MakeLabClock()
    {
        var clock = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(1) };
        clock.Tick += (_, _) =>
        {
            if (_kurisuLook is null || !_fullScreen || _glitch is not null) return;
            if (LoadLabBackdrop()) ApplySize();   // Evening came, or night
        };
        return clock;
    }

    private string LabPictureNow() => _labPicture ?? _kurisuLook?.PictureFor(DateTime.Now) ?? "";

    // The lab behind her (from LoadBackdrop). True when the picture changed.
    private bool LoadLabBackdrop()
    {
        if (_backdrop is null || _kurisuLook is null) return false;
        var fs = _settings.FullScreen;
        string file = LabPictureNow();
        string key = $"kurisu|{file}|{fs.Letterbox}";
        if (key == _backdropKey && _backdrop.HasPicture) return false;
        _backdropKey = key;
        _liveCodeHere = false;

        var picture = LoadBackgroundPicture(file);
        if (picture is null)
        {
            // That one isn't there: any of the lab's pictures, else plain
            foreach (string other in LabPictures())
            {
                picture = LoadBackgroundPicture(other);
                if (picture is null) continue;
                _log($"Kurisu mode: {file} isn't in {BackgroundFolder()}, so the lab is {other}.");
                break;
            }
        }
        if (picture is null)
        {
            _log($"Kurisu mode: no lab picture ({file}) in {BackgroundFolder()}, so the background is plain.");
            _backdrop.SetArt(null, default, false, PlainDark, fs.Letterbox);
            return true;
        }
        _backdrop.SetArt(picture, default, false, null, fs.Letterbox);   // The whole picture, no Amadeus bezel
        return true;
    }

    // The lab's pictures in amadeus_ui\backgrounds (the game's BG01* and BG02*)
    private List<string> LabPictures()
    {
        try
        {
            string folder = BackgroundFolder();
            if (!Directory.Exists(folder)) return new List<string>();
            return Directory.EnumerateFiles(folder, "BG*.png")
                .Select(Path.GetFileName)
                .Where(n => !string.IsNullOrEmpty(n))
                .Select(n => n!)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new List<string>();
        }
    }

    // F9 in Kurisu mode: the lab's other pictures in turn, then back to the time of day (for this visit only)
    private void NextLabBackground()
    {
        if (_kurisuLook is null) return;
        var all = LabPictures();
        if (all.Count == 0)
        {
            _log($"Kurisu mode: no BG*.png pictures in {BackgroundFolder()}.");
            return;
        }
        int i = _labPicture is null ? -1 : all.FindIndex(n => n.Equals(_labPicture, StringComparison.OrdinalIgnoreCase));
        _labPicture = i + 1 < all.Count ? all[i + 1] : null;
        if (_fullScreen && LoadLabBackdrop()) ApplySize();
        _log(_labPicture is null
            ? $"Lab background: by the time of day ({LabPictureNow()}). F9 changes it again."
            : $"Lab background: {_labPicture} (for now; kurisu_mode.json \"background\" keeps one). F9 changes it again.");
    }

    // Kurisu mode's own height in the lab (heightPercent), else the full-screen one
    private int FullHeightPercent(int normal) => _kurisuLook is { HeightPercent: > 0 } look ? look.HeightPercent : normal;

    private void EndGlitch()
    {
        var run = _glitch;
        _glitch = null;
        run?.Stop();
    }

    // ------------------------------------------------------------------------
    // The glitch: a picture of her screen torn apart for a moment (CPU-made frames, at about 30 a second), with
    // scrambled binary over it and the name scrambling. It only ever darkens and shifts what's there: no white.
    // ------------------------------------------------------------------------
    private sealed class GlitchRun
    {
        private const int MaxWidth = 900;   // Frames are made at this size at most, and stretched to the screen

        private readonly SpriteStage _s;
        private readonly int _ms;
        private readonly Random _rng = new();
        private readonly List<(UIElement Element, double Opacity)> _hidden = new();
        private Image? _image;
        private Canvas? _code;
        private readonly List<TextBlock> _codeLines = new();
        private WriteableBitmap? _bitmap;
        private byte[] _src = Array.Empty<byte>();
        private byte[] _dst = Array.Empty<byte>();
        private int[] _rowShift = Array.Empty<int>();
        private int _w, _h;
        private DispatcherTimer? _timer;
        private DateTime _start;
        private Transform? _panelTransform;
        private string _titleFrom = "", _titleTo = "", _nameFrom = "", _nameTo = "";
        private int _frame;

        public KurisuModeSettings? Look { get; }
        public TaskCompletionSource Done { get; }
        public bool Swapped { get; private set; }

        public GlitchRun(SpriteStage stage, KurisuModeSettings? look, TaskCompletionSource done, int ms)
        {
            _s = stage;
            Look = look;
            Done = done;
            _ms = ms;
        }

        public bool Start()
        {
            var root = _s._root;
            if (root is null || root.ActualWidth < 50 || root.ActualHeight < 50) return false;

            double k = Math.Min(1.0, MaxWidth / root.ActualWidth);
            _w = Math.Max(16, (int)Math.Round(root.ActualWidth * k));
            _h = Math.Max(16, (int)Math.Round(root.ActualHeight * k));
            if (!Snapshot()) return false;
            _dst = new byte[_src.Length];
            _rowShift = new int[_h];
            _bitmap = new WriteableBitmap(_w, _h, 96, 96, PixelFormats.Pbgra32, null);

            _image = new Image { Source = _bitmap, Stretch = Stretch.Fill, IsHitTestVisible = false };
            RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.NearestNeighbor);   // Blocky, like a broken signal
            _code = new Canvas { IsHitTestVisible = false, ClipToBounds = true };
            var mono = new FontFamily("Consolas, Courier New");
            double size = Math.Clamp(root.ActualHeight / 34, 11, 40);
            for (int i = 0; i < 14; i++)
            {
                var line = new TextBlock { FontFamily = mono, FontSize = size * (0.6 + _rng.NextDouble() * 0.9), Opacity = 0 };
                _codeLines.Add(line);
                _code.Children.Add(line);
            }

            // Over her and the background, under the textbox (which stays readable, only shaken)
            int at = _s._bottomPanel is not null && root.Children.Contains(_s._bottomPanel)
                ? root.Children.IndexOf(_s._bottomPanel)
                : root.Children.Count;
            root.Children.Insert(at, _code);
            root.Children.Insert(at, _image);

            // What's under the glitch picture hides while it runs (in her see-through window it would show through)
            foreach (UIElement child in root.Children)
            {
                if (ReferenceEquals(child, _image) || ReferenceEquals(child, _code) || ReferenceEquals(child, _s._bottomPanel)) continue;
                _hidden.Add((child, child.Opacity));
                child.Opacity = 0;
            }

            if (_s._bottomPanel is not null) _panelTransform = _s._bottomPanel.RenderTransform;
            _nameFrom = _s.CurrentSpeaker;
            _titleFrom = _s._fullTitleText?.Text ?? AmadeusTitle;
            _nameTo = Look is { NamePlate.Length: > 0 } ? Look.NamePlate : _s._settings.Textbox.SpeakerName;
            _titleTo = Look is { Title.Length: > 0 } ? Look.Title : AmadeusTitle;

            _start = DateTime.UtcNow;
            _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
            _timer.Tick += (_, _) => Step();
            _timer.Start();
            Step();
            return true;
        }

        // Her screen as it looks now, small, into _src (everything but the textbox)
        private bool Snapshot()
        {
            var root = _s._root!;
            double w = root.ActualWidth, h = root.ActualHeight;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                foreach (UIElement child in root.Children)
                {
                    if (ReferenceEquals(child, _image) || ReferenceEquals(child, _code) || ReferenceEquals(child, _s._bottomPanel)) continue;
                    if (child.Visibility != Visibility.Visible) continue;
                    double opacity = _hidden.FirstOrDefault(x => ReferenceEquals(x.Element, child)) is { Element: not null } kept
                        ? kept.Opacity
                        : child.Opacity;
                    if (opacity <= 0.001) continue;
                    var brush = new VisualBrush(child)
                    {
                        ViewboxUnits = BrushMappingMode.Absolute,
                        Viewbox = new Rect(0, 0, w, h),
                        ViewportUnits = BrushMappingMode.Absolute,
                        Viewport = new Rect(0, 0, w, h),
                        Stretch = Stretch.Fill
                    };
                    dc.PushOpacity(opacity);
                    dc.DrawRectangle(brush, null, new Rect(0, 0, w, h));
                    dc.Pop();
                }
            }

            // Hidden layers are drawn as they were, for this one picture (no frame is shown in between)
            foreach (var (element, opacity) in _hidden) element.Opacity = 1;
            try
            {
                var rtb = new RenderTargetBitmap(_w, _h, 96.0 * _w / w, 96.0 * _h / h, PixelFormats.Pbgra32);
                rtb.Render(visual);
                var pixels = new byte[_w * _h * 4];
                rtb.CopyPixels(pixels, _w * 4, 0);
                _src = pixels;
                return true;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or OutOfMemoryException or System.Runtime.InteropServices.COMException)
            {
                _s.WriteSessionLog($"Kurisu mode: the glitch couldn't take a picture of the screen ({ex.Message}).");
                return false;
            }
            finally
            {
                foreach (var (element, _) in _hidden) element.Opacity = 0;
            }
        }

        private void Step()
        {
            try
            {
                double p = Math.Clamp((DateTime.UtcNow - _start).TotalMilliseconds / _ms, 0, 1);

                // Halfway: the other side. Its look goes in under the glitch, and the glitch tears that apart now
                if (!Swapped && p >= 0.5)
                {
                    Swapped = true;
                    _s.ApplyLook(Look);
                    _s._root?.UpdateLayout();
                    var root = _s._root!;
                    double k = Math.Min(1.0, MaxWidth / Math.Max(50, root.ActualWidth));
                    int w = Math.Max(16, (int)Math.Round(root.ActualWidth * k)), h = Math.Max(16, (int)Math.Round(root.ActualHeight * k));
                    if (w != _w || h != _h)   // Went full screen in between: frames of the new size
                    {
                        _w = w;
                        _h = h;
                        _dst = new byte[_w * _h * 4];
                        _rowShift = new int[_h];
                        _bitmap = new WriteableBitmap(_w, _h, 96, 96, PixelFormats.Pbgra32, null);
                        if (_image is not null) _image.Source = _bitmap;
                    }
                    if (!Snapshot()) _src = new byte[_w * _h * 4];
                }

                if (p >= 1)
                {
                    Finish();
                    return;
                }

                // How torn it is: up to the middle, the worst right around it, then settling, with random spikes
                double t = p < 0.5 ? Ease(p / 0.5) : Ease((1 - p) / 0.5);
                t = Math.Pow(t, 0.8);
                if (_rng.NextDouble() < 0.18) t = Math.Min(1, t + 0.25 + _rng.NextDouble() * 0.3);
                if (Math.Abs(p - 0.5) < 0.06) t = 1;

                MakeFrame(t);
                _bitmap!.WritePixels(new Int32Rect(0, 0, _w, _h), _dst, _w * 4, 0);
                ScrambleCode(t);
                ScrambleNames(p, t);
                ShakeTextbox(t);
                _frame++;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _s.ReportUiError(ex);
                Finish();
            }
        }

        private static double Ease(double x) => x * x * (3 - 2 * x);

        private void MakeFrame(double t)
        {
            int w = _w, h = _h;
            int stride = w * 4;
            var src = _src;
            var dst = _dst;
            if (src.Length != dst.Length) return;
            double unit = w / 960.0;

            // Tearing: bands of rows pushed sideways
            Array.Clear(_rowShift);
            int bands = (int)(2 + 14 * t);
            for (int b = 0; b < bands; b++)
            {
                int y0 = _rng.Next(h);
                int bh = 1 + _rng.Next(Math.Max(2, (int)(h * (0.015 + 0.07 * t))));
                int shift = (int)((_rng.NextDouble() * 2 - 1) * w * (0.03 + 0.2 * t));
                for (int y = y0; y < Math.Min(h, y0 + bh); y++) _rowShift[y] += shift;
            }
            // Now and then the whole picture rolls a little
            int roll = t > 0.55 && _rng.NextDouble() < 0.35 ? _rng.Next(-(int)(h * 0.08 * t), (int)(h * 0.08 * t) + 1) : 0;

            // The red/blue split: red one way, blue the other, both darker than they were
            int split = (int)Math.Round((2 + 22 * t) * unit);
            double dark = 1 - 0.55 * t;
            if (t > 0.75 && _rng.NextDouble() < 0.25) dark *= 0.45;   // A dark drop-out (never a bright flash)
            int fr = (int)(256 * dark * 0.95), fg = (int)(256 * dark * 0.72), fb = (int)(256 * dark * 0.9);
            int scan = (int)(256 * (1 - 0.35 * t));

            for (int y = 0; y < h; y++)
            {
                int sy = y + roll;
                if (sy < 0) sy += h;
                else if (sy >= h) sy -= h;
                int row = sy * stride;
                int shift = _rowShift[y];
                int o = y * stride;
                bool scanRow = (y & 1) == 1;
                for (int x = 0; x < w; x++, o += 4)
                {
                    int xg = x - shift;
                    int xr = xg + split;
                    int xb = xg - split;
                    xg = xg < 0 ? 0 : xg >= w ? w - 1 : xg;
                    xr = xr < 0 ? 0 : xr >= w ? w - 1 : xr;
                    xb = xb < 0 ? 0 : xb >= w ? w - 1 : xb;
                    int ig = row + xg * 4, ir = row + xr * 4, ib = row + xb * 4;

                    // Premultiplied BGRA: each colour only gets darker, and alpha is the most any of them had
                    int bl = src[ib] * fb >> 8;
                    int gr = src[ig + 1] * fg >> 8;
                    int rd = src[ir + 2] * fr >> 8;
                    int a = Math.Max(src[ib + 3], Math.Max(src[ig + 3], src[ir + 3]));
                    if (scanRow)
                    {
                        bl = bl * scan >> 8;
                        gr = gr * scan >> 8;
                        rd = rd * scan >> 8;
                    }
                    dst[o] = (byte)bl;
                    dst[o + 1] = (byte)gr;
                    dst[o + 2] = (byte)rd;
                    dst[o + 3] = (byte)a;
                }
            }

            // Corrupted blocks: a piece of the picture moved, with red and blue swapped
            int blocks = (int)(10 * t * t);
            for (int n = 0; n < blocks; n++)
            {
                int bw = Math.Max(4, (int)(w * (0.02 + _rng.NextDouble() * 0.16)));
                int bh = Math.Max(2, (int)(h * (0.006 + _rng.NextDouble() * 0.045)));
                int dx = _rng.Next(Math.Max(1, w - bw)), dy = _rng.Next(Math.Max(1, h - bh));
                int sx = _rng.Next(Math.Max(1, w - bw)), sy = _rng.Next(Math.Max(1, h - bh));
                for (int y = 0; y < bh; y++)
                {
                    int so = (sy + y) * stride + sx * 4, d = (dy + y) * stride + dx * 4;
                    for (int x = 0; x < bw; x++, so += 4, d += 4)
                    {
                        dst[d] = (byte)(src[so + 2] * fb >> 8);
                        dst[d + 1] = (byte)(src[so + 1] * fg >> 9);
                        dst[d + 2] = (byte)(src[so] * fr >> 8);
                        dst[d + 3] = src[so + 3];
                    }
                }
            }

            // Thin interference lines in dark red and dark cyan
            int lines = (int)(6 * t);
            for (int n = 0; n < lines; n++)
            {
                int y = _rng.Next(h);
                int x0 = _rng.Next(w), len = Math.Min(w - x0, (int)(w * (0.1 + _rng.NextDouble() * 0.6)));
                bool red = _rng.Next(2) == 0;
                byte alpha = (byte)(140 + _rng.Next(80));
                byte r = (byte)((red ? 120 : 10) * alpha / 255), g = (byte)((red ? 8 : 70) * alpha / 255), bb = (byte)((red ? 20 : 90) * alpha / 255);
                int o = y * stride + x0 * 4;
                for (int x = 0; x < len; x++, o += 4)
                {
                    dst[o] = bb;
                    dst[o + 1] = g;
                    dst[o + 2] = r;
                    dst[o + 3] = Math.Max(dst[o + 3], alpha);
                }
            }
        }

        private static readonly Color[] CodeColours =
        {
            Color.FromRgb(0x8E, 0x16, 0x1E), Color.FromRgb(0x6A, 0x10, 0x18), Color.FromRgb(0x14, 0x5E, 0x6E),
            Color.FromRgb(0x10, 0x48, 0x58), Color.FromRgb(0x5A, 0x1A, 0x40)
        };

        // Scrambled binary across the screen
        private void ScrambleCode(double t)
        {
            if (_code is null || _s._root is null) return;
            double w = _s._root.ActualWidth, h = _s._root.ActualHeight;
            foreach (var line in _codeLines)
            {
                if (t < 0.15)
                {
                    line.Opacity = 0;
                    continue;
                }
                if (_frame % 3 != 0 && line.Opacity > 0 && _rng.NextDouble() < 0.7) continue;   // Most stay for a few frames
                int length = 8 + _rng.Next(56);
                var sb = new StringBuilder(length);
                for (int i = 0; i < length; i++) sb.Append(_rng.Next(9) == 0 ? ' ' : (char)('0' + _rng.Next(2)));
                line.Text = sb.ToString();
                line.Foreground = new SolidColorBrush(CodeColours[_rng.Next(CodeColours.Length)]);
                line.Opacity = (0.35 + _rng.NextDouble() * 0.45) * Math.Min(1, t * 1.3);
                Canvas.SetLeft(line, _rng.NextDouble() * w * 0.9 - w * 0.1);
                Canvas.SetTop(line, _rng.NextDouble() * h);
                line.RenderTransform = new ScaleTransform(0.8 + _rng.NextDouble() * 1.6, 1);
            }
        }

        private const string Noise = "01010110AMDEUSKRI#%&$@<>/\\|=+";

        // The name plate and the title scramble from the old name into the new one
        private void ScrambleNames(double p, double t)
        {
            if (_frame % 2 != 0) return;
            if (_s._text is not null) _s._text.NameOverride = Scramble(_nameFrom, _nameTo, p, t);
            if (_s._fullTitleText is { } title)
            {
                BindingOperations.ClearBinding(title, TextBlock.TextProperty);
                title.Text = Scramble(_titleFrom, _titleTo, p, t);
            }
        }

        private string Scramble(string from, string to, double p, double t)
        {
            string basis = p < 0.5 ? from : to;
            int length = Math.Max(1, (int)Math.Round(from.Length + (to.Length - from.Length) * Ease(p)));
            if (t > 0.9 && _rng.NextDouble() < 0.3) length = Math.Max(1, length + _rng.Next(-3, 4));
            var sb = new StringBuilder(length);
            for (int i = 0; i < length; i++)
            {
                bool noise = _rng.NextDouble() < 0.15 + 0.8 * t;
                char c = !noise && i < basis.Length ? basis[i] : Noise[_rng.Next(Noise.Length)];
                sb.Append(c);
            }
            return sb.ToString();
        }

        private void ShakeTextbox(double t)
        {
            if (_s._bottomPanel is null) return;
            double amount = 9 * t;
            _s._bottomPanel.RenderTransform = amount < 0.5
                ? _panelTransform ?? Transform.Identity
                : new TranslateTransform((_rng.NextDouble() * 2 - 1) * amount, (_rng.NextDouble() * 2 - 1) * amount * 0.3);
        }

        private void Finish()
        {
            if (!Swapped)
            {
                Swapped = true;
                _s.ApplyLook(Look);
            }
            if (ReferenceEquals(_s._glitch, this)) _s._glitch = null;
            Stop();
            if (Look is null) _s.LeaveFullIfWeWent();
            Done.TrySetResult();
        }

        // Takes the glitch away and puts everything back as it was
        public void Stop()
        {
            _timer?.Stop();
            _timer = null;
            var root = _s._root;
            if (root is not null)
            {
                if (_image is not null) root.Children.Remove(_image);
                if (_code is not null) root.Children.Remove(_code);
            }
            foreach (var (element, opacity) in _hidden) element.Opacity = opacity;
            _hidden.Clear();
            if (_s._bottomPanel is not null) _s._bottomPanel.RenderTransform = _panelTransform ?? Transform.Identity;
            if (_s._text is not null) _s._text.NameOverride = null;
            if (_s._fullTitleText is not null && _s._fullWindow is not null) _s.ShowTitle(_s._fullTitleText, _s._fullWindow);
            _image = null;
            _code = null;
            _bitmap = null;
        }
    }
}
