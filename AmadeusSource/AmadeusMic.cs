using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace AmadeusStandalone;

// ============================================================================
// Her ears on the PC, always on: the microphone (Windows' waveIn, open while the app runs) and the amadeus_ears.exe
// engine in D:\AmadeusClaude\amadeus_ears, next to its speech models. The listening itself (when you start and
// stop talking, what counts as words) is in AmadeusEars.cs, shared with the phone.
//
// Settings: amadeus_data\ears_settings.json. Log: amadeus_data\ears_log.txt (timings only, never what you said).
// ============================================================================

public sealed class EarsService : IEarsHost, IDisposable
{
    public const string EngineFile = "amadeus_ears.exe";
    public const string DefaultModel = "base.en";
    public const string TestClip = "test-jfk.wav";

    private readonly string _dataDir;
    private readonly string _settingsPath;
    private readonly string _logPath;
    private readonly Action<string> _console;
    private readonly object _logLock = new();
    private readonly object _engineLock = new();
    private readonly AutoResetEvent _reload = new(false);
    private readonly Thread _loader;
    private readonly CancellationTokenSource _stop = new();
    private EarsSettings _settings;
    private Process? _process;
    private volatile EarsEngine? _engine;
    private WinMic? _mic;
    private volatile string _problem = "";
    private volatile bool _testNext;
    private bool _downloading;
    private DateTime _silentSince = DateTime.MaxValue;
    private bool _toldSilent;
    private long _lastAudioMs;                 // Environment.TickCount64 of the last audio from the microphone
    private DateTime _micRetryAt = DateTime.MinValue;
    private bool _micFailing;
    private volatile bool _paused;             // /listen bench has the engine for a moment
    private readonly Timer _keepListeningTimer;
    private const int MicRetrySeconds = 10;
    private const int MicStallMs = 5000;       // Open but silent from Windows this long (sleep, unplugged): open it again

    public EarsListener Listener { get; }

    /// <summary>Set by the app: her voice is playing now.</summary>
    public Func<bool> VoiceAudible { get; set; } = () => false;

    /// <summary>Set by the app: she's thinking, typing or speaking.</summary>
    public Func<bool> Busy { get; set; } = () => false;

    /// <summary>Words you said, ready to send (not raised for /listen test).</summary>
    public event Action<string, EarsHeard>? Heard;

    public EarsSettings Settings => _settings;
    public string Problem => _problem;

    private EarsService(string dataDir, Action<string> console)
    {
        _dataDir = dataDir;
        _console = console;
        _settingsPath = Path.Combine(dataDir, "ears_settings.json");
        _logPath = Path.Combine(dataDir, "ears_log.txt");
        _settings = LoadSettings();
        Listener = new EarsListener(this, () => _settings, DefaultThreads());
        Listener.Heard += OnHeard;
        _loader = new Thread(LoaderLoop) { IsBackground = true, Name = "Amadeus ears loader" };
        // Always on: (re)start listening whenever it isn't (after a reload, a download, a test, a microphone problem...)
        _keepListeningTimer = new Timer(_ => KeepListening(), null, 1500, 700);
    }

    /// <summary>Starts loading her ears in the background. Never throws; problems are logged and shown by /listen.</summary>
    public static EarsService Start(string dataDir, Action<string> console)
    {
        var s = new EarsService(dataDir, console);
        s._loader.Start();
        return s;
    }

    /// <summary>The folder with amadeus_ears.exe and the speech models: amadeus_ears next to amadeus_data.</summary>
    public string Folder
    {
        get
        {
            string parent = Path.GetDirectoryName(Path.GetFullPath(_dataDir.TrimEnd('\\', '/'))) ?? _dataDir;
            return Path.Combine(parent, "amadeus_ears");
        }
    }

    public EarsModel? CurrentModel => EarsModels.Find(ModelName);
    public string ModelName => string.IsNullOrWhiteSpace(_settings.Model) ? DefaultModel : _settings.Model;

    public string ModelPath
    {
        get
        {
            var m = CurrentModel;
            return Path.Combine(Folder, m?.File ?? ModelName);
        }
    }

    // ------------------------------------------------------------------------
    // What the app calls
    // ------------------------------------------------------------------------

    /// <summary>/listen test: the next thing you say is shown, not sent; then she goes back to always listening.</summary>
    private void TestListen()
    {
        _testNext = true;
        Listener.Begin(ListenMode.Once);
    }

