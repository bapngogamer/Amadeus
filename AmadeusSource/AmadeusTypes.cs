using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AmadeusStandalone;

// ============================================================================
// Configuration & Persistent Data Models
// ============================================================================

public sealed class AmadeusConfig
{
    // "Cloud", "Local", or "CloudWithLocalFallback"
    [JsonPropertyName("providerMode")]
    public string ProviderMode { get; set; } = "Cloud";

    [JsonPropertyName("geminiApiKey")]
    public string GeminiApiKey { get; set; } = "";

    [JsonPropertyName("geminiChatModels")]
    public List<string> GeminiChatModels { get; set; } = new()
    {
        "gemini-3.5-flash-lite",
        "gemini-4-hydrogen",
        "gemini-3.8-flash"
    };

    [JsonPropertyName("geminiEmbeddingModel")]
    public string GeminiEmbeddingModel { get; set; } = "gemini-embedding-001";

    // Gemini's address (change it only for a proxy or a regional endpoint)
    [JsonPropertyName("geminiEndpoint")]
    public string GeminiEndpoint { get; set; } = "https://generativelanguage.googleapis.com";

    [JsonPropertyName("ollamaEndpoint")]
    public string OllamaEndpoint { get; set; } = "http://localhost:11434";

    [JsonPropertyName("ollamaChatModel")]
    public string OllamaChatModel { get; set; } = "gemma4:e2b";

    [JsonPropertyName("ollamaEmbeddingModel")]
    public string OllamaEmbeddingModel { get; set; } = "nomic-embed-text";

    // How long to wait for one AI request. Local models on a CPU, and "thinking" cloud models, can be slow.
    [JsonPropertyName("requestTimeoutSeconds")]
    public int RequestTimeoutSeconds { get; set; } = 90;

    // CloudWithLocalFallback: how long she waits for Gemini (all its models together) before answering with Ollama
    // instead. Screen glances get twice as long. In Cloud mode each model still gets requestTimeoutSeconds.
    [JsonPropertyName("cloudTimeoutSeconds")]
    public int CloudTimeoutSeconds { get; set; } = 10;

    // After Gemini turns out busy or unreachable, she answers with Ollama for this many minutes, then tries Gemini again
    [JsonPropertyName("cloudRetryMinutes")]
    public int CloudRetryMinutes { get; set; } = 3;

    // Minutes Ollama keeps her model loaded after a reply, so the next one doesn't wait for loading
    [JsonPropertyName("ollamaKeepAliveMinutes")]
    public int OllamaKeepAliveMinutes { get; set; } = 30;

    // How much text (in tokens) the Ollama model takes in at once. Her persona, memories and the conversation
    // need more than Ollama's small default; more needs more memory.
    [JsonPropertyName("ollamaContextLength")]
    public int OllamaContextLength { get; set; } = 8192;

    [JsonPropertyName("showJapaneseSubtitle")]
    public bool ShowJapaneseSubtitle { get; set; } = false;

    // She greets you first when you open the app
    [JsonPropertyName("greetOnStartup")]
    public bool GreetOnStartup { get; set; } = true;

    // Lets her start a conversation herself after you have been quiet for a while
    [JsonPropertyName("proactiveEnabled")]
    public bool ProactiveEnabled { get; set; } = true;

    // Quiet minutes before she speaks up, and again before each follow-up if you still don't answer
    [JsonPropertyName("proactiveIdleMinutes")]
    public int ProactiveIdleMinutes { get; set; } = 10;

    // Most unprompted messages she sends while you stay quiet (the startup greeting counts as one).
    // Answering her starts the count again.
    [JsonPropertyName("proactiveMaxPerSilence")]
    public int ProactiveMaxPerSilence { get; set; } = 2;

    // Minimum minutes between any two unprompted messages
    [JsonPropertyName("proactiveCooldownMinutes")]
    public int ProactiveCooldownMinutes { get; set; } = 10;

    // She can send several messages in a row when she has more to say (a story about herself, an afterthought...).
    // She decides how many each time; they arrive one by one, like someone typing them.
    [JsonPropertyName("doubleTextEnabled")]
    public bool DoubleTextEnabled { get; set; } = true;

    // Safety ceiling for messages in a row, counting her first one (1 = always a single message, at most 12)
    [JsonPropertyName("maxMessagesInARow")]
    public int MaxMessagesInARow { get; set; } = 6;

    // When you don't answer her for a little while, she may keep talking on her own: finish her thought, add something,
    // tell you about herself, or bring up something new. She decides each time, and may choose to wait for you instead.
    [JsonPropertyName("keepTalkingEnabled")]
    public bool KeepTalkingEnabled { get; set; } = true;

    // Seconds of quiet after she finishes speaking before she may go on (5 to 600). Each further time she waits
    // twice as long. She holds off while you're typing to her (in her window, or in the console).
    [JsonPropertyName("keepTalkingPauseSeconds")]
    public int KeepTalkingPauseSeconds { get; set; } = 20;

    // Most times she goes on by herself before she waits for you (1 to 10). Answering her starts the count again.
    [JsonPropertyName("keepTalkingMaxPerSilence")]
    public int KeepTalkingMaxPerSilence { get; set; } = 3;

    // She glances at your screen now and then and may say something about it (most glances end in silence).
    // Off unless you turn it on (/screen on). PRIVACY: in Cloud mode, and in CloudWithLocalFallback, each glance
    // sends a screenshot of the monitor you're using to Google Gemini. In Local mode it only goes to Ollama on this PC.
    // Her unprompted-message limits above (cooldown, max per silence) apply to these comments too.
    [JsonPropertyName("screenWatchEnabled")]
    public bool ScreenWatchEnabled { get; set; } = false;

    // Minutes between glances. Each glance is one AI request with an image.
    [JsonPropertyName("screenWatchIntervalMinutes")]
    public int ScreenWatchIntervalMinutes { get; set; } = 5;

    // She never looks while the active window's title contains one of these
    [JsonPropertyName("screenWatchSkipTitles")]
    public List<string> ScreenWatchSkipTitles { get; set; } = new()
    {
        "password", "1password", "bitwarden", "keepass", "lastpass", "dashlane",
        "incognito", "inprivate", "private browsing", "bank", "login", "log in", "sign in"
    };

    // Ollama model for screen glances; it must accept images. Empty = use ollamaChatModel
    // (Gemma 4 and Qwen3.5 models can see images; otherwise e.g. "gemma3:4b" or "qwen2.5vl:7b").
    [JsonPropertyName("ollamaVisionModel")]
    public string OllamaVisionModel { get; set; } = "";

    // When she answers with Ollama (Local mode, or Gemini busy), use a shorter prompt and fewer past turns,
    // so a small model on a CPU answers much sooner. Edit amadeus_data/kurisu_persona_local.txt to change it.
    [JsonPropertyName("localCompactPrompt")]
    public bool LocalCompactPrompt { get; set; } = true;

    // How hard newer Gemini models (3.x, 4.x) "think" before answering: "low" keeps her quick in conversation.
    // "minimal" is faster still where a model allows it; "medium"/"high" are slower; "" = the model's own default.
    [JsonPropertyName("geminiThinkingLevel")]
    public string GeminiThinkingLevel { get; set; } = "low";

    // Past conversation turns sent to Ollama with the compact prompt (Gemini always gets the full window)
    [JsonPropertyName("localHistoryTurns")]
    public int LocalHistoryTurns { get; set; } = 8;

    // How many memories she recalls for each reply (lab-days memories count separately, at most 2)
    [JsonPropertyName("memoryRecallCount")]
    public int MemoryRecallCount { get; set; } = 6;

    // A copy of her memory files is made once a day, in amadeus_data/backups. How many days to keep.
    [JsonPropertyName("memoryBackupDays")]
    public int MemoryBackupDays { get; set; } = 14;

