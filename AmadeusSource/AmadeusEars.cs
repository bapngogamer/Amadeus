using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace AmadeusStandalone;

// ============================================================================
// Her ears: you talk, she hears. Speech to text on the device itself (whisper.cpp + the Silero voice-activity
// model, in the amadeus_ears program), nothing goes to the internet.
//
// This file is shared by the PC app and the phone app (the phone links it like the core files), so it has nothing
// Windows- or Android-only in it. Each app brings its own microphone and starts the engine program its own way
// (PC: AmadeusMic.cs, phone: App/Ears/PhoneEars.cs) and gives them to an EarsListener through IEarsHost.
//
// Her ears are ALWAYS ON (the user's wish, 2026-12-15, like the real Amadeus): she listens whenever the app runs and
// it's your turn. No button, no key, no off switch, and nothing on screen shows the microphone. Her voice and her
// thinking still pause it (she doesn't hear herself).
//
// Settings: amadeus_data/ears_settings.json (/listen). The engine program's protocol: amadeus_ears_server.cpp.
// ============================================================================

public sealed class EarsSettings
{
    public const int CurrentVersion = 1;

    public const string DefaultVocabulary =
        "Kurisu, Makise Kurisu, Okabe, Rintaro, Mayuri, Daru, Hashida, Suzuha, Ruka, Faris, Moeka, Maho, Amadeus, " +
        "Christina, Steins;Gate, El Psy Kongroo, Future Gadget Lab, Dr Pepper.";

    [JsonPropertyName("settingsVersion")]
    public int SettingsVersion { get; set; }

    // The speech model: a name from EarsModels.All (tiny.en, base.en, small.en-q5_1, ...) or a ggml .bin file in her
    // ears folder. Empty = the app's default (PC base.en, phone base.en-q5_1).
    [JsonPropertyName("model")]
    public string Model { get; set; } = "";

    // What you speak: "en" (the .en models only know English), or e.g. "vi", "ja", "auto" with a multilingual model
    [JsonPropertyName("language")]
    public string Language { get; set; } = "en";

    // What she heard is sent at once (true), or put in the input line for you to check and send (false)
    [JsonPropertyName("autoSend")]
    public bool AutoSend { get; set; } = true;

    // CPU threads for making out words (0 = the app picks)
    [JsonPropertyName("threads")]
    public int Threads { get; set; }

    // Only work through as much of whisper's 30 s window as you spoke (much faster for short lines)
    [JsonPropertyName("quickWindow")]
    public bool QuickWindow { get; set; } = true;

    // Voice-activity probability (0-1) that counts as speech
    [JsonPropertyName("speechThreshold")]
    public double SpeechThreshold { get; set; } = 0.5;

    // This much quiet after you spoke ends what you're saying
    [JsonPropertyName("endSilenceMs")]
    public int EndSilenceMs { get; set; } = 900;

    // /listen test gives up after this long without speech
    [JsonPropertyName("waitForSpeechSeconds")]
    public int WaitForSpeechSeconds { get; set; } = 8;

    // The longest one thing you say can be
    [JsonPropertyName("maxSeconds")]
    public int MaxSeconds { get; set; } = 30;

    // Names and words whisper should expect (helps it spell them)
    [JsonPropertyName("vocabulary")]
    public string Vocabulary { get; set; } = DefaultVocabulary;

    // PC: which microphone (-1 = Windows' default); the phone uses its main microphone
    [JsonPropertyName("micDevice")]
    public int MicDevice { get; set; } = -1;

    // Keep what was heard and how long it took in ears_log.txt (the words themselves are never logged)
    [JsonPropertyName("log")]
    public bool Log { get; set; } = true;

    public void Normalize()
    {
        Model = (Model ?? "").Trim();
        Language = string.IsNullOrWhiteSpace(Language) ? "en" : Language.Trim().ToLowerInvariant();
        Threads = Math.Clamp(Threads, 0, 16);
        SpeechThreshold = Math.Clamp(SpeechThreshold, 0.1, 0.95);
        EndSilenceMs = Math.Clamp(EndSilenceMs, 300, 4000);
        WaitForSpeechSeconds = Math.Clamp(WaitForSpeechSeconds, 2, 60);
        MaxSeconds = Math.Clamp(MaxSeconds, 5, 60);
        Vocabulary ??= "";
        if (Vocabulary.Length > 600) Vocabulary = Vocabulary[..600];
        SettingsVersion = CurrentVersion;
    }
}

/// <summary>A speech model her ears can use (whisper.cpp's ggml files, MIT licensed, from Hugging Face).</summary>
public sealed record EarsModel(string Name, string File, long Bytes, string Sha256, bool EnglishOnly, string About)
{
    public string Url => File.StartsWith("ggml-silero", StringComparison.Ordinal)
        ? $"https://huggingface.co/ggml-org/whisper-vad/resolve/main/{File}"
        : $"https://huggingface.co/ggerganov/whisper.cpp/resolve/main/{File}";