    /// <summary>Her ears are always on: (re)start listening whenever they're ready and not listening.</summary>
    private void KeepListening()
    {
        CheckMic();
        if (_paused || _downloading || Listener.Active || _engine is not { Dead: false }) return;
        if (Listener.State is not (EarsState.Ready or EarsState.Listening)) return;
        if (DateTime.UtcNow < _micRetryAt) return;
        Listener.Begin(ListenMode.HandsFree);
    }

    // The microphone is open but Windows stopped sending audio (the PC slept, the mic was unplugged): open it again
    private void CheckMic()
    {
        WinMic? stalled;
        lock (_engineLock)
        {
            if (_mic is null || Environment.TickCount64 - Interlocked.Read(ref _lastAudioMs) < MicStallMs) return;
            stalled = _mic;
            _mic = null;
        }
        Log("the microphone gave no audio for 5 s: opening it again");
        try { stalled.Dispose(); } catch (Exception ex) { Log($"mic close: {ex.Message}"); }
        MicWanted(true);
    }

    private bool Usable(out string why)
    {
        why = "";
        if (_engine is { Dead: false }) return true;
        if (!File.Exists(ModelPath))
            why = $"Her ears need a speech model first: /listen setup (downloads {CurrentModel?.SizeText ?? "it"} once from Hugging Face; after that everything stays on this PC).";
        else if (!File.Exists(Path.Combine(Folder, EngineFile)))
            why = $"{EngineFile} is missing from {Folder}.";
        else if (_problem.Length > 0)
            why = $"Her ears couldn't start: {_problem} (/listen reload to try again)";
        else
            why = "Her ears are still loading. Try again in a moment.";
        return false;
    }

    // ------------------------------------------------------------------------
    // IEarsHost
    // ------------------------------------------------------------------------

    public EarsEngine? Engine => _engine;
    public bool HerVoiceAudible => SafeCall(VoiceAudible);
    public bool HerTurn => SafeCall(Busy) || SafeCall(VoiceAudible);

    private static bool SafeCall(Func<bool> f)
    {
        try { return f(); }
        catch (Exception) { return false; }
    }

    public void MicWanted(bool on)
    {
        lock (_engineLock)
        {
            if (on)
            {
                if (_mic is not null) return;
                try
                {
                    Interlocked.Exchange(ref _lastAudioMs, Environment.TickCount64);
                    _mic = WinMic.Open(_settings.MicDevice, OnMicAudio, Log);
                    _silentSince = DateTime.UtcNow;
                    _toldSilent = false;
                    Log($"mic open: {_mic.DeviceName}");
                    if (_micFailing)
                    {
                        _micFailing = false;
                        _console("Her ears have the microphone again.");
                    }
                }
                catch (Exception ex)
                {
                    // Always on: try again in a while, and say so only once
                    _micRetryAt = DateTime.UtcNow.AddSeconds(MicRetrySeconds);
                    if (!_micFailing) _console($"Her ears can't open the microphone: {ex.Message} (she keeps trying)");
                    _micFailing = true;
                    Log($"mic failed: {ex.Message}");
                    Listener.End(send: false);
                }
            }
            else if (_mic is not null)
            {
                _mic.Dispose();
                _mic = null;
                Log("mic closed");
            }
        }
    }

    private void OnMicAudio(short[] pcm, int count)
    {
        Interlocked.Exchange(ref _lastAudioMs, Environment.TickCount64);
        // Windows' privacy switch (or a muted mic) gives pure silence: say so once
        bool allZero = true;
        for (int i = 0; i < count && allZero; i++) allZero = pcm[i] == 0;
        if (!allZero) _silentSince = DateTime.UtcNow;
        else if (!_toldSilent && (DateTime.UtcNow - _silentSince).TotalSeconds > 3)
        {
            _toldSilent = true;
            _console("The microphone gives only silence. Is it muted? (Windows: Settings > Privacy & security > Microphone, and the mic's own mute key)");
        }
        Listener.Feed(pcm, count);
    }

    public void EngineFailed(string reason)
    {
        _problem = reason;
        Log($"engine failed: {reason}");
        _reload.Set();   // The loader starts a new one
    }