    // Her reflexes: things that always hit a nerve with Kurisu (being called "Christina", "nurupo", @channel,
    // Okabe, Dr Pepper, her father...) reliably get a reaction from her, and a fresh one if you keep at it
    [JsonPropertyName("kurisuReflexes")]
    public bool KurisuReflexes { get; set; } = true;

    // For each reply she is shown a few short examples of how Kurisu sounds in moments like this one
    // (style only: she never copies them). 0 = off, at most 5. Her local model always gets just one.
    [JsonPropertyName("voiceSamplesPerReply")]
    public int VoiceSamplesPerReply { get; set; } = 3;

    // She remembers things you mention that are coming up (an exam, a trip, an interview) and asks how they went
    // afterwards, as if she just happened to remember. /followups lists them.
    [JsonPropertyName("followUpsEnabled")]
    public bool FollowUpsEnabled { get; set; } = true;

    // Her own inner life: something of her own on her mind between your talks, a mood that fades instead of
    // resetting every line, and the dates that matter to her (her birthday, the day she met Okabe, your birthday...)
    [JsonPropertyName("innerLifeEnabled")]
    public bool InnerLifeEnabled { get; set; } = true;
}

public sealed class ChatTurn
{
    [JsonPropertyName("role")]
    public string Role { get; set; } = "user"; // "user" or "model"

    [JsonPropertyName("text")]
    public string Text { get; set; } = "";

    [JsonPropertyName("timestampUnix")]
    public long TimestampUnix { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
}

public sealed class SessionHistory
{
    [JsonPropertyName("turns")]
    public List<ChatTurn> Turns { get; set; } = new();

    // A short running recap of the conversation that has already left the working window,
    // so she still knows what you were talking about a few minutes ago
    [JsonPropertyName("recap")]
    public string Recap { get; set; } = "";

    [JsonPropertyName("recapUpdatedUnix")]
    public long RecapUpdatedUnix { get; set; }
}

public sealed class CoreProfile
{
    [JsonPropertyName("userName")]
    public string UserName { get; set; } = "Unknown";

    [JsonPropertyName("relationshipDynamic")]
    public string RelationshipDynamic { get; set; } = "New acquaintance / fellow researcher";

    [JsonPropertyName("keyFacts")]
    public List<string> KeyFacts { get; set; } = new();

    [JsonPropertyName("ongoingTopics")]
    public List<string> OngoingTopics { get; set; } = new();

    [JsonPropertyName("insideJokes")]
    public List<string> InsideJokes { get; set; } = new();

    // Moments that mattered between you (first real talk, a promise, an argument you made up after)
    [JsonPropertyName("milestones")]
    public List<string> Milestones { get; set; } = new();

    // Her own private opinion of the user, in her words ("They undersell themselves. Annoying.").
    // Rebuilt by sleep consolidation; she never recites it.
    [JsonPropertyName("herImpressions")]
    public List<string> HerImpressions { get; set; } = new();

    // What she has already told them about herself (her father, the lab, Maho...), so she builds on it
    // instead of telling the same story as news. Filled from older conversation as it leaves Tier 1.
    [JsonPropertyName("sharedWithThem")]
    public List<string> SharedWithThem { get; set; } = new();

    // Things coming up in their life that she means to ask about afterwards (an exam, a trip, an interview)
    [JsonPropertyName("followUps")]
    public List<FollowUp> FollowUps { get; set; } = new();

    // The user's birthday as "MM-dd" ("" = she doesn't know it). /birthday sets it.
    [JsonPropertyName("userBirthday")]
    public string UserBirthday { get; set; } = "";

    // How long you've known each other: when you first talked (0 = unknown), how many messages you've sent her,
    // on how many different days, and the last of those days ("yyyy-MM-dd", local time)
    [JsonPropertyName("firstMetUnix")]
    public long FirstMetUnix { get; set; }

    [JsonPropertyName("exchangeCount")]
    public int ExchangeCount { get; set; }

    [JsonPropertyName("daysTalked")]
    public int DaysTalked { get; set; }

    [JsonPropertyName("lastTalkDate")]
    public string LastTalkDate { get; set; } = "";

    // 0 = made by an older version, which could mix her own lore into the user's facts (repaired at consolidation)
    [JsonPropertyName("version")]
    public int Version { get; set; }

    [JsonPropertyName("lastUpdatedUnix")]
    public long LastUpdatedUnix { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
}

/// <summary>Something coming up for the user that she means to ask about once it has happened.</summary>
public sealed class FollowUp
{
    [JsonPropertyName("text")]
    public string Text { get; set; } = "";

    // The day it happens, "yyyy-MM-dd" (local)
    [JsonPropertyName("due")]
    public string Due { get; set; } = "";

    [JsonPropertyName("createdUnix")]
    public long CreatedUnix { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    // When she brought it up after it was due (0 = not yet)
    [JsonPropertyName("askedUnix")]
    public long AskedUnix { get; set; }
}

public sealed class EpisodicMemory
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];

    [JsonPropertyName("content")]
    public string Content { get; set; } = "";

    [JsonPropertyName("importance")]
    public float Importance { get; set; } = 0.5f;

