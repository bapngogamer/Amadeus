using System.Collections.Concurrent;
using System.Diagnostics;
using System.Media;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace AmadeusStandalone;

// ============================================================================
// Her voice (phase 3). She speaks her jp_text in Japanese, made on the CPU by qwen3-tts.cpp. Everything stays on this PC.
//
// Her voices (/voice speaker <name>):
//   amadeus    the Amadeus device voice from Steins;Gate 0 (her everyday voice)
//   kurisu     her own voice (saved for Kurisu mode)
//   phone      her voice over a phone line
//     These three are one model: starrydark/Makise_Kurisu_Qwen3_TTS, a fan-made Qwen3-TTS 1.7B voice trained on her
//     original Japanese voice. Unofficial fan model: private use only, nothing it makes is shared or sold, credit
//     starrydark. They can sigh and laugh on cue: [sigh] or [nv] in jp_text, right before the sound.
//   christina  her first voice, Christina TTS 1.5 (Loke-60000/christina-TTS-1.5-q4, a fan-made Qwen3-TTS 0.6B voice,
//     free to use with credit)
//
// Each voice folder (next to amadeus_sprites: amadeus_voice_kurisu for the first three, amadeus_voice for christina):
//   libqwen3tts.dll                 the engine (Windows x64, CPU, AVX2)
//   libqwen3tts-avx512.dll          the same engine for CPUs with AVX-512 (used when the engine setting allows it)
//   qwen3-tts-0.6b-f16.gguf         the voice model (the engine wants this name, whatever the model's size)
//   qwen3-tts-tokenizer-f16.gguf    the sound decoder (the same file in both folders)
//   *.spk                           the voices: amadeus.spk, kurisu.spk, phone.spk / christina-jp.spk
// Names she'd misread in kanji are given to her voice in kana: amadeus_data\voice_readings.txt (yours to edit).
// Settings: amadeus_data\voice_settings.json (/voice in the console). Timings: amadeus_data\voice_log.txt
// ============================================================================

public sealed class VoiceSettings
{
    // 2 = filter presets (v24), 3 = basic engine by default (v24b), 4 = smooth lines, 5 = the real-Kurisu voices
    // (amadeus becomes her voice when its files are there). Older files are moved over once.
    [JsonPropertyName("settingsVersion")]
    public int SettingsVersion { get; set; }

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    // amadeus, kurisu, phone or christina. /voice speaker <name> sets this, speaker and the sampling below.
    [JsonPropertyName("voice")]
    public string Voice { get; set; } = "";

    // Empty = the voice's own folder next to amadeus_sprites (amadeus_voice_kurisu, or amadeus_voice for christina)
    [JsonPropertyName("folder")]
    public string Folder { get; set; } = "";

    // avx2 = the basic engine (default). avx512 or auto = the AVX-512 engine when this CPU has it (it goes back to the
    // basic one by itself if it ever fails to start). In tests its sound decoder wasn't faster, so it's only worth a try
    // with /voice bench before and after.
    [JsonPropertyName("engine")]
    public string Engine { get; set; } = "avx2";

    // Her voice file in that folder. Only used when "voice" isn't one of hers (each of hers has its own file).
    [JsonPropertyName("speaker")]
    public string Speaker { get; set; } = "christina-jp.spk";

    // en, ja, zh, ko, de, fr, es, ru, it, pt
    [JsonPropertyName("language")]
    public string Language { get; set; } = "ja";

    // CPU threads for the voice. 0 = automatic (half the logical cores, at least 2). /voice bench finds the best.
    [JsonPropertyName("threads")]
    public int Threads { get; set; } = 0;

    // CPU threads for the voice while she's speaking: her sound, mouth and window need the CPU too, and the engine's
    // threads all wait for the slowest one at every step. 0 = automatic (two logical cores fewer, at most "threads").
    [JsonPropertyName("threadsWhileSpeaking")]
    public int ThreadsWhileSpeaking { get; set; } = 0;

    // 0-100. Loudness of her voice
    [JsonPropertyName("volume")]
    public int Volume { get; set; } = 90;

    // The "Amadeus" filter: clean, subtle, phone, digital, glitch, or custom (your own, below). /voice compare plays them all.
    [JsonPropertyName("preset")]
    public string Preset { get; set; } = "subtle";

    // 0-100: how strongly the preset is applied (100 = as designed, 0 = her clean voice)
    [JsonPropertyName("effect")]
    public int Effect { get; set; } = 100;

    // Your own filter, used when preset is "custom". Starts as a copy of "subtle".
    [JsonPropertyName("custom")]
    public FilterPreset Custom { get; set; } = FilterPreset.Subtle.Copy("custom", "your own settings");

    // How long her text waits for her voice before it types out anyway (the voice still plays when ready).
    // When her voice is clearly going to take longer than this, the text doesn't wait at all.
    [JsonPropertyName("waitForVoiceMs")]
    public int WaitForVoiceMs { get; set; } = 20000;

    // On: she starts a line only once she can say all of it without stopping halfway (on a PC that makes her voice
    // slower than she speaks, she starts later). Off: she starts as soon as her first sentence is ready and may stop
    // between sentences while the rest is still being made.
    [JsonPropertyName("smooth")]
    public bool Smooth { get; set; } = true;

    // Smooth lines: the longest pause she may make between two sentences (a short one sounds natural)
    [JsonPropertyName("maxPauseMs")]
    public int MaxPauseMs { get; set; } = 600;

    // Longest audio for one sentence, so a confused model can't ramble on
    [JsonPropertyName("maxSecondsPerSentence")]
    public int MaxSecondsPerSentence { get; set; } = 20;

    // Sampling, as her voice's author suggests (/voice speaker sets these: 0.9, 50, 1.0, 1.05 for amadeus, kurisu and
    // phone, whose model loops without them; 0.7, 20, 0.85, 1.1 for christina)
    [JsonPropertyName("temperature")]
    public float Temperature { get; set; } = 0.7f;

    [JsonPropertyName("topK")]
    public int TopK { get; set; } = 20;

    [JsonPropertyName("topP")]
    public float TopP { get; set; } = 0.85f;

    [JsonPropertyName("repetitionPenalty")]
    public float RepetitionPenalty { get; set; } = 1.1f;

    // Saves her last sentence as voice_last.wav in amadeus_data (for checking the sound)
    [JsonPropertyName("saveLastWav")]
    public bool SaveLastWav { get; set; } = false;
}