    public void Log(string line)
    {
        if (!_settings.Log) return;
        lock (_logLock)
        {
            try
            {
                if (File.Exists(_logPath) && new FileInfo(_logPath).Length > 512 * 1024)
                    File.Move(_logPath, _logPath + ".old", overwrite: true);
                File.AppendAllText(_logPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The log is only for tuning
            }
        }
    }

    private void OnHeard(string text, EarsHeard info)
    {
        if (_testNext)
        {
            _testNext = false;
            _console($"She heard: \"{text}\" ({info.WorkMs / 1000.0:0.0} s to make out; nothing was sent)");
            return;
        }
        Heard?.Invoke(text, info);
    }

    // ------------------------------------------------------------------------
    // The engine program
    // ------------------------------------------------------------------------

    private void LoaderLoop()
    {
        bool first = true;
        while (!_stop.IsCancellationRequested)
        {
            if (!first)
            {
                _reload.WaitOne();
                if (_stop.IsCancellationRequested) return;
            }
            first = false;
            StopEngine();
            if (!File.Exists(ModelPath))
            {
                _problem = "";
                Listener.SetIdleState(EarsState.NoModel);
                continue;
            }
            StartEngine();
            if (_engine is not null) KeepListening();
        }
    }

    private void StartEngine()
    {
        string exe = Path.Combine(Folder, EngineFile);
        if (!File.Exists(exe))
        {
            _problem = $"{EngineFile} is missing from {Folder}";
            Listener.SetIdleState(EarsState.Problem);
            return;
        }
        Listener.SetIdleState(EarsState.Loading);
        string vad = Path.Combine(Folder, EarsModels.Vad.File);
        int threads = _settings.Threads > 0 ? _settings.Threads : DefaultThreads();
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Folder,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        psi.ArgumentList.Add(ModelPath);
        psi.ArgumentList.Add(File.Exists(vad) ? vad : "-");
        psi.ArgumentList.Add(threads.ToString());
        try
        {
            var sw = Stopwatch.StartNew();
            var process = Process.Start(psi) ?? throw new InvalidOperationException("Windows wouldn't start it");
            process.ErrorDataReceived += (_, e) => { if (e.Data is { Length: > 0 } line) Log($"[engine] {line}"); };
            process.BeginErrorReadLine();
            var engine = EarsEngine.Connect(process.StandardInput.BaseStream, process.StandardOutput.BaseStream,
                why => KillProcess(process, why), () => ExitText(process), TimeSpan.FromSeconds(120));
            engine.WarmUp(threads);
            lock (_engineLock)
            {
                _process = process;
                _engine = engine;
            }
            _problem = "";
            Log($"ready: {ModelName} in {sw.Elapsed.TotalSeconds:0.0} s, {engine.ResidentMb} MB, {threads} threads, " +
                $"voice activity {(engine.HasVad ? "Silero" : "by loudness (no " + EarsModels.Vad.File + ")")}; {engine.SystemInfo}");
            Listener.SetIdleState(EarsState.Ready);
        }
        catch (Exception ex)
        {
            _problem = ex.Message;
            Log($"start failed: {ex.Message}");
            Listener.SetIdleState(EarsState.Problem);
        }
    }

    private static string ExitText(Process p)
    {
        try
        {
            if (!p.WaitForExit(500)) return "it stopped answering";
            int code = p.ExitCode;
            return code switch
            {
                unchecked((int)0xC000001D) => "this CPU can't run it (illegal instruction)",
                unchecked((int)0xC0000005) => "it crashed (access violation)",
                unchecked((int)0xC0000017) or unchecked((int)0xC000012D) => "not enough memory",
                1 => "the speech model would not load",
                _ => $"exit code 0x{code:X8}"
            };
        }
        catch (Exception) { return "unknown"; }
    }

    private void KillProcess(Process p, string why)
    {
        Log($"engine killed: {why}");
        try { p.Kill(entireProcessTree: true); }
        catch (Exception) { }
    }

    private void StopEngine()
    {
        EarsEngine? engine;
        Process? process;
        lock (_engineLock)
        {
            engine = _engine;
            process = _process;
            _engine = null;
            _process = null;
        }
        if (Listener.Active) Listener.End(send: false);
        engine?.Dispose();
        if (process is not null)
        {
            try { if (!process.WaitForExit(2000)) process.Kill(entireProcessTree: true); }
            catch (Exception) { }
            process.Dispose();
        }
    }

    private static int DefaultThreads() => Math.Clamp(Environment.ProcessorCount / 2, 2, 8);

    // ------------------------------------------------------------------------
    // Settings and /listen
    // ------------------------------------------------------------------------

    private EarsSettings LoadSettings()
    {
        EarsSettings? s = null;
        try
        {
            if (File.Exists(_settingsPath))
                s = JsonSerializer.Deserialize<EarsSettings>(File.ReadAllText(_settingsPath));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _console($"ears_settings.json couldn't be read ({ex.Message}); using the defaults.");
        }
        bool fresh = s is null;
        s ??= new EarsSettings();
        s.Normalize();
        if (fresh) SaveSettings(s);
        return s;
    }

    private void SaveSettings(EarsSettings? s = null)
    {
        try
        {
            AtomicJsonStore.SaveAsync(_settingsPath, s ?? _settings).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            _console($"Couldn't save ears_settings.json: {ex.Message}");
        }
    }

    /// <summary>/listen ...: returns what to show in the console.</summary>
    public string HandleCommand(string args)
    {
        string[] words = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string cmd = words.Length > 0 ? words[0].ToLowerInvariant() : "";
        string arg = words.Length > 1 ? words[1] : "";
        switch (cmd)
        {
            case "":
            case "status":
                return Status();
            case "help":
                return EarsCommands.Help(pc: true);
            case "reload":
                _reload.Set();
                return "Starting her ears again...";
            case "test":
                if (!Usable(out string whyTest)) return whyTest;
                TestListen();
                return "Say something: I'll show what she heard and send nothing.";
            case "setup":
                return Setup(arg.Length > 0 ? arg : ModelName, switchTo: arg.Length > 0);
            case "model":
                if (arg.Length == 0)
                    return $"Speech model: {ModelName}\n" + string.Join("\n", EarsModels.All.Select(m =>
                        $"  {m.Name,-14} {m.SizeText,7}  {m.About}{(File.Exists(Path.Combine(Folder, m.File)) ? "  [downloaded]" : "")}"))
                        + "\n/listen model <name> (downloads it if needed)";
                var model = EarsModels.Find(arg);
                if (model is null && !File.Exists(Path.Combine(Folder, arg)))
                    return $"I don't know \"{arg}\". /listen model shows the choices.";
                _settings.Model = model?.Name ?? arg;
                SaveSettings();
                if (model is not null && !File.Exists(Path.Combine(Folder, model.File)))
                    return Setup(model.Name, switchTo: true);
                _reload.Set();
                return $"Speech model: {ModelName}. Loading it...";
            case "mics":
                return WinMic.ListDevices(_settings.MicDevice);
            case "mic":
                if (arg.Equals("default", StringComparison.OrdinalIgnoreCase)) _settings.MicDevice = -1;
                else if (int.TryParse(arg, out int dev)) _settings.MicDevice = dev;
                else return "Use /listen mic <number from /listen mics> or /listen mic default.";
                SaveSettings();
                if (Listener.Active) { MicWanted(false); MicWanted(true); }
                return $"Microphone: {(_settings.MicDevice < 0 ? "Windows' default" : $"#{_settings.MicDevice}")}.";
            case "bench":
                return Bench();
        }

        string? reply = EarsCommands.ApplySetting(_settings, words);
        if (reply is null) return EarsCommands.Help(pc: true);
        SaveSettings();
        if (cmd is "threads") _reload.Set();
        return reply;
    }

    private string Status()
    {
        var e = _engine;
        var sb = new StringBuilder();
        sb.AppendLine($"Her ears (always on): {(e is { Dead: false } ? "ready" : _problem.Length > 0 ? "problem: " + _problem : File.Exists(ModelPath) ? "loading" : "no speech model yet (/listen setup)")}");
        sb.AppendLine($"  now: {Listener.State}{(_micFailing ? " (can't open the microphone; she keeps trying)" : "")}");
        sb.AppendLine($"  model: {ModelName} ({(File.Exists(ModelPath) ? "downloaded" : "not downloaded")}), language {_settings.Language}, folder {Folder}");
        if (e is { Dead: false })
            sb.AppendLine($"  engine: loaded in {e.LoadMs / 1000.0:0.0} s, {e.ResidentMb} MB, voice activity {(e.HasVad ? "Silero" : "by loudness")}");
        sb.AppendLine($"  send {(_settings.AutoSend ? "auto" : "review")}, pause {_settings.EndSilenceMs} ms, " +
                      $"sensitivity {_settings.SpeechThreshold:0.00}, quick window {(_settings.QuickWindow ? "on" : "off")}, threads {(_settings.Threads > 0 ? _settings.Threads : DefaultThreads())}");
        sb.Append($"  microphone: {(_settings.MicDevice < 0 ? "Windows' default" : $"#{_settings.MicDevice}")} (/listen mics)");
        return sb.ToString();
    }

    private string Setup(string name, bool switchTo)
    {
        var model = EarsModels.Find(name);
        if (model is null) return $"I don't know the model \"{name}\". /listen model shows the choices.";
        if (_downloading) return "Already downloading.";
        var needed = new List<EarsModel>();
        if (!File.Exists(Path.Combine(Folder, model.File))) needed.Add(model);
        if (!File.Exists(Path.Combine(Folder, EarsModels.Vad.File))) needed.Add(EarsModels.Vad);
        if (needed.Count == 0)
        {
            if (switchTo) { _settings.Model = model.Name; SaveSettings(); }
            _reload.Set();
            return $"{model.Name} is already here. Loading her ears...";
        }
        _downloading = true;
        _ = Task.Run(async () =>
        {
            try
            {
                foreach (var m in needed)
                {
                    _console($"Downloading {m.File} ({m.SizeText}) from Hugging Face...");
                    int lastTenth = -1;
                    await EarsModels.DownloadAsync(m, Folder, p =>
                    {
                        int tenth = (int)(p * 10);
                        if (tenth != lastTenth && tenth is > 0 and < 10) { lastTenth = tenth; _console($"  {m.File}: {tenth * 10}%"); }
                    }, _stop.Token);
                    Log($"downloaded {m.File}");
                }
                if (switchTo) { _settings.Model = model.Name; SaveSettings(); }
                _console($"Her ears are set up ({model.Name}). Loading...");
                _reload.Set();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _console($"Download failed: {ex.Message}");
            }
            finally
            {
                _downloading = false;
            }
        });
        return $"Setting up her ears: {string.Join(" + ", needed.Select(m => $"{m.Name} ({m.SizeText})"))}. You can keep talking meanwhile.";
    }

    // /listen bench: how fast this PC makes out the test clip, quick window and full window
    private string Bench()
    {
        var e = _engine;
        if (e is null || e.Dead) return Usable(out string why) ? "Her ears aren't ready." : why;
        string clip = Path.Combine(Folder, TestClip);
        short[]? pcm = ReadWav16kMono(clip);
        if (pcm is null) return $"The test clip {clip} is missing or not 16 kHz mono 16-bit.";
        var sb = new StringBuilder($"Bench, {ModelName}, {pcm.Length / 16000.0:0.0} s clip:\n");
        int threads = _settings.Threads > 0 ? _settings.Threads : DefaultThreads();
        _paused = true;   // She stops listening for the few seconds this takes
        try
        {
            Listener.End(send: false);
            for (int i = 0; i < 100 && Listener.Active; i++) Thread.Sleep(50);
            foreach (int ctx in new[] { EarsListener.AudioContextFor(pcm.Length), 0 })
            {
                var r = e.Transcribe(pcm, pcm.Length, "en", threads, ctx, "");
                sb.AppendLine($"  {(ctx == 0 ? "full window " : "quick window")}: {r.Ms / 1000.0:0.00} s  \"{EarsText.Clean(r.Text)}\"");
            }
        }
        finally
        {
            _paused = false;
        }
        Log(sb.ToString().Replace(Environment.NewLine, " | "));
        return sb.ToString().TrimEnd();
    }

    private static short[]? ReadWav16kMono(string path)
    {
        try
        {
            byte[] b = File.ReadAllBytes(path);
            if (b.Length < 44 || Encoding.ASCII.GetString(b, 0, 4) != "RIFF") return null;
            int pos = 12;
            bool okFormat = false;
            while (pos + 8 <= b.Length)
            {
                string id = Encoding.ASCII.GetString(b, pos, 4);
                int size = BitConverter.ToInt32(b, pos + 4);
                if (id == "fmt ")
                    okFormat = BitConverter.ToInt16(b, pos + 8) == 1 && BitConverter.ToInt16(b, pos + 10) == 1
                               && BitConverter.ToInt32(b, pos + 12) == 16000 && BitConverter.ToInt16(b, pos + 22) == 16;
                if (id == "data")
                {
                    if (!okFormat) return null;
                    int n = Math.Min(size, b.Length - pos - 8) / 2;
                    var pcm = new short[n];
                    Buffer.BlockCopy(b, pos + 8, pcm, 0, n * 2);
                    return pcm;
                }
                pos += 8 + size + (size & 1);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return null;
    }

    public void Dispose()
    {
        _keepListeningTimer.Dispose();
        _stop.Cancel();
        _reload.Set();
        Listener.Dispose();
        MicWanted(false);
        StopEngine();
    }
}

/// <summary>
/// The microphone through Windows' waveIn: 16 kHz mono 16-bit (Windows converts from the mic's own format), in
/// 100 ms buffers, read on its own thread. Her ears are always on, so it stays open while the app runs.
/// </summary>
internal sealed class WinMic : IDisposable
{
    private const int Rate = 16000;
    private const int BufferSamples = Rate / 10;
    private const int BufferCount = 4;
    private const uint WaveMapper = 0xFFFFFFFF;
    private const uint CallbackEvent = 0x00050000;
    private const int WhdrDone = 0x1;

    private readonly IntPtr _handle;
    private readonly IntPtr[] _headers = new IntPtr[BufferCount];
    private readonly IntPtr[] _data = new IntPtr[BufferCount];
    private readonly AutoResetEvent _event;   // Windows sets it whenever a buffer is full
    private readonly Thread _thread;
    private readonly Action<short[], int> _onAudio;
    private readonly Action<string> _log;
    private volatile bool _stopping;

    public string DeviceName { get; }

    private WinMic(IntPtr handle, AutoResetEvent ev, string name, Action<short[], int> onAudio, Action<string> log)
    {
        _handle = handle;
        _event = ev;
        DeviceName = name;
        _onAudio = onAudio;
        _log = log;
        _thread = new Thread(Loop) { IsBackground = true, Name = "Amadeus microphone", Priority = ThreadPriority.AboveNormal };
    }

    public static WinMic Open(int device, Action<short[], int> onAudio, Action<string> log)
    {
        var format = new WaveFormatEx
        {
            FormatTag = 1,
            Channels = 1,
            SamplesPerSec = Rate,
            AvgBytesPerSec = Rate * 2,
            BlockAlign = 2,
            BitsPerSample = 16,
            Size = 0
        };
        var ev = new AutoResetEvent(false);
        uint id = device < 0 ? WaveMapper : (uint)device;
        int err = waveInOpen(out IntPtr handle, id, ref format, ev.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CallbackEvent);
        if (err != 0)
        {
            ev.Dispose();
            throw new InvalidOperationException(Explain(err));
        }
        string name = device < 0 ? "Windows' default microphone" : DeviceNameOf(device) ?? $"microphone #{device}";
        var mic = new WinMic(handle, ev, name, onAudio, log);
        try
        {
            for (int i = 0; i < BufferCount; i++)
            {
                mic._data[i] = Marshal.AllocHGlobal(BufferSamples * 2);
                mic._headers[i] = Marshal.AllocHGlobal(Marshal.SizeOf<WaveHdr>());
                var hdr = new WaveHdr { Data = mic._data[i], BufferLength = BufferSamples * 2 };
                Marshal.StructureToPtr(hdr, mic._headers[i], false);
                Check(waveInPrepareHeader(handle, mic._headers[i], Marshal.SizeOf<WaveHdr>()), "prepare");
                Check(waveInAddBuffer(handle, mic._headers[i], Marshal.SizeOf<WaveHdr>()), "add buffer");
            }
            Check(waveInStart(handle), "start");
        }
        catch
        {
            mic.Dispose();
            throw;
        }
        mic._thread.Start();
        return mic;
    }

    private void Loop()
    {
        var pcm = new short[BufferSamples];
        int next = 0;
        while (!_stopping)
        {
            _event.WaitOne(250);
            // Buffers come back in order: hand each finished one over, then give it back to Windows
            for (int k = 0; k < BufferCount && !_stopping; k++)
            {
                var hdr = Marshal.PtrToStructure<WaveHdr>(_headers[next]);
                if ((hdr.Flags & WhdrDone) == 0) break;
                int samples = (int)Math.Min(hdr.BytesRecorded / 2, (uint)BufferSamples);
                if (samples > 0)
                {
                    Marshal.Copy(hdr.Data, pcm, 0, samples);
                    try { _onAudio(pcm, samples); }
                    catch (Exception ex) { _log($"mic handler: {ex.Message}"); }
                }
                hdr.Flags &= ~(uint)WhdrDone;
                hdr.BytesRecorded = 0;
                Marshal.StructureToPtr(hdr, _headers[next], false);
                if (!_stopping) waveInAddBuffer(_handle, _headers[next], Marshal.SizeOf<WaveHdr>());
                next = (next + 1) % BufferCount;
            }
        }
    }

    public void Dispose()
    {
        _stopping = true;
        _event.Set();
        if (_thread.IsAlive && Thread.CurrentThread != _thread) _thread.Join(1000);
        waveInReset(_handle);
        for (int i = 0; i < BufferCount; i++)
        {
            if (_headers[i] != IntPtr.Zero)
            {
                waveInUnprepareHeader(_handle, _headers[i], Marshal.SizeOf<WaveHdr>());
                Marshal.FreeHGlobal(_headers[i]);
                _headers[i] = IntPtr.Zero;
            }
            if (_data[i] != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_data[i]);
                _data[i] = IntPtr.Zero;
            }
        }
        waveInClose(_handle);
        _event.Dispose();
    }

    public static string ListDevices(int chosen)
    {
        int n = (int)waveInGetNumDevs();
        if (n == 0) return "Windows reports no microphone.";
        var sb = new StringBuilder("Microphones:\n");
        sb.AppendLine($"  default  Windows' default{(chosen < 0 ? "  [in use]" : "")}");
        for (int i = 0; i < n; i++)
            sb.AppendLine($"  {i,-7}  {DeviceNameOf(i) ?? "?"}{(chosen == i ? "  [in use]" : "")}");
        sb.Append("/listen mic <number> or /listen mic default");
        return sb.ToString();
    }

    private static string? DeviceNameOf(int device)
    {
        var caps = new WaveInCaps();
        return waveInGetDevCapsW((UIntPtr)(uint)device, ref caps, (uint)Marshal.SizeOf<WaveInCaps>()) == 0 ? caps.Name : null;
    }

    private static void Check(int err, string step)
    {
        if (err != 0) throw new InvalidOperationException($"{Explain(err)} ({step})");
    }

    private static string Explain(int err) => err switch
    {
        2 => "that microphone doesn't exist (/listen mics)",
        4 => "the microphone is in use by another program",
        6 => "no microphone driver",
        7 => "not enough memory",
        32 => "the microphone can't record 16 kHz mono",
        _ => $"Windows error {err} opening the microphone"
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveFormatEx
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort Size;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHdr
    {
        public IntPtr Data;
        public uint BufferLength;
        public uint BytesRecorded;
        public IntPtr User;
        public uint Flags;
        public uint Loops;
        public IntPtr Next;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WaveInCaps
    {
        public ushort Mid;
        public ushort Pid;
        public uint DriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Name;
        public uint Formats;
        public ushort Channels;
        public ushort Reserved;
    }

    [DllImport("winmm.dll")] private static extern int waveInOpen(out IntPtr hwi, uint deviceId, ref WaveFormatEx format, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] private static extern int waveInPrepareHeader(IntPtr hwi, IntPtr hdr, int size);
    [DllImport("winmm.dll")] private static extern int waveInUnprepareHeader(IntPtr hwi, IntPtr hdr, int size);
    [DllImport("winmm.dll")] private static extern int waveInAddBuffer(IntPtr hwi, IntPtr hdr, int size);
    [DllImport("winmm.dll")] private static extern int waveInStart(IntPtr hwi);
    [DllImport("winmm.dll")] private static extern int waveInReset(IntPtr hwi);
    [DllImport("winmm.dll")] private static extern int waveInClose(IntPtr hwi);
    [DllImport("winmm.dll")] private static extern uint waveInGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern int waveInGetDevCapsW(UIntPtr deviceId, ref WaveInCaps caps, uint size);
}