    [JsonPropertyName("createdUnix")]
    public long CreatedUnix { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    [JsonPropertyName("lastAccessedUnix")]
    public long LastAccessedUnix { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    [JsonPropertyName("reinforcementCount")]
    public int ReinforcementCount { get; set; } = 1;

    [JsonPropertyName("consolidated")]
    public bool Consolidated { get; set; } = false;

    [JsonPropertyName("embedding")]
    public float[]? Embedding { get; set; }

    // Which model produced Embedding. Vectors from different models live in different spaces
    // and must never be compared, even when their lengths match. Null = saved by an older version.
    [JsonPropertyName("embeddingModel")]
    public string? EmbeddingModel { get; set; }

    // "note" (she noted it during a chat), "summary" (from an older part of a conversation), "manual" (/remember),
    // "lore" (her own lab-days memories). Null = saved by an older version.
    [JsonPropertyName("kind")]
    public string? Kind { get; set; }

    // When it was last confirmed or corrected (0 = never since it was made)
    [JsonPropertyName("lastReinforcedUnix")]
    public long LastReinforcedUnix { get; set; }

    /// <summary>Her own canon memories (seeded lore), not something about the user.</summary>
    [JsonIgnore]
    public bool IsLore => Kind == "lore" || Content.StartsWith("[Kurisu ", StringComparison.Ordinal);

    public bool HasComparableEmbedding(EmbeddingResult query) =>
        Embedding is { Length: > 0 } &&
        Embedding.Length == query.Vector.Length &&
        (EmbeddingModel is null || EmbeddingModel == query.Model);
}

/// <summary>A normalized embedding vector plus the model that produced it.</summary>
public sealed record EmbeddingResult(float[] Vector, string Model);

public sealed class EpisodicArchive
{
    [JsonPropertyName("memories")]
    public List<EpisodicMemory> Memories { get; set; } = new();

    [JsonPropertyName("memoriesSinceConsolidation")]
    public int MemoriesSinceConsolidation { get; set; } = 0;
}

public sealed class DaemonState
{
    [JsonPropertyName("lastInteractionUnix")]
    public long LastInteractionUnix { get; set; }

    [JsonPropertyName("lastConsolidationUnix")]
    public long LastConsolidationUnix { get; set; }

    [JsonPropertyName("lastReachOutUnix")]
    public long LastReachOutUnix { get; set; }

    // Her last strong feeling and when she last showed it, so a mood fades instead of vanishing between
    // lines (or app restarts). "" = settled.
    [JsonPropertyName("lastMood")]
    public string LastMood { get; set; } = "";

    [JsonPropertyName("lastMoodUnix")]
    public long LastMoodUnix { get; set; }

    // Phone calls she placed that the user declined or didn't pick up (the phone app reports them). She brings them
    // up once, the next time she speaks, and then lets it go. missedCallUnix = the latest one (0 = nothing pending).
    [JsonPropertyName("missedCallUnix")]
    public long MissedCallUnix { get; set; }

    [JsonPropertyName("missedCalls")]
    public int MissedCalls { get; set; }

    [JsonPropertyName("missedCallDeclined")]
    public bool MissedCallDeclined { get; set; }
}

public sealed class AmadeusReply
{
    [JsonPropertyName("dialogue")]
    public string Dialogue { get; set; } = "";

    [JsonPropertyName("action")]
    public string Action { get; set; } = "";

    [JsonPropertyName("jp_text")]
    public string JpText { get; set; } = "";

    // The jp_text line as her voice says it: her [sigh] / [nv] sound cues kept, where JpText has every [bracket]
    // taken out. Set by the core; empty means "say JpText".
    [JsonIgnore]
    public string JpVoice { get; set; } = "";

    [JsonPropertyName("emotion")]
    public string Emotion { get; set; } = "neutral";

    [JsonPropertyName("memory_note")]
    public string MemoryNote { get; set; } = "";

    [JsonPropertyName("importance")]
    public float Importance { get; set; } = 0.5f;

    // The name the user just told her (or asked to be called), if any
    [JsonPropertyName("user_name")]
    public string? UserName { get; set; }

    // Something coming up for them that she wants to ask about once it has happened: "yyyy-MM-dd: what it is".
    // Usually empty. (Not to be confused with "followup", the old single extra message.)
    [JsonPropertyName("ask_later")]
    public string? AskLater { get; set; }

    // Extra messages she chose to send right after this one, in order: [{ "dialogue", "emotion", "jp_text" }]
    // (plain strings are accepted too). Usually empty.
    [JsonPropertyName("more")]
    public JsonElement More { get; set; }

    // Older single-afterthought field; still understood if a model sends it
    [JsonPropertyName("followup")]
    public string? Followup { get; set; }

    // True when she started this exchange herself (not saved to disk or asked of the AI)
    [JsonIgnore]
    public bool Spontaneous { get; set; }

    // True for the delayed second message that follows one of her replies
    [JsonIgnore]
    public bool IsFollowUp { get; set; }

    // Set when she's reacting to something she saw on the user's screen
    [JsonIgnore]
    public bool AboutScreen { get; set; }

    // Set when she went on by herself because the user hadn't answered yet
    [JsonIgnore]
    public bool KeptTalking { get; set; }

    /// <summary>The extra messages she decided to send after this one (at most max), ready to publish.</summary>
    public List<AmadeusReply> ExtraLines(int max)
    {
        var lines = new List<AmadeusReply>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Dialogue.Trim() };

        void Add(string? dialogue, string? emotion, string? jp)
        {
            dialogue = (dialogue ?? "").Trim();
            if (lines.Count >= max || dialogue.Trim('.', '…', ' ').Length == 0) return;   // Empty, or a copied "..." placeholder
            if (!seen.Add(dialogue)) return;                                               // No repeats
            lines.Add(new AmadeusReply
            {
                Dialogue = dialogue,
                Emotion = string.IsNullOrWhiteSpace(emotion) ? Emotion : emotion.Trim(),
                JpText = (jp ?? "").Trim(),
                Spontaneous = true,
                IsFollowUp = true
            });
        }

        if (More.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in More.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                    Add(item.GetString(), null, null);
                else if (item.ValueKind == JsonValueKind.Object)
                    Add(Text(item, "dialogue"), Text(item, "emotion"), Text(item, "jp_text"));
            }
        }
        else if (More.ValueKind == JsonValueKind.String)
        {
            Add(More.GetString(), null, null);
        }

        Add(Followup, null, null);
        return lines;
    }

    private static string? Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}

// ============================================================================
// Thread-Safe Atomic JSON I/O
// ============================================================================

public static class AtomicJsonStore
{
    private const int MaxReplaceAttempts = 5;

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> FileLocks = new(StringComparer.OrdinalIgnoreCase);

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // AI replies sometimes quote numbers ("importance": "0.7"); accept them instead of failing the whole reply
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    /// <summary>Raised when a data file could not be read and was set aside (the app keeps running).</summary>
    public static event Action<string>? OnWarning;

    public static async Task<T> LoadOrCreateAsync<T>(string path, Func<T> defaultFactory, CancellationToken ct = default)
    {
        var sem = GetLock(path);
        await sem.WaitAsync(ct);
        try
        {
            if (File.Exists(path))
            {
                string json = await File.ReadAllTextAsync(path, Encoding.UTF8, ct);
                if (!string.IsNullOrWhiteSpace(json))
                {
                    try
                    {
                        var loaded = JsonSerializer.Deserialize<T>(json, JsonOptions);
                        if (loaded is not null) return loaded;
                    }
                    catch (JsonException ex)
                    {
                        // Never crash on (or silently overwrite) a damaged file: keep a copy for recovery
                        string backup = $"{path}.corrupt-{DateTime.Now:yyyyMMdd-HHmmss}";
                        File.Copy(path, backup, overwrite: true);
                        OnWarning?.Invoke(
                            $"Could not read {Path.GetFileName(path)} ({ex.Message}). " +
                            $"A copy was saved as {Path.GetFileName(backup)} and a fresh file was created.");
                    }
                }
            }

            T created = defaultFactory();
            await SaveUnlockedAsync(path, created, ct);
            return created;
        }
        finally
        {
            sem.Release();
        }
    }

    public static async Task SaveAsync<T>(string path, T data, CancellationToken ct = default)
    {
        var sem = GetLock(path);
        await sem.WaitAsync(ct);
        try
        {
            await SaveUnlockedAsync(path, data, ct);
        }
        finally
        {
            sem.Release();
        }
    }

    private static SemaphoreSlim GetLock(string path) =>
        FileLocks.GetOrAdd(Path.GetFullPath(path), _ => new SemaphoreSlim(1, 1));

    private static async Task SaveUnlockedAsync<T>(string path, T data, CancellationToken ct)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        string tmpPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            string json = JsonSerializer.Serialize(data, JsonOptions);
            await File.WriteAllTextAsync(tmpPath, json, Encoding.UTF8, ct);

            // On Windows, antivirus, search indexing or OneDrive can hold the target open for a moment
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    File.Move(tmpPath, path, overwrite: true);
                    return;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < MaxReplaceAttempts)
                {
                    await Task.Delay(50 * attempt, ct);
                }
            }
        }
        finally
        {
            // Don't leave stray .tmp files behind when a write or replace fails
            try
            {
                if (File.Exists(tmpPath)) File.Delete(tmpPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Best effort only
            }
        }
    }
}

// ============================================================================
// Vector Math & Text Utilities
// ============================================================================

public static class VectorMath
{
    public static float[] NormalizeL2(float[] vector)
    {
        double sumSq = 0;
        for (int i = 0; i < vector.Length; i++) sumSq += vector[i] * vector[i];
        float norm = (float)Math.Sqrt(sumSq);
        if (norm <= 1e-8f) return vector;

        var result = new float[vector.Length];
        for (int i = 0; i < vector.Length; i++) result[i] = vector[i] / norm;
        return result;
    }

    public static float CosineSimilarity(float[] a, float[] b)
    {
        if (a.Length == 0 || a.Length != b.Length) return 0f;
        double dot = 0, normA = 0, normB = 0;
        for (int i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            normA += a[i] * a[i];
            normB += b[i] * b[i];
        }
        double denom = Math.Sqrt(normA) * Math.Sqrt(normB);
        return denom <= 1e-8 ? 0f : (float)Math.Clamp(dot / denom, -1.0, 1.0);
    }

    public static float KeywordOverlapScore(string query, string document)
    {
        var qTokens = Tokenize(query);
        var dTokens = Tokenize(document);
        if (qTokens.Count == 0 || dTokens.Count == 0) return 0f;

        int overlap = qTokens.Count(t => dTokens.Contains(t));
        return (float)overlap / Math.Max(1, Math.Min(qTokens.Count, dTokens.Count));
    }