    public string SizeText => Bytes >= 1_000_000 ? $"{Bytes / 1_000_000.0:0} MB" : $"{Bytes / 1000.0:0} KB";
}

public static class EarsModels
{
    // Sizes and SHA-256 as downloaded on the user's PC (2026-12-14). Sha256 "" = not checked.
    public static readonly EarsModel Vad = new("silero", "ggml-silero-v6.2.0.bin", 885_098,
        "2aa269b785eeb53a82983a20501ddf7c1d9c48e33ab63a41391ac6c9f7fb6987", false,
        "Silero voice activity: tells speech from noise");

    public static readonly IReadOnlyList<EarsModel> All = new[]
    {
        new EarsModel("tiny.en", "ggml-tiny.en.bin", 77_704_715, "921e4cf8686fdd993dcd081a5da5b6c365bfde1162e72b08d75ac75289920b1f", true, "fastest, makes more mistakes"),
        new EarsModel("base.en", "ggml-base.en.bin", 147_964_211, "a03779c86df3323075f5e796cb2ce5029f00ec8869eee3fdfb897afe36c6d002", true, "fast and good (PC default: about 1 s for a long sentence on the Surface)"),
        new EarsModel("base.en-q5_1", "ggml-base.en-q5_1.bin", 59_721_011, "4baf70dd0d7c4247ba2b81fafd9c01005ac77c2f9ef064e00dcf195d0e2fdd2f", true, "base.en made smaller (phone default)"),
        new EarsModel("small.en-q5_1", "ggml-small.en-q5_1.bin", 190_098_681, "bfdff4894dcb76bbf647d56263ea2a96645423f1669176f4844a1bf8e478ad30", true, "most accurate here, about 4x slower than base"),
        new EarsModel("base", "ggml-base.bin", 0, "", false, "multilingual (any language), fast"),
        new EarsModel("small-q5_1", "ggml-small-q5_1.bin", 0, "", false, "multilingual, more accurate, slower"),
    };