/// <summary>
/// One of her voices: its folder and voice file, its sampling, whether it can sigh and laugh on cue, and how fast
/// she speaks with it (seconds per beat, see VoiceService.Beats) until her own lines have shown it.
/// </summary>
public sealed record VoiceChoice(string Name, string About, string FolderName, string Speaker, long MinModelBytes,
                                 float Temperature, int TopK, float TopP, float RepetitionPenalty, bool Cues,
                                 double SecondsPerBeat)
{
    public const string KurisuFolder = "amadeus_voice_kurisu";
    public const string ChristinaFolder = "amadeus_voice";

    // The real-Kurisu model (starrydark/Makise_Kurisu_Qwen3_TTS, 1.7B): three voices in one model
    public static readonly VoiceChoice Amadeus = new("amadeus", "the Amadeus device voice from Steins;Gate 0",
        KurisuFolder, "amadeus.spk", 1_680_000_000, 0.9f, 50, 1.0f, 1.05f, true, 0.14);
    public static readonly VoiceChoice Kurisu = new("kurisu", "her own voice, saved for Kurisu mode",
        KurisuFolder, "kurisu.spk", 1_680_000_000, 0.9f, 50, 1.0f, 1.05f, true, 0.14);
    public static readonly VoiceChoice Phone = new("phone", "her voice over a phone line",
        KurisuFolder, "phone.spk", 1_680_000_000, 0.9f, 50, 1.0f, 1.05f, true, 0.14);
    // Her first voice (Christina TTS 1.5, 0.6B)
    public static readonly VoiceChoice Christina = new("christina", "her first voice, Christina TTS",
        ChristinaFolder, "christina-jp.spk", 1_000_000_000, 0.7f, 20, 0.85f, 1.1f, false, 0.12);

    public static readonly IReadOnlyList<VoiceChoice> All = new[] { Amadeus, Kurisu, Phone, Christina };

    public static VoiceChoice? Find(string? name) =>
        All.FirstOrDefault(v => string.Equals(v.Name, (name ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>What /voice speaker did.</summary>
public enum VoiceSwitch { Unknown, Same, NextLine, Loading }

/// <summary>One sound for the Amadeus filter. Mixes are 0-1, at full effect strength.</summary>
public sealed class FilterPreset
{
    [JsonPropertyName("name")] public string Name { get; set; } = "custom";
    [JsonPropertyName("about")] public string About { get; set; } = "";
    // Tone: cut below / above (Hz), and a lift in the "presence" range that makes a voice come forward
    [JsonPropertyName("highPassHz")] public double HighPassHz { get; set; } = 40;
    [JsonPropertyName("lowPassHz")] public double LowPassHz { get; set; } = 12000;
    [JsonPropertyName("presenceDb")] public double PresenceDb { get; set; }
    [JsonPropertyName("presenceHz")] public double PresenceHz { get; set; } = 3000;
    // Soft saturation, like a small, pushed speaker (0-1)
    [JsonPropertyName("drive")] public double Drive { get; set; }
    // Digital grain: fewer levels and a lower sample rate, mixed under the voice
    [JsonPropertyName("crushMix")] public double CrushMix { get; set; }
    [JsonPropertyName("crushBits")] public int CrushBits { get; set; } = 12;
    [JsonPropertyName("crushRateHz")] public int CrushRateHz { get; set; } = 16000;
    // Two slightly delayed, slowly moving copies: a doubled, synthetic shimmer
    [JsonPropertyName("chorusMix")] public double ChorusMix { get; set; }
    [JsonPropertyName("chorusDelayMs")] public double ChorusDelayMs { get; set; } = 15;
    [JsonPropertyName("chorusDepthMs")] public double ChorusDepthMs { get; set; } = 1.5;
    [JsonPropertyName("chorusRateHz")] public double ChorusRateHz { get; set; } = 0.5;
    // Ring modulation: a metallic, robotic edge
    [JsonPropertyName("ringMix")] public double RingMix { get; set; }
    [JsonPropertyName("ringHz")] public double RingHz { get; set; } = 70;
    // Very short echoes, the "inside a machine" ring
    [JsonPropertyName("metalMix")] public double MetalMix { get; set; }
    // A small, bright room behind her
    [JsonPropertyName("roomMix")] public double RoomMix { get; set; }
    // Tiny stutters, like a signal skipping (average number per second)
    [JsonPropertyName("glitchPerSecond")] public double GlitchPerSecond { get; set; }

    public FilterPreset Copy(string name, string? about = null)
    {
        var copy = (FilterPreset)MemberwiseClone();
        copy.Name = name;
        if (about is not null) copy.About = about;
        return copy;
    }

    public static readonly FilterPreset Clean = new()
    {
        Name = "clean", About = "her voice exactly as the model makes it"
    };

    public static readonly FilterPreset Subtle = new()
    {
        Name = "subtle", About = "a light digital shimmer and a little grain, still clear",
        HighPassHz = 130, LowPassHz = 9500, PresenceDb = 2, PresenceHz = 3200,
        CrushMix = 0.10, CrushBits = 12, CrushRateHz = 16000,
        ChorusMix = 0.22, ChorusDelayMs = 16, ChorusDepthMs = 1.2, ChorusRateHz = 0.45,
        MetalMix = 0.05, RoomMix = 0.10
    };

    public static readonly FilterPreset Phone = new()
    {
        Name = "phone", About = "through a phone speaker, narrow and a bit pushed",
        HighPassHz = 330, LowPassHz = 3600, PresenceDb = 3, PresenceHz = 1800,
        Drive = 0.35, CrushMix = 0.18, CrushBits = 10, CrushRateHz = 8000, RoomMix = 0.03
    };

    public static readonly FilterPreset Digital = new()
    {
        Name = "digital", About = "clearly a machine voice: doubled, metallic and grainy",
        HighPassHz = 160, LowPassHz = 7600, PresenceDb = 1.5, PresenceHz = 2800, Drive = 0.10,
        CrushMix = 0.28, CrushBits = 9, CrushRateHz = 12000,
        ChorusMix = 0.32, ChorusDelayMs = 12, ChorusDepthMs = 2.0, ChorusRateHz = 0.7,
        RingMix = 0.12, RingHz = 70, MetalMix = 0.16, RoomMix = 0.12
    };

    public static readonly FilterPreset Glitch = new()
    {
        Name = "glitch", About = "like subtle, with small skips as if the signal were unstable",
        HighPassHz = 130, LowPassHz = 9000, PresenceDb = 2, PresenceHz = 3200,
        CrushMix = 0.20, CrushBits = 10, CrushRateHz = 12000,
        ChorusMix = 0.22, ChorusDelayMs = 16, ChorusDepthMs = 1.2, ChorusRateHz = 0.45,
        MetalMix = 0.06, RoomMix = 0.10, GlitchPerSecond = 0.5
    };

    public static IReadOnlyList<FilterPreset> BuiltIn { get; } = new[] { Clean, Subtle, Phone, Digital, Glitch };
}

public enum VoiceStatus { None, Waiting, Playing, Done, Failed }

public sealed class VoiceService : IDisposable
{
    private const int SampleRate = 24000;
    private const int EnvelopeMs = 20;
    private const string Avx2Dll = "libqwen3tts.dll";
    private const string Avx512Dll = "libqwen3tts-avx512.dll";

    // The line /voice test and /voice compare use
    public const string TestLineEnglish = "This is Amadeus. Voice output test... Can you hear me?";
    public const string TestLineJapanese = "こちらはアマデウス。音声出力のテストよ。…ちゃんと聞こえてる？";

    private readonly string _settingsPath;
    private readonly string _logPath;
    private readonly string _enginePath;
    private readonly string _dataDir;
    private readonly Action<string> _log;
    private readonly object _lock = new();
    private readonly BlockingCollection<Job> _work = new();
    private readonly AutoResetEvent _playSignal = new(false);
    private readonly AutoResetEvent _retry = new(false);   // /voice on or /voice reload: try loading her voice again
    private readonly Thread _synthThread;
    private readonly Thread _playThread;
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<long, VoiceItem> _items = new();
    private readonly object _logLock = new();

    private VoiceSettings _settings;
    private NativeTts? _tts;
    private float[]? _speaker;
    private string _loadedFolder = "";       // The model in memory: a voice from the same folder only swaps her .spk
    private string _loadedSpeaker = "";      // The .spk in use
    private IReadOnlyList<(string Kanji, string Kana)> _readings = VoiceText.DefaultReadings;
    private long _nextId;
    private VoiceItem? _current;          // The line she's meant to be saying now
    private SoundPlayer? _player;
    private volatile string _engineState = "starting";
    private volatile string _problem = "";   // Why her voice couldn't start (shown by /voice)
    private string _engineName = "";         // avx2 or avx512
    private double _lastRealtimeFactor;      // Seconds of work per second of voice, last sentence
    private double _avgRealtimeFactor;       // The same, averaged over recent sentences
    private int _sentencesDone;
    private double _secondsPerBeat = 0.12;   // How fast she speaks (see Beats), learned from her sentences
    private double _quietFactor;             // Seconds of work per second of voice while she's quiet (learned)
    private double _speakingFactor;          // The same while she's speaking: slower, her sound and window need the CPU
    private long _lastPlayTicks;             // When her voice was last coming out (Stopwatch ticks)
    private bool _lastSentenceSpeaking;      // The sentence just made was made (partly) while she spoke
    private readonly string _speedPath;      // amadeus_data\voice_speed.json: what she learned, per voice

    // Smooth lines: the guesses behind "when will the rest be ready"
    private const double PerSentenceSeconds = 0.3;   // Work for a sentence besides its length (reading the text)
    private const double SilenceSeconds = 0.25;      // Quiet at the start and end of each made sentence
    private const double BetweenSeconds = 0.05;      // From one sentence's sound to the next

    private abstract class Job { }

    private sealed class VoiceItem : Job
    {
        public long Id;
        public required string Text;
        public required List<string> Sentences;
        public readonly List<Segment> Ready = new();   // Made sentences, in order
        public int SynthIndex;                         // Next sentence to make
        public bool Cancelled;
        public bool Failed;
        public bool Wanted;                            // Play() was called for it
        public int PlayIndex;                          // Segment playing (or next to play)
        public long PlayStartTicks;                    // Stopwatch ticks when the current segment started
        public bool Playing;
        public bool Finished;
        public DateTime FinishedAt;
        public bool AllSynthesized => SynthIndex >= Sentences.Count;

        // Smooth lines
        public long MakeStartTicks;                    // When the sentence being made now was started (0 = not yet)
        public double Factor;                          // Seconds of work per second of voice, on this line so far
        public double QuietFactor;                     // The same, sentences made while she was quiet
        public double SpeakingFactor;                  // The same, sentences made while she was speaking
        public long WantedTicks;                       // When her window asked for it
        public bool Started;                           // Her voice for it has begun
        public long PauseSinceTicks;                   // She's waiting for her next sentence since then (0 = not)
    }

    // /voice compare: the raw (unfiltered) sound of a line, made once
    private sealed class RawJob : Job
    {
        public required List<string> Sentences;
        public readonly TaskCompletionSource<List<float[]>?> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    // /voice bench: the same line with different thread counts
    private sealed class BenchJob : Job
    {
        public readonly TaskCompletionSource<string> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    // /voice speaker or /voice reload: use the voice the settings name now
    private sealed class SwitchJob : Job { }

    private sealed class Segment
    {
        public required byte[] Wav;
        public required bool[] Voiced;   // Per 20 ms: is she making sound
        public required double Seconds;
    }

    private VoiceService(string dataDir, Action<string> log)
    {
        _dataDir = dataDir;
        _log = log;
        _settingsPath = Path.Combine(dataDir, "voice_settings.json");
        _logPath = Path.Combine(dataDir, "voice_log.txt");
        _enginePath = Path.Combine(dataDir, "voice_engine_state.txt");
        _speedPath = Path.Combine(dataDir, "voice_speed.json");
        _settings = LoadSettings();
        LoadReadings();
        LoadSpeed(sameModel: false);
        // Normal priority: the engine's helper threads wait for this one at every step, so slowing it slows them all
        _synthThread = new Thread(SynthLoop) { IsBackground = true, Name = "Amadeus voice" };
        _playThread = new Thread(PlayLoop) { IsBackground = true, Name = "Amadeus voice playback" };
    }

    /// <summary>Starts loading her voice in the background. Never throws; problems are logged.</summary>
    public static VoiceService Start(string dataDir, Action<string> log)
    {
        KeepFullSpeed();
        var v = new VoiceService(dataDir, log);
        v._synthThread.Start();
        v._playThread.Start();
        return v;
    }

    public VoiceSettings Settings => _settings;
    public bool Enabled => _settings.Enabled;
    public bool Ready => _tts is not null && _speaker is not null && _engineState == "ready";
    public string EngineState => _engineState;
    public string Problem => _problem;
    public string VoiceFolder => ResolveFolder();

    /// <summary>The voice she's set to speak with.</summary>
    public VoiceChoice CurrentVoice => VoiceOf(_settings);

    /// <summary>The filters /voice compare plays, in order.</summary>
    public IReadOnlyList<FilterPreset> ComparePresets =>
        string.Equals(_settings.Preset, "custom", StringComparison.OrdinalIgnoreCase)
            ? FilterPreset.BuiltIn.Append(_settings.Custom).ToList()
            : FilterPreset.BuiltIn;

    // ------------------------------------------------------------------------
    // Called by her window
    // ------------------------------------------------------------------------

    /// <summary>Starts working on a line in the background. 0 = nothing to say (voice off or no Japanese text).</summary>
    public long Prepare(string? japanese)
    {
        if (!_settings.Enabled || _engineState == "failed" || string.IsNullOrWhiteSpace(japanese)) return 0;
        string text = VoiceText.ForVoice(japanese, CurrentVoice.Cues, _readings);
        var sentences = SplitSentences(text);
        if (sentences.Count == 0) return 0;

        // A fast PC: a long first sentence is split at its first comma, so she starts sooner and the rest is ready in time
        if (_avgRealtimeFactor is > 0 and <= 1.2) SplitFirstAtComma(sentences);

        VoiceItem item;
        lock (_lock)
        {
            item = new VoiceItem { Id = ++_nextId, Text = text, Sentences = sentences };
            _items[item.Id] = item;
            ForgetOld(item.Id);
        }
        _work.Add(item);
        return item.Id;
    }

    /// <summary>Her window shows this line now: say it (as soon as it's ready). Anything else stops.</summary>
    public void Play(long id)
    {
        lock (_lock)
        {
            foreach (var it in _items.Values)
            {
                if (it.Id == id) continue;
                if (it.Id < id || it.Wanted) Cancel(it);   // Earlier lines are over; later ones stay queued
            }
            if (_items.TryGetValue(id, out var item) && !item.Cancelled)
            {
                item.Wanted = true;
                if (item.WantedTicks == 0) item.WantedTicks = Stopwatch.GetTimestamp();
                _current = item;
            }
        }
        _playSignal.Set();
    }

    /// <summary>The user spoke, or she's being skipped: stop talking and drop what's queued.</summary>
    public void StopAll()
    {
        lock (_lock)
        {
            foreach (var it in _items.Values) Cancel(it);
            _current = null;
        }
        _playSignal.Set();
    }

    /// <summary>Her voice is coming out of the speakers right now (her ears ignore the microphone meanwhile).</summary>
    public bool PlayingNow
    {
        get
        {
            lock (_lock) return _current is { Playing: true };
        }
    }

    public VoiceStatus Status(long id)
    {
        if (id == 0) return VoiceStatus.None;
        lock (_lock)
        {
            if (!_items.TryGetValue(id, out var it)) return VoiceStatus.None;
            if (it.Failed && it.Ready.Count == 0) return VoiceStatus.Failed;
            if (it.Finished || it.Cancelled) return VoiceStatus.Done;
            if (it.Playing) return VoiceStatus.Playing;
            return VoiceStatus.Waiting;
        }
    }

    /// <summary>When she finished saying this line (DateTime.MinValue if she hasn't).</summary>
    public DateTime FinishedAt(long id)
    {
        lock (_lock)
            return _items.TryGetValue(id, out var it) && it.Finished ? it.FinishedAt : DateTime.MinValue;
    }

    /// <summary>Lip-sync: is there sound in her voice right now? (pauses and sentence ends say no)</summary>
    public bool IsVoicedNow(long id)
    {
        lock (_lock)
        {
            if (!_items.TryGetValue(id, out var it) || !it.Playing || it.PlayIndex >= it.Ready.Count) return false;
            var seg = it.Ready[it.PlayIndex];
            double ms = (Stopwatch.GetTimestamp() - it.PlayStartTicks) * 1000.0 / Stopwatch.Frequency;
            int i = (int)(ms / EnvelopeMs);
            return i >= 0 && i < seg.Voiced.Length && seg.Voiced[i];
        }
    }

    /// <summary>
    /// About how many seconds until her voice for this line starts: 0 = it's playing (or over), -1 = can't tell yet.
    /// Her window uses it to decide whether her text should wait for her voice.
    /// </summary>
    public double ExpectedWaitSeconds(long id)
    {
        lock (_lock)
        {
            if (!_items.TryGetValue(id, out var it) || it.Started || it.Finished || it.Cancelled) return 0;
            if (it.MakeStartTicks == 0 || WorkFactor(it) <= 0) return -1;   // Not being made yet, or no speed known
            return StartDelay(it, Stopwatch.GetTimestamp());
        }
    }

    // ------------------------------------------------------------------------
    // /voice compare and /voice bench
    // ------------------------------------------------------------------------

    /// <summary>Makes a line once, without the filter (null if her voice isn't ready or it failed).</summary>
    public Task<List<float[]>?> MakeRawAsync(string japanese)
    {
        if (!Ready) return Task.FromResult<List<float[]>?>(null);
        var job = new RawJob { Sentences = SplitSentences(VoiceText.ForVoice(japanese, CurrentVoice.Cues, _readings)) };
        _work.Add(job);
        return job.Done.Task;
    }

    /// <summary>A ready-made line: the raw sound through one filter (at full strength), for her window to play.</summary>
    public long CreateFromRaw(List<float[]> raw, FilterPreset preset)
    {
        var segments = raw.Select((pcm, i) => MakeSegment(pcm, preset, 1.0, i + 1)).ToList();
        lock (_lock)
        {
            var item = new VoiceItem
            {
                Id = ++_nextId,
                Text = preset.Name,
                Sentences = raw.Select(_ => "").ToList(),
                SynthIndex = raw.Count
            };
            item.Ready.AddRange(segments);
            _items[item.Id] = item;
            ForgetOld(item.Id);
            return item.Id;
        }
    }

    /// <summary>Times the same line with a few thread counts, keeps the fastest and says how it went.</summary>
    public Task<string> BenchAsync()
    {
        if (!Ready) return Task.FromResult($"Her voice isn't ready ({_engineState}), so there's nothing to test yet.");
        var job = new BenchJob();
        _work.Add(job);
        return job.Done.Task;
    }

    // ------------------------------------------------------------------------
    // /voice settings
    // ------------------------------------------------------------------------

    public void SetEnabled(bool on)
    {
        _settings.Enabled = on;
        if (!on) StopAll();
        Save();
        if (on) _retry.Set();   // If it failed before (e.g. files missing), try again now
    }

    public void SetEffect(int amount) { _settings.Effect = Math.Clamp(amount, 0, 100); Save(); }
    public void SetVolume(int volume) { _settings.Volume = Math.Clamp(volume, 0, 100); Save(); }
    public void SetSmooth(bool on) { _settings.Smooth = on; Save(); }

    /// <summary>Picks a filter by name. False if there's no such preset.</summary>
    public bool SetPreset(string name)
    {
        var preset = FindPreset(name);
        if (preset is null) return false;
        _settings.Preset = preset.Name;
        Save();
        return true;
    }

    public FilterPreset CurrentPreset => FindPreset(_settings.Preset) ?? FilterPreset.Subtle;

    /// <summary>auto, avx2 or avx512. Takes effect the next time she starts.</summary>
    public bool SetEngine(string mode)
    {
        mode = (mode ?? "").Trim().ToLowerInvariant();
        if (mode is not ("auto" or "avx2" or "avx512")) return false;
        _settings.Engine = mode;
        Save();
        if (mode is "auto" or "avx512") WriteEngineState("");   // Give the faster engine another chance
        return true;
    }

    public static bool CpuHasAvx512 => DetectAvx512();

    /// <summary>
    /// /voice speaker: she speaks with another of her voices from now on (she stops talking first). One from the
    /// model already loaded is ready for her next line; another model is loaded first (as long as her start).
    /// </summary>
    public VoiceSwitch SetVoice(string name)
    {
        var choice = VoiceChoice.Find(name);
        if (choice is null) return VoiceSwitch.Unknown;
        if (Ready && choice == CurrentVoice && _settings.Speaker == choice.Speaker) return VoiceSwitch.Same;

        StopAll();
        UseVoice(_settings, choice);
        Save();
        bool sameModel = _tts is not null && SamePath(ResolveFolder(), _loadedFolder);
        QueueSwitch();
        return sameModel ? VoiceSwitch.NextLine : VoiceSwitch.Loading;
    }

    public void Reload()
    {
        _settings = LoadSettings();
        LoadReadings();
        QueueSwitch();   // A new voice, folder or voice file in the settings: she picks it up now
    }

    private void QueueSwitch()
    {
        if (!_work.IsAddingCompleted) _work.Add(new SwitchJob());
        _retry.Set();   // If her voice couldn't start, it tries again with these settings
    }

    public string Describe()
    {
        var s = _settings;
        static string X(double f) => f > 0 ? $"{f:0.0}x" : "not measured yet";
        string speed = _sentencesDone == 0 && _quietFactor <= 0 && _speakingFactor <= 0
            ? "no lines spoken yet"
            : $"making her voice takes {X(_quietFactor)} as long as she speaks while she's quiet, {X(_speakingFactor)} while she's speaking " +
              $"({(Math.Max(_quietFactor, _speakingFactor) <= 1 ? "fast enough to keep up" : "she has to wait for it")}" +
              (_sentencesDone > 0 ? $"; last sentence {_lastRealtimeFactor:0.0}x)" : ")");
        string engine = _engineName.Length > 0 ? $"{_engineName} engine" : $"engine {s.Engine}";
        string smooth = s.Smooth
            ? "Smooth lines on (she starts once she can say the whole line without stopping halfway)"
            : "Smooth lines off (she starts as soon as her first sentence is ready)";
        var v = CurrentVoice;
        string others = string.Join(", ", VoiceChoice.All.Where(c => c != v).Select(c => c.Name));
        string threads = ThreadsWhileSpeaking() == Threads() ? $"{Threads()} threads" : $"{Threads()} threads, {ThreadsWhileSpeaking()} while she speaks";
        string text = $"Voice {(s.Enabled ? "ON" : "OFF")} ({_engineState}, {engine}, {threads}). " +
                      $"Her voice: {v.Name} ({v.About}); also {others} (/voice speaker <name>).\n" +
                      $"Filter \"{CurrentPreset.Name}\" at {s.Effect}%, volume {s.Volume}. Speed: {speed}.\n" +
                      $"{smooth}.\n" +
                      $"Folder: {ResolveFolder()}\nSettings: {_settingsPath}\nTimings: {_logPath}";
        if (_engineState == "failed" && _problem.Length > 0)
            text += $"\nWhy it failed: {_problem}\nFix that, then type /voice on to try again (no restart needed).";
        return text;
    }

    // ------------------------------------------------------------------------
    // Background: load the engine, then make her lines one sentence at a time
    // ------------------------------------------------------------------------

    private void SynthLoop()
    {
        bool tryNow = true;   // false right after a voice switch failed (and said why): wait for a fix first
        while (!_stop.IsCancellationRequested)
        {
            // Load her voice. If that fails, wait for /voice on, /voice speaker or /voice reload and try again.
            while (_tts is null && !_stop.IsCancellationRequested)
            {
                if (!_settings.Enabled)
                {
                    _engineState = "off";
                    // Wait until switched on
                    while (!_settings.Enabled && !_stop.IsCancellationRequested) _retry.WaitOne(500);
                    if (_stop.IsCancellationRequested) return;
                }

                if (tryNow)
                {
                    try
                    {
                        LoadEngine();
                    }
                    catch (Exception ex)
                    {
                        Fail($"the engine could not start: {ex.Message}");
                    }
                }
                tryNow = true;

                if (_tts is null)
                    WaitHandle.WaitAny(new[] { _retry, _stop.Token.WaitHandle });
            }
            if (_stop.IsCancellationRequested) return;

            try
            {
                foreach (var job in _work.GetConsumingEnumerable(_stop.Token))
                {
                    try
                    {
                        switch (job)
                        {
                            case VoiceItem item: MakeItem(item); break;
                            case RawJob raw: raw.Done.TrySetResult(MakeRaw(raw.Sentences)); break;
                            case BenchJob bench: bench.Done.TrySetResult(RunBench()); break;
                            case SwitchJob: SwitchVoice(); break;
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _log($"Her voice ran into a problem: {ex.Message}");
                        if (job is RawJob r) r.Done.TrySetResult(null);
                        if (job is BenchJob b) b.Done.TrySetResult($"The test failed: {ex.Message}");
                    }
                    _playSignal.Set();
                    if (_tts is null)
                    {
                        tryNow = false;   // The new voice didn't load: wait for a fix, as at her start
                        break;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return;   // Closing
            }
        }
    }

    // /voice speaker or /voice reload, on this thread (so no sentence is being made right now). A voice from the
    // model already loaded only needs its .spk; another model means freeing this one first (both at once would
    // need over 3 GB).
    private void SwitchVoice()
    {
        if (_tts is null) return;
        _retry.Reset();   // This switch answers every request so far
        string folder = ResolveFolder();
        string spk = Path.Combine(folder, SpeakerFile);
        if (SamePath(folder, _loadedFolder) && _engineState == "ready")
        {
            if (SamePath(spk, _loadedSpeaker)) return;   // Nothing changed
            try
            {
                _speaker = ReadSpeaker(spk);
                _loadedSpeaker = spk;
                LoadSpeed(sameModel: true);   // Same model, so the same speed unless this voice has its own
                WriteLog($"voice: {CurrentVoice.Name} ({SpeakerFile})");
                _log($"She speaks with her {CurrentVoice.Name} voice now.");
                return;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                // Missing or broken: loading it all again below says exactly what's wrong
            }
        }

        var old = _tts;
        _tts = null;
        _speaker = null;
        _loadedFolder = _loadedSpeaker = "";
        _engineState = "switching";
        old?.Free();
        // How fast she speaks and how long her voice takes: what she learned with this voice before, else learned anew
        LoadSpeed(sameModel: false);
        try
        {
            LoadEngine();
        }
        catch (Exception ex)
        {
            Fail($"the engine could not start: {ex.Message}");
        }
        if (_tts is null) StopAll();   // Lines waiting for this voice are dropped (she says them without it)
    }

    private void MakeItem(VoiceItem item)
    {
        while (true)
        {
            int index;
            lock (_lock)
            {
                if (item.Cancelled || item.AllSynthesized) break;
                index = item.SynthIndex;
                item.MakeStartTicks = Stopwatch.GetTimestamp();
            }

            Segment? seg = null;
            try
            {
                long t0 = Stopwatch.GetTimestamp();
                float[]? pcm = SynthesizeRaw(item.Sentences[index], ThreadsFor(item, index), record: true);
                if (pcm is not null)
                {
                    double seconds = pcm.Length / (double)SampleRate;
                    double work = (Stopwatch.GetTimestamp() - t0) / (double)Stopwatch.Frequency;
                    LearnSpeed(item, item.Sentences[index], seconds, work, _lastSentenceSpeaking);
                    seg = MakeSegment(pcm, CurrentPreset, _settings.Effect / 100.0, index + 1);
                    if (_settings.SaveLastWav)
                    {
                        try { File.WriteAllBytes(Path.Combine(_dataDir, "voice_last.wav"), seg.Wav); }
                        catch (IOException) { }
                    }
                }
            }
            catch (Exception ex)
            {
                _log($"Her voice failed on a line: {ex.Message}");
            }

            lock (_lock)
            {
                item.SynthIndex++;
                if (seg is not null) item.Ready.Add(seg);
                else item.Failed = true;
                item.MakeStartTicks = Stopwatch.GetTimestamp();   // The next one starts now
            }
            _playSignal.Set();
        }
    }

    // ------------------------------------------------------------------------
    // Smooth lines: her PC may make her voice slower than she speaks. Then a line only starts once every sentence
    // still being made will be ready by the time she gets to it, so she never stops halfway for long.
    // ------------------------------------------------------------------------

    private void LearnSpeed(VoiceItem item, string sentence, double seconds, double work, bool speaking)
    {
        double factor = work / Math.Max(0.3, seconds);
        double perBeat = Math.Clamp((seconds - SilenceSeconds) / Beats(sentence), 0.05, 0.4);
        lock (_lock)
        {
            item.Factor = item.Factor <= 0 ? factor : item.Factor * 0.5 + factor * 0.5;
            if (speaking)
            {
                item.SpeakingFactor = item.SpeakingFactor <= 0 ? factor : item.SpeakingFactor * 0.5 + factor * 0.5;
                _speakingFactor = _speakingFactor <= 0 ? factor : _speakingFactor * 0.7 + factor * 0.3;
            }
            else
            {
                item.QuietFactor = item.QuietFactor <= 0 ? factor : item.QuietFactor * 0.5 + factor * 0.5;
                _quietFactor = _quietFactor <= 0 ? factor : _quietFactor * 0.7 + factor * 0.3;
            }
            _secondsPerBeat = _secondsPerBeat * 0.7 + perBeat * 0.3;
        }
        SaveSpeed();
    }

    // Seconds of work per second of voice measured on this line (else lately; 0 = nothing measured yet)
    private double WorkFactor(VoiceItem item) => item.Factor > 0 ? item.Factor : _avgRealtimeFactor;

    // Seconds of work per second of voice to expect for what's still to make on this line. Once she starts, the rest
    // is made while she speaks, which is slower (her sound, mouth and window need the CPU too): what this line showed
    // while she spoke, else its quiet speed times how much slower speaking has made her voice so far. Never more
    // hopeful than this line has been, and a little margin, as speed varies from sentence to sentence.
    private double RestFactor(VoiceItem item)
    {
        double quiet = item.QuietFactor > 0 ? item.QuietFactor : _quietFactor;
        double speaking = item.SpeakingFactor > 0 ? item.SpeakingFactor
                        : quiet > 0 ? quiet * SpeakingSlowdown()
                        : _speakingFactor;
        double rest = Math.Max(speaking, WorkFactor(item));
        return rest * 1.1;
    }

    // How much slower her voice is made while she speaks (learned; a third slower until it has been measured)
    private double SpeakingSlowdown() =>
        _speakingFactor > 0 && _quietFactor > 0 ? Math.Clamp(_speakingFactor / _quietFactor, 1.0, 3.0) : 1.3;

    // Threads for the sentence she's about to make: fewer if she's speaking, or will be for most of it (her line
    // starts before it's half made)
    private int ThreadsFor(VoiceItem item, int index)
    {
        if (PlayingNow) return ThreadsWhileSpeaking();
        lock (_lock)
        {
            if (index == 0 || !item.Wanted || !_settings.Smooth || WorkFactor(item) <= 0) return Threads();
            double work = PerSentenceSeconds + RestFactor(item) * EstimateSeconds(item.Sentences[index]);
            return StartDelay(item, Stopwatch.GetTimestamp()) < work / 2 ? ThreadsWhileSpeaking() : Threads();
        }
    }

    // While she speaks, her sound, mouth and window need the CPU too, and the engine's threads all wait for the
    // slowest one at every step: one pushed aside stalls them all. So it leaves two logical cores free then.
    private int ThreadsWhileSpeaking() =>
        _settings.ThreadsWhileSpeaking > 0
            ? Math.Clamp(_settings.ThreadsWhileSpeaking, 1, 64)
            : Math.Max(2, Math.Min(Threads(), Environment.ProcessorCount - 2));

    // How long a sentence she hasn't made yet will probably be
    private double EstimateSeconds(string sentence) => SilenceSeconds + Beats(sentence) * _secondsPerBeat;

    // Seconds from now until she can start this line. Smooth: every sentence still being made must be ready by
    // the time she gets to it (a pause of up to maxPauseMs is fine). Otherwise just her first sentence.
    // Call with _lock held.
    private double StartDelay(VoiceItem item, long nowTicks)
    {
        if (WorkFactor(item) <= 0) return item.Ready.Count > 0 ? 0 : -1;
        double factor = RestFactor(item);
        double slack = Math.Clamp(_settings.MaxPauseMs, 0, 10_000) / 1000.0;
        double making = item.MakeStartTicks == 0 ? 0 : (nowTicks - item.MakeStartTicks) / (double)Stopwatch.Frequency;

        double delay = 0;
        double reachAt = 0;   // When she'd get to the next sentence, counted from her start
        foreach (var seg in item.Ready) reachAt += seg.Seconds + BetweenSeconds;

        double readyIn = 0;   // When the next sentence to make will be ready, from now
        for (int j = item.SynthIndex; j < item.Sentences.Count; j++)
        {
            double length = EstimateSeconds(item.Sentences[j]);
            double work = PerSentenceSeconds + factor * length;
            // The one being made now: what's left of it (if it's taking longer than expected, a little more)
            readyIn = j == item.SynthIndex ? Math.Max(work - making, 0.15 * work + 0.2) : readyIn + work;

            bool first = j == item.SynthIndex && item.Ready.Count == 0;   // Nothing to say before it
            if (!first && !_settings.Smooth) break;                       // Not smooth: only her first sentence counts
            delay = Math.Max(delay, first ? readyIn : readyIn - reachAt - slack);
            reachAt += length + BetweenSeconds;
        }
        return Math.Max(0, delay);
    }

    // Rough length of Japanese text in "beats" (about one kana each): kanji count more (most are read with two kana),
    // small kana and the long-vowel mark less, punctuation adds a pause
    internal static double Beats(string text)
    {
        double beats = 0;
        foreach (char c in text)
        {
            if (c is >= '\u4E00' and <= '\u9FFF' or '々' or '〆') beats += 1.7;
            else if (c is >= '\u3041' and <= '\u3096' or >= '\u30A1' and <= '\u30FA')
                beats += "ぁぃぅぇぉっゃゅょゎァィゥェォッャュョヮ".IndexOf(c) >= 0 ? 0.5 : 1.0;
            else if (c == 'ー') beats += 0.8;
            else if (c is '、' or '，' or ',') beats += 2.0;
            else if (c is '…' or '‥') beats += 2.5;
            else if (c is '。' or '！' or '？' or '!' or '?') beats += 1.0;
            else if (char.IsLetterOrDigit(c)) beats += 1.0;   // Latin letters and digits: roughly a kana each
            else beats += 0.2;
        }
        return Math.Max(1.0, beats);
    }

    private List<float[]>? MakeRaw(List<string> sentences)
    {
        var result = new List<float[]>();
        foreach (string s in sentences)
        {
            float[]? pcm = SynthesizeRaw(s, Threads(), record: true);
            if (pcm is not null) result.Add(pcm);
        }
        return result.Count > 0 ? result : null;
    }

    private string RunBench()
    {
        const string line = "今日の実験は、思ったより順調だったわ。";
        int cores = Environment.ProcessorCount;
        var counts = new SortedSet<int> { 2, 4, Math.Max(1, cores / 2), cores }.Where(n => n >= 1 && n <= cores).ToList();
        var results = new List<(int Threads, double Factor)>();
        WriteLog($"bench start ({_engineName} engine, {cores} logical cores)");
        foreach (int n in counts)
        {
            if (_stop.IsCancellationRequested) break;
            var sw = Stopwatch.StartNew();
            float[]? pcm = SynthesizeRaw(line, n, record: false);
            if (pcm is null || pcm.Length == 0) continue;
            double factor = sw.Elapsed.TotalSeconds / (pcm.Length / (double)SampleRate);
            results.Add((n, factor));
            WriteLog($"bench {n} threads: {factor:0.00}x ({pcm.Length / (double)SampleRate:0.0} s of voice in {sw.Elapsed.TotalSeconds:0.0} s){_tts?.LastTimingText()}");
        }
        if (results.Count == 0) return "The speed test failed: no sound came out (see the [VOICE] messages).";

        var best = results.MinBy(r => r.Factor);
        _settings.Threads = best.Threads;
        Save();
        string all = string.Join(", ", results.Select(r => $"{r.Threads} threads {r.Factor:0.0}x"));
        string verdict = best.Factor <= 1
            ? "Your PC makes her voice faster than she speaks, so she shouldn't have to wait."
            : $"Your PC needs about {best.Factor:0.0} seconds per second of her voice, so a 3 second line takes about {3 * best.Factor:0} seconds before she starts.";
        return $"Speed test ({_engineName} engine): {all}. Using {best.Threads} threads from now on. {verdict}";
    }

    // The model files and the smallest size a complete copy can have (the voice model's depends on the voice)
    private const string ModelFile = "qwen3-tts-0.6b-f16.gguf";
    private const string DecoderFile = "qwen3-tts-tokenizer-f16.gguf";

    private void LoadEngine()
    {
        _engineState = "checking";
        var voice = CurrentVoice;
        string folder = ResolveFolder();
        string spk = Path.Combine(folder, SpeakerFile);
        long minModel = string.IsNullOrWhiteSpace(_settings.Folder) ? voice.MinModelBytes : 1_000_000_000;
        var modelFiles = new[] { (ModelFile, minModel), (DecoderFile, 300_000_000L), (SpeakerFile, 8L) };

        var problems = new List<string>();
        if (!Directory.Exists(folder))
        {
            Fail($"the folder {folder} doesn't exist. It should hold libqwen3tts.dll and the voice model files" +
                 (voice.FolderName == VoiceChoice.ChristinaFolder ? "." : " (/voice speaker christina switches to her first voice meanwhile)."));
            return;
        }
        if (!File.Exists(Path.Combine(folder, Avx2Dll))) problems.Add($"{Avx2Dll} is missing (the engine)");
        foreach (var (name, minBytes) in modelFiles)
        {
            string path = Path.Combine(folder, name);
            if (!File.Exists(path))
                problems.Add($"{name} is missing{SimilarFileHint(folder, name)}");
            else if (new FileInfo(path).Length < minBytes)
                problems.Add($"{name} is only {new FileInfo(path).Length / 1_000_000.0:0} MB, so its download isn't complete");
        }
        if (problems.Count > 0)
        {
            Fail($"{string.Join("; ", problems)}. Folder: {folder}. " +
                 (voice.FolderName == VoiceChoice.ChristinaFolder
                     ? "Download from https://huggingface.co/Loke-60000/christina-TTS-1.5-q4/tree/main, then type /voice on."
                     : "Her new voice files belong there (see README.txt in that folder), then type /voice on. " +
                       "/voice speaker christina switches to her first voice meanwhile."));
            return;
        }

        _speaker = ReadSpeaker(spk);
        var (dll, engineName) = PickEngine(folder);
        _engineName = engineName;
        _engineState = "loading";
        _problem = "";
        WriteLog($"start: {voice.Name} voice ({SpeakerFile}), {engineName} engine, CPU {CpuName()}, {Environment.ProcessorCount} logical cores, AVX-512 {(DetectAvx512() ? "yes" : "no")}");

        var sw = Stopwatch.StartNew();
        _tts = NativeTts.Load(dll, folder);
        double loadSeconds = sw.Elapsed.TotalSeconds;

        // A first, throwaway sentence: the engine is much slower the very first time, so her first real line isn't
        sw.Restart();
        _engineState = "warming up";
        SynthesizeRaw("こんにちは。", Threads(), record: false, maxSeconds: 3);
        double warmSeconds = sw.Elapsed.TotalSeconds;
        if (engineName == "avx512") WriteEngineState("ok");

        _loadedFolder = folder;
        _loadedSpeaker = spk;
        _engineState = "ready";
        WriteLog($"ready: load {loadSeconds:0.0} s, warm-up {warmSeconds:0.0} s, {Threads()} threads");
        _log($"Her voice is ready ({voice.Name} voice, {engineName} engine, {loadSeconds + warmSeconds:0.0} s to load).");
    }

    // The AVX-512 engine if this CPU has it. If it ever failed to start (the app closed mid-start or crashed),
    // she goes back to the basic engine by herself.
    private (string Dll, string Name) PickEngine(string folder)
    {
        string basic = Path.Combine(folder, Avx2Dll), fast = Path.Combine(folder, Avx512Dll);
        string mode = (_settings.Engine ?? "auto").Trim().ToLowerInvariant();
        if (mode == "avx2" || !File.Exists(fast) || !DetectAvx512()) return (basic, "avx2");

        string state = ReadEngineState();
        if (mode == "auto")
        {
            if (state == "crashed") return (basic, "avx2");
            if (state == "trying")
            {
                WriteEngineState("crashed");
                WriteLog("the AVX-512 engine didn't finish starting last time: using AVX2");
                _log("Last time the faster AVX-512 engine didn't finish starting, so she's using the basic one. " +
                     "(/voice engine auto tries the faster one again.)");
                return (basic, "avx2");
            }
        }
        if (state != "ok") WriteEngineState("trying");
        return (fast, "avx512");
    }

    private float[]? SynthesizeRaw(string sentence, int threads, bool record, int? maxSeconds = null)
    {
        if (_tts is null || _speaker is null) return null;
        var s = _settings;
        var sw = Stopwatch.StartNew();
        long startTicks = Stopwatch.GetTimestamp();
        bool speakingAtStart = PlayingNow;
        // The codec makes 12 frames per second of sound
        int maxTokens = Math.Clamp(maxSeconds ?? s.MaxSecondsPerSentence, 2, 120) * 12;
        float[]? pcm = _tts.Synthesize(sentence, _speaker, new NativeTts.Params
        {
            max_audio_tokens = maxTokens,
            temperature = s.Temperature,
            top_p = s.TopP,
            top_k = s.TopK,
            n_threads = threads,
            repetition_penalty = s.RepetitionPenalty,
            language_id = LanguageId(s.Language),
            ref_code_path = IntPtr.Zero
        });
        if (pcm is null || pcm.Length == 0)
        {
            _log($"Her voice made no sound for \"{sentence}\": {_tts.LastError}");
            return null;
        }

        _lastSentenceSpeaking = speakingAtStart || PlayingNow || Volatile.Read(ref _lastPlayTicks) >= startTicks;
        if (record)
        {
            double seconds = pcm.Length / (double)SampleRate;
            double factor = sw.Elapsed.TotalSeconds / Math.Max(0.1, seconds);
            _lastRealtimeFactor = factor;
            _avgRealtimeFactor = _avgRealtimeFactor <= 0 ? factor : _avgRealtimeFactor * 0.7 + factor * 0.3;
            _sentencesDone++;
            WriteLog($"{sentence.Length,3} chars  {seconds,4:0.0} s of voice  made in {sw.Elapsed.TotalSeconds,4:0.0} s  ({factor:0.00}x)  {threads} threads{_tts.LastTimingText()}" +
                     (_lastSentenceSpeaking ? "  while she spoke" : ""));
        }
        return pcm;
    }

    // Filter, loudness and lip-sync for one sentence
    private Segment MakeSegment(float[] raw, FilterPreset preset, double strength, int seed)
    {
        var voiced = Envelope(raw, SampleRate);   // From the clean voice: the filter's echoes don't open her mouth
        float[] wet = AmadeusFilter.Apply(raw, SampleRate, preset, strength, seed);
        Loudness(wet, Math.Clamp(_settings.Volume, 0, 100) / 100.0);
        return new Segment { Wav = ToWav(wet, SampleRate), Voiced = voiced, Seconds = wet.Length / (double)SampleRate };
    }

    // ------------------------------------------------------------------------
    // Playback: one sentence after another for the line she's saying now
    // ------------------------------------------------------------------------

    private void PlayLoop()
    {
        while (!_stop.IsCancellationRequested)
        {
            _playSignal.WaitOne(250);
            while (!_stop.IsCancellationRequested)
            {
                VoiceItem? item;
                Segment? seg = null;
                lock (_lock)
                {
                    item = _current;
                    if (item is null || item.Cancelled || item.Finished) break;
                    long now = Stopwatch.GetTimestamp();
                    if (item.PlayIndex < item.Ready.Count)
                    {
                        if (!item.Started)
                        {
                            // Smooth lines: not until the rest can follow without a long stop (checked 4 times a second)
                            if (_settings.Smooth && !item.AllSynthesized && StartDelay(item, now) > 0) break;
                            item.Started = true;
                            NoteStart(item, now);
                        }
                        else if (item.PauseSinceTicks != 0)
                        {
                            double paused = (now - item.PauseSinceTicks) / (double)Stopwatch.Frequency;
                            if (paused >= 0.5) WriteLog($"  she waited {paused:0.0} s for sentence {item.PlayIndex + 1} of {item.Sentences.Count}");
                            item.PauseSinceTicks = 0;
                        }
                        seg = item.Ready[item.PlayIndex];
                        item.Playing = true;
                        item.PlayStartTicks = now;
                        Volatile.Write(ref _lastPlayTicks, now);
                    }
                    else if (item.AllSynthesized)
                    {
                        Finish(item);
                        break;
                    }
                    else
                    {
                        item.Playing = item.PlayIndex > 0;   // Between sentences: still "talking", mouth closed
                        if (item.Started && item.PauseSinceTicks == 0) item.PauseSinceTicks = now;
                        break;                                // Next sentence isn't ready yet
                    }
                }

                PlaySync(seg);

                lock (_lock)
                {
                    Volatile.Write(ref _lastPlayTicks, Stopwatch.GetTimestamp());
                    if (item.Cancelled) { Finish(item); break; }
                    item.PlayIndex++;
                }
            }
        }
    }

    // voice_log.txt: how long her window waited for this line's voice (for tuning smooth lines)
    private void NoteStart(VoiceItem item, long now)
    {
        if (item.Sentences.Count < 2 || item.WantedTicks == 0) return;
        double waited = (now - item.WantedTicks) / (double)Stopwatch.Frequency;
        string rest = item.AllSynthesized ? "all made" : $"{item.Sentences.Count - item.SynthIndex} still being made";
        WriteLog($"  line of {item.Sentences.Count} sentences starts after {waited:0.0} s ({rest}, {WorkFactor(item):0.0}x on this line, " +
                 $"{RestFactor(item):0.0}x expected while she speaks)");
    }

    private void PlaySync(Segment seg)
    {
        try
        {
            using var ms = new MemoryStream(seg.Wav, writable: false);
            var player = new SoundPlayer(ms);
            lock (_lock) _player = player;
            player.Load();
            player.PlaySync();   // Stop() from another thread ends it early
        }
        catch (Exception ex)
        {
            _log($"Could not play her voice: {ex.Message}");
            Thread.Sleep((int)(seg.Seconds * 1000));
        }
        finally
        {
            lock (_lock) _player = null;
        }
    }

    private void Cancel(VoiceItem it)
    {
        if (it.Cancelled || it.Finished) return;
        it.Cancelled = true;
        if (ReferenceEquals(_current, it))
        {
            try { _player?.Stop(); } catch { /* already stopped */ }
            Finish(it);
        }
    }

    private void Finish(VoiceItem it)
    {
        if (it.Finished) return;
        it.Finished = true;
        it.Playing = false;
        it.FinishedAt = DateTime.UtcNow;
        if (ReferenceEquals(_current, it)) _current = null;
    }

    private void ForgetOld(long newest)
    {
        foreach (var old in _items.Keys.Where(k => k < newest - 40).ToList()) _items.Remove(old);
    }

    // ------------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------------

    private FilterPreset? FindPreset(string? name)
    {
        string key = (name ?? "").Trim();
        if (key.Equals("custom", StringComparison.OrdinalIgnoreCase)) return _settings.Custom;
        return FilterPreset.BuiltIn.FirstOrDefault(p => p.Name.Equals(key, StringComparison.OrdinalIgnoreCase));
    }

    private void Fail(string problem)
    {
        _problem = problem;
        _engineState = "failed";
        WriteLog($"failed: {problem}");
        _log($"Her voice is off: {problem}");
    }

    // "qwen3-tts-0.6b-f16 (1).gguf" or a ".crdownload" next to where the file should be: say so
    private static string SimilarFileHint(string folder, string name)
    {
        try
        {
            string stem = Path.GetFileNameWithoutExtension(name);
            string? other = Directory.EnumerateFiles(folder)
                .Select(Path.GetFileName)
                .FirstOrDefault(f => f is not null && !f.Equals(name, StringComparison.OrdinalIgnoreCase)
                                     && f.StartsWith(stem, StringComparison.OrdinalIgnoreCase));
            if (other is null) return "";
            return other.EndsWith(".crdownload", StringComparison.OrdinalIgnoreCase) || other.EndsWith(".part", StringComparison.OrdinalIgnoreCase)
                ? $" (\"{other}\" is there: it's still downloading)"
                : $" (there is a \"{other}\": rename it to {name})";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    private string ResolveFolder() => FolderFor(_settings, CurrentVoice);

    private string FolderFor(VoiceSettings s, VoiceChoice voice)
    {
        if (!string.IsNullOrWhiteSpace(s.Folder)) return s.Folder;
        string home = AmadeusPaths.FindHome() ?? Path.GetDirectoryName(Path.GetFullPath(_dataDir)) ?? AmadeusPaths.AppFolder;
        return Path.Combine(home, voice.FolderName);
    }

    // Her voice file: each of her voices has its own; "speaker" only counts for a voice that isn't one of hers
    private string SpeakerFile => VoiceChoice.Find(_settings.Voice)?.Speaker ?? _settings.Speaker;

    // The voice the settings name (an unknown name: the one whose voice file "speaker" is, else christina)
    private static VoiceChoice VoiceOf(VoiceSettings s) =>
        VoiceChoice.Find(s.Voice)
        ?? VoiceChoice.All.FirstOrDefault(v => string.Equals(v.Speaker, s.Speaker, StringComparison.OrdinalIgnoreCase))
        ?? VoiceChoice.Christina;

    private static void UseVoice(VoiceSettings s, VoiceChoice v)
    {
        s.Voice = v.Name;
        s.Speaker = v.Speaker;
        s.Temperature = v.Temperature;
        s.TopK = v.TopK;
        s.TopP = v.TopP;
        s.RepetitionPenalty = v.RepetitionPenalty;
    }

    // Are this voice's files in place (so she can switch to it by herself)?
    private bool HasFiles(VoiceSettings s, VoiceChoice v)
    {
        try
        {
            string folder = FolderFor(s, v);
            var model = new FileInfo(Path.Combine(folder, ModelFile));
            return model.Exists && model.Length >= v.MinModelBytes &&
                   File.Exists(Path.Combine(folder, DecoderFile)) &&
                   File.Exists(Path.Combine(folder, Avx2Dll)) &&
                   File.Exists(Path.Combine(folder, v.Speaker));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static bool SamePath(string a, string b) =>
        a.Length > 0 && b.Length > 0 &&
        string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    // Names she'd misread in kanji (voice_readings.txt, made with the built-in list the first time)
    private void LoadReadings()
    {
        string path = Path.Combine(_dataDir, "voice_readings.txt");
        try
        {
            if (!File.Exists(path)) File.WriteAllText(path, VoiceText.DefaultReadingsFile, new UTF8Encoding(false));
            _readings = VoiceText.ParseReadings(File.ReadAllLines(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _readings = VoiceText.DefaultReadings;
        }
    }

    private int Threads() =>
        _settings.Threads > 0 ? Math.Clamp(_settings.Threads, 1, 64) : Math.Max(2, Environment.ProcessorCount / 2);

    private static int LanguageId(string lang) => (lang ?? "").Trim().ToLowerInvariant() switch
    {
        "en" or "english" => 2050,
        "ru" or "russian" => 2069,
        "zh" or "chinese" => 2055,
        "ko" or "korean" => 2064,
        "de" or "german" => 2053,
        "fr" or "french" => 2061,
        "es" or "spanish" => 2054,
        "it" or "italian" => 2070,
        "pt" or "portuguese" => 2071,
        _ => 2058   // ja
    };

    // Windows 11 may run a process's threads in "efficiency mode" (EcoQoS: lower clocks) when it thinks they're background
    // work. Making her voice is real-time work, so ask for full speed for the whole app.
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessPowerThrottlingState
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(IntPtr process, int informationClass,
                                                     ref ProcessPowerThrottlingState information, uint size);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    private static void KeepFullSpeed()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 16299)) return;
        try
        {
            var state = new ProcessPowerThrottlingState { Version = 1, ControlMask = 0x1, StateMask = 0 };   // EXECUTION_SPEED: off
            SetProcessInformation(GetCurrentProcess(), 4 /* ProcessPowerThrottling */, ref state,
                                  (uint)Marshal.SizeOf<ProcessPowerThrottlingState>());
        }
        catch (Exception)
        {
            // Older Windows: nothing to do
        }
    }

    // The AVX-512 engine needs F, CD, BW, DQ, VL, VBMI and VNNI (Intel 10th gen "Ice Lake" laptops have them)
    private static bool DetectAvx512()
    {
        try
        {
            if (!Avx512F.IsSupported || !Avx512F.VL.IsSupported || !Avx512BW.IsSupported ||
                !Avx512CD.IsSupported || !Avx512DQ.IsSupported || !Avx512Vbmi.IsSupported)
                return false;
            var (_, _, ecx, _) = X86Base.CpuId(7, 0);
            return (ecx & (1 << 11)) != 0;   // AVX512_VNNI
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string CpuName()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                if (key?.GetValue("ProcessorNameString") is string name) return name.Trim();
            }
        }
        catch (Exception)
        {
            // Only for the log
        }
        return "unknown";
    }

    private string ReadEngineState()
    {
        try { return File.Exists(_enginePath) ? File.ReadAllText(_enginePath).Trim().ToLowerInvariant() : ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    private void WriteEngineState(string state)
    {
        try
        {
            if (state.Length == 0) { if (File.Exists(_enginePath)) File.Delete(_enginePath); }
            else File.WriteAllText(_enginePath, state);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort
        }
    }

    private void WriteLog(string line)
    {
        lock (_logLock)
        {
            try
            {
                // Keep it small: past 256 KB only the newer half stays
                if (File.Exists(_logPath) && new FileInfo(_logPath).Length > 256 * 1024)
                {
                    var lines = File.ReadAllLines(_logPath);
                    File.WriteAllLines(_logPath, lines.Skip(lines.Length / 2));
                }
                File.AppendAllText(_logPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {line}{Environment.NewLine}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Only a log
            }
        }
    }

    // Sentence by sentence, so she can start talking while the rest is still being made
    internal static List<string> SplitSentences(string text)
    {
        var result = new List<string>();
        var sb = new StringBuilder();
        string cue = "";   // A [sigh] or [nv] with nothing said after it yet: it goes with the words that follow
        foreach (char c in text.Replace('\n', ' ').Trim())
        {
            sb.Append(c);
            if (c is '。' or '！' or '？' or '!' or '?' or '…')
            {
                Flush();
            }
        }
        Flush();
        if (cue.Length > 0 && result.Count > 0) result[^1] += cue;   // A cue at the very end: with the last sentence

        // Very short bits ("え？") join the sentence before them, so the voice keeps its flow. A short sound that leads
        // into what she says next ("はぁ……", "[sigh]はぁ……", "[nv]ふふっ") is made together with the next sentence:
        // a sigh or laugh on its own, or tacked on to the end of a sentence, comes out glitchy.
        var merged = new List<string>();
        string lead = "";
        for (int i = 0; i < result.Count; i++)
        {
            string s = lead + result[i];
            lead = "";
            bool sound = LeadsIn(s);
            if (sound && i + 1 < result.Count)
            {
                lead = s;
                continue;
            }
            if (merged.Count > 0 && (s.Length <= 3 || sound || merged[^1].Length <= 3) &&
                (merged[^1].Length + s.Length < 60 || sound))
                merged[^1] += s;
            else
                merged.Add(s);
        }
        return merged;

        void Flush()
        {
            string s = sb.ToString().Trim();
            sb.Clear();
            if (s.Length == 0) return;
            if (VoiceText.SpokenLetters(s) > 0)
            {
                result.Add(cue + s);
                cue = "";
            }
            else if (cue.Length > 0 || VoiceText.HasCue(s)) cue += s;
            else if (result.Count > 0) result[^1] += s;   // Nothing but punctuation is not worth saying
        }
    }

    // "はぁ……", "べ、別に…" (a few words trailing off), or a sigh or laugh cue with hardly any words
    private static bool LeadsIn(string s)
    {
        int letters = VoiceText.SpokenLetters(s);
        if (VoiceText.HasCue(s)) return letters <= 6;
        string end = s.TrimEnd();
        return letters <= 3 && (end.EndsWith('…') || end.EndsWith('‥'));
    }

    // "長い文だけど、ここで分ければ早く話せる。" -> "長い文だけど、" + "ここで分ければ早く話せる。"
    internal static void SplitFirstAtComma(List<string> sentences)
    {
        if (sentences.Count == 0 || sentences[0].Length < 16) return;
        string first = sentences[0];
        char[] commas = { '、', '，', ',' };
        int cut = first.IndexOfAny(commas, 5);
        // At least a few words before the cut: a sigh or laugh stays with what she says after it
        while (cut >= 0 && VoiceText.SpokenLetters(first[..cut]) < 5) cut = first.IndexOfAny(commas, cut + 1);
        if (cut < 0 || cut > first.Length - 6) return;
        sentences[0] = first[..(cut + 1)];
        sentences.Insert(1, first[(cut + 1)..].Trim());
    }

    private static float[] ReadSpeaker(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length < 8) throw new InvalidDataException($"{Path.GetFileName(path)} is too short to be a voice file.");
        int count = (int)BitConverter.ToUInt32(bytes, 0);
        if (count <= 0 || count > 8192 || bytes.Length < 4 + count * 4)
            throw new InvalidDataException($"{Path.GetFileName(path)} doesn't look like a voice file.");
        var emb = new float[count];
        Buffer.BlockCopy(bytes, 4, emb, 0, count * 4);
        return emb;
    }

    // Every filter at the same loudness (a louder one would always sound "better"), with a soft limit instead of clipping
    private static void Loudness(float[] pcm, double volume)
    {
        int win = SampleRate * EnvelopeMs / 1000;
        var energies = new List<double>();
        for (int start = 0; start < pcm.Length; start += win)
        {
            double sum = 0;
            int end = Math.Min(pcm.Length, start + win);
            for (int i = start; i < end; i++) sum += pcm[i] * (double)pcm[i];
            energies.Add(sum / Math.Max(1, end - start));
        }
        if (energies.Count == 0) return;
        double loudest = energies.Max();
        if (loudest < 1e-9) return;
        // Speech level: the average of the windows within 30 dB of the loudest
        var speech = energies.Where(e => e >= loudest * 1e-3).ToList();
        double rms = Math.Sqrt(speech.Average());
        double gain = 0.14 * volume / rms;

        const double knee = 0.8;
        for (int i = 0; i < pcm.Length; i++)
        {
            double v = pcm[i] * gain;
            double a = Math.Abs(v);
            if (a > knee) v = Math.Sign(v) * (knee + (1 - knee) * Math.Tanh((a - knee) / (1 - knee)));
            pcm[i] = (float)(v * 0.97);
        }
    }

    // 20 ms windows: loud enough to count as her speaking? A short hold keeps the mouth from flickering.
    private static bool[] Envelope(float[] pcm, int rate)
    {
        int win = rate * EnvelopeMs / 1000;
        int n = (pcm.Length + win - 1) / win;
        var rms = new float[n];
        float max = 0;
        for (int w = 0; w < n; w++)
        {
            double sum = 0;
            int start = w * win, end = Math.Min(pcm.Length, start + win);
            for (int i = start; i < end; i++) sum += pcm[i] * pcm[i];
            rms[w] = (float)Math.Sqrt(sum / Math.Max(1, end - start));
            max = Math.Max(max, rms[w]);
        }
        float threshold = Math.Max(0.015f * (max > 0.05f ? 1 : max / 0.05f), max * 0.12f);
        var voiced = new bool[n];
        int hold = 0;
        for (int w = 0; w < n; w++)
        {
            if (rms[w] >= threshold && rms[w] > 0) hold = 3;   // 60 ms
            voiced[w] = hold > 0;
            if (hold > 0) hold--;
        }
        return voiced;
    }

    private static byte[] ToWav(float[] pcm, int rate)
    {
        int dataBytes = pcm.Length * 2;
        using var ms = new MemoryStream(44 + dataBytes);
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8.ToArray()); w.Write(36 + dataBytes); w.Write("WAVE"u8.ToArray());
        w.Write("fmt "u8.ToArray()); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8.ToArray()); w.Write(dataBytes);
        foreach (float f in pcm) w.Write((short)Math.Clamp((int)MathF.Round(f * 32767f), -32768, 32767));
        w.Flush();
        return ms.ToArray();
    }

    // What she learned about one voice's speed (voice_speed.json, by voice name)
    private sealed class LearnedSpeed
    {
        [JsonPropertyName("quiet")] public double Quiet { get; set; }
        [JsonPropertyName("speaking")] public double Speaking { get; set; }
        [JsonPropertyName("secondsPerBeat")] public double SecondsPerBeat { get; set; }
    }

    private Dictionary<string, LearnedSpeed> ReadSpeeds()
    {
        try
        {
            if (File.Exists(_speedPath))
            {
                var read = JsonSerializer.Deserialize<Dictionary<string, LearnedSpeed>>(File.ReadAllText(_speedPath));
                if (read is not null) return new Dictionary<string, LearnedSpeed>(read, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // Unreadable: she learns again
        }
        return new Dictionary<string, LearnedSpeed>(StringComparer.OrdinalIgnoreCase);
    }

    // At the start and after a switch: what she learned with this voice before. sameModel: another voice from the
    // model already in use keeps the speed measured so far unless it has its own.
    private void LoadSpeed(bool sameModel)
    {
        var v = CurrentVoice;
        ReadSpeeds().TryGetValue(v.Name, out var stored);
        lock (_lock)
        {
            if (stored is { Quiet: > 0 })
            {
                _quietFactor = stored.Quiet;
                _speakingFactor = Math.Max(0, stored.Speaking);
            }
            else if (!sameModel)
            {
                _quietFactor = _speakingFactor = 0;
            }
            _secondsPerBeat = stored is { SecondsPerBeat: > 0 } ? Math.Clamp(stored.SecondsPerBeat, 0.05, 0.4) : v.SecondsPerBeat;
            _avgRealtimeFactor = _quietFactor;   // Until this voice's own sentences say otherwise
            _lastRealtimeFactor = 0;
            _sentencesDone = 0;
        }
    }

    private void SaveSpeed()
    {
        try
        {
            var all = ReadSpeeds();
            lock (_lock)
                all[CurrentVoice.Name] = new LearnedSpeed
                {
                    Quiet = Math.Round(_quietFactor, 3), Speaking = Math.Round(_speakingFactor, 3), SecondsPerBeat = Math.Round(_secondsPerBeat, 4)
                };
            File.WriteAllText(_speedPath, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Only a memory of her speed: she learns it again next time
        }
    }

    private VoiceSettings LoadSettings()
    {
        VoiceSettings loaded;
        try
        {
            if (!File.Exists(_settingsPath))
            {
                _settings = new VoiceSettings { SettingsVersion = 5 };
                UseVoice(_settings, HasFiles(_settings, VoiceChoice.Amadeus) ? VoiceChoice.Amadeus : VoiceChoice.Christina);
                Save();
                return _settings;
            }
            loaded = JsonSerializer.Deserialize<VoiceSettings>(File.ReadAllText(_settingsPath)) ?? new VoiceSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _log($"voice_settings.json could not be read ({ex.Message}); using the defaults.");
            var defaults = new VoiceSettings { SettingsVersion = 5 };
            UseVoice(defaults, HasFiles(defaults, VoiceChoice.Amadeus) ? VoiceChoice.Amadeus : VoiceChoice.Christina);
            return defaults;
        }

        loaded.Custom ??= FilterPreset.Subtle.Copy("custom", "your own settings");
        loaded.Custom.Name = "custom";
        if (loaded.SettingsVersion < 4)
        {
            if (loaded.SettingsVersion < 3)
            {
                if (loaded.SettingsVersion < 2)
                {
                    // The first filter (radio, crush, metal, wobble) is replaced by presets; "subtle" is the new default
                    loaded.Preset = "subtle";
                    loaded.Effect = 100;
                }
                // The basic engine is the default now (the AVX-512 one wasn't faster at the slow part)
                if (string.Equals(loaded.Engine, "auto", StringComparison.OrdinalIgnoreCase)) loaded.Engine = "avx2";
            }
            // Smooth lines start later, so her text waits a little longer for her voice (if it had the old default)
            if (loaded.WaitForVoiceMs == 8000) loaded.WaitForVoiceMs = 20000;
            loaded.SettingsVersion = 4;
            _settings = loaded;
            Save();
        }
        if (loaded.SettingsVersion < 5)
        {
            // The real-Kurisu voices: the Amadeus device voice becomes her voice if its files are in place. Otherwise
            // she keeps her first voice (/voice speaker amadeus once they are).
            if (VoiceChoice.Find(loaded.Voice) is null)
            {
                if (HasFiles(loaded, VoiceChoice.Amadeus)) UseVoice(loaded, VoiceChoice.Amadeus);
                else loaded.Voice = VoiceOf(loaded).Name;
            }
            loaded.SettingsVersion = 5;
            _settings = loaded;
            Save();
        }
        return loaded;
    }

    private void Save()
    {
        try
        {
            File.WriteAllText(_settingsPath, JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log($"Could not save voice_settings.json: {ex.Message}");
        }
    }

    public void Dispose()
    {
        StopAll();
        _stop.Cancel();
        _work.CompleteAdding();
        _playSignal.Set();
        // The engine stays loaded until the process ends: freeing it while a sentence is being made would crash
    }
}

// ============================================================================
// The "Amadeus" filter: her voice as it would come out of a lab PC or a phone, a little digital.
// Works on 24 kHz mono samples and returns a new array (a little longer when the preset has echoes,
// so they can ring out). strength 0 = untouched, 1 = the preset as designed.
// ============================================================================

internal static class AmadeusFilter
{
    public static float[] Apply(float[] input, int fs, FilterPreset p, double strength, int seed)
    {
        double s = Math.Clamp(strength, 0, 1.5);
        if (s <= 0.001 || input.Length == 0) return (float[])input.Clone();

        bool tail = p.RoomMix > 0 || p.MetalMix > 0 || p.ChorusMix > 0;
        int pad = tail ? fs * 150 / 1000 : 0;
        var x = new double[input.Length + pad];
        double peak = 0;
        for (int i = 0; i < input.Length; i++) { x[i] = input[i]; peak = Math.Max(peak, Math.Abs(x[i])); }
        if (peak < 1e-6) return (float[])input.Clone();
        for (int i = 0; i < input.Length; i++) x[i] *= 0.7 / peak;   // A known level, so drive and grain act the same on every line

        // 1. Tone: trim the lows and highs, lift the presence range
        double hp = 40 + (Math.Clamp(p.HighPassHz, 20, 2000) - 40) * Math.Min(1, s);
        double lp = Math.Exp(Math.Log(12000) + (Math.Log(Math.Clamp(p.LowPassHz, 1000, 12000)) - Math.Log(12000)) * Math.Min(1, s));
        Biquad.HighPass(fs, hp).Run(x);
        if (lp < 11500)
        {
            Biquad.LowPass(fs, lp).Run(x);
            Biquad.LowPass(fs, lp).Run(x);
        }
        if (Math.Abs(p.PresenceDb) > 0.01) Biquad.Peaking(fs, p.PresenceHz, 1.0, p.PresenceDb * s).Run(x);

        // 2. Drive: soft saturation
        double drive = p.Drive * s;
        if (drive > 0)
        {
            double k = 1 + 4 * drive, norm = Math.Tanh(k);
            for (int i = 0; i < x.Length; i++) x[i] = Math.Tanh(k * x[i]) / norm;
        }

        // 3. Chorus: two slightly delayed, slowly moving copies
        double cm = Math.Min(1, p.ChorusMix * s);
        if (cm > 0)
        {
            var dry = (double[])x.Clone();
            double baseDelay = p.ChorusDelayMs * fs / 1000, depth = p.ChorusDepthMs * fs / 1000;
            double w = 2 * Math.PI * p.ChorusRateHz / fs;
            for (int i = 0; i < x.Length; i++)
            {
                double d1 = baseDelay + depth * Math.Sin(w * i);
                double d2 = baseDelay * 1.37 + depth * Math.Sin(w * 1.13 * i + 1.7);
                double wet = 0.5 * (Tap(dry, i - d1) + Tap(dry, i - d2));
                x[i] = dry[i] * (1 - cm * 0.5) + wet * cm;
            }
        }

        // 4. Ring modulation: a metallic, robotic edge
        double rm = Math.Min(1, p.RingMix * s);
        if (rm > 0)
        {
            double w = 2 * Math.PI * p.RingHz / fs;
            for (int i = 0; i < x.Length; i++) x[i] = x[i] * (1 - rm) + x[i] * Math.Sin(w * i) * rm;
        }

        // 5. Metal: very short feedback echoes
        double mm = Math.Min(1, p.MetalMix * s);
        if (mm > 0)
        {
            int d1 = (int)(0.0065 * fs), d2 = (int)(0.0115 * fs);
            var buf = new double[x.Length];
            for (int i = 0; i < x.Length; i++)
            {
                double e = 0;
                if (i >= d1) e += buf[i - d1] * 0.5;
                if (i >= d2) e += buf[i - d2] * 0.3;
                buf[i] = x[i] + e * 0.5;
                x[i] = x[i] * (1 - mm * 0.5) + e * mm;
            }
        }

        // 6. Crush: fewer levels and a lower sample rate, mixed under the voice
        double km = Math.Min(1, p.CrushMix * s);
        if (km > 0)
        {
            double levels = Math.Pow(2, Math.Clamp(p.CrushBits, 4, 16) - 1);
            double step = (double)fs / Math.Clamp(p.CrushRateHz, 2000, fs);
            double held = 0, next = 0;
            for (int i = 0; i < x.Length; i++)
            {
                if (i >= next) { held = Math.Round(x[i] * levels) / levels; next += step; }
                x[i] = x[i] * (1 - km) + held * km;
            }
            Biquad.LowPass(fs, Math.Min(11000, lp * 1.25)).Run(x);   // Soften the harshest aliasing
        }

        // 7. Glitch: now and then a tiny stutter
        double gr = p.GlitchPerSecond * s;
        if (gr > 0) Glitch(x, input.Length, fs, gr, seed);

        // 8. Room: a small, bright room
        double room = Math.Min(1, p.RoomMix * s);
        if (room > 0) Room(x, fs, room);

        var result = new float[x.Length];
        for (int i = 0; i < x.Length; i++) result[i] = (float)x[i];
        return result;
    }

    private static double Tap(double[] a, double pos)
    {
        if (pos < 0) return 0;
        int i0 = (int)pos;
        if (i0 >= a.Length) return 0;
        double f = pos - i0;
        double v1 = i0 + 1 < a.Length ? a[i0 + 1] : 0;
        return a[i0] + (v1 - a[i0]) * f;
    }

    // Repeats a 30-70 ms slice once or twice in place (the length doesn't change, so lip-sync stays right)
    private static void Glitch(double[] x, int length, int fs, double perSecond, int seed)
    {
        var rnd = new Random(seed * 7919 + length);
        double seconds = length / (double)fs;
        int fade = fs / 500;   // 2 ms
        for (double t = 0.3; t < seconds - 0.3; t += 0.25)
        {
            if (rnd.NextDouble() >= perSecond * 0.25) continue;
            int start = (int)((t + rnd.NextDouble() * 0.2) * fs);
            int slice = (int)((0.03 + rnd.NextDouble() * 0.04) * fs);
            int repeats = 1 + rnd.Next(2);
            if (start + slice * (repeats + 1) >= length) continue;
            for (int r = 1; r <= repeats; r++)
            {
                for (int j = 0; j < slice; j++)
                {
                    int dst = start + r * slice + j;
                    double v = Math.Round(x[start + j] * 32) / 32;   // The repeat sounds a little more digital
                    double g = j < fade ? j / (double)fade : j > slice - fade ? (slice - j) / (double)fade : 1;
                    x[dst] = x[dst] * (1 - g) + v * g;
                }
            }
        }
    }

    // A tiny Schroeder reverb: four damped combs and two allpasses
    private static void Room(double[] x, int fs, double mix)
    {
        var wet = new double[x.Length];
        foreach (double ms in new[] { 19.3, 22.7, 25.1, 27.9 })
        {
            int d = Math.Max(1, (int)(ms * fs / 1000));
            var buf = new double[d];
            int idx = 0;
            double damped = 0;
            for (int i = 0; i < x.Length; i++)
            {
                double y = buf[idx];
                damped = y * 0.65 + damped * 0.35;
                buf[idx] = x[i] + damped * 0.55;
                if (++idx == d) idx = 0;
                wet[i] += y * 0.25;
            }
        }
        foreach (double ms in new[] { 5.0, 1.7 })
        {
            int d = Math.Max(1, (int)(ms * fs / 1000));
            var buf = new double[d];
            int idx = 0;
            for (int i = 0; i < wet.Length; i++)
            {
                double delayed = buf[idx];
                double input = wet[i];
                buf[idx] = input + delayed * 0.5;
                wet[i] = delayed - input * 0.5;
                if (++idx == d) idx = 0;
            }
        }
        for (int i = 0; i < x.Length; i++) x[i] = x[i] * (1 - mix * 0.3) + wet[i] * mix;
    }

    // RBJ audio EQ cookbook biquads (transposed direct form II)
    private sealed class Biquad
    {
        private double _b0, _b1, _b2, _a1, _a2;

        public static Biquad LowPass(int fs, double f, double q = 0.7071)
        {
            var (c, al) = Prep(fs, f, q);
            double a0 = 1 + al;
            return new Biquad { _b0 = (1 - c) / 2 / a0, _b1 = (1 - c) / a0, _b2 = (1 - c) / 2 / a0, _a1 = -2 * c / a0, _a2 = (1 - al) / a0 };
        }

        public static Biquad HighPass(int fs, double f, double q = 0.7071)
        {
            var (c, al) = Prep(fs, f, q);
            double a0 = 1 + al;
            return new Biquad { _b0 = (1 + c) / 2 / a0, _b1 = -(1 + c) / a0, _b2 = (1 + c) / 2 / a0, _a1 = -2 * c / a0, _a2 = (1 - al) / a0 };
        }

        public static Biquad Peaking(int fs, double f, double q, double gainDb)
        {
            var (c, al) = Prep(fs, f, q);
            double a = Math.Pow(10, gainDb / 40);
            double a0 = 1 + al / a;
            return new Biquad { _b0 = (1 + al * a) / a0, _b1 = -2 * c / a0, _b2 = (1 - al * a) / a0, _a1 = -2 * c / a0, _a2 = (1 - al / a) / a0 };
        }

        private static (double Cos, double Alpha) Prep(int fs, double f, double q)
        {
            double w = 2 * Math.PI * Math.Clamp(f, 10, fs * 0.45) / fs;
            return (Math.Cos(w), Math.Sin(w) / (2 * q));
        }

        public void Run(double[] x)
        {
            double z1 = 0, z2 = 0;
            for (int i = 0; i < x.Length; i++)
            {
                double input = x[i];
                double y = _b0 * input + z1;
                z1 = _b1 * input - _a1 * y + z2;
                z2 = _b2 * input - _a2 * y;
                x[i] = y;
            }
        }
    }
}

// ============================================================================
// libqwen3tts.dll (qwen3-tts.cpp's C API), loaded from the amadeus_voice folder
// ============================================================================

internal sealed class NativeTts
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Params
    {
        public int max_audio_tokens;
        public float temperature;
        public float top_p;
        public int top_k;
        public int n_threads;
        public float repetition_penalty;
        public int language_id;
        public IntPtr ref_code_path;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Audio
    {
        public IntPtr samples;
        public int n_samples;
        public int sample_rate;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr CreateFn([MarshalAs(UnmanagedType.LPUTF8Str)] string modelDir, int threads);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr SynthEmbFn(IntPtr tts, [MarshalAs(UnmanagedType.LPUTF8Str)] string text,
                                       float[] embedding, int embeddingSize, ref Params p);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void FreeAudioFn(IntPtr audio);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr GetErrorFn(IntPtr tts);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int GetTimingFn(IntPtr tts, out long generateMs, out long decodeMs);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DestroyFn(IntPtr tts);

    private IntPtr _handle;
    private readonly SynthEmbFn _synth;
    private readonly FreeAudioFn _free;
    private readonly GetErrorFn _error;
    private readonly GetTimingFn? _timing;   // Engines from v25 on: how long each part of the last sentence took
    private readonly DestroyFn? _destroy;

    private NativeTts(IntPtr handle, SynthEmbFn synth, FreeAudioFn free, GetErrorFn error, GetTimingFn? timing, DestroyFn? destroy)
    {
        _handle = handle;
        _synth = synth;
        _free = free;
        _error = error;
        _timing = timing;
        _destroy = destroy;
    }

    /// <summary>
    /// Frees the model's memory (her voice switching to another model). Only call it from the thread that makes her
    /// voice, never while a sentence is being made. The engine itself stays loaded, which is harmless.
    /// </summary>
    public void Free()
    {
        IntPtr h = _handle;
        _handle = IntPtr.Zero;
        if (h != IntPtr.Zero) _destroy?.Invoke(h);
    }

    public static NativeTts Load(string dllPath, string modelDir)
    {
        if (!Environment.Is64BitProcess) throw new PlatformNotSupportedException("her voice needs 64-bit Windows.");
        IntPtr lib = NativeLibrary.Load(dllPath);
        T Fn<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(lib, name));

        var create = Fn<CreateFn>("qwen3_tts_create");
        IntPtr handle = create(modelDir, 4);
        if (handle == IntPtr.Zero)
            throw new InvalidOperationException("the voice model would not load (are the .gguf files complete?).");

        GetTimingFn? timing = NativeLibrary.TryGetExport(lib, "qwen3_tts_get_last_timing", out IntPtr timingPtr)
            ? Marshal.GetDelegateForFunctionPointer<GetTimingFn>(timingPtr)
            : null;
        DestroyFn? destroy = NativeLibrary.TryGetExport(lib, "qwen3_tts_destroy", out IntPtr destroyPtr)
            ? Marshal.GetDelegateForFunctionPointer<DestroyFn>(destroyPtr)
            : null;
        return new NativeTts(handle, Fn<SynthEmbFn>("qwen3_tts_synthesize_with_embedding"),
                             Fn<FreeAudioFn>("qwen3_tts_free_audio"), Fn<GetErrorFn>("qwen3_tts_get_error"), timing, destroy);
    }

    public string LastError => _handle == IntPtr.Zero ? "her voice was switched" : Marshal.PtrToStringUTF8(_error(_handle)) ?? "";

    // The last sentence: seconds spent writing her speech codes, and turning them into sound
    public bool LastTiming(out double codesSeconds, out double soundSeconds)
    {
        codesSeconds = soundSeconds = 0;
        if (_timing is null || _handle == IntPtr.Zero || _timing(_handle, out long generateMs, out long decodeMs) != 0) return false;
        codesSeconds = generateMs / 1000.0;
        soundSeconds = decodeMs / 1000.0;
        return true;
    }

    // " (codes 2.1 s + sound 1.4 s)" for the timing log, or nothing with an older engine
    public string LastTimingText() =>
        LastTiming(out double codes, out double sound) ? $"  (codes {codes:0.0} s + sound {sound:0.0} s)" : "";

    public float[]? Synthesize(string text, float[] speaker, Params p)
    {
        if (_handle == IntPtr.Zero) return null;
        IntPtr audio = _synth(_handle, text, speaker, speaker.Length, ref p);
        if (audio == IntPtr.Zero) return null;
        try
        {
            var a = Marshal.PtrToStructure<Audio>(audio);
            if (a.n_samples <= 0 || a.samples == IntPtr.Zero) return null;
            var pcm = new float[a.n_samples];
            Marshal.Copy(a.samples, pcm, 0, a.n_samples);
            return pcm;
        }
        finally
        {
            _free(audio);
        }
    }
}

// ============================================================================
// What her voice reads: the [sigh] / [nv] cues kept (or taken out for a voice that can't do them), anything else
// in brackets dropped, and names she'd misread in kanji written in kana.
// ============================================================================
internal static class VoiceText
{
    // The cues and the other ways a chat model writes them ([sighs], ［ため息］, [laughs]...) are known to
    // StageDirections in AmadeusCore.cs, which keeps them in reply.JpVoice
    public const string Sigh = StageDirections.Sigh;     // [sigh]
    public const string Laugh = StageDirections.Laugh;   // [nv]: the voice model's cue for laughs, breaths and other sounds that aren't words

    private static readonly Regex Cues = new(@"\[(?:sigh|nv)\]", RegexOptions.Compiled);
    private static readonly Regex OtherBrackets = new(@"[\[［][^\[\]［］\n]{0,60}[\]］]", RegexOptions.Compiled);
    private static readonly Regex SpaceAfterCue = new(@"(\[(?:sigh|nv)\])[ \t　]+", RegexOptions.Compiled);

    public static bool HasCue(string text) =>
        text.Contains(Sigh, StringComparison.Ordinal) || text.Contains(Laugh, StringComparison.Ordinal);

    public static string StripCues(string text) => Cues.Replace(text, "");

    /// <summary>Letters and digits she actually says (the cues don't count).</summary>
    public static int SpokenLetters(string text) => StripCues(text).Count(char.IsLetterOrDigit);

    /// <summary>The text as her voice gets it.</summary>
    public static string ForVoice(string text, bool cues, IReadOnlyList<(string Kanji, string Kana)> readings)
    {
        string t = StageDirections.KeepCues(text, s => OtherBrackets.Replace(s, ""));
        if (!cues) t = StripCues(t);
        foreach (var (kanji, kana) in readings) t = t.Replace(kanji, kana, StringComparison.Ordinal);
        t = SpaceAfterCue.Replace(t, "$1");   // "[sigh] はぁ" -> "[sigh]はぁ", as the model learned it
        return t.Trim();
    }

    // Names from her world that her voice reads wrongly in kanji (紅莉栖 did). Longest first.
    public static readonly IReadOnlyList<(string Kanji, string Kana)> DefaultReadings = new (string, string)[]
    {
        ("鳳凰院凶真", "ほうおういんきょうま"),
        ("岡部倫太郎", "おかべりんたろう"),
        ("比屋定真帆", "ひやじょうまほ"),
        ("阿万音鈴羽", "あまねすずは"),
        ("秋葉留未穂", "あきはるみほ"),
        ("天王寺綯", "てんのうじなえ"),
        ("桐生萌郁", "きりゅうもえか"),
        ("漆原るか", "うるしばらるか"),
        ("橋田至", "はしだいたる"),
        ("紅莉栖", "くりす"),
        ("比屋定", "ひやじょう"),
        ("阿万音", "あまね"),
        ("留未穂", "るみほ"),
        ("倫太郎", "りんたろう"),
        ("凶真", "きょうま"),
        ("鈴羽", "すずは"),
        ("萌郁", "もえか"),
    };

    public static string DefaultReadingsFile =>
        "# How her voice should read words it gets wrong in kanji: one per line, the word = how to say it (in kana).\n" +
        "# Add a word whenever she misreads one. /voice reload (or a restart) picks up changes. Lines with # are notes.\n" +
        string.Concat(DefaultReadings.Select(r => $"{r.Kanji} = {r.Kana}\n"));

    public static IReadOnlyList<(string Kanji, string Kana)> ParseReadings(IEnumerable<string> lines)
    {
        var list = new List<(string Kanji, string Kana)>();
        foreach (string raw in lines)
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            int eq = line.IndexOfAny(new[] { '=', '＝' });
            if (eq <= 0) continue;
            string kanji = line[..eq].Trim(), kana = line[(eq + 1)..].Trim();
            if (kanji.Length > 0 && kana.Length > 0 && !list.Any(r => r.Kanji == kanji)) list.Add((kanji, kana));
        }
        return list.OrderByDescending(r => r.Kanji.Length).ToList();
    }
}