    private static HashSet<string> Tokenize(string text)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sb = new StringBuilder();
        foreach (char c in text)
        {
            if (char.IsLetterOrDigit(c)) sb.Append(c);
            else if (sb.Length > 0)
            {
                if (sb.Length >= 3) set.Add(sb.ToString());
                sb.Clear();
            }
        }
        if (sb.Length >= 3) set.Add(sb.ToString());
        return set;
    }

    public static string ExtractJsonObject(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "{}";
        string trimmed = raw.Trim();

        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            int firstNewline = trimmed.IndexOf('\n');
            if (firstNewline >= 0) trimmed = trimmed[(firstNewline + 1)..];
            int lastFence = trimmed.LastIndexOf("```", StringComparison.Ordinal);
            if (lastFence >= 0) trimmed = trimmed[..lastFence];
            trimmed = trimmed.Trim();
        }

        int start = trimmed.IndexOf('{');
        int end = trimmed.LastIndexOf('}');
        if (start >= 0 && end > start)
            return trimmed[start..(end + 1)];

        return trimmed;
    }
}

// ============================================================================
// Unified AI Client (Gemini Cloud REST + Optional Local Ollama)
// ============================================================================

public sealed class AmadeusAiClient : IDisposable
{
    private const int GeminiEmbeddingDimensions = 768;
    private static readonly TimeSpan OllamaQuickCheck = TimeSpan.FromSeconds(5);

    private readonly HttpClient _http;
    private AmadeusConfig _config;

    // Cloud health. With a local fallback, a busy Gemini costs one short wait: then she answers with Ollama
    // for cloudRetryMinutes before trying Gemini again. A model that was just busy is tried last for that long.
    private readonly object _health = new();
    private DateTimeOffset _cloudRestUntil = DateTimeOffset.MinValue;
    private readonly Dictionary<string, DateTimeOffset> _modelRestUntil = new(StringComparer.OrdinalIgnoreCase);
    private string _cloudProblem = "";
    private bool _fallbackAnnounced;

    // Gemini models that don't exist (HTTP 404) are skipped for a while instead of costing a request every time,
    // and models that refused the thinking setting are asked without it from then on
    private readonly Dictionary<string, DateTimeOffset> _modelMissingUntil = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, bool> _noThinkingConfig = new(StringComparer.OrdinalIgnoreCase);

    // An Ollama embedding model that isn't installed: don't ask again for a few minutes
    private DateTimeOffset _ollamaEmbedMissingUntil = DateTimeOffset.MinValue;

    // What each Ollama model can do ("thinking", "vision"...), as /api/show reports it
    private readonly ConcurrentDictionary<string, HashSet<string>> _ollamaCaps = new(StringComparer.OrdinalIgnoreCase);

    public string ActiveModelLabel { get; private set; } = "Uninitialized";
    public string LastError { get; private set; } = "";

    /// <summary>
    /// Raised when she answers with Ollama because Gemini is busy or failing: once, and again each time the user
    /// actually had to wait for Gemini. The argument explains it for the console.
    /// </summary>
    public event Action<string>? OnFallbackToLocal;

    public AmadeusAiClient(AmadeusConfig config)
    {
        _config = config;
        // Timeouts are applied per request (see StartTimeout) so they can follow config.json
        _http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
    }

    public void UpdateConfig(AmadeusConfig config) => _config = config;

    private string Mode => (_config.ProviderMode ?? "").Trim();
    private bool IsLocal => Mode.Equals("Local", StringComparison.OrdinalIgnoreCase);
    private bool IsHybrid => Mode.Equals("CloudWithLocalFallback", StringComparison.OrdinalIgnoreCase);

    /// <summary>True while she skips a busy Gemini and answers with Ollama (CloudWithLocalFallback only).</summary>
    public bool CloudResting
    {
        get { lock (_health) return IsHybrid && DateTimeOffset.UtcNow < _cloudRestUntil; }
    }

    /// <summary>When she'll try Gemini again (while CloudResting).</summary>
    public DateTimeOffset CloudRestUntil
    {
        get { lock (_health) return _cloudRestUntil; }
    }

    private int CloudBudgetSeconds => Math.Clamp(_config.CloudTimeoutSeconds, 3, 120);
    private int CloudRetryMinutes => Math.Clamp(_config.CloudRetryMinutes, 1, 60);
    private string OllamaKeepAlive => $"{Math.Clamp(_config.OllamaKeepAliveMinutes, 1, 1440)}m";
    private int OllamaContext => Math.Clamp(_config.OllamaContextLength, 2048, 131072);
    private string OllamaBase => (_config.OllamaEndpoint ?? "").Trim().TrimEnd('/');
    private string GeminiBase => string.IsNullOrWhiteSpace(_config.GeminiEndpoint)
        ? "https://generativelanguage.googleapis.com"
        : _config.GeminiEndpoint.Trim().TrimEnd('/');

    // Screen glances need a model that can see images
    private string OllamaModelFor(byte[]? imageJpeg) =>
        imageJpeg is not null && !string.IsNullOrWhiteSpace(_config.OllamaVisionModel)
            ? _config.OllamaVisionModel.Trim()
            : (_config.OllamaChatModel ?? "").Trim();

    public async Task<string?> GenerateAsync(
        string systemPrompt,
        IReadOnlyList<ChatTurn> history,
        string userPrompt,
        bool expectJson = true,
        float temperature = 0.75f,
        CancellationToken ct = default,
        byte[]? imageJpeg = null,          // Attached to the last user turn (screen glances)
        bool announceFallback = false,     // The user is waiting: tell them if she switches to Ollama
        string? localSystemPrompt = null,  // Shorter prompt for a small local model (null = the same prompt)
        int localHistoryTurns = 0)         // Most past turns sent to Ollama (0 = all)
    {
        string ollamaPrompt = string.IsNullOrWhiteSpace(localSystemPrompt) ? systemPrompt : localSystemPrompt;
        IReadOnlyList<ChatTurn> ollamaHistory = localHistoryTurns > 0 && history.Count > localHistoryTurns
            ? history.Skip(history.Count - localHistoryTurns).ToList()
            : history;

        if (IsLocal)
            return await CallOllamaChatAsync(ollamaPrompt, ollamaHistory, userPrompt, expectJson, temperature, imageJpeg, ct);

        bool hybrid = IsHybrid;
        double waitedSeconds = 0;
        if (!hybrid || !CloudResting)
        {
            // With Ollama behind it, Gemini gets a short budget for all its models together; alone, the full timeout each
            TimeSpan? budget = hybrid ? TimeSpan.FromSeconds(CloudBudgetSeconds * (imageJpeg is null ? 1 : 2)) : null;
            var started = DateTimeOffset.UtcNow;
            string? cloudResult = await CallGeminiChatWithFallbackAsync(
                systemPrompt, history, userPrompt, expectJson, temperature, imageJpeg, budget, ct);
            if (cloudResult is not null) return cloudResult;
            waitedSeconds = (DateTimeOffset.UtcNow - started).TotalSeconds;
        }

        if (!hybrid) return null;

        string cloudProblem;
        lock (_health) cloudProblem = _cloudProblem;
        if (announceFallback) AnnounceFallback(OllamaModelFor(imageJpeg), userWaited: waitedSeconds >= 3);

        string? local = await CallOllamaChatAsync(ollamaPrompt, ollamaHistory, userPrompt, expectJson, temperature, imageJpeg, ct);
        if (local is null && cloudProblem.Length > 0)
            LastError = $"{LastError}\n  (Gemini before that: {Truncate(cloudProblem, 200)})";
        return local;
    }

    /// <summary>True when the next reply will most likely come from Ollama (Local mode, or Gemini resting).</summary>
    public bool LikelyLocal => IsLocal || CloudResting;

    /// <summary>True when an image would go to Google (Cloud, or cloud first with local fallback).</summary>
    public bool SendsImagesToCloud => !IsLocal;