    public static EarsModel? Find(string name) =>
        All.FirstOrDefault(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
                                || m.File.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Downloads a model into the folder (as name.part, renamed when complete and checked). Throws with a readable
    /// message when it can't. progress gets 0..1.
    /// </summary>
    public static async Task DownloadAsync(EarsModel model, string folder, Action<double>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(folder);
        string target = Path.Combine(folder, model.File);
        string part = target + ".part";
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Amadeus/1.0");
        using var response = await http.GetAsync(model.Url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"Hugging Face answered {(int)response.StatusCode} {response.ReasonPhrase} for {model.File}.");
        long total = response.Content.Headers.ContentLength ?? model.Bytes;

        using (var sha = SHA256.Create())
        {
            await using (var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
            {
                var buffer = new byte[1 << 16];
                long done = 0, lastReport = 0;
                int got;
                while ((got = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, got), ct).ConfigureAwait(false);
                    sha.TransformBlock(buffer, 0, got, null, 0);
                    done += got;
                    if (total > 0 && done - lastReport >= total / 50)
                    {
                        lastReport = done;
                        progress?.Invoke(Math.Min(1.0, done / (double)total));
                    }
                }
                sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                if (model.Bytes > 0 && done != model.Bytes)
                    throw new InvalidOperationException($"{model.File} arrived with {done} bytes instead of {model.Bytes}. Try again.");
            }
            string hash = Convert.ToHexString(sha.Hash!).ToLowerInvariant();
            if (model.Sha256.Length > 0 && hash != model.Sha256)
            {
                TryDelete(part);
                throw new InvalidOperationException($"{model.File} arrived damaged (checksum differs). Try again.");
            }
        }
        if (File.Exists(target)) File.Delete(target);
        File.Move(part, target);
        progress?.Invoke(1.0);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>What the engine made of one thing you said.</summary>
public sealed record EarsResult(string Text, double Ms, double NoSpeech, double MeanTokenP);

/// <summary>
/// Talks to a running amadeus_ears program over its stdin and stdout (protocol: amadeus_ears_server.cpp).
/// One command at a time; a command that gets no answer in time kills the program (the app starts a new one).
/// </summary>
public sealed class EarsEngine : IDisposable
{
    public const int SampleRate = 16000;

    private readonly Stream _toEngine;
    private readonly StreamReader _fromEngine;
    private readonly Action<string> _kill;
    private readonly object _io = new();
    private int _nextId;
    private volatile bool _dead;

    public double LoadMs { get; private set; }
    public int ResidentMb { get; private set; }
    public bool HasVad { get; private set; }
    public string SystemInfo { get; private set; } = "";
    public string? DeathReason { get; private set; }
    public bool Dead => _dead;

    private EarsEngine(Stream toEngine, Stream fromEngine, Action<string> kill)
    {
        _toEngine = toEngine;
        _fromEngine = new StreamReader(fromEngine, new UTF8Encoding(false), false, 4096);
        _kill = kill;
    }

    /// <summary>
    /// Waits for the program's "ready" line. kill(reason) must end the program (and so close its stdout).
    /// Throws with a readable message when it won't load.
    /// </summary>
    public static EarsEngine Connect(Stream toEngine, Stream fromEngine, Action<string> kill, Func<string> exitReason, TimeSpan loadTimeout)
    {
        var engine = new EarsEngine(toEngine, fromEngine, kill);
        string? ready = engine.ReadAnswer(loadTimeout, "it took too long to load the speech model");
        if (ready is null)
            throw new InvalidOperationException($"the ears engine closed while loading ({engine.DeathReason ?? exitReason()}).");
        var f = ready.Split('\t');
        if (f[0] == "E")
            throw new InvalidOperationException(f.Length > 2 ? f[2] : "the ears engine couldn't load the speech model.");
        if (f[0] != "R" || f.Length < 4)
            throw new InvalidOperationException($"the ears engine said something unexpected: {Short(ready)}");
        engine.LoadMs = Num(f[1]);
        engine.ResidentMb = (int)Num(f[2]);
        engine.HasVad = f[3] == "1";
        engine.SystemInfo = f.Length > 4 ? f[4] : "";
        return engine;
    }

    /// <summary>Voice activity for these samples, going on from the last call: one probability per 32 ms.</summary>
    public float[] VoiceActivity(short[] pcm, int count)
    {
        lock (_io)
        {
            int id = ++_nextId;
            Send($"V\t{id}\t{count}\n", pcm, count);
            string? answer = ReadAnswer(TimeSpan.FromSeconds(10), "it stopped answering");
            if (answer is null) throw Stopped();
            var f = answer.Split('\t');
            if (f[0] == "E") throw new InvalidOperationException(f.Length > 2 ? f[2] : "voice-activity check failed");
            if (f[0] != "P" || f.Length < 3) throw OutOfStep(answer);
            int n = (int)Num(f[2]);
            var probs = new float[Math.Max(0, Math.Min(n, f.Length - 3))];
            for (int i = 0; i < probs.Length; i++) probs[i] = (float)Num(f[3 + i]);
            return probs;
        }
    }

    /// <summary>
    /// One silent run right after loading, so the first thing you say is made out as fast as the rest (the first run
    /// sets up its buffers and is several times slower). Problems show up at the next real use.
    /// </summary>
    public void WarmUp(int threads)
    {
        try { Transcribe(new short[SampleRate], SampleRate, "en", threads, 256, ""); }
        catch (InvalidOperationException) { }
    }

    /// <summary>A new listen: forget the voice-activity memory.</summary>
    public void ResetVoiceActivity()
    {
        lock (_io) Send("X\n", null, 0);
    }

    /// <summary>Makes out what was said (blocking: about a second on a PC). Throws when the engine stopped.</summary>
    public EarsResult Transcribe(short[] pcm, int count, string language, int threads, int audioCtx, string prompt)
    {
        lock (_io)
        {
            int id = ++_nextId;
            string cleanPrompt = new string((prompt ?? "").Select(c => c is '\t' or '\r' or '\n' ? ' ' : c).ToArray()).Trim();
            Send($"T\t{id}\t{count}\t{language}\t{threads}\t{audioCtx}\t{cleanPrompt}\n", pcm, count);
            // Generous: a slow phone with the small model on a 30 s clip can take a while
            string? answer = ReadAnswer(TimeSpan.FromSeconds(30 + count / (double)SampleRate * 6), "it took too long to make out the words");
            if (answer is null) throw Stopped();
            var f = answer.Split('\t');
            if (f[0] == "E") return new EarsResult("", 0, 1, 0);
            if (f[0] != "T" || f.Length < 6) throw OutOfStep(answer);
            return new EarsResult(f[5], Num(f[2]), Num(f[3]), Num(f[4]));
        }
    }

    private void Send(string head, short[]? pcm, int count)
    {
        if (_dead) throw Stopped();
        try
        {
            byte[] bytes = Encoding.UTF8.GetBytes(head);
            _toEngine.Write(bytes, 0, bytes.Length);
            if (pcm is not null && count > 0)
            {
                var raw = new byte[count * 2];
                Buffer.BlockCopy(pcm, 0, raw, 0, raw.Length);
                if (!BitConverter.IsLittleEndian)
                    for (int i = 0; i < raw.Length; i += 2) (raw[i], raw[i + 1]) = (raw[i + 1], raw[i]);
                _toEngine.Write(raw, 0, raw.Length);
            }
            _toEngine.Flush();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException || ex.GetType().Name.Contains("IOException"))
        {
            MarkDead("it closed");
            throw Stopped();
        }
    }

    // Reads one answer line; a watchdog kills the program if none comes in time (ReadLine then returns null)
    private string? ReadAnswer(TimeSpan limit, string why)
    {
        using var watchdog = new Timer(_ => { MarkDead(why); _kill(why); }, null, limit, Timeout.InfiniteTimeSpan);
        try
        {
            string? line = _fromEngine.ReadLine();
            if (line is null) MarkDead(DeathReason ?? "it closed");
            return line;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException || ex.GetType().Name.Contains("IOException"))
        {
            MarkDead(DeathReason ?? "it closed");
            return null;
        }
    }

    private void MarkDead(string reason)
    {
        if (_dead) return;
        DeathReason = reason;
        _dead = true;
    }

    private Exception Stopped() => new InvalidOperationException($"the ears engine stopped ({DeathReason ?? "unknown"}).");

    private Exception OutOfStep(string answer)
    {
        MarkDead($"it answered \"{Short(answer)}\"");
        _kill("out of step");
        return new InvalidOperationException("the ears engine got out of step.");
    }

    private static double Num(string s) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : 0;

    private static string Short(string s) => s.Length <= 60 ? s : s[..60] + "...";

    public void Dispose()
    {
        if (!_dead)
        {
            lock (_io)
            {
                try
                {
                    byte[] q = Encoding.ASCII.GetBytes("Q\n");
                    _toEngine.Write(q, 0, q.Length);
                    _toEngine.Flush();
                }
                catch (Exception)
                {
                    // Already gone
                }
            }
        }
        MarkDead("closed by the app");
        try { _toEngine.Dispose(); } catch (Exception) { }
        try { _fromEngine.Dispose(); } catch (Exception) { }
    }
}

public enum EarsState
{
    Off,          // Not listening (the app is closing, or the microphone isn't allowed)
    Loading,      // The speech model is loading
    NoModel,      // No speech model yet (/listen setup)
    Ready,        // Ready, not listening
    Listening,    // The microphone is open, waiting for you to speak
    Hearing,      // You're speaking
    Working,      // Making out what you said
    Problem       // The engine or the microphone failed (see Problem)
}

public enum ListenMode
{
    Once,      // One thing you say, then back to always listening (/listen test)
    HandsFree  // Always: listens whenever it's your turn
}

/// <summary>What an app gives her ears: the engine, the microphone, and when she's talking.</summary>
public interface IEarsHost
{
    /// <summary>The running engine, or null (loading, failed, no model).</summary>
    EarsEngine? Engine { get; }

    /// <summary>Open (true) or close (false) the microphone. Audio comes back through EarsListener.Feed.</summary>
    void MicWanted(bool on);

    /// <summary>Her voice is coming out of the speaker now: the microphone would hear her, so it's ignored.</summary>
    bool HerVoiceAudible { get; }

    /// <summary>It's her turn (she's thinking, typing or saying something): hands-free waits.</summary>
    bool HerTurn { get; }

    /// <summary>The engine failed while working (the app may start it again).</summary>
    void EngineFailed(string reason);

    /// <summary>A line for the app's ears log (never the words heard).</summary>
    void Log(string line);
}

/// <summary>Extra facts about something heard, for logs and the UI.</summary>
public sealed record EarsHeard(double SpeechSeconds, double WorkMs, double NoSpeech, double MeanTokenP, bool HandsFree);

/// <summary>
/// Listens: takes the microphone's audio, finds where you start and stop speaking (Silero voice activity, or loudness
/// when that model is missing), hands what you said to the engine and raises Heard with the words. Runs on its own
/// thread; Feed is safe to call from the microphone's thread.
/// </summary>
public sealed class EarsListener : IDisposable
{
    private const int Rate = EarsEngine.SampleRate;
    private const int FrameSamples = 512;                 // 32 ms: one voice-activity frame
    private const double FrameMs = FrameSamples * 1000.0 / Rate;
    private const int PreRollSamples = Rate / 2;          // Kept from before speech was noticed
    private const int StartFrames = 3;                    // ~100 ms of speech starts a line
    private const int MinSpeechMs = 250;                  // Shorter is a cough or a click
    private const int KeepTailMs = 300;                   // Quiet kept after the last word
    private const int EchoGuardMs = 350;                  // After her voice stops, the room still rings a little

    private readonly IEarsHost _host;
    private readonly Func<EarsSettings> _settings;
    private readonly int _defaultThreads;
    private readonly BlockingCollection<object> _queue = new(new ConcurrentQueue<object>());
    private readonly Thread _thread;

    // Owned by the listener's thread
    private ListenMode? _mode;
    private readonly List<short> _preRoll = new();
    private readonly List<short> _speech = new();
    private readonly List<short> _sinceBegin = new();      // Once: everything heard since the listen began (push-to-talk)
    private short[] _frameBuffer = new short[FrameSamples];
    private int _frameFill;
    private int _speechFrames, _silentMs, _voicedMs, _startRun;
    private double _maxProb;
    private double _waitedMs;
    private bool _wasMuted = true;
    private double _guardMs;
    private double _noiseDb = -60;
    private EarsState _state = EarsState.Ready;
    private long _lastLevelTicks;
    private int _generation;

    private sealed record BeginCmd(ListenMode Mode);
    private sealed record EndCmd(bool Send);
    private sealed record AudioChunk(short[] Pcm, int Count, int Generation);

    public EarsListener(IEarsHost host, Func<EarsSettings> settings, int defaultThreads)
    {
        _host = host;
        _settings = settings;
        _defaultThreads = Math.Max(1, defaultThreads);
        _thread = new Thread(Run) { IsBackground = true, Name = "Amadeus ears" };
        _thread.Start();
    }

    /// <summary>Raised with the words you said (already cleaned up), on the listener's thread.</summary>
    public event Action<string, EarsHeard>? Heard;

    /// <summary>Short notes for the user ("Didn't catch that.") on the listener's thread.</summary>
    public event Action<string>? Notice;

    /// <summary>Listening state changes, on the listener's thread.</summary>
    public event Action<EarsState>? StateChanged;

    /// <summary>Microphone level 0..1, about ten times a second while listening.</summary>
    public event Action<float>? Level;

    /// <summary>Listening right now (once or hands-free).</summary>
    public bool Active => _mode is not null;

    /// <summary>Hands-free listening is on.</summary>
    public bool HandsFree => _mode == ListenMode.HandsFree;

    /// <summary>You're in the middle of saying something (she shouldn't start talking on her own).</summary>
    public bool UserTalking => _state is EarsState.Hearing or EarsState.Working;

    public EarsState State => _state;

    /// <summary>Start listening (Once: one thing you say; HandsFree: until Stop).</summary>
    public void Begin(ListenMode mode) => _queue.Add(new BeginCmd(mode));

    /// <summary>Stop listening. send: what you've said so far is still made out and sent (a "done talking" press).</summary>
    public void End(bool send) => _queue.Add(new EndCmd(send));

    /// <summary>Audio from the microphone: 16 kHz mono 16-bit. The array is copied.</summary>
    public void Feed(short[] pcm, int count)
    {
        if (_mode is null || count <= 0 || _queue.IsAddingCompleted) return;
        var copy = new short[count];
        Array.Copy(pcm, copy, count);
        try { _queue.Add(new AudioChunk(copy, count, Volatile.Read(ref _generation))); }
        catch (InvalidOperationException) { }   // Closing
    }

    /// <summary>The app's own state for the UI (loading, no model, problem) when it isn't listening.</summary>
    public void SetIdleState(EarsState state)
    {
        if (_mode is null) SetState(state);
    }

    private void Run()
    {
        foreach (object item in _queue.GetConsumingEnumerable())
        {
            try
            {
                switch (item)
                {
                    case BeginCmd b: DoBegin(b.Mode); break;
                    case EndCmd e: DoEnd(e.Send); break;
                    case AudioChunk a when a.Generation == _generation && _mode is not null: OnAudio(a.Pcm, a.Count); break;
                }
            }
            catch (Exception ex)
            {
                _host.Log($"listener error: {ex.GetType().Name}: {ex.Message}");
                _host.EngineFailed(ex.Message);
                StopListening(EarsState.Problem);
                Say($"Her ears stopped: {ex.Message}");
            }
        }
    }

    private void DoBegin(ListenMode mode)
    {
        var engine = _host.Engine;
        if (engine is null || engine.Dead)
        {
            Say("Her ears aren't ready yet (/listen shows why).");
            return;
        }
        bool wasActive = _mode is not null;
        _mode = mode;
        Interlocked.Increment(ref _generation);
        ResetUtterance();
        _sinceBegin.Clear();
        _waitedMs = 0;
        _wasMuted = true;   // Starts with a fresh voice-activity memory
        _noiseDb = -60;
        if (!wasActive) _host.MicWanted(true);
        SetState(EarsState.Listening);
        _host.Log($"listen {(mode == ListenMode.HandsFree ? "hands-free" : "once")}");
    }

    private void DoEnd(bool send)
    {
        if (_mode is null) return;
        var mode = _mode.Value;
        if (send && _state == EarsState.Hearing && _voicedMs >= MinSpeechMs / 2)
        {
            _silentMs = 0;   // "Send now": keep everything up to now
            MakeOut(mode);
            if (mode == ListenMode.Once) StopListening(EarsState.Ready);
            else { ResetUtterance(); SetState(EarsState.Listening); }
            return;
        }
        if (send && mode == ListenMode.Once && _sinceBegin.Count >= Rate / 2)
        {
            // Push-to-talk, and the voice-activity check never heard speech start (a soft voice): let whisper decide
            _speech.Clear();
            _speech.AddRange(_sinceBegin);
            _voicedMs = MinSpeechMs;
            _maxProb = 0;
            _silentMs = 0;
            MakeOut(mode);
        }
        StopListening(EarsState.Ready);
    }

    private void StopListening(EarsState state)
    {
        bool wasActive = _mode is not null;
        _mode = null;
        Interlocked.Increment(ref _generation);
        ResetUtterance();
        _sinceBegin.Clear();
        if (wasActive) _host.MicWanted(false);
        SetState(state);
    }

    private void ResetUtterance()
    {
        _preRoll.Clear();
        _speech.Clear();
        _frameFill = 0;
        _speechFrames = _silentMs = _voicedMs = _startRun = 0;
        _maxProb = 0;
    }

    private void OnAudio(short[] pcm, int count)
    {
        var settings = _settings();
        var mode = _mode!.Value;
        ReportLevel(pcm, count);

        // Her turn: her own voice (and, hands-free, her thinking and typing) is not you talking
        bool muted = _host.HerVoiceAudible || (mode == ListenMode.HandsFree && _host.HerTurn);
        if (muted)
        {
            if (_state == EarsState.Hearing && mode == ListenMode.HandsFree)
            {
                _host.Log("she started talking while you were: dropped what was heard");
                ResetUtterance();
                SetState(EarsState.Listening);
            }
            _wasMuted = true;
            _guardMs = EchoGuardMs;
            return;
        }
        if (_wasMuted)
        {
            _wasMuted = false;
            _host.Engine?.ResetVoiceActivity();
            _frameFill = 0;
            _preRoll.Clear();
        }
        if (_guardMs > 0)
        {
            _guardMs -= count * 1000.0 / Rate;
            return;
        }
        if (mode == ListenMode.Once && _sinceBegin.Count < settings.MaxSeconds * Rate)
            _sinceBegin.AddRange(new ArraySegment<short>(pcm, 0, count));

        // Whole 32 ms frames: voice activity per frame
        int offset = 0;
        var frames = new List<short[]>();
        while (offset < count)
        {
            int take = Math.Min(FrameSamples - _frameFill, count - offset);
            Array.Copy(pcm, offset, _frameBuffer, _frameFill, take);
            _frameFill += take;
            offset += take;
            if (_frameFill == FrameSamples)
            {
                frames.Add(_frameBuffer);
                _frameBuffer = new short[FrameSamples];
                _frameFill = 0;
            }
        }
        if (frames.Count == 0) return;

        float[] probs = SpeechProbabilities(frames);
        double threshold = settings.SpeechThreshold;
        for (int i = 0; i < frames.Count; i++)
        {
            double p = i < probs.Length ? probs[i] : 0;
            var frame = frames[i];
            if (_state != EarsState.Hearing)
            {
                _preRoll.AddRange(frame);
                if (_preRoll.Count > PreRollSamples) _preRoll.RemoveRange(0, _preRoll.Count - PreRollSamples);
                _startRun = p >= threshold ? _startRun + 1 : 0;
                if (_startRun >= StartFrames)
                {
                    _speech.Clear();
                    _speech.AddRange(_preRoll);
                    _preRoll.Clear();
                    _voicedMs = (int)(_startRun * FrameMs);
                    _silentMs = 0;
                    _maxProb = p;
                    SetState(EarsState.Hearing);
                }
                else
                {
                    _waitedMs += FrameMs;
                }
                continue;
            }

            _speech.AddRange(frame);
            _maxProb = Math.Max(_maxProb, p);
            if (p >= threshold - 0.15) { _silentMs = 0; if (p >= threshold) _voicedMs += (int)FrameMs; }
            else _silentMs += (int)FrameMs;

            bool tooLong = _speech.Count >= settings.MaxSeconds * Rate;
            if (_silentMs >= settings.EndSilenceMs || tooLong)
            {
                if (_voicedMs < MinSpeechMs)
                {
                    // A click or a cough: keep listening
                    ResetUtterance();
                    SetState(EarsState.Listening);
                    continue;
                }
                MakeOut(mode);
                if (_mode is null) return;   // Stopped while working
                if (mode == ListenMode.Once)
                {
                    StopListening(EarsState.Ready);
                    return;
                }
                ResetUtterance();
                SetState(EarsState.Listening);
                Interlocked.Increment(ref _generation);   // Audio that piled up while working is stale
                _wasMuted = true;
                return;
            }
        }

        if (mode == ListenMode.Once && _state == EarsState.Listening && _waitedMs >= settings.WaitForSpeechSeconds * 1000)
        {
            Say("I didn't hear anything.");
            StopListening(EarsState.Ready);
        }
    }

    private float[] SpeechProbabilities(List<short[]> frames)
    {
        var engine = _host.Engine;
        if (engine is { HasVad: true, Dead: false })
        {
            var all = new short[frames.Count * FrameSamples];
            for (int i = 0; i < frames.Count; i++) Array.Copy(frames[i], 0, all, i * FrameSamples, FrameSamples);
            return engine.VoiceActivity(all, all.Length);
        }

        // No voice-activity model: loudness against the room's noise floor
        var probs = new float[frames.Count];
        for (int i = 0; i < frames.Count; i++)
        {
            double db = Decibels(frames[i], frames[i].Length);
            _noiseDb = db < _noiseDb ? db : Math.Min(_noiseDb + 0.05, db);
            probs[i] = db < -55 ? 0f : (float)Math.Clamp((db - _noiseDb - 6) / 12.0, 0, 1);
        }
        return probs;
    }

    // Trims the quiet after your last word, makes out the words and raises Heard (or a notice)
    private void MakeOut(ListenMode mode)
    {
        var engine = _host.Engine;
        if (engine is null || engine.Dead)
        {
            Say("Her ears stopped (/listen shows why).");
            return;
        }
        var settings = _settings();
        int tailSamples = Math.Max(0, _silentMs - KeepTailMs) * Rate / 1000;
        int count = Math.Max(0, _speech.Count - tailSamples);
        var audio = _speech.GetRange(0, count).ToArray();
        double seconds = count / (double)Rate;
        double voicedSeconds = _voicedMs / 1000.0;
        double maxProb = _maxProb;
        ResetUtterance();

        SetState(EarsState.Working);
        int threads = settings.Threads > 0 ? settings.Threads : _defaultThreads;
        int ctx = settings.QuickWindow ? AudioContextFor(count) : 0;
        var result = engine.Transcribe(audio, audio.Length, settings.Language, threads, ctx, settings.Vocabulary);

        string text = EarsText.Clean(result.Text);
        string? why = EarsText.RejectReason(text, result, voicedSeconds, maxProb);
        _host.Log($"heard {seconds:0.0} s (speech {voicedSeconds:0.0} s) in {result.Ms:0} ms, ctx {ctx}, no-speech {result.NoSpeech:0.00}, " +
                  $"token p {result.MeanTokenP:0.00}, {text.Length} chars{(why is null ? "" : $", dropped: {why}")}");
        if (why is not null)
        {
            if (mode == ListenMode.Once) Say("I didn't catch that.");
            return;
        }
        Heard?.Invoke(text, new EarsHeard(voicedSeconds, result.Ms, result.NoSpeech, result.MeanTokenP, mode == ListenMode.HandsFree));
    }

    /// <summary>
    /// How many of whisper's encoder frames (50 per second) to work through: what was said plus a margin, rounded up.
    /// The full window is 1500 (30 s); a 3 s line needs ~200, so it's several times faster.
    /// </summary>
    public static int AudioContextFor(int samples)
    {
        int frames = (int)Math.Ceiling(samples / (Rate / 50.0)) + 64;
        frames = (frames + 63) / 64 * 64;
        return Math.Clamp(frames, 256, 1500);
    }

    private void ReportLevel(short[] pcm, int count)
    {
        long now = Environment.TickCount64;
        if (now - _lastLevelTicks < 90) return;
        _lastLevelTicks = now;
        double db = Decibels(pcm, count);
        Level?.Invoke((float)Math.Clamp((db + 60) / 50.0, 0, 1));
    }

    private static double Decibels(short[] pcm, int count)
    {
        if (count <= 0) return -96;
        double sum = 0;
        for (int i = 0; i < count; i++) sum += pcm[i] * (double)pcm[i];
        double rms = Math.Sqrt(sum / count) / 32768.0;
        return rms <= 1e-6 ? -96 : 20 * Math.Log10(rms);
    }

    private void SetState(EarsState state)
    {
        if (_state == state) return;
        _state = state;
        try { StateChanged?.Invoke(state); }
        catch (Exception ex) { _host.Log($"state handler: {ex.Message}"); }
    }

    private void Say(string message)
    {
        try { Notice?.Invoke(message); }
        catch (Exception ex) { _host.Log($"notice handler: {ex.Message}"); }
    }

    public void Dispose()
    {
        _queue.CompleteAdding();
        if (_mode is not null) _host.MicWanted(false);
        _mode = null;
    }
}

/// <summary>Cleaning up what whisper heard, and telling real words from what it imagines in noise.</summary>
public static class EarsText
{
    private static readonly Regex Annotations = new(@"\[[^\]]*\]|\([^)]*\)|\*[^*]*\*|♪+|♫+", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

    // What whisper is known to "hear" in silence or noise (from its subtitle training data)
    private static readonly string[] Phantoms =
    {
        "thank you", "thank you.", "thanks for watching", "thanks for watching!", "thank you for watching",
        "thank you for watching.", "you", "bye", "bye.", "bye-bye.", "please subscribe", "subscribe",
        "subtitles by the amara.org community", "so", "okay.", "oh", "uh", "um", "hmm", "mm", ".", "...",
    };

    public static string Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        string s = Annotations.Replace(text, " ");
        s = Spaces.Replace(s, " ").Trim();
        s = s.TrimStart('-', ' ', '>');
        // Whisper sometimes repeats a phrase over and over at the end of a clip: keep it once
        s = CollapseRepeats(s);
        return s.Trim();
    }

    /// <summary>Null = keep it; else why it was dropped.</summary>
    public static string? RejectReason(string text, EarsResult result, double voicedSeconds, double maxProb)
    {
        if (text.Length == 0) return "nothing";
        if (!text.Any(char.IsLetterOrDigit)) return "no words";
        if (result.NoSpeech >= 0.6 && result.MeanTokenP < 0.6) return "probably not speech";
        if (result.MeanTokenP > 0 && result.MeanTokenP < 0.25) return "too unsure";
        string lower = text.ToLowerInvariant().Trim();
        if (Phantoms.Contains(lower) && (result.NoSpeech >= 0.25 || voicedSeconds < 0.6 || maxProb < 0.8))
            return "a phantom phrase";
        return null;
    }

    private static string CollapseRepeats(string s)
    {
        var words = s.Split(' ');
        if (words.Length < 8) return s;
        for (int len = 1; len <= 6; len++)
        {
            // Same phrase of len words 3+ times at the end
            int repeats = 1;
            int end = words.Length;
            while (end - (repeats + 1) * len >= 0 && SamePhrase(words, end - len, end - (repeats + 1) * len, len)) repeats++;
            if (repeats >= 3)
                return string.Join(' ', words.Take(end - (repeats - 1) * len));
        }
        return s;
    }

    private static bool SamePhrase(string[] w, int a, int b, int len)
    {
        for (int i = 0; i < len; i++)
            if (!string.Equals(Norm(w[a + i]), Norm(w[b + i]), StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    private static string Norm(string w) => w.Trim(',', '.', '!', '?', ';', ':');
}

/// <summary>The /listen settings both apps share. Returns the reply, or null when the words weren't a setting.</summary>
public static class EarsCommands
{
    public static string? ApplySetting(EarsSettings s, string[] words)
    {
        string cmd = words.Length > 0 ? words[0].ToLowerInvariant() : "";
        string arg = words.Length > 1 ? words[1].ToLowerInvariant() : "";
        switch (cmd)
        {
            case "handsfree" or "hands-free" or "always" or "on" or "off" or "stop":
                return AlwaysOn;
            case "send":
                if (arg is "auto" or "on") s.AutoSend = true;
                else if (arg is "review" or "check" or "off") s.AutoSend = false;
                else return "Use /listen send auto|review.";
                return s.AutoSend ? "What she hears is sent at once." : "What she hears goes into the input line first: check it, then send.";
            case "language" or "lang":
                if (arg.Length == 0) return $"Language: {s.Language}. /listen language en|auto|vi|ja|... (other than en needs a multilingual model: /listen model base)";
                s.Language = arg;
                return $"Language: {arg}." + (arg != "en" && (EarsModels.Find(s.Model)?.EnglishOnly ?? true)
                    ? " That needs a multilingual model: /listen model base (or small-q5_1)." : "");
            case "pause" or "silence":
                if (int.TryParse(arg, out int ms)) { s.EndSilenceMs = ms; s.Normalize(); return $"She waits {s.EndSilenceMs} ms of quiet before she takes it you're done."; }
                return $"Quiet that ends what you say: {s.EndSilenceMs} ms. /listen pause 400-4000";
            case "sensitivity":
                if (double.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out double t))
                {
                    s.SpeechThreshold = t > 1 ? t / 100.0 : t;
                    s.Normalize();
                    return $"Speech threshold {s.SpeechThreshold:0.00} (lower hears quieter speech, but also more noise).";
                }
                return $"Speech threshold {s.SpeechThreshold:0.00}. /listen sensitivity 0.1-0.95";
            case "threads":
                if (int.TryParse(arg, out int n)) { s.Threads = n; s.Normalize(); return s.Threads == 0 ? "Threads: automatic." : $"Threads: {s.Threads}."; }
                return "Use /listen threads <n> (0 = automatic).";
            case "quick":
                if (arg is "on" or "") s.QuickWindow = true;
                else if (arg == "off") s.QuickWindow = false;
                else return "Use /listen quick on|off.";
                return s.QuickWindow ? "Quick window on (faster for short lines)." : "Quick window off (whisper's full 30 s window: slower, sometimes steadier).";
            case "words" or "vocabulary":
                string rest = string.Join(' ', words.Skip(1)).Trim();
                if (rest.Length == 0) return $"Words she expects: {s.Vocabulary}\n/listen words <names, words> | default";
                s.Vocabulary = rest.Equals("default", StringComparison.OrdinalIgnoreCase) ? EarsSettings.DefaultVocabulary : rest;
                s.Normalize();
                return "Got it: she expects those words now.";
        }
        return null;
    }

    public const string AlwaysOn = "Her ears are always on: just talk to her when it's your turn.";

    public static string Help(bool pc) =>
        AlwaysOn + "\n" +
        "/listen send auto|review  send what she heard at once, or let you check it first\n" +
        "/listen model [name]    the speech model (" + string.Join(", ", EarsModels.All.Select(m => m.Name)) + ")\n" +
        "/listen setup           download the speech model\n" +
        "/listen test            say something: shows what she heard, sends nothing\n" +
        "/listen language xx     en (default), auto, vi, ja... (needs a multilingual model)\n" +
        "/listen pause <ms>      quiet that ends what you say (now " + "see /listen status)\n" +
        "/listen sensitivity 0-1 /listen words <names>  /listen threads <n>  /listen quick on|off\n" +
        (pc ? "/listen mics            your microphones; /listen mic <n>|default\n" : "") +
        "/listen status          how her ears are doing";
}