    public async Task<EmbeddingResult?> EmbedAsync(string text, bool isQuery, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        if (IsLocal)
            return await CallOllamaEmbedAsync(text, ct);

        bool hybrid = IsHybrid;
        if (!hybrid || !CloudResting)
        {
            TimeSpan wait = TimeSpan.FromSeconds(hybrid ? CloudBudgetSeconds : TimeoutSeconds);
            EmbeddingResult? cloudVec = await CallGeminiEmbedAsync(text, isQuery, wait, ct);
            if (cloudVec is not null) return cloudVec;
        }

        return hybrid ? await CallOllamaEmbedAsync(text, ct) : null;
    }

    // ------------------------------------------------------------------------
    // Cloud health
    // ------------------------------------------------------------------------

    // Overloaded, rate-limited or briefly broken: worth waiting out rather than retrying right away
    private static bool IsBusyStatus(int code) => code is 408 or 429 or 500 or 502 or 503 or 504;

    private bool ModelResting(string model)
    {
        lock (_health) return _modelRestUntil.TryGetValue(model, out var until) && DateTimeOffset.UtcNow < until;
    }

    private void RestModel(string model)
    {
        lock (_health) _modelRestUntil[model] = DateTimeOffset.UtcNow.AddMinutes(CloudRetryMinutes);
    }

    private bool ModelMissing(string model)
    {
        lock (_health) return _modelMissingUntil.TryGetValue(model, out var until) && DateTimeOffset.UtcNow < until;
    }

    private void MarkModelMissing(string model)
    {
        lock (_health) _modelMissingUntil[model] = DateTimeOffset.UtcNow.AddMinutes(30);
    }

    /// <summary>Gemini models skipped right now because Gemini said they don't exist (for /telemetry).</summary>
    public IReadOnlyList<string> MissingGeminiModels
    {
        get
        {
            lock (_health)
                return _modelMissingUntil.Where(kv => DateTimeOffset.UtcNow < kv.Value).Select(kv => kv.Key).ToList();
        }
    }

    // The thinking setting for a Gemini model, or null to send none. Gemini 3 and later take a level
    // ("minimal", "low", "medium", "high"); 2.5 Flash takes a token budget, where 0 turns thinking off.
    private object? GeminiThinkingFor(string model)
    {
        string level = (_config.GeminiThinkingLevel ?? "").Trim().ToLowerInvariant();
        if (level is "" or "default" or "auto") return null;

        string m = model.Trim().ToLowerInvariant();
        if (m.StartsWith("models/", StringComparison.Ordinal)) m = m[7..];
        if (!m.StartsWith("gemini-", StringComparison.Ordinal)) return null;   // Gemma and others: leave alone

        string version = new string(m[7..].TakeWhile(c => char.IsDigit(c) || c == '.').ToArray());
        if (!double.TryParse(version, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v))
            return null;

        if (v < 2.5) return null;                       // No thinking setting at all
        if (v < 3)
        {
            // 2.5 Flash can switch thinking off; Flash-Lite doesn't think by default and Pro can't switch it off
            bool quick = level is "minimal" or "low";
            return quick && m.Contains("flash", StringComparison.Ordinal) && !m.Contains("lite", StringComparison.Ordinal)
                ? new { thinkingBudget = 0 }
                : null;
        }

        // Flash-Lite already defaults to "minimal", which is quicker than "low"
        if (level == "low" && m.Contains("lite", StringComparison.Ordinal)) return null;
        return new { thinkingLevel = level };
    }

    private async Task<(int Code, string Body)> PostGeminiAsync(string model, string jsonBody, CancellationToken ct)
    {
        string url = $"{GeminiBase}/v1beta/models/{model}:generateContent";
        using var req = new HttpRequestMessage(HttpMethod.Post, url);
        req.Headers.Add("x-goog-api-key", _config.GeminiApiKey.Trim());
        req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

        using var res = await _http.SendAsync(req, ct);
        string body = await res.Content.ReadAsStringAsync(ct);
        return ((int)res.StatusCode, body);
    }

    private void NoteCloudOk()
    {
        lock (_health)
        {
            _cloudRestUntil = DateTimeOffset.MinValue;
            _cloudProblem = "";
            _fallbackAnnounced = false;
        }
    }

    // busy = overloaded, timed out or unreachable: skip Gemini for a while (only matters with a local fallback)
    private void NoteCloudFailure(string problem, bool busy)
    {
        lock (_health)
        {
            _cloudProblem = problem;
            if (busy) _cloudRestUntil = DateTimeOffset.UtcNow.AddMinutes(CloudRetryMinutes);
        }
    }

    private void AnnounceFallback(string localModel, bool userWaited)
    {
        string note;
        lock (_health)
        {
            if (_fallbackAnnounced && !userWaited) return;
            _fallbackAnnounced = true;
            bool resting = DateTimeOffset.UtcNow < _cloudRestUntil;
            note = resting
                ? $"(Gemini is busy, so she's answering with {localModel} on this PC. She'll try Gemini again in about {CloudRetryMinutes} min.)"
                : $"(Gemini didn't work ({Truncate(_cloudProblem.TrimEnd('.'), 140)}), so she's answering with {localModel} on this PC.)";
        }

        try { OnFallbackToLocal?.Invoke(note); }
        catch (Exception) { /* Only a courtesy: never let it stop the reply */ }
    }

    // ------------------------------------------------------------------------
    // Gemini
    // ------------------------------------------------------------------------

    private async Task<string?> CallGeminiChatWithFallbackAsync(
        string systemPrompt,
        IReadOnlyList<ChatTurn> history,
        string userPrompt,
        bool expectJson,
        float temperature,
        byte[]? imageJpeg,
        TimeSpan? budget,      // All models together; null = each model gets requestTimeoutSeconds
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_config.GeminiApiKey))
        {
            LastError = "Gemini API key is missing in config.json.";
            NoteCloudFailure(LastError, busy: false);
            return null;
        }

        var conversation = BuildConversation(history, userPrompt);
        var contents = new List<object>();
        for (int i = 0; i < conversation.Count; i++)
        {
            var (role, text) = conversation[i];
            object[] parts = imageJpeg is not null && i == conversation.Count - 1
                ? new object[]
                {
                    new { inline_data = new { mime_type = "image/jpeg", data = Convert.ToBase64String(imageJpeg) } },
                    new { text }
                }
                : new object[] { new { text } };
            contents.Add(new { role, parts });
        }

        string BuildBody(string model, bool withThinking)
        {
            var genConfig = new Dictionary<string, object> { ["temperature"] = temperature };
            if (expectJson) genConfig["responseMimeType"] = "application/json";
            if (withThinking && GeminiThinkingFor(model) is { } thinking) genConfig["thinkingConfig"] = thinking;

            var payload = new
            {
                system_instruction = new { parts = new[] { new { text = systemPrompt } } },
                contents,
                generationConfig = genConfig
            };
            return JsonSerializer.Serialize(payload);
        }

        // Models that were just busy go last (if every model was busy, try them all anyway).
        // Models Gemini says don't exist are left out for a while, unless nothing else is left.
        var models = _config.GeminiChatModels
            .Where(m => !string.IsNullOrWhiteSpace(m))
            .Select(m => m.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var present = models.Where(m => !ModelMissing(m)).ToList();
        if (present.Count > 0) models = present;
        var order = models.Where(m => !ModelResting(m)).Concat(models.Where(ModelResting)).ToList();

        var started = DateTimeOffset.UtcNow;
        bool busy = false;

        foreach (string model in order)
        {
            TimeSpan wait = TimeSpan.FromSeconds(TimeoutSeconds);
            if (budget is TimeSpan total)
            {
                wait = total - (DateTimeOffset.UtcNow - started);
                if (wait < TimeSpan.FromSeconds(1))
                {
                    busy = true;   // Out of time: Gemini is too slow right now
                    break;
                }
            }

            try
            {
                using var timeout = StartTimeout(ct, wait);
                bool withThinking = !_noThinkingConfig.ContainsKey(model);
                var (code, body) = await PostGeminiAsync(model, BuildBody(model, withThinking), timeout.Token);

                // A model that doesn't take the thinking setting: ask once more without it, and remember
                if (code == 400 && withThinking && GeminiThinkingFor(model) is not null &&
                    body.Contains("think", StringComparison.OrdinalIgnoreCase))
                {
                    _noThinkingConfig[model] = true;
                    (code, body) = await PostGeminiAsync(model, BuildBody(model, withThinking: false), timeout.Token);
                }

                if (code is < 200 or > 299)
                {
                    LastError = $"Gemini [{model}] HTTP {code}: {Truncate(body, 180)}";
                    if (IsBusyStatus(code))
                    {
                        busy = true;
                        RestModel(model);
                    }
                    else if (code == 404)
                    {
                        // Usually a model name that doesn't exist (any more): check geminiChatModels in config.json
                        MarkModelMissing(model);
                        LastError = $"Gemini has no model called \"{model}\" (HTTP 404). Check geminiChatModels in config.json.";
                    }
                    continue;
                }

                string? text = ExtractGeminiText(body);
                if (!string.IsNullOrWhiteSpace(text))
                {
                    ActiveModelLabel = $"Gemini/{model}";
                    LastError = "";
                    NoteCloudOk();
                    return text;
                }

                LastError = $"Gemini [{model}] returned an empty candidate (possibly blocked or cut off).";
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // A user cancel must propagate; anything else (timeouts, network, bad JSON) tries the next model
                LastError = $"Gemini [{model}] {Describe(ex, wait, budget is null)}";
                if (ex is OperationCanceledException or HttpRequestException)
                {
                    busy = true;
                    RestModel(model);
                }
            }
        }

        NoteCloudFailure(LastError, busy);
        return null;
    }

    // Joins every non-"thought" text part of the first candidate. Thinking models can return
    // several parts, and the answer is not always parts[0].
    private static string? ExtractGeminiText(string body)
    {
        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("candidates", out var candidates) ||
            candidates.ValueKind != JsonValueKind.Array ||
            candidates.GetArrayLength() == 0 ||
            !candidates[0].TryGetProperty("content", out var content) ||
            !content.TryGetProperty("parts", out var parts) ||
            parts.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var sb = new StringBuilder();
        foreach (var part in parts.EnumerateArray())
        {
            bool isThought = part.TryGetProperty("thought", out var t) && t.ValueKind == JsonValueKind.True;
            if (!isThought && part.TryGetProperty("text", out var textElem))
                sb.Append(textElem.GetString());
        }
        return sb.Length > 0 ? sb.ToString() : null;
    }

    private async Task<EmbeddingResult?> CallGeminiEmbedAsync(string text, bool isQuery, TimeSpan wait, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_config.GeminiApiKey)) return null;

        try
        {
            string model = string.IsNullOrWhiteSpace(_config.GeminiEmbeddingModel)
                ? "gemini-embedding-001"
                : _config.GeminiEmbeddingModel.Trim();

            string url = $"{GeminiBase}/v1beta/models/{model}:embedContent";
            var payload = new
            {
                model = $"models/{model}",
                content = new { parts = new[] { new { text } } },
                taskType = isQuery ? "RETRIEVAL_QUERY" : "RETRIEVAL_DOCUMENT",
                outputDimensionality = GeminiEmbeddingDimensions
            };

            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Headers.Add("x-goog-api-key", _config.GeminiApiKey.Trim());
            req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

            using var timeout = StartTimeout(ct, wait);
            using var res = await _http.SendAsync(req, timeout.Token);
            if (!res.IsSuccessStatusCode)
            {
                // A busy Gemini here means the reply would wait too: let it go straight to Ollama
                if (IsBusyStatus((int)res.StatusCode))
                    NoteCloudFailure($"Gemini [{model}] HTTP {(int)res.StatusCode} (busy)", busy: true);
                return null;
            }

            string body = await res.Content.ReadAsStringAsync(timeout.Token);
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("embedding", out var emb) &&
                emb.TryGetProperty("values", out var vals) &&
                ReadVector(vals) is { } vec)
            {
                return new EmbeddingResult(vec, $"gemini/{model}@{GeminiEmbeddingDimensions}");
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Degrade gracefully to keyword retrieval; a timeout or network failure also means "busy"
            if (ex is OperationCanceledException or HttpRequestException)
                NoteCloudFailure($"Gemini {Describe(ex, wait, cloudOnly: false)}", busy: true);
        }

        return null;
    }

    // ------------------------------------------------------------------------
    // Ollama
    // ------------------------------------------------------------------------

    private async Task<string?> CallOllamaChatAsync(
        string systemPrompt,
        IReadOnlyList<ChatTurn> history,
        string userPrompt,
        bool expectJson,
        float temperature,
        byte[]? imageJpeg,
        CancellationToken ct)
    {
        string model = OllamaModelFor(imageJpeg);

        try
        {
            var messages = new List<object> { new { role = "system", content = systemPrompt } };

            var conversation = BuildConversation(history, userPrompt);
            for (int i = 0; i < conversation.Count; i++)
            {
                var (role, text) = conversation[i];
                string ollamaRole = role == "model" ? "assistant" : "user";
                if (imageJpeg is not null && i == conversation.Count - 1)
                    messages.Add(new { role = ollamaRole, content = text, images = new[] { Convert.ToBase64String(imageJpeg) } });
                else
                    messages.Add(new { role = ollamaRole, content = text });
            }

            // Models like Qwen 3.5 "think" at length before every answer, which can take minutes on a laptop.
            // Her replies don't need it, so it's turned off wherever the model allows.
            var caps = await GetOllamaCapabilitiesAsync(model, ct);
            bool noThink = caps is null || caps.Contains("thinking");
            var payload = OllamaChatPayload(model, messages, expectJson, temperature, noThink, maxTokens: 1024);

            var (code, body) = await PostOllamaAsync("/api/chat", payload, TimeSpan.FromSeconds(TimeoutSeconds), ct);
            if (code == 400 && noThink && body.Contains("think", StringComparison.OrdinalIgnoreCase))
            {
                // An older Ollama, or a model without thinking: ask again without that switch
                ForgetThinking(model);
                payload.Remove("think");
                (code, body) = await PostOllamaAsync("/api/chat", payload, TimeSpan.FromSeconds(TimeoutSeconds), ct);
            }

            if (code != 200)
            {
                LastError = DescribeOllamaHttp(model, code, body);
                return null;
            }

            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("message", out var msg) &&
                msg.TryGetProperty("content", out var textElem))
            {
                ActiveModelLabel = $"Ollama/{model}";
                LastError = "";
                return textElem.GetString();
            }

            LastError = $"Ollama ({model}) sent an answer without any text.";
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            LastError = DescribeOllamaFailure(model, ex);
        }

        return null;
    }

    private Dictionary<string, object?> OllamaChatPayload(
        string model, List<object> messages, bool expectJson, float temperature, bool noThink, int? maxTokens)
    {
        var options = new Dictionary<string, object>
        {
            ["temperature"] = temperature,
            ["num_ctx"] = OllamaContext          // Room for her persona, memories and the conversation
        };
        if (maxTokens is int n) options["num_predict"] = n;   // A runaway answer can't hold her up forever

        var payload = new Dictionary<string, object?>
        {
            ["model"] = model,
            ["messages"] = messages,
            ["stream"] = false,
            ["keep_alive"] = OllamaKeepAlive,    // Stays loaded between messages, so only the first one waits for loading
            ["options"] = options
        };
        if (expectJson) payload["format"] = "json";
        if (noThink) payload["think"] = false;
        return payload;
    }

    private async Task<(int Code, string Body)> PostOllamaAsync(string path, object payload, TimeSpan wait, CancellationToken ct)
    {
        using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var timeout = StartTimeout(ct, wait);
        using var res = await _http.PostAsync(OllamaBase + path, content, timeout.Token);
        string body = await res.Content.ReadAsStringAsync(timeout.Token);
        return ((int)res.StatusCode, body);
    }

    private async Task<(int Code, string Body)> GetOllamaAsync(string path, TimeSpan wait, CancellationToken ct)
    {
        using var timeout = StartTimeout(ct, wait);
        using var res = await _http.GetAsync(OllamaBase + path, timeout.Token);
        string body = await res.Content.ReadAsStringAsync(timeout.Token);
        return ((int)res.StatusCode, body);
    }

    // What the model can do, from /api/show ("completion", "thinking", "vision"...). Null when Ollama doesn't say.
    private async Task<HashSet<string>?> GetOllamaCapabilitiesAsync(string model, CancellationToken ct)
    {
        if (_ollamaCaps.TryGetValue(model, out var known)) return known;

        try
        {
            var (code, body) = await PostOllamaAsync("/api/show", new { model }, OllamaQuickCheck, ct);
            if (code != 200) return null;

            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("capabilities", out var list) || list.ValueKind != JsonValueKind.Array)
                return null;

            var caps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in list.EnumerateArray())
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } cap)
                    caps.Add(cap);

            _ollamaCaps[model] = caps;   // Only remembered once Ollama has answered
            return caps;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private void ForgetThinking(string model)
    {
        var caps = _ollamaCaps.TryGetValue(model, out var known)
            ? new HashSet<string>(known, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        caps.Remove("thinking");
        _ollamaCaps[model] = caps;
    }

    private string DescribeOllamaHttp(string model, int code, string body)
    {
        if (code == 404 && body.Contains("not found", StringComparison.OrdinalIgnoreCase))
            return $"Ollama doesn't have the model \"{model}\". Install it with: ollama pull {model} " +
                   "(or put an installed model in ollamaChatModel in config.json; /ollama lists them).";
        return $"Ollama ({model}) HTTP {code}: {Truncate(body, 180)}";
    }

    private string DescribeOllamaFailure(string model, Exception ex) => ex switch
    {
        OperationCanceledException =>
            $"Ollama ({model}) gave no answer within {TimeoutSeconds}s. It may still be loading the model, or the model is " +
            "too slow on this PC. Type /ollama to test it.",
        HttpRequestException =>
            $"Ollama isn't reachable at {OllamaBase} ({ex.Message}). Is the Ollama app running?",
        _ => $"Ollama ({model}) error: {ex.Message}"
    };

    private async Task<EmbeddingResult?> CallOllamaEmbedAsync(string text, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_config.OllamaEmbeddingModel)) return null;
        lock (_health)
            if (DateTimeOffset.UtcNow < _ollamaEmbedMissingUntil) return null;   // Not installed: word search only

        try
        {
            var payload = new { model = _config.OllamaEmbeddingModel, input = text, keep_alive = OllamaKeepAlive };
            var (code, body) = await PostOllamaAsync("/api/embed", payload, TimeSpan.FromSeconds(TimeoutSeconds), ct);
            if (code != 200)
            {
                if (code is 400 or 404)
                    lock (_health) _ollamaEmbedMissingUntil = DateTimeOffset.UtcNow.AddMinutes(10);
                return null;
            }

            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("embeddings", out var embs) &&
                embs.ValueKind == JsonValueKind.Array &&
                embs.GetArrayLength() > 0 &&
                ReadVector(embs[0]) is { } vec)
            {
                return new EmbeddingResult(vec, $"ollama/{_config.OllamaEmbeddingModel}");
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Degrade gracefully to keyword retrieval
        }

        return null;
    }

    /// <summary>Loads the local chat model in the background, so her first local reply doesn't wait for it.</summary>
    public async Task WarmUpOllamaAsync(CancellationToken ct = default)
    {
        string model = (_config.OllamaChatModel ?? "").Trim();
        if (model.Length == 0) return;

        try
        {
            // An empty conversation only loads the model (with the same context size her replies use)
            var payload = new Dictionary<string, object?>
            {
                ["model"] = model,
                ["messages"] = Array.Empty<object>(),
                ["keep_alive"] = OllamaKeepAlive,
                ["options"] = new Dictionary<string, object> { ["num_ctx"] = OllamaContext }
            };
            await PostOllamaAsync("/api/chat", payload, TimeSpan.FromSeconds(Math.Max(TimeoutSeconds, 120)), ct);
        }
        catch (Exception)
        {
            // Only a head start: a real reply loads it anyway
        }
    }

    // Installed models (name, size in bytes), or null when Ollama can't be reached
    private async Task<List<(string Name, long Size)>?> GetOllamaModelsAsync(CancellationToken ct)
    {
        try
        {
            var (code, body) = await GetOllamaAsync("/api/tags", OllamaQuickCheck, ct);
            if (code != 200) return null;

            var models = new List<(string Name, long Size)>();
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("models", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var m in list.EnumerateArray())
                {
                    string name = m.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                    long size = m.TryGetProperty("size", out var s) && s.TryGetInt64(out long bytes) ? bytes : 0;
                    if (name.Length > 0) models.Add((name, size));
                }
            }
            return models;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    // "nomic-embed-text" and "nomic-embed-text:latest" are the same model
    private static string NormalizeModelName(string name)
    {
        string n = name.Trim().ToLowerInvariant();
        return n.Length == 0 || n.Contains(':') ? n : n + ":latest";
    }

    private static bool HasModel(IEnumerable<(string Name, long Size)> installed, string wanted)
    {
        string w = NormalizeModelName(wanted);
        return w.Length > 0 && installed.Any(m => NormalizeModelName(m.Name) == w);
    }

    /// <summary>
    /// Quick look at the local setup when Ollama is in use: is it running, are her models installed?
    /// Returns a warning to show, or null when everything she needs is there.
    /// </summary>
    public async Task<string?> CheckOllamaSetupAsync(CancellationToken ct = default)
    {
        if (!IsLocal && !IsHybrid) return null;

        var installed = await GetOllamaModelsAsync(ct);
        if (installed is null)
        {
            return IsLocal
                ? $"Ollama isn't running at {OllamaBase}, so she can't answer in Local mode. Start the Ollama app."
                : $"Ollama isn't running at {OllamaBase}, so she has no backup when Gemini is busy. Start the Ollama app.";
        }

        var problems = new List<string>();
        string chat = (_config.OllamaChatModel ?? "").Trim();
        if (!HasModel(installed, chat))
            problems.Add($"her chat model \"{chat}\" isn't installed (ollama pull {chat})");

        string vision = (_config.OllamaVisionModel ?? "").Trim();
        if (vision.Length > 0 && !HasModel(installed, vision))
            problems.Add($"her screen-glance model \"{vision}\" isn't installed (ollama pull {vision})");

        if (problems.Count == 0) return null;

        string have = installed.Count == 0 ? "nothing yet" : string.Join(", ", installed.Select(m => m.Name));
        return $"Ollama: {string.Join("; ", problems)}.\nInstalled: {have}. Put one of these in config.json, or type /ollama to test.";
    }

    /// <summary>/ollama: is Ollama running, which models are there, and how fast her local replies will be.</summary>
    public async Task<string> DiagnoseOllamaAsync(CancellationToken ct = default)
    {
        var installed = await GetOllamaModelsAsync(ct);
        if (installed is null)
            return $"Ollama isn't reachable at {OllamaBase}. Start the Ollama app (or fix ollamaEndpoint in config.json), then try /ollama again.";

        var sb = new StringBuilder();
        string version = "";
        try
        {
            var (vCode, vBody) = await GetOllamaAsync("/api/version", OllamaQuickCheck, ct);
            if (vCode == 200)
            {
                using var vDoc = JsonDocument.Parse(vBody);
                if (vDoc.RootElement.TryGetProperty("version", out var v)) version = " " + v.GetString();
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // The version is only a nice-to-have
        }

        sb.AppendLine($"Ollama{version} is running at {OllamaBase}.");
        sb.AppendLine("Installed: " + (installed.Count == 0
            ? "nothing yet"
            : string.Join(", ", installed.Select(m => $"{m.Name} ({m.Size / 1e9:0.0} GB)"))));

        string model = (_config.OllamaChatModel ?? "").Trim();
        if (!HasModel(installed, model))
        {
            sb.AppendLine($"Her chat model \"{model}\" is NOT installed. Run: ollama pull {model}");
            sb.Append("(or set ollamaChatModel in config.json to one of the models above, then /reload)");
            return sb.ToString();
        }

        var caps = await GetOllamaCapabilitiesAsync(model, ct);
        bool canThink = caps is null || caps.Contains("thinking");
        sb.AppendLine($"Her chat model \"{model}\" is installed" +
                      (caps is { Count: > 0 } ? $" ({string.Join(", ", caps)})." : ".") +
                      (canThink ? " Its slow \"thinking\" step is switched off for her replies." : ""));

        // A timed reply with a prompt of some length (a fresh tag each time, so Ollama can't reuse an earlier run)
        string filler = string.Concat(Enumerable.Repeat("Amadeus keeps memories and a personality in a neural network. ", 50));
        var messages = new List<object>
        {
            new { role = "system", content = $"Test {Guid.NewGuid():N}. Answer with one word." },
            new { role = "user", content = filler + "\nSay OK." }
        };
        var payload = OllamaChatPayload(model, messages, expectJson: false, temperature: 0f, noThink: canThink, maxTokens: 24);
        var started = DateTimeOffset.UtcNow;
        int code;
        string body;
        try
        {
            (code, body) = await PostOllamaAsync("/api/chat", payload, TimeSpan.FromSeconds(Math.Max(TimeoutSeconds, 180)), ct);
            if (code == 400 && canThink && body.Contains("think", StringComparison.OrdinalIgnoreCase))
            {
                ForgetThinking(model);
                payload.Remove("think");
                (code, body) = await PostOllamaAsync("/api/chat", payload, TimeSpan.FromSeconds(Math.Max(TimeoutSeconds, 180)), ct);
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            sb.Append($"Test reply failed: {DescribeOllamaFailure(model, ex)}");
            return sb.ToString();
        }
        double totalSec = (DateTimeOffset.UtcNow - started).TotalSeconds;

        if (code != 200)
        {
            sb.Append($"Test reply failed: {DescribeOllamaHttp(model, code, body)}");
            return sb.ToString();
        }

        double loadSec = 0, readRate = 0, writeRate = 0;
        long readTokens = 0, writeTokens = 0;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            long Ns(string name) => root.TryGetProperty(name, out var e) && e.TryGetInt64(out long v) ? v : 0;
            loadSec = Ns("load_duration") / 1e9;
            readTokens = Ns("prompt_eval_count");
            writeTokens = Ns("eval_count");
            double readSec = Ns("prompt_eval_duration") / 1e9;
            double writeSec = Ns("eval_duration") / 1e9;
            if (readTokens > 0 && readSec > 0) readRate = readTokens / readSec;
            if (writeTokens > 0 && writeSec > 0) writeRate = writeTokens / writeSec;
        }
        catch (JsonException)
        {
            // Timings are optional
        }

        sb.AppendLine($"Test reply: {totalSec:0.0} s in total" +
                      (loadSec >= 0.5 ? $", including {loadSec:0.0} s to load the model" : "") +
                      (readRate > 0 ? $". Reads {readRate:0} tokens/s" : "") +
                      (writeRate > 0 ? $", writes {writeRate:0.0} tokens/s." : "."));

        string placement = await DescribeOllamaPlacementAsync(model, ct);
        if (placement.Length > 0) sb.AppendLine(placement);

        if (readRate > 0 && writeRate > 0)
        {
            // Her real prompt (persona, memories, conversation) is a few thousand tokens (about half that with
            // localCompactPrompt); a reply is a couple of hundred
            double promptTokens = _config.LocalCompactPrompt ? 1800 : 4000;
            double estimate = promptTokens / readRate + (_config.LocalCompactPrompt ? 120 : 250) / writeRate;
            sb.AppendLine($"A typical reply should take about {estimate:0} s here (her limit is {TimeoutSeconds} s).");
            if (estimate > TimeoutSeconds * 0.8)
                sb.AppendLine("That's too close to the limit: try a smaller model, let Ollama use the graphics card, or raise requestTimeoutSeconds in config.json.");
        }

        string embed = (_config.OllamaEmbeddingModel ?? "").Trim();
        sb.Append(HasModel(installed, embed)
            ? $"Her memory-search model \"{embed}\" is installed."
            : $"Her memory-search model \"{embed}\" isn't installed. Optional: \"ollama pull {embed}\" lets her search memories by meaning when she runs offline.");
        return sb.ToString();
    }

    // From /api/ps: how much of the loaded model sits on the graphics card
    private async Task<string> DescribeOllamaPlacementAsync(string model, CancellationToken ct)
    {
        try
        {
            var (code, body) = await GetOllamaAsync("/api/ps", OllamaQuickCheck, ct);
            if (code != 200) return "";

            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("models", out var list) || list.ValueKind != JsonValueKind.Array) return "";

            string wanted = NormalizeModelName(model);
            foreach (var m in list.EnumerateArray())
            {
                string name = m.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                if (NormalizeModelName(name) != wanted) continue;

                long size = m.TryGetProperty("size", out var s) && s.TryGetInt64(out long a) ? a : 0;
                long vram = m.TryGetProperty("size_vram", out var v) && v.TryGetInt64(out long b) ? b : 0;
                if (size <= 0) return "";
                double share = (double)vram / size;
                return share >= 0.98 ? "It runs fully on the graphics card (GPU): the fast way."
                     : share <= 0.02 ? "It runs on the processor only (no GPU), which is slow for her long prompts."
                     : $"About {share * 100:0}% of it fits on the graphics card; the rest runs on the processor, which slows it down.";
            }
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            // Only extra detail
        }
        return "";
    }

    // ------------------------------------------------------------------------
    // Shared helpers
    // ------------------------------------------------------------------------

    private static float[]? ReadVector(JsonElement values)
    {
        if (values.ValueKind != JsonValueKind.Array || values.GetArrayLength() == 0) return null;

        var vec = new float[values.GetArrayLength()];
        int i = 0;
        foreach (var v in values.EnumerateArray()) vec[i++] = v.GetSingle();
        return VectorMath.NormalizeL2(vec);
    }

    // Gemini wants strictly alternating turns that start with the user. Her unprompted messages
    // can leave two "model" turns in a row, or a window that begins with one, so tidy that up here
    // without losing what she said (the user is often answering exactly that line).
    private static List<(string Role, string Text)> BuildConversation(IReadOnlyList<ChatTurn> history, string userPrompt)
    {
        var result = new List<(string Role, string Text)>();

        void Add(string role, string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            if (result.Count == 0 && role == "model")
                result.Add(("user", "[The conversation continues.]"));
            if (result.Count > 0 && result[^1].Role == role)
                result[^1] = (role, result[^1].Text + "\n\n" + text);
            else
                result.Add((role, text));
        }

        foreach (var turn in history)
            Add(turn.Role == "model" ? "model" : "user", turn.Text);
        Add("user", userPrompt);

        return result;
    }

    private int TimeoutSeconds => Math.Max(5, _config.RequestTimeoutSeconds);

    // Cancels when the caller cancels or when the wait is over
    private static CancellationTokenSource StartTimeout(CancellationToken ct, TimeSpan wait)
    {
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(wait);
        return cts;
    }

    private static string Describe(Exception ex, TimeSpan wait, bool cloudOnly) => ex is OperationCanceledException
        ? $"gave no answer within {Math.Max(1, wait.TotalSeconds):0}s" +
          (cloudOnly ? " (raise requestTimeoutSeconds in config.json if this keeps happening)" : "")
        : $"error: {ex.Message}";

    private static string Truncate(string s, int maxLen) =>
        s.Length <= maxLen ? s : s[..maxLen] + "...";

    public void Dispose() => _http.Dispose();
}
