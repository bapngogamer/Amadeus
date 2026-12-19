using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AmadeusStandalone;

/// <summary>
/// Her memory, in three tiers:
///   Tier 1  session_history.json   the last turns word for word, plus a running recap of what scrolled out
///   Tier 2  core_profile.json      who the user is and what you are to each other (rebuilt by consolidation)
///   Tier 3  episodic_archive.json  single memories, recalled by meaning (vectors) and by words (BM25)
/// Every file is written atomically, backed up once a day, and never dropped when an AI reply is bad.
/// </summary>
public sealed class AmadeusMemory
{
    public const int MaxWorkingTurns = 20;            // 10 exchanges in active Tier 1 window
    public const int RolloverBatchSize = 6;           // Summarize 3 exchanges when the window overflows
    public const float DeduplicationThreshold = 0.90f;
    public const int AutoConsolidateThreshold = 20;   // Sleep-consolidate every 20 new memories
    private const int MaxBadSummaries = 3;            // Unreadable AI replies before a batch is skipped
    private const int MaxRolloverBatchesPerRun = 3;   // Clears a backlog without holding things up for long
    private const int ConsolidationBatch = 30;
    private const int MaxConsolidationBatchesPerRun = 3;
    private const int MaxRecapChars = 1200;
    private const int CurrentProfileVersion = 2;      // 2 = only facts about the user (older ones mixed in her lore)
    private const int MaxImpressions = 8;
    private const int MaxShared = 15;
    private const int MaxFollowUps = 12;
    private const int FollowUpAskDays = 5;            // A missed follow-up is dropped this many days after it was due

    private readonly string _dataDir;
    private readonly string _sessionPath;
    private readonly string _profilePath;
    private readonly string _archivePath;
    private readonly AmadeusAiClient _ai;

    private readonly SemaphoreSlim _stateGate = new(1, 1);
    private readonly SemaphoreSlim _consolidationGate = new(1, 1);
    private readonly SemaphoreSlim _rolloverGate = new(1, 1);
    private readonly SemaphoreSlim _maintenanceGate = new(1, 1);
    private int _badSummaries;                        // Only touched while holding _rolloverGate

    private SessionHistory _session = new();
    private CoreProfile _profile = new();
    private EpisodicArchive _archive = new();

    // Recent query vectors, so "go on" and repeated recalls don't pay for a new embedding each time
    private readonly object _cacheSync = new();
    private readonly Dictionary<string, (EmbeddingResult Vec, DateTimeOffset At)> _queryCache = new();
    private string? _lastEmbedModel;                  // Model of the last vector we got (for re-embedding old ones)

    // The user's birthday and when you met, for the daemon's special days (read without waiting on _stateGate)
    private readonly object _datesSync = new();
    private (string Birthday, long FirstMetUnix) _profileDates = ("", 0);

    public event Action<string>? OnSystemLog;

    /// <summary>Days of daily backups to keep (from config).</summary>
    public int BackupDays { get; set; } = 14;

    /// <summary>Whose memory this is, as the memory summaries describe her (Kurisu mode: "Makise Kurisu").</summary>
    public string Subject { get; set; } = "Amadeus, an AI that carries the memories of Makise Kurisu";

    /// <summary>The user's birthday ("MM-dd" or "") and when she first talked to them (0 = unknown).</summary>
    public (string Birthday, long FirstMetUnix) ProfileDates
    {
        get { lock (_datesSync) return _profileDates; }
    }

    // Caller holds _stateGate
    private void RefreshProfileDatesUnlocked()
    {
        lock (_datesSync) _profileDates = (_profile.UserBirthday ?? "", _profile.FirstMetUnix);
    }

    private static string LocalDate(long unix) =>
        DateTimeOffset.FromUnixTimeSeconds(unix).ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public string BackupDir => Path.Combine(_dataDir, "backups");

    public AmadeusMemory(string dataDir, AmadeusAiClient ai)
    {
        _ai = ai;
        _dataDir = dataDir;
        _sessionPath = Path.Combine(dataDir, "session_history.json");
        _profilePath = Path.Combine(dataDir, "core_profile.json");
        _archivePath = Path.Combine(dataDir, "episodic_archive.json");
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await _stateGate.WaitAsync(ct);
        try
        {
            // Before anything is loaded (or set aside as unreadable), keep today's copy of the files as they are
            BackupUnlocked(force: false);

            _session = await AtomicJsonStore.LoadOrCreateAsync(_sessionPath, () => new SessionHistory(), ct);
            _profile = await AtomicJsonStore.LoadOrCreateAsync(_profilePath, () => new CoreProfile(), ct);
            _archive = await AtomicJsonStore.LoadOrCreateAsync(_archivePath, () => new EpisodicArchive(), ct);

            // Files from older versions (or hand edits) may have nulls where lists belong
            _session.Turns ??= new();
            _session.Recap ??= "";
            _profile.KeyFacts ??= new();
            _profile.OngoingTopics ??= new();
            _profile.InsideJokes ??= new();
            _profile.Milestones ??= new();
            _profile.UserName ??= "Unknown";
            _profile.RelationshipDynamic ??= "";
            _profile.HerImpressions ??= new();
            _profile.SharedWithThem ??= new();
            _profile.FollowUps ??= new();
            _profile.FollowUps.RemoveAll(f => f is null || string.IsNullOrWhiteSpace(f.Text));
            _profile.UserBirthday ??= "";
            _profile.LastTalkDate ??= "";
            bool emptyProfile = _profile.KeyFacts.Count == 0 && _profile.OngoingTopics.Count == 0 &&
                                _profile.InsideJokes.Count == 0 && _profile.Milestones.Count == 0;
            if (emptyProfile && _profile.Version < CurrentProfileVersion) _profile.Version = CurrentProfileVersion;   // Nothing to repair
            _archive.Memories ??= new();
            _archive.Memories.RemoveAll(m => m is null || string.IsNullOrWhiteSpace(m.Content));
            foreach (var m in _archive.Memories)
                if (m.Kind is null && m.IsLore) m.Kind = "lore";

            // Profiles from before she counted how long you've known each other: estimate it once from what's there
            if (_profile.FirstMetUnix <= 0 && EstimateAcquaintanceUnlocked())
                await AtomicJsonStore.SaveAsync(_profilePath, _profile, ct);
            RefreshProfileDatesUnlocked();
        }
        finally
        {
            _stateGate.Release();
        }
    }

    // When you first met, on how many days you've talked and roughly how many messages, from the memories and turns
    // already saved. Caller holds _stateGate. False on a fresh install (the first message sets it).
    private bool EstimateAcquaintanceUnlocked()
    {
        var aboutThem = _archive.Memories.Where(m => !m.IsLore).ToList();
        var stamps = aboutThem.Select(m => m.CreatedUnix)
            .Concat(_session.Turns.Select(t => t.TimestampUnix))
            .Where(u => u > 0)
            .ToList();
        if (stamps.Count == 0) return false;

        var days = stamps.Select(LocalDate).Distinct(StringComparer.Ordinal).ToList();
        _profile.FirstMetUnix = stamps.Min();
        _profile.DaysTalked = Math.Max(_profile.DaysTalked, days.Count);
        _profile.LastTalkDate = days.Max(StringComparer.Ordinal) ?? "";
        // Roughly one remembered note per three messages, plus what's still in the window
        _profile.ExchangeCount = Math.Max(_profile.ExchangeCount,
            aboutThem.Count * 3 + _session.Turns.Count(t => t.Role == "user"));
        return true;
    }

    // ------------------------------------------------------------------------
    // Tier 1: the working window and the recap
    // ------------------------------------------------------------------------

    public async Task<List<ChatTurn>> GetWorkingHistorySnapshotAsync(CancellationToken ct = default)
    {
        await _stateGate.WaitAsync(ct);
        try
        {
            // The file may briefly hold more than the window while turns wait to be summarized
            return _session.Turns.TakeLast(MaxWorkingTurns).Select(t => new ChatTurn
            {
                Role = t.Role,
                Text = t.Text,
                TimestampUnix = t.TimestampUnix
            }).ToList();
        }
        finally
        {
            _stateGate.Release();
        }
    }

    /// <summary>The running recap of earlier conversation, and when it was last updated (0 = none).</summary>
    public async Task<(string Recap, long UpdatedUnix)> GetRecapAsync(CancellationToken ct = default)
    {
        await _stateGate.WaitAsync(ct);
        try
        {
            return (_session.Recap ?? "", _session.RecapUpdatedUnix);
        }
        finally
        {
            _stateGate.Release();
        }
    }

    /// <param name="userText">What the user said, or null when she spoke first (only her line is recorded then).</param>
    public async Task RecordExchangeAsync(string? userText, AmadeusReply reply, CancellationToken ct = default)
    {
        await _stateGate.WaitAsync(ct);
        try
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (userText is not null)
                _session.Turns.Add(new ChatTurn { Role = "user", Text = userText, TimestampUnix = now });

            string modelRecord = string.IsNullOrWhiteSpace(reply.Action)
                ? reply.Dialogue
                : $"{reply.Dialogue}\n[{reply.Action}]";

            var last = _session.Turns.Count > 0 ? _session.Turns[^1] : null;
            if (userText is null && last is { Role: "model" } && now - last.TimestampUnix <= 60)
            {
                // Several messages in a row are one turn, so they don't crowd the rest of the conversation out of Tier 1
                last.Text = $"{last.Text}\n\n{modelRecord}";
                last.TimestampUnix = now;
            }
            else
            {
                _session.Turns.Add(new ChatTurn { Role = "model", Text = modelRecord, TimestampUnix = now });
            }

            await AtomicJsonStore.SaveAsync(_sessionPath, _session, ct);

            // How long you've known each other, and the things coming up in their life that she means to ask about
            bool profileChanged = MarkFollowUpsAskedUnlocked(reply.Dialogue, now);
            if (userText is not null)
            {
                CountExchangeUnlocked(now);
                profileChanged = true;
                if (TryParseFollowUp(reply.AskLater, DateTime.Now.Date) is { } coming)
                    AddFollowUpUnlocked(coming);
            }
            profileChanged |= PruneFollowUpsUnlocked(now);
            if (profileChanged) await AtomicJsonStore.SaveAsync(_profilePath, _profile, ct);
        }
        finally
        {
            _stateGate.Release();
        }

        // They told her their name: it goes into the profile right away instead of waiting for consolidation
        if (userText is not null && PlausibleName(reply.UserName, userText) is { } newName)
            await SetUserNameAsync(newName, ct);

        // Archive explicit memory note from Kurisu's reply (nothing new was learned when she spoke first)
        if (userText is not null && !string.IsNullOrWhiteSpace(reply.MemoryNote) && LooksLikeRealNote(reply.MemoryNote))
        {
            await RememberAsync(reply.MemoryNote, Math.Clamp(reply.Importance, 0.1f, 1.0f), kind: "note", ct: ct);
        }

        // Roll off oldest Tier 1 turns into Tier 3 memories and the recap
        await RollOverAsync(ct);
    }

    // Only a name the user actually typed in this message, and not one of hers
    private static string? PlausibleName(string? name, string userText)
    {
        string n = (name ?? "").Trim().Trim('"', '\'', '.', '!', ' ');
        if (n.Length is < 2 or > 40 || KnownName(n) is null) return null;
        if (n.Equals("none", StringComparison.OrdinalIgnoreCase) || n.Equals("n/a", StringComparison.OrdinalIgnoreCase) ||
            n.Contains("kurisu", StringComparison.OrdinalIgnoreCase) || n.Contains("christina", StringComparison.OrdinalIgnoreCase) ||
            n.Contains("amadeus", StringComparison.OrdinalIgnoreCase) || n.Contains("okabe", StringComparison.OrdinalIgnoreCase))
            return null;
        return userText.Contains(n, StringComparison.OrdinalIgnoreCase) ? n : null;
    }

    /// <summary>Sets the user's name in the core profile (from a reply, or a command).</summary>
    public async Task SetUserNameAsync(string name, CancellationToken ct = default)
    {
        string clean = name.Trim();
        if (clean.Length == 0) return;

        await _stateGate.WaitAsync(ct);
        try
        {
            if (string.Equals(_profile.UserName, clean, StringComparison.Ordinal)) return;
            _profile.UserName = clean;
            _profile.LastUpdatedUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            await AtomicJsonStore.SaveAsync(_profilePath, _profile, ct);
        }
        finally
        {
            _stateGate.Release();
        }
        OnSystemLog?.Invoke($"[Memory] She'll remember your name: {clean}");
    }

    // Small models sometimes fill memory_note with "none", "N/A" or a copy of the instructions
    private static bool LooksLikeRealNote(string note)
    {
        string n = note.Trim().Trim('.', '"', '\'', ' ').ToLowerInvariant();
        if (n.Length < 8) return false;
        return n is not ("none" or "n/a" or "nothing" or "empty" or "empty string" or "no memory note")
               && !n.StartsWith("if the user", StringComparison.Ordinal)
               && !n.StartsWith("nothing ", StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------------
    // How long you've known each other
    // ------------------------------------------------------------------------

    // Caller holds _stateGate
    private void CountExchangeUnlocked(long now)
    {
        if (_profile.FirstMetUnix <= 0) _profile.FirstMetUnix = now;
        _profile.ExchangeCount++;
        string today = LocalDate(now);
        if (!string.Equals(_profile.LastTalkDate, today, StringComparison.Ordinal))
        {
            _profile.DaysTalked++;
            _profile.LastTalkDate = today;
        }
        RefreshProfileDatesUnlocked();
    }

    /// <summary>
    /// How close she is to them, from how much and on how many different days you've talked:
    /// 0 new, 1 getting used to them, 2 a regular (like a fellow lab member), 3 someone she trusts.
    /// Both have to grow, so a single marathon night doesn't make you old friends.
    /// </summary>
    public static int RelationshipStage(int exchanges, int days) =>
        exchanges < 25 || days < 2 ? 0 :
        exchanges < 120 || days < 4 ? 1 :
        exchanges < 500 || days < 10 ? 2 : 3;

    public static string RelationshipStageName(int stage) => stage switch
    {
        0 => "new acquaintance",
        1 => "getting used to you",
        2 => "fellow lab member",
        _ => "someone she trusts"
    };

    // compact = for the local model, whose replies have no Japanese line
    private static string StageGuidance(int stage, bool compact = false) => stage switch
    {
        0 => "They are still close to a stranger to you: polite but guarded, sharp, curious about who they are. " +
             (compact ? "" : "In Japanese, です/ます. ") + "No pet names, no teasing about personal things yet, no claims of closeness.",
        1 => "You're getting used to them: drier, more candid, light teasing, still reserved about yourself." +
             (compact ? "" : " Casual Japanese starts to slip out."),
        2 => "They're a regular part of your days now, like a fellow lab member: you tease and argue freely, nag about " +
             "their sleep and meals, and share more of yourself, though you'd never admit you look forward to talking.",
        _ => "You trust them: candid, openly worried about them at times (then covering for it), building on your shared " +
             "history, and now and then letting real warmth show before you catch yourself. Never clingy or sugary."
    };

    /// <summary>For /relationship: when you met, messages, days, the stage, and whether a birthday is known.</summary>
    public async Task<Acquaintance> GetAcquaintanceAsync(CancellationToken ct = default)
    {
        await _stateGate.WaitAsync(ct);
        try
        {
            int stage = RelationshipStage(_profile.ExchangeCount, _profile.DaysTalked);
            return new Acquaintance(_profile.FirstMetUnix, _profile.ExchangeCount, _profile.DaysTalked, stage,
                RelationshipStageName(stage), _profile.UserBirthday ?? "", _profile.RelationshipDynamic ?? "");
        }
        finally
        {
            _stateGate.Release();
        }
    }

    /// <summary>
    /// /birthday: sets (or with "" clears) the user's birthday. Accepts MM-DD, MM/DD, YYYY-MM-DD and "Mar 14".
    /// Returns the stored "MM-dd", "" when cleared, or null when the text isn't a date.
    /// </summary>
    public async Task<string?> SetUserBirthdayAsync(string text, CancellationToken ct = default)
    {
        string? mmdd = text.Trim().Length == 0 ? "" : ParseBirthday(text);
        if (mmdd is null) return null;

        await _stateGate.WaitAsync(ct);
        try
        {
            _profile.UserBirthday = mmdd;
            _profile.LastUpdatedUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            await AtomicJsonStore.SaveAsync(_profilePath, _profile, ct);
            RefreshProfileDatesUnlocked();
            return mmdd;
        }
        finally
        {
            _stateGate.Release();
        }
    }

    private static readonly string[] BirthdayFormats =
    {
        "MM-dd", "M-d", "MM/dd", "M/d", "yyyy-MM-dd", "yyyy-M-d", "yyyy/MM/dd", "yyyy/M/d",
        "MMM d", "MMMM d", "d MMM", "d MMMM", "MMM d yyyy", "MMMM d yyyy", "d MMM yyyy", "d MMMM yyyy", "MM.dd", "M.d"
    };

    /// <summary>"MM-dd" from a birthday the user typed or the AI found, or null.</summary>
    public static string? ParseBirthday(string? text)
    {
        string t = (text ?? "").Trim().Trim('"', '.', ' ').Replace(",", "");
        if (t.Length == 0) return null;
        // Feb 29 has to parse in a leap year, so dates without a year get one
        foreach (var f in BirthdayFormats)
        {
            bool hasYear = f.Contains('y');
            string input = hasYear ? t : $"{t} 2000";
            string format = hasYear ? f : $"{f} yyyy";
            if (DateTime.TryParseExact(input, format, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var d))
                return d.ToString("MM-dd", CultureInfo.InvariantCulture);
        }
        return null;
    }

    // ------------------------------------------------------------------------
    // Things coming up in their life, to ask about afterwards
    // ------------------------------------------------------------------------

    /// <summary>
    /// A follow-up from her reply's "ask_later": "yyyy-MM-dd: what it is" (a bare text means tomorrow).
    /// Null when empty, unreadable or not a real date within the next four months.
    /// </summary>
    public static FollowUp? TryParseFollowUp(string? note, DateTime today)
    {
        string n = (note ?? "").Trim().Trim('"', ' ');
        if (n.Length < 6 || !LooksLikeRealNote(n)) return null;

        // "2026-12-20: their driving test", or the date somewhere in the text; none = tomorrow
        DateTime due = today.AddDays(1);
        string text = n;
        var m = System.Text.RegularExpressions.Regex.Match(n, @"(?:^|[\s(])(\d{4}-\d{1,2}-\d{1,2})(?:$|[\s:)\-–—,.])");
        if (m.Success)
        {
            if (!DateTime.TryParseExact(m.Groups[1].Value, new[] { "yyyy-MM-dd", "yyyy-M-d" }, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out due))
                return null;
            text = (n[..m.Groups[1].Index] + " " + n[(m.Groups[1].Index + m.Groups[1].Length)..])
                .Trim().Trim(':', '-', '–', '—', ',', '(', ')', ' ').Replace("()", "").Trim();
        }

        // Something that already happened is a conversation topic, not something to ask about later
        if (due < today || due > today.AddDays(120)) return null;
        if (text.Length < 4) return null;
        if (text.Length > 140) text = text[..140].TrimEnd() + "...";
        return new FollowUp { Text = text, Due = due.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) };
    }

    // Caller holds _stateGate. The same event mentioned again updates the one she has.
    private void AddFollowUpUnlocked(FollowUp item)
    {
        var same = _profile.FollowUps.FirstOrDefault(f => f.AskedUnix == 0 &&
            (Bm25.Jaccard(f.Text, item.Text) >= 0.5f || (f.Due == item.Due && Bm25.Jaccard(f.Text, item.Text) >= 0.25f)));
        if (same is not null)
        {
            same.Text = item.Text;
            same.Due = item.Due;
            return;
        }

        _profile.FollowUps.Add(item);
        while (_profile.FollowUps.Count > MaxFollowUps)
        {
            // Make room: ones already asked about first, then the oldest
            var drop = _profile.FollowUps.OrderBy(f => f.AskedUnix == 0 ? 1 : 0).ThenBy(f => f.CreatedUnix).First();
            _profile.FollowUps.Remove(drop);
        }
        OnSystemLog?.Invoke($"[Memory] She'll ask you about this later: {item.Text} ({item.Due})");
    }

    // She brought up something that was due (or is today): it counts as asked, so she won't ask again.
    // Caller holds _stateGate.
    private bool MarkFollowUpsAskedUnlocked(string? herLine, long now)
    {
        if (string.IsNullOrWhiteSpace(herLine) || _profile.FollowUps.Count == 0) return false;
        string today = LocalDate(now);
        var said = Bm25.Tokens(herLine).ToHashSet(StringComparer.Ordinal);
        bool changed = false;
        foreach (var f in _profile.FollowUps)
        {
            // Not yet due, already asked, or only just mentioned (her "good luck" isn't asking how it went)
            if (f.AskedUnix != 0 || string.CompareOrdinal(f.Due, today) > 0 || now - f.CreatedUnix < 3 * 3600) continue;
            var words = Bm25.Tokens(f.Text).Where(w => w.Length >= 4).Distinct().ToList();
            if (words.Count == 0) continue;
            int hits = words.Count(said.Contains);
            if (hits >= (words.Count <= 2 ? 1 : 2))
            {
                f.AskedUnix = now;
                changed = true;
            }
        }
        return changed;
    }

    // Asked ones go after two days, missed ones FollowUpAskDays after they were due. Caller holds _stateGate.
    private bool PruneFollowUpsUnlocked(long now)
    {
        string lastAskDay = LocalDate(now - FollowUpAskDays * 86400L);
        int removed = _profile.FollowUps.RemoveAll(f =>
            (f.AskedUnix > 0 && now - f.AskedUnix > 2 * 86400) ||
            (f.AskedUnix == 0 && string.CompareOrdinal(f.Due, lastAskDay) < 0) ||
            now - f.CreatedUnix > 150 * 86400L);
        return removed > 0;
    }

    /// <summary>For /followups: what she means to ask them about, soonest first.</summary>
    public async Task<List<FollowUp>> GetFollowUpsAsync(CancellationToken ct = default)
    {
        await _stateGate.WaitAsync(ct);
        try
        {
            return _profile.FollowUps
                .OrderBy(f => f.Due, StringComparer.Ordinal)
                .Select(f => new FollowUp { Text = f.Text, Due = f.Due, CreatedUnix = f.CreatedUnix, AskedUnix = f.AskedUnix })
                .ToList();
        }
        finally
        {
            _stateGate.Release();
        }
    }

    /// <summary>The thing she most wants to ask about now (due, not asked yet), or null.</summary>
    public async Task<string?> GetDueFollowUpAsync(CancellationToken ct = default)
    {
        await _stateGate.WaitAsync(ct);
        try
        {
            string today = LocalDate(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            return _profile.FollowUps
                .Where(f => f.AskedUnix == 0 && string.CompareOrdinal(f.Due, today) <= 0)
                .OrderByDescending(f => f.Due, StringComparer.Ordinal)
                .Select(f => $"{f.Text} ({DescribeDue(f.Due, today)})")
                .FirstOrDefault();
        }
        finally
        {
            _stateGate.Release();
        }
    }

    /// <summary>/followups clear. Returns how many were dropped.</summary>
    public async Task<int> ClearFollowUpsAsync(CancellationToken ct = default)
    {
        await _stateGate.WaitAsync(ct);
        try
        {
            int n = _profile.FollowUps.Count;
            if (n == 0) return 0;
            _profile.FollowUps.Clear();
            await AtomicJsonStore.SaveAsync(_profilePath, _profile, ct);
            return n;
        }
        finally
        {
            _stateGate.Release();
        }
    }

    private static string DescribeDue(string due, string today)
    {
        if (!DateTime.TryParseExact(due, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ||
            !DateTime.TryParseExact(today, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
            return due;
        int days = (int)(d - t).TotalDays;
        return days switch
        {
            0 => "today",
            1 => "tomorrow",
            -1 => "it was yesterday",
            < -1 => $"it was {-days} days ago",
            _ => $"on {d.ToString("dddd, MMM d", CultureInfo.InvariantCulture)}, in {days} days"
        };
    }

    // ------------------------------------------------------------------------
    // Tier 2: the core profile
    // ------------------------------------------------------------------------

    /// <summary>The raw profile, for /profile.</summary>
    public async Task<string> BuildCoreProfileContextAsync(CancellationToken ct = default)
    {
        await _stateGate.WaitAsync(ct);
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("TIER 2 — SEMANTIC CORE PROFILE (PERMANENT):");
            sb.AppendLine($"- User Name: {_profile.UserName}");
            sb.AppendLine($"- Relationship Dynamic: {_profile.RelationshipDynamic}");
            if (_profile.KeyFacts.Count > 0)
                sb.AppendLine($"- Key Facts: {string.Join("; ", _profile.KeyFacts)}");
            if (_profile.OngoingTopics.Count > 0)
                sb.AppendLine($"- Ongoing Projects/Topics: {string.Join("; ", _profile.OngoingTopics)}");
            if (_profile.InsideJokes.Count > 0)
                sb.AppendLine($"- Inside Jokes / Quirks: {string.Join("; ", _profile.InsideJokes)}");
            if (_profile.Milestones.Count > 0)
                sb.AppendLine($"- Moments Shared: {string.Join("; ", _profile.Milestones)}");
            if (_profile.HerImpressions.Count > 0)
                sb.AppendLine($"- Her Private Impressions: {string.Join("; ", _profile.HerImpressions)}");
            if (_profile.SharedWithThem.Count > 0)
                sb.AppendLine($"- What She Has Told You About Herself: {string.Join("; ", _profile.SharedWithThem)}");
            if (_profile.FollowUps.Count > 0)
                sb.AppendLine($"- To Ask You About Later: {string.Join("; ", _profile.FollowUps.Select(f => $"{f.Text} ({f.Due}{(f.AskedUnix > 0 ? ", asked" : "")})"))}");
            if (!string.IsNullOrEmpty(_profile.UserBirthday))
                sb.AppendLine($"- Your Birthday: {_profile.UserBirthday}");
            if (_profile.FirstMetUnix > 0)
            {
                int stage = RelationshipStage(_profile.ExchangeCount, _profile.DaysTalked);
                sb.AppendLine($"- Known Since: {LocalDate(_profile.FirstMetUnix)} ({_profile.ExchangeCount} messages over " +
                              $"{_profile.DaysTalked} days; {RelationshipStageName(stage)})");
            }
            return sb.ToString().TrimEnd();
        }
        finally
        {
            _stateGate.Release();
        }
    }

    /// <summary>
    /// What she knows about the user, written for her prompt. compact = fewer entries, for small local models.
    /// </summary>
    public async Task<string> BuildProfileForPromptAsync(bool compact, CancellationToken ct = default)
    {
        await _stateGate.WaitAsync(ct);
        try
        {
            int cap = compact ? 8 : 25;
            var sb = new StringBuilder();
            sb.AppendLine("WHAT YOU KNOW ABOUT THE PERSON YOU'RE TALKING TO");
            sb.AppendLine(KnownName(_profile.UserName) is { } name
                ? $"- Name: {name}"
                : "- Name: you don't know it yet. Ask naturally at some point; don't invent one.");
            if (!string.IsNullOrWhiteSpace(_profile.RelationshipDynamic))
                sb.AppendLine($"- Where things stand between you: {_profile.RelationshipDynamic}");

            // Until the one-time cleanup has run, leave out old entries that are plainly about her, not them
            bool old = _profile.Version < CurrentProfileVersion;
            var facts = old ? AboutUserOnly(null, _profile.KeyFacts, 25) : _profile.KeyFacts;
            var topics = old ? AboutUserOnly(null, _profile.OngoingTopics, 15) : _profile.OngoingTopics;
            AppendList(sb, "Facts about them", facts, cap);
            AppendList(sb, "What they're working on or dealing with lately", topics, compact ? 4 : 15);
            AppendList(sb, "Running jokes between you", _profile.InsideJokes, compact ? 3 : 15);
            AppendList(sb, "Moments you've shared", _profile.Milestones, compact ? 3 : 12);
            if (_profile.KeyFacts.Count == 0 && _profile.OngoingTopics.Count == 0)
                sb.AppendLine("- You barely know them yet.");
            if (!string.IsNullOrEmpty(_profile.UserBirthday) &&
                DateTime.TryParseExact(_profile.UserBirthday, "MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var bday))
                sb.AppendLine($"- Their birthday: {bday.ToString("MMMM d", CultureInfo.InvariantCulture)}");

            // Your private view of them colours how you treat them; it's never something you recite
            AppendList(sb, "Your own private impressions of them (they color how you treat them; never recite them)",
                _profile.HerImpressions, compact ? 3 : MaxImpressions);

            // So she builds on what she has told them instead of telling the same story as news
            AppendList(sb, "Things about yourself you've already told them (build on these; don't present them as news again)",
                _profile.SharedWithThem, compact ? 4 : MaxShared);

            AppendFollowUps(sb, compact);
            AppendRelationship(sb, compact);
            return sb.ToString().TrimEnd();
        }
        finally
        {
            _stateGate.Release();
        }
    }

    /// <summary>True when the profile still needs the one-time cleanup of her own lore (done by consolidation).</summary>
    public async Task<bool> NeedsProfileRepairAsync(CancellationToken ct = default)
    {
        await _stateGate.WaitAsync(ct);
        try { return _profile.Version < CurrentProfileVersion; }
        finally { _stateGate.Release(); }
    }

    /// <summary>The user's name if she knows it, else null.</summary>
    public async Task<string?> GetUserNameAsync(CancellationToken ct = default)
    {
        await _stateGate.WaitAsync(ct);
        try { return KnownName(_profile.UserName); }
        finally { _stateGate.Release(); }
    }

    private static string? KnownName(string? name)
    {
        string n = (name ?? "").Trim();
        return n.Length == 0 || n.Equals("Unknown", StringComparison.OrdinalIgnoreCase) ||
               n.Equals("User", StringComparison.OrdinalIgnoreCase) || n.Equals("the user", StringComparison.OrdinalIgnoreCase)
            ? null
            : n;
    }

    // Caller holds _stateGate
    private void AppendFollowUps(StringBuilder sb, bool compact)
    {
        string today = LocalDate(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        var open = _profile.FollowUps
            .Where(f => f.AskedUnix == 0)
            .OrderBy(f => f.Due, StringComparer.Ordinal)
            .Take(compact ? 3 : 8)
            .ToList();
        if (open.Count == 0) return;

        sb.AppendLine("- Coming up in their life (things they mentioned):");
        foreach (var f in open)
        {
            int order = string.CompareOrdinal(f.Due, today);
            string when = DescribeDue(f.Due, today);
            sb.AppendLine(order < 0
                ? $"  • {f.Text} ({when}). Ask how it went, once, casually, when it fits, as if you just remembered."
                : order == 0
                    ? $"  • {f.Text} (today). If it's probably over by now, ask how it went; if not, a word of encouragement, your way."
                    : $"  • {f.Text} ({when})");
        }
    }

    // Caller holds _stateGate
    private void AppendRelationship(StringBuilder sb, bool compact)
    {
        if (_profile.FirstMetUnix <= 0)
        {
            sb.AppendLine("- You've only just met them. " + StageGuidance(0, compact));
            return;
        }

        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        int daysKnown = (int)Math.Max(0, (now - _profile.FirstMetUnix) / 86400);
        string since = daysKnown switch
        {
            0 => "today",
            1 => "yesterday",
            < 60 => $"{daysKnown} days ago",
            < 730 => $"about {daysKnown / 30} months ago",
            _ => $"about {daysKnown / 365} years ago"
        };
        int stage = RelationshipStage(_profile.ExchangeCount, _profile.DaysTalked);
        sb.AppendLine(compact
            ? $"- You first talked {since}. {StageGuidance(stage, compact: true)}"
            : $"- You first talked {since} ({LocalDate(_profile.FirstMetUnix)}): about {_profile.ExchangeCount} messages from them, " +
              $"on {_profile.DaysTalked} different day{(_profile.DaysTalked == 1 ? "" : "s")}. {StageGuidance(stage)} " +
              "Where things stand between you (above) refines this. Closeness grows slowly: don't leap ahead.");
    }

    private static void AppendList(StringBuilder sb, string label, List<string> items, int max)
    {
        var shown = items.Where(x => !string.IsNullOrWhiteSpace(x)).Take(max).ToList();
        if (shown.Count == 0) return;
        sb.AppendLine($"- {label}:");
        foreach (var item in shown) sb.AppendLine($"  • {item.Trim()}");
    }

    // ------------------------------------------------------------------------
    // Tier 3: recall
    // ------------------------------------------------------------------------

    /// <summary>
    /// Finds the memories that fit the query: by meaning when vectors are available, always also by words,
    /// favouring important, recent and often-confirmed ones, and skipping near-copies of each other.
    /// At most topK memories about the user plus at most maxLore of her own lab-days memories.
    /// </summary>
    public async Task<List<(EpisodicMemory Memory, float Score, bool UsedVector)>> RetrieveRelevantAsync(
        string query,
        int topK = 6,
        CancellationToken ct = default,
        int maxLore = 2)
    {
        var result = new List<(EpisodicMemory Memory, float Score, bool UsedVector)>();
        if (string.IsNullOrWhiteSpace(query) || (topK <= 0 && maxLore <= 0)) return result;

        EmbeddingResult? queryVec = await EmbedQueryAsync(query, ct);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        await _stateGate.WaitAsync(ct);
        try
        {
            var mems = _archive.Memories;
            if (mems.Count == 0) return result;

            float[] lexical = Bm25.Score(query, mems.Select(m => m.Content).ToList());

            // Cosine values depend on the embedding model (some never go below 0.5), so they're judged against
            // the typical similarity for this query: the median across the archive
            var cos = new float?[mems.Count];
            var allCos = new List<float>();
            if (queryVec is not null)
            {
                for (int i = 0; i < mems.Count; i++)
                {
                    if (!mems[i].HasComparableEmbedding(queryVec)) continue;
                    float c = VectorMath.CosineSimilarity(queryVec.Vector, mems[i].Embedding!);
                    cos[i] = c;
                    allCos.Add(c);
                }
            }
            float floor = 0.5f;
            if (allCos.Count >= 8)
            {
                allCos.Sort();
                floor = Math.Max(0.2f, allCos[allCos.Count / 2]);
            }

            var candidates = new List<(EpisodicMemory Memory, float Score, bool UsedVector, float Relevance)>();
            for (int i = 0; i < mems.Count; i++)
            {
                var mem = mems[i];
                bool useVec = cos[i].HasValue;
                float lex = lexical[i];
                float relevance = useVec
                    ? 0.75f * Math.Clamp((cos[i]!.Value - floor) / Math.Max(0.05f, 1f - floor) * 2f, 0f, 1f) + 0.25f * lex
                    : lex;

                // Lab-days lore only when it's clearly on topic; the user's memories a little more freely
                float gate = mem.IsLore ? 0.30f : 0.12f;
                if (relevance < gate && !(mem.Importance >= 0.9f && relevance >= 0.06f)) continue;

                long lastConfirmed = Math.Max(mem.CreatedUnix, mem.LastReinforcedUnix);
                double ageDays = Math.Max(0, (now - lastConfirmed) / 86400.0);
                float recency = mem.IsLore ? 0.5f : (float)Math.Exp(-ageDays / 45.0);
                float reinforced = Math.Min(1f, (float)Math.Log2(Math.Max(1, mem.ReinforcementCount)) / 3f);

                float score = 0.62f * relevance + 0.18f * mem.Importance + 0.12f * recency + 0.08f * reinforced;
                candidates.Add((mem, score, useVec, relevance));
            }

            // Best first, skipping near-copies of something already picked
            int userCount = 0, loreCount = 0;
            foreach (var c in candidates.OrderByDescending(x => x.Score))
            {
                bool lore = c.Memory.IsLore;
                if (lore ? loreCount >= maxLore : userCount >= topK) continue;
                if (result.Any(r => TooSimilar(r.Memory, c.Memory))) continue;

                result.Add((c.Memory, c.Score, c.UsedVector));
                if (lore) loreCount++; else userCount++;
                if (userCount >= topK && loreCount >= maxLore) break;
            }

            // Saved with the next archive write, so replies don't wait on rewriting the whole file
            foreach (var item in result) item.Memory.LastAccessedUnix = now;

            return result;
        }
        finally
        {
            _stateGate.Release();
        }
    }

    private static bool TooSimilar(EpisodicMemory a, EpisodicMemory b)
    {
        if (a.Embedding is { Length: > 0 } && b.Embedding is { Length: > 0 } &&
            a.Embedding.Length == b.Embedding.Length && a.EmbeddingModel == b.EmbeddingModel)
            return VectorMath.CosineSimilarity(a.Embedding, b.Embedding) >= 0.93f;

        return Bm25.Jaccard(a.Content, b.Content) >= 0.6f;
    }

    private async Task<EmbeddingResult?> EmbedQueryAsync(string query, CancellationToken ct)
    {
        string key = query.Trim();
        if (key.Length > 2000) key = key[..2000];

        lock (_cacheSync)
        {
            if (_queryCache.TryGetValue(key, out var hit) && DateTimeOffset.UtcNow - hit.At < TimeSpan.FromMinutes(30))
                return hit.Vec;
        }

        var vec = await _ai.EmbedAsync(key, isQuery: true, ct);
        if (vec is null) return null;

        lock (_cacheSync)
        {
            _lastEmbedModel = vec.Model;
            if (_queryCache.Count >= 64)
            {
                foreach (var old in _queryCache.OrderBy(kv => kv.Value.At).Take(16).Select(kv => kv.Key).ToList())
                    _queryCache.Remove(old);
            }
            _queryCache[key] = (vec, DateTimeOffset.UtcNow);
        }
        return vec;
    }

    // ------------------------------------------------------------------------
    // Tier 3: storing
    // ------------------------------------------------------------------------

    /// <param name="excludeFromConsolidation">
    /// For fixed background knowledge (e.g. canon lore): stored as already reviewed, so sleep
    /// consolidation never merges it into the user's profile or prunes it.
    /// </param>
    /// <param name="kind">"note", "summary", "manual" or "lore" (lore is implied by excludeFromConsolidation).</param>
    public async Task<(EpisodicMemory Entry, bool Reinforced, bool HasVector)> RememberAsync(
        string content,
        float importance = 0.6f,
        bool excludeFromConsolidation = false,
        CancellationToken ct = default,
        string? kind = null)
    {
        string clean = content.Trim();
        if (excludeFromConsolidation) kind = "lore";
        EmbeddingResult? vec = await _ai.EmbedAsync(clean, isQuery: false, ct);
        if (vec is not null) lock (_cacheSync) _lastEmbedModel = vec.Model;
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        bool triggerConsolidation = false;
        EpisodicMemory result;
        bool reinforced = false;

        await _stateGate.WaitAsync(ct);
        try
        {
            // Exact text first (also catches memories saved while embeddings were unavailable)
            EpisodicMemory? duplicate = _archive.Memories.FirstOrDefault(m =>
                m.Content.Equals(clean, StringComparison.OrdinalIgnoreCase));

            // Otherwise take the closest match above the threshold, not merely the first.
            // Lore and memories about the user never merge into each other.
            if (duplicate is null && vec is not null)
            {
                float best = DeduplicationThreshold;
                bool newIsLore = kind == "lore";
                foreach (var existing in _archive.Memories)
                {
                    if (existing.IsLore != newIsLore || !existing.HasComparableEmbedding(vec)) continue;
                    float sim = VectorMath.CosineSimilarity(vec.Vector, existing.Embedding!);
                    if (sim >= best)
                    {
                        best = sim;
                        duplicate = existing;
                    }
                }
            }

            // Without vectors, a near-identical sentence still counts as the same memory
            if (duplicate is null && vec is null && kind != "lore")
            {
                duplicate = _archive.Memories
                    .Where(m => !m.IsLore)
                    .Select(m => (Mem: m, Sim: Bm25.Jaccard(m.Content, clean)))
                    .Where(x => x.Sim >= 0.8f)
                    .OrderByDescending(x => x.Sim)
                    .Select(x => x.Mem)
                    .FirstOrDefault();
            }

            if (duplicate is not null)
            {
                duplicate.ReinforcementCount++;
                duplicate.LastAccessedUnix = now;
                duplicate.LastReinforcedUnix = now;
                duplicate.Importance = Math.Min(1.0f, Math.Max(duplicate.Importance, importance) + 0.05f);
                if (kind == "lore") duplicate.Kind = "lore";
                if (!duplicate.Content.Equals(clean, StringComparison.OrdinalIgnoreCase))
                {
                    // Newest wording wins, so corrections stick; re-review it at next consolidation
                    duplicate.Content = clean;
                    SetEmbedding(duplicate, vec);
                    duplicate.Consolidated = excludeFromConsolidation;
                }
                else if (excludeFromConsolidation)
                {
                    // Re-seeding lore protects copies saved before lore was kept out of consolidation
                    duplicate.Consolidated = true;
                    if (vec is not null && (duplicate.Embedding is null || duplicate.EmbeddingModel != vec.Model))
                        SetEmbedding(duplicate, vec);
                }
                else if (vec is not null && (duplicate.Embedding is null || duplicate.EmbeddingModel != vec.Model))
                {
                    // Fill in a missing vector, or re-embed one made by another model (e.g. after /mode)
                    SetEmbedding(duplicate, vec);
                }
                result = duplicate;
                reinforced = true;
            }
            else
            {
                result = new EpisodicMemory
                {
                    Content = clean,
                    Importance = Math.Clamp(importance, 0.1f, 1.0f),
                    CreatedUnix = now,
                    LastAccessedUnix = now,
                    Consolidated = excludeFromConsolidation,
                    Kind = kind
                };
                SetEmbedding(result, vec);
                _archive.Memories.Add(result);

                if (!excludeFromConsolidation)
                {
                    _archive.MemoriesSinceConsolidation++;
                    triggerConsolidation = _archive.MemoriesSinceConsolidation >= AutoConsolidateThreshold;
                }
            }

            await AtomicJsonStore.SaveAsync(_archivePath, _archive, ct);
        }
        finally
        {
            _stateGate.Release();
        }

        if (triggerConsolidation)
        {
            // Fire-and-forget is safe: ConsolidateMemoriesAsync catches and logs its own errors
            _ = Task.Run(() => ConsolidateMemoriesAsync(CancellationToken.None));
        }

        return (result, reinforced, vec is not null);
    }

    private static void SetEmbedding(EpisodicMemory memory, EmbeddingResult? embedding)
    {
        memory.Embedding = embedding?.Vector;
        memory.EmbeddingModel = embedding?.Model;
    }

    // ------------------------------------------------------------------------
    // Tier 1 -> Tier 3: rollover
    // ------------------------------------------------------------------------

    private async Task RollOverAsync(CancellationToken ct)
    {
        if (!await _rolloverGate.WaitAsync(0, ct)) return;

        try
        {
            for (int run = 0; run < MaxRolloverBatchesPerRun; run++)
            {
                List<ChatTurn> batch;
                string recap;

                await _stateGate.WaitAsync(ct);
                try
                {
                    if (_session.Turns.Count <= MaxWorkingTurns) return;
                    // Never more than the overflow plus a little, so the window doesn't shrink far below its size
                    int take = Math.Min(RolloverBatchSize, _session.Turns.Count - MaxWorkingTurns + 2);
                    batch = _session.Turns.Take(Math.Max(2, take)).ToList();
                    recap = _session.Recap ?? "";
                }
                finally
                {
                    _stateGate.Release();
                }

                // On failure the turns stay on disk and are retried after the next exchange
                var (ok, newRecap) = await SummarizeToEpisodicAsync(batch, recap, ct);
                if (!ok) return;

                await _stateGate.WaitAsync(ct);
                try
                {
                    // The session may have been cleared while we were waiting on the AI
                    if (_session.Turns.Count < batch.Count || !ReferenceEquals(_session.Turns[0], batch[0])) return;

                    _session.Turns.RemoveRange(0, batch.Count);
                    if (!string.IsNullOrWhiteSpace(newRecap))
                    {
                        _session.Recap = newRecap.Length > MaxRecapChars ? newRecap[..MaxRecapChars] : newRecap;
                        _session.RecapUpdatedUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    }
                    await AtomicJsonStore.SaveAsync(_sessionPath, _session, ct);
                }
                finally
                {
                    _stateGate.Release();
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            OnSystemLog?.Invoke($"[Tier 1 -> Tier 3] Postponed: {ex.Message}");
        }
        finally
        {
            _rolloverGate.Release();
        }
    }

    // ok = the batch is safe to remove from Tier 1. recap = the updated running recap (null = keep the old one).
    private async Task<(bool Ok, string? Recap)> SummarizeToEpisodicAsync(List<ChatTurn> batch, string recap, CancellationToken ct)
    {
        string? name = await GetUserNameAsync(ct);
        string who = name ?? "the user";

        var sb = new StringBuilder();
        sb.AppendLine("RECAP SO FAR:");
        sb.AppendLine(string.IsNullOrWhiteSpace(recap) ? "(nothing yet)" : recap.Trim());
        sb.AppendLine();
        sb.AppendLine("NEXT PART OF THE CONVERSATION:");
        foreach (var t in batch)
        {
            string when = DateTimeOffset.FromUnixTimeSeconds(t.TimestampUnix).ToLocalTime()
                .ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            sb.AppendLine($"[{when}] {(t.Role == "user" ? (name ?? "User") : "Kurisu")}: {t.Text}");
        }

        string today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string sysPrompt =
            $"You keep the long-term memory of {Subject}. " +
            $"You get the recap so far and the next part of a conversation between Kurisu and {who}, which is about to " +
            "leave her short-term memory. Return strict JSON only:\n" +
            "{\"memories\": [{\"text\": \"...\", \"importance\": 0.5}], \"shared\": [\"...\"], \"recap\": \"...\"}\n" +
            "memories: 0 to 3 things worth remembering for weeks. Facts about the user (their life, work, plans, " +
            "preferences, feelings, the people in their life), promises or plans made together, or a moment that " +
            "mattered between them. One standalone sentence each, under 30 words, in the third person, naming the user " +
            $"as {who}, with the concrete details; for events add the date ({today} unless the text says otherwise). " +
            "importance: 0.2 passing detail, 0.5 useful, 0.8 important, 1.0 core to who they are. " +
            "Skip greetings, small talk, and anything Kurisu only said about herself or her own past. Never invent. " +
            "Use [] when nothing qualifies.\n" +
            "shared: 0 to 2 short notes on something Kurisu told them about HER OWN life, past or opinions in this part " +
            "(a story, a confession, a strong opinion), so she won't tell it again as if it were news. Start each with " +
            "\"Told them\" (e.g. \"Told them how she and Maho bonded over Mozart\"). Under 20 words. [] if none.\n" +
            "recap: rewrite the recap so it also covers the new part, in at most 120 words, oldest first: what they " +
            "talked about lately and how it went (mood, anything left unresolved). Drop the least important details to stay short.";

        string? raw = await _ai.GenerateAsync(sysPrompt, Array.Empty<ChatTurn>(), sb.ToString(), expectJson: true, temperature: 0.2f, ct);
        if (string.IsNullOrWhiteSpace(raw)) return (false, null);

        var notes = new List<(string Text, float Importance)>();
        var shared = new List<string>();
        string? newRecap = null;
        try
        {
            using var doc = JsonDocument.Parse(VectorMath.ExtractJsonObject(raw));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new JsonException("not an object");

            if (root.TryGetProperty("memories", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in list.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                        notes.Add((item.GetString() ?? "", 0.45f));
                    else if (item.ValueKind == JsonValueKind.Object)
                        notes.Add((Str(item, "text") ?? Str(item, "summary") ?? "", Num(item, "importance") ?? 0.45f));
                }
            }
            else if (Str(root, "summary") is { } single)
            {
                // The older one-memory format, which small models sometimes fall back to
                notes.Add((single, Num(root, "importance") ?? 0.45f));
            }
            else if (!root.TryGetProperty("recap", out _))
            {
                throw new JsonException("no memories or recap");
            }

            if (root.TryGetProperty("shared", out var told) && told.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in told.EnumerateArray())
                    if (item.ValueKind == JsonValueKind.String && item.GetString() is { } line) shared.Add(line);
            }

            newRecap = Str(root, "recap")?.Trim();
            _badSummaries = 0;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            // Retry later, but don't let one stubborn batch block the queue forever
            if (++_badSummaries < MaxBadSummaries) return (false, null);
            _badSummaries = 0;
            OnSystemLog?.Invoke("[Tier 1 -> Tier 3] Skipped a batch after repeated unreadable summaries.");
            return (true, null);
        }

        int stored = 0;
        foreach (var (text, importance) in notes.Take(3))
        {
            if (string.IsNullOrWhiteSpace(text) || !LooksLikeRealNote(text)) continue;
            await RememberAsync(text, Math.Clamp(importance, 0.1f, 1.0f), kind: "summary", ct: ct);
            stored++;
        }
        if (stored > 0) OnSystemLog?.Invoke($"[Tier 1 -> Tier 3] Archived {stored} memor{(stored == 1 ? "y" : "ies")} from earlier in the conversation.");
        await AddSharedAsync(shared.Take(2), ct);
        return (true, newRecap);
    }

    // What she told them about herself: newest last, near-copies replaced by the newer wording
    private async Task AddSharedAsync(IEnumerable<string> lines, CancellationToken ct)
    {
        var clean = lines
            .Select(l => (l ?? "").Trim().Trim('"', ' '))
            .Where(l => l.Length is >= 10 and <= 200 && LooksLikeRealNote(l))
            .ToList();
        if (clean.Count == 0) return;

        await _stateGate.WaitAsync(ct);
        try
        {
            foreach (var line in clean)
            {
                _profile.SharedWithThem.RemoveAll(x => Bm25.Jaccard(x, line) >= 0.6f);
                _profile.SharedWithThem.Add(line);
            }
            while (_profile.SharedWithThem.Count > MaxShared) _profile.SharedWithThem.RemoveAt(0);
            await AtomicJsonStore.SaveAsync(_profilePath, _profile, ct);
        }
        finally
        {
            _stateGate.Release();
        }
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static float? Num(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetSingle(out float f)) return f;
        if (v.ValueKind == JsonValueKind.String &&
            float.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float s)) return s;
        return null;
    }

    // ------------------------------------------------------------------------
    // Tier 3 -> Tier 2: sleep consolidation
    // ------------------------------------------------------------------------

    public async Task<bool> ConsolidateMemoriesAsync(CancellationToken ct = default)
    {
        if (!await _consolidationGate.WaitAsync(0, ct)) return false;

        try
        {
            bool any = false;
            for (int run = 0; run < MaxConsolidationBatchesPerRun; run++)
            {
                bool more = await ConsolidateBatchAsync(ct);
                if (!more) break;
                any = true;
            }
            return any;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return false;   // Shutting down; nothing to report
        }
        catch (Exception ex)
        {
            OnSystemLog?.Invoke($"[Sleep Consolidation] Skipped: {ex.Message}");
            return false;
        }
        finally
        {
            _consolidationGate.Release();
        }
    }

    // One batch of up to 30 unreviewed memories (or a profile repair). Returns true if it ran.
    private async Task<bool> ConsolidateBatchAsync(CancellationToken ct)
    {
        Dictionary<string, string> sent;   // Id -> content as the AI saw it
        string payload;
        bool repairing;

        await _stateGate.WaitAsync(ct);
        try
        {
            var pending = _archive.Memories
                .Where(m => !m.Consolidated && !m.IsLore)
                .OrderBy(m => m.CreatedUnix)
                .Take(ConsolidationBatch)
                .ToList();
            repairing = _profile.Version < CurrentProfileVersion;
            if (pending.Count == 0 && !repairing) return false;

            sent = pending.ToDictionary(m => m.Id, m => m.Content);

            // Serialized under the lock so nothing changes halfway through
            payload = JsonSerializer.Serialize(new
            {
                today = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                current_profile = _profile,
                recent_memories = pending.Select(m => new
                {
                    m.Id,
                    m.Content,
                    m.Importance,
                    m.ReinforcementCount,
                    date = DateTimeOffset.FromUnixTimeSeconds(m.CreatedUnix).ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                })
            });
        }
        finally
        {
            _stateGate.Release();
        }

        const string RepairNote =
            "\nIMPORTANT, ONE-TIME CLEANUP: current_profile was built by an older version that mixed in facts about " +
            "Kurisu HERSELF (her research, her paper, her father, her tastes, @channel, her lab, her nicknames, Amadeus). " +
            "Those are her own memories, not facts about the user. Remove every entry that describes Kurisu or her world " +
            "rather than the user; keep only what is really about the user or about the two of them. Empty lists are fine. " +
            "relationshipDynamic must describe how Kurisu and the user get along.";

        string sysPrompt =
            $"You perform sleep consolidation for {Subject}. " +
            "current_profile is what she permanently knows about the person she talks to; recent_memories are new " +
            "notes about them. Update the profile:\n" +
            "- keyFacts: lasting facts about the user (who they are, life, work, tastes, people close to them). Merge " +
            "duplicates, replace facts that newer memories correct, keep the concrete details.\n" +
            "- ongoingTopics: what they're working on or dealing with now. Drop items that are clearly finished or stale.\n" +
            "- insideJokes: running jokes, nicknames, recurring bits between them.\n" +
            "- milestones: moments that mattered in their relationship, with a date (first meeting, a promise, a fight " +
            "made up, a shared success). Keep old ones.\n" +
            "- relationshipDynamic: one or two sentences, from Kurisu's point of view, on where she and the user stand " +
            "now (trust, closeness, the usual tone between them: bickering, teasing, mutual respect...). It changes slowly: " +
            "only move it when the memories show real change in trust or closeness.\n" +
            "- herImpressions: Kurisu's own private, honest impressions of the user, first person, in her dry voice, " +
            "short lines (e.g. \"Smarter than they let on, and they know it.\", \"Never sleeps enough. Someone has to " +
            "say it.\"). Only what the profile and memories support; keep earlier ones that still hold, revise ones the " +
            "memories contradict.\n" +
            "- userName: their name or the name they want to be called, if known.\n" +
            "- userBirthday: their birthday as \"MM-DD\" if a memory states it, else \"\".\n" +
            "Return each list COMPLETE, including old entries that are still true " +
            "(max 25 keyFacts, 15 ongoingTopics, 15 insideJokes, 12 milestones, 8 herImpressions). Never invent anything.\n" +
            "pruneIds: IDs of recent_memories that are trivial, or fully covered by the profile or by a newer memory. " +
            "Keep memories that hold details the profile doesn't.\n" +
            "Return strict JSON only:\n" +
            "{\"userName\": \"...\", \"relationshipDynamic\": \"...\", \"keyFacts\": [\"...\"], \"ongoingTopics\": [\"...\"], " +
            "\"insideJokes\": [\"...\"], \"milestones\": [\"...\"], \"herImpressions\": [\"...\"], \"userBirthday\": \"\", " +
            "\"pruneIds\": [\"id1\"]}" +
            (repairing ? RepairNote : "");

        string? raw = await _ai.GenerateAsync(
            sysPrompt,
            Array.Empty<ChatTurn>(),
            payload,
            expectJson: true,
            temperature: 0.2f,
            ct);

        if (string.IsNullOrWhiteSpace(raw)) return false;

        var parsed = JsonSerializer.Deserialize<ConsolidationResult>(
            VectorMath.ExtractJsonObject(raw),
            AtomicJsonStore.JsonOptions);

        if (parsed is null) return false;

        await _stateGate.WaitAsync(ct);
        try
        {
            // One-step undo in case the AI rewrites or prunes badly (the daily backups go further back)
            await AtomicJsonStore.SaveAsync(Path.ChangeExtension(_profilePath, ".prev.json"), _profile, ct);
            await AtomicJsonStore.SaveAsync(Path.ChangeExtension(_archivePath, ".prev.json"), _archive, ct);

            if (KnownName(parsed.UserName) is { } newName && PlausibleProfileName(newName)) _profile.UserName = newName;
            if (!string.IsNullOrWhiteSpace(parsed.RelationshipDynamic)) _profile.RelationshipDynamic = parsed.RelationshipDynamic.Trim();
            if (repairing)
            {
                // The cleanup is meant to shrink the lists, so the AI's lists are taken as they are (even empty),
                // minus anything that is plainly about her. The old profile stays in core_profile.prev.json.
                _profile.KeyFacts = AboutUserOnly(parsed.KeyFacts, _profile.KeyFacts, 25);
                _profile.OngoingTopics = AboutUserOnly(parsed.OngoingTopics, _profile.OngoingTopics, 15);
                _profile.InsideJokes = (parsed.InsideJokes ?? _profile.InsideJokes).Where(x => !string.IsNullOrWhiteSpace(x)).Take(15).ToList();
                _profile.Milestones = (parsed.Milestones ?? _profile.Milestones).Where(x => !string.IsNullOrWhiteSpace(x)).Take(12).ToList();
                _profile.Version = CurrentProfileVersion;
            }
            else
            {
                _profile.KeyFacts = MergeList(parsed.KeyFacts, _profile.KeyFacts, 25);
                _profile.OngoingTopics = MergeList(parsed.OngoingTopics, _profile.OngoingTopics, 15, allowShrink: true);
                _profile.InsideJokes = MergeList(parsed.InsideJokes, _profile.InsideJokes, 15);
                _profile.Milestones = MergeList(parsed.Milestones, _profile.Milestones, 12);
            }
            // Her view of them may change its mind, so a shorter list is fine (an empty one keeps the old)
            _profile.HerImpressions = MergeList(parsed.HerImpressions, _profile.HerImpressions, MaxImpressions, allowShrink: true);
            // A birthday set with /birthday wins over one the AI found
            if (string.IsNullOrEmpty(_profile.UserBirthday) && ParseBirthday(parsed.UserBirthday) is { } birthday)
            {
                _profile.UserBirthday = birthday;
                RefreshProfileDatesUnlocked();
            }
            _profile.LastUpdatedUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            // Only touch memories the AI actually saw and that haven't changed since
            var reviewed = _archive.Memories
                .Where(m => sent.TryGetValue(m.Id, out var text) && text == m.Content)
                .ToHashSet();
            foreach (var mem in reviewed)
                mem.Consolidated = true;

            // Pruning is limited: never her lore, never strongly held memories, never most of a batch at once
            var pruneSet = new HashSet<string>(parsed.PruneIds ?? new(), StringComparer.OrdinalIgnoreCase);
            var toPrune = reviewed
                .Where(m => pruneSet.Contains(m.Id) && !m.IsLore && m.Importance < 0.85f && m.ReinforcementCount < 3 && m.Kind != "manual")
                .OrderBy(m => m.Importance)
                .Take(Math.Max(1, reviewed.Count / 2))
                .ToHashSet();
            int pruned = _archive.Memories.RemoveAll(m => toPrune.Contains(m));

            _archive.MemoriesSinceConsolidation = Math.Max(0, _archive.MemoriesSinceConsolidation - reviewed.Count);

            await AtomicJsonStore.SaveAsync(_profilePath, _profile, ct);
            await AtomicJsonStore.SaveAsync(_archivePath, _archive, ct);

            OnSystemLog?.Invoke(repairing
                ? $"[Sleep Consolidation] Cleaned her own lore out of your profile (old copy: core_profile.prev.json). Reviewed {reviewed.Count} memories, pruned {pruned}."
                : $"[Sleep Consolidation] Reviewed {reviewed.Count} memories, pruned {pruned}, updated Core Profile.");
            return true;
        }
        finally
        {
            _stateGate.Release();
        }
    }

    private static bool PlausibleProfileName(string name) =>
        name.Length <= 40 &&
        !name.Contains("kurisu", StringComparison.OrdinalIgnoreCase) &&
        !name.Contains("amadeus", StringComparison.OrdinalIgnoreCase) &&
        !name.Contains("christina", StringComparison.OrdinalIgnoreCase);

    // For the one-time cleanup: the AI's list as it is, without lines that are plainly about Kurisu herself
    private static List<string> AboutUserOnly(List<string>? proposed, List<string> current, int max)
    {
        var source = proposed ?? current;
        return source
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Where(x => !x.StartsWith("Kurisu", StringComparison.OrdinalIgnoreCase) &&
                        !x.StartsWith("Amadeus", StringComparison.OrdinalIgnoreCase) &&
                        !x.StartsWith("She ", StringComparison.Ordinal) &&
                        !x.StartsWith("Her ", StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(max)
            .ToList();
    }

    // An empty list from the AI must not wipe permanent memory, and a list that suddenly lost most of its
    // entries is more likely a lazy answer than a real cleanup: then the new entries are added to the old ones.
    private static List<string> MergeList(List<string>? proposed, List<string> current, int max, bool allowShrink = false)
    {
        var clean = (proposed ?? new())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (clean.Count == 0) return current;

        double keepRatio = allowShrink ? 0.3 : 0.6;
        if (current.Count >= 4 && clean.Count < current.Count * keepRatio)
        {
            var merged = new List<string>(current);
            foreach (var item in clean)
                if (!merged.Contains(item, StringComparer.OrdinalIgnoreCase)) merged.Add(item);
            // Newest last; when over the cap, the oldest go first
            return merged.Skip(Math.Max(0, merged.Count - max)).ToList();
        }

        return clean.Take(max).ToList();
    }

    // ------------------------------------------------------------------------
    // Maintenance: backups, consolidation, missing vectors
    // ------------------------------------------------------------------------

    /// <summary>
    /// Idle-time upkeep (the daemon calls this after a quiet spell): today's backup, sleep consolidation,
    /// and vectors for memories saved while embeddings were unavailable.
    /// </summary>
    public async Task RunMaintenanceAsync(CancellationToken ct = default)
    {
        if (!await _maintenanceGate.WaitAsync(0, ct)) return;
        try
        {
            await BackupNowAsync(force: false, ct);
            await PruneFollowUpsAsync(ct);
            await ConsolidateMemoriesAsync(ct);
            int filled = await BackfillEmbeddingsAsync(20, ct);
            if (filled > 0) OnSystemLog?.Invoke($"[Memory] Added search vectors to {filled} older memories.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            OnSystemLog?.Invoke($"[Memory] Upkeep skipped: {ex.Message}");
        }
        finally
        {
            _maintenanceGate.Release();
        }
    }

    private async Task PruneFollowUpsAsync(CancellationToken ct)
    {
        await _stateGate.WaitAsync(ct);
        try
        {
            if (PruneFollowUpsUnlocked(DateTimeOffset.UtcNow.ToUnixTimeSeconds()))
                await AtomicJsonStore.SaveAsync(_profilePath, _profile, ct);
        }
        finally
        {
            _stateGate.Release();
        }
    }

    /// <summary>Copies her memory files to backups/&lt;date&gt;. force = even if today's copy exists. Returns the folder, or null.</summary>
    public async Task<string?> BackupNowAsync(bool force, CancellationToken ct = default)
    {
        await _stateGate.WaitAsync(ct);
        try
        {
            return BackupUnlocked(force);
        }
        finally
        {
            _stateGate.Release();
        }
    }

    // Caller holds _stateGate, so no save replaces a file while it's copied
    private string? BackupUnlocked(bool force)
    {
        try
        {
            string folder = Path.Combine(BackupDir, DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            if (force && Directory.Exists(folder))
                folder = Path.Combine(BackupDir, DateTime.Now.ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture));
            else if (Directory.Exists(folder))
                return null;

            string[] files =
            {
                _sessionPath, _profilePath, _archivePath,
                Path.Combine(_dataDir, "lore_seed_state.json"),
                Path.Combine(_dataDir, "kurisu_persona.txt"),
                Path.Combine(_dataDir, "config.json")
            };
            if (!files.Any(File.Exists)) return null;   // First run: nothing to keep yet

            Directory.CreateDirectory(folder);
            foreach (var f in files.Where(File.Exists))
                File.Copy(f, Path.Combine(folder, Path.GetFileName(f)), overwrite: true);

            // Keep the newest BackupDays folders
            var old = new DirectoryInfo(BackupDir).GetDirectories()
                .OrderByDescending(d => d.Name, StringComparer.Ordinal)
                .Skip(Math.Clamp(BackupDays, 1, 365));
            foreach (var d in old)
            {
                try { d.Delete(recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Next time */ }
            }
            return folder;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            OnSystemLog?.Invoke($"[Memory] Backup skipped: {ex.Message}");
            return null;
        }
    }

    /// <summary>Gives vectors to memories that have none, or one from a different embedding model. Returns how many.</summary>
    public async Task<int> BackfillEmbeddingsAsync(int max, CancellationToken ct = default)
    {
        List<(string Id, string Content)> todo;
        string? model;
        lock (_cacheSync) model = _lastEmbedModel;

        await _stateGate.WaitAsync(ct);
        try
        {
            todo = _archive.Memories
                .Where(m => m.Embedding is not { Length: > 0 } || (model is not null && m.EmbeddingModel is not null && m.EmbeddingModel != model))
                .OrderByDescending(m => m.Importance)
                .Take(max)
                .Select(m => (m.Id, m.Content))
                .ToList();
        }
        finally
        {
            _stateGate.Release();
        }

        if (todo.Count == 0) return 0;

        var results = new List<(string Id, string Content, EmbeddingResult Vec)>();
        foreach (var (id, content) in todo)
        {
            var vec = await _ai.EmbedAsync(content, isQuery: false, ct);
            if (vec is null) break;   // Embeddings unavailable right now: try again next time
            results.Add((id, content, vec));
            await Task.Delay(250, ct);
        }
        if (results.Count == 0) return 0;

        await _stateGate.WaitAsync(ct);
        try
        {
            int filled = 0;
            foreach (var (id, content, vec) in results)
            {
                var mem = _archive.Memories.FirstOrDefault(m => m.Id == id && m.Content == content);
                if (mem is null) continue;
                SetEmbedding(mem, vec);
                filled++;
            }
            if (filled > 0) await AtomicJsonStore.SaveAsync(_archivePath, _archive, ct);
            return filled;
        }
        finally
        {
            _stateGate.Release();
        }
    }

    // ------------------------------------------------------------------------
    // Housekeeping used by commands and the lore seeder
    // ------------------------------------------------------------------------

    /// <summary>
    /// Marks memories with exactly these texts as already reviewed, so consolidation leaves them alone.
    /// Used for lore saved by older versions. Returns how many were changed.
    /// </summary>
    public async Task<int> ExcludeFromConsolidationAsync(IEnumerable<string> contents, CancellationToken ct = default)
    {
        var texts = new HashSet<string>(contents.Select(c => c.Trim()), StringComparer.OrdinalIgnoreCase);

        await _stateGate.WaitAsync(ct);
        try
        {
            int changed = 0;
            foreach (var mem in _archive.Memories)
            {
                if (!texts.Contains(mem.Content)) continue;
                if (mem.Consolidated && mem.Kind == "lore") continue;
                mem.Consolidated = true;
                mem.Kind = "lore";
                changed++;
            }

            if (changed > 0) await AtomicJsonStore.SaveAsync(_archivePath, _archive, ct);
            return changed;
        }
        finally
        {
            _stateGate.Release();
        }
    }

    /// <summary>Deletes memories with exactly these texts (e.g. lore entries that were rewritten). Returns how many.</summary>
    public async Task<int> RemoveExactContentAsync(IEnumerable<string> contents, CancellationToken ct = default)
    {
        var texts = new HashSet<string>(contents.Select(c => c.Trim()), StringComparer.OrdinalIgnoreCase);

        await _stateGate.WaitAsync(ct);
        try
        {
            int removed = _archive.Memories.RemoveAll(m => texts.Contains(m.Content));
            if (removed > 0) await AtomicJsonStore.SaveAsync(_archivePath, _archive, ct);
            return removed;
        }
        finally
        {
            _stateGate.Release();
        }
    }

    /// <summary>
    /// Stores her lab-days lore at once, without waiting for vectors (BackfillEmbeddingsAsync adds them later, and
    /// word search finds them meanwhile). Existing copies of the same text are kept and protected. Returns how many are new.
    /// </summary>
    public async Task<int> AddLoreAsync(IEnumerable<(string Text, float Importance)> entries, CancellationToken ct = default)
    {
        var list = entries
            .Select(e => (Text: (e.Text ?? "").Trim(), e.Importance))
            .Where(e => e.Text.Length > 0)
            .ToList();
        if (list.Count == 0) return 0;

        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        await _stateGate.WaitAsync(ct);
        try
        {
            int added = 0;
            bool changed = false;
            foreach (var (text, importance) in list)
            {
                var existing = _archive.Memories.FirstOrDefault(m => m.Content.Equals(text, StringComparison.OrdinalIgnoreCase));
                if (existing is not null)
                {
                    if (existing.Kind != "lore" || !existing.Consolidated)
                    {
                        existing.Kind = "lore";
                        existing.Consolidated = true;
                        changed = true;
                    }
                    continue;
                }

                _archive.Memories.Add(new EpisodicMemory
                {
                    Content = text,
                    Importance = Math.Clamp(importance, 0.1f, 1.0f),
                    CreatedUnix = now,
                    LastAccessedUnix = now,
                    Consolidated = true,
                    Kind = "lore"
                });
                added++;
                changed = true;
            }

            if (changed) await AtomicJsonStore.SaveAsync(_archivePath, _archive, ct);
            return added;
        }
        finally
        {
            _stateGate.Release();
        }
    }

    /// <summary>
    /// Deletes her lore whose text starts with one of these tags (e.g. an older version of the lab-days lore).
    /// Never touches memories about the user. Returns how many were removed.
    /// </summary>
    public async Task<int> RemoveLoreByPrefixAsync(IEnumerable<string> prefixes, CancellationToken ct = default)
    {
        var tags = prefixes.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).ToList();
        if (tags.Count == 0) return 0;

        await _stateGate.WaitAsync(ct);
        try
        {
            bool Matches(EpisodicMemory m) =>
                m.IsLore && tags.Any(t => m.Content.StartsWith(t, StringComparison.OrdinalIgnoreCase));
            if (!_archive.Memories.Any(Matches)) return 0;

            // The undo copy first (the daily backups go further back)
            await AtomicJsonStore.SaveAsync(Path.ChangeExtension(_archivePath, ".prev.json"), _archive, ct);
            int removed = _archive.Memories.RemoveAll(Matches);
            await AtomicJsonStore.SaveAsync(_archivePath, _archive, ct);
            return removed;
        }
        finally
        {
            _stateGate.Release();
        }
    }

    /// <summary>/forget: deletes one memory by its id (or the start of it). Returns what was removed, or null.</summary>
    public async Task<EpisodicMemory?> ForgetAsync(string idPrefix, CancellationToken ct = default)
    {
        string id = idPrefix.Trim();
        if (id.Length < 4) return null;

        await _stateGate.WaitAsync(ct);
        try
        {
            var matches = _archive.Memories.Where(m => m.Id.StartsWith(id, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count != 1) return null;   // None, or ambiguous

            // The undo copy first, so a slip of the keyboard can be reversed
            await AtomicJsonStore.SaveAsync(Path.ChangeExtension(_archivePath, ".prev.json"), _archive, ct);
            _archive.Memories.Remove(matches[0]);
            await AtomicJsonStore.SaveAsync(_archivePath, _archive, ct);
            return matches[0];
        }
        finally
        {
            _stateGate.Release();
        }
    }

    public async Task ClearWorkingSessionAsync(CancellationToken ct = default)
    {
        await _stateGate.WaitAsync(ct);
        try
        {
            _session.Turns.Clear();
            _session.Recap = "";
            _session.RecapUpdatedUnix = 0;
            await AtomicJsonStore.SaveAsync(_sessionPath, _session, ct);
        }
        finally
        {
            _stateGate.Release();
        }
    }

    public async Task<(int WorkingCount, int EpisodicCount, int VectorCount)> GetStatsAsync(CancellationToken ct = default)
    {
        await _stateGate.WaitAsync(ct);
        try
        {
            return (
                _session.Turns.Count,
                _archive.Memories.Count,
                _archive.Memories.Count(m => m.Embedding is { Length: > 0 })
            );
        }
        finally
        {
            _stateGate.Release();
        }
    }

    /// <summary>Lore count, unreviewed count and whether a recap exists (for /telemetry).</summary>
    public async Task<(int Lore, int Unreviewed, bool HasRecap)> GetDetailStatsAsync(CancellationToken ct = default)
    {
        await _stateGate.WaitAsync(ct);
        try
        {
            return (
                _archive.Memories.Count(m => m.IsLore),
                _archive.Memories.Count(m => !m.Consolidated && !m.IsLore),
                !string.IsNullOrWhiteSpace(_session.Recap));
        }
        finally
        {
            _stateGate.Release();
        }
    }

    /// <summary>Most recently made or recalled memories. includeLore = false hides her own canon memories.</summary>
    public async Task<List<EpisodicMemory>> GetRecentMemoriesAsync(int count = 15, CancellationToken ct = default, bool includeLore = true)
    {
        await _stateGate.WaitAsync(ct);
        try
        {
            return _archive.Memories
                .Where(m => includeLore || !m.IsLore)
                .OrderByDescending(m => Math.Max(m.LastAccessedUnix, m.CreatedUnix))
                .Take(count)
                .ToList();
        }
        finally
        {
            _stateGate.Release();
        }
    }

    private sealed class ConsolidationResult
    {
        [JsonPropertyName("userName")] public string? UserName { get; set; }
        [JsonPropertyName("relationshipDynamic")] public string? RelationshipDynamic { get; set; }
        [JsonPropertyName("keyFacts")] public List<string>? KeyFacts { get; set; }
        [JsonPropertyName("ongoingTopics")] public List<string>? OngoingTopics { get; set; }
        [JsonPropertyName("insideJokes")] public List<string>? InsideJokes { get; set; }
        [JsonPropertyName("milestones")] public List<string>? Milestones { get; set; }
        [JsonPropertyName("herImpressions")] public List<string>? HerImpressions { get; set; }
        [JsonPropertyName("userBirthday")] public string? UserBirthday { get; set; }
        [JsonPropertyName("pruneIds")] public List<string>? PruneIds { get; set; }
    }
}

/// <summary>How long she has known the user (for /relationship).</summary>
public sealed record Acquaintance(
    long FirstMetUnix, int Exchanges, int Days, int Stage, string StageName, string Birthday, string Dynamic);

/// <summary>
/// Word-based search (BM25), so recall still works without vectors (e.g. Ollama without an embedding model),
/// and also catches names and exact terms that vectors blur.
/// </summary>
public static class Bm25
{
    private const float K1 = 1.2f;
    private const float B = 0.75f;

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "the", "and", "for", "are", "but", "not", "you", "your", "all", "any", "can", "had", "her", "was", "one", "our",
        "out", "has", "have", "him", "his", "how", "its", "may", "who", "did", "get", "got", "she", "they", "them",
        "their", "this", "that", "with", "from", "what", "when", "where", "which", "will", "would", "could", "should",
        "about", "into", "than", "then", "there", "these", "those", "were", "been", "being", "just", "like", "really",
        "very", "also", "some", "more", "much", "too", "yes", "yeah", "okay", "well", "now", "user", "kurisu",
        "memory", "origin", "said", "says", "tell", "told", "know", "think", "thing", "things", "dont", "don", "im",
        "its", "it's", "i'm", "you're", "let", "lets", "make", "want"
    };

    /// <summary>A 0..1 relevance per document: BM25 scaled to the best match, times how much of the query it covers.</summary>
    public static float[] Score(string query, IReadOnlyList<string> documents)
    {
        var scores = new float[documents.Count];
        var qTerms = Tokens(query).Distinct().ToList();
        if (qTerms.Count == 0 || documents.Count == 0) return scores;

        var docs = documents.Select(d => Tokens(d)).ToList();
        double avgLen = Math.Max(1, docs.Average(d => d.Count));

        var df = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var d in docs)
            foreach (var t in d.Distinct())
                if (qTerms.Contains(t)) df[t] = df.GetValueOrDefault(t) + 1;

        var idf = qTerms.ToDictionary(t => t, t =>
        {
            int n = df.GetValueOrDefault(t);
            return Math.Log(1 + (documents.Count - n + 0.5) / (n + 0.5));
        });
        double idfTotal = idf.Values.Sum();

        var raw = new double[documents.Count];
        var coverage = new double[documents.Count];
        for (int i = 0; i < docs.Count; i++)
        {
            var tf = docs[i].GroupBy(t => t).ToDictionary(g => g.Key, g => g.Count());
            double s = 0, covered = 0;
            foreach (var t in qTerms)
            {
                if (!tf.TryGetValue(t, out int f)) continue;
                s += idf[t] * (f * (K1 + 1)) / (f + K1 * (1 - B + B * docs[i].Count / avgLen));
                covered += idf[t];
            }
            raw[i] = s;
            coverage[i] = idfTotal > 0 ? covered / idfTotal : 0;
        }

        double best = raw.Max();
        if (best <= 0) return scores;
        for (int i = 0; i < scores.Length; i++)
            scores[i] = (float)Math.Clamp(0.5 * (raw[i] / best) + 0.5 * Math.Min(1.0, coverage[i] * 1.5), 0, 1) * (raw[i] > 0 ? 1 : 0);
        return scores;
    }

    /// <summary>Word overlap between two texts (0..1).</summary>
    public static float Jaccard(string a, string b)
    {
        var x = Tokens(a).ToHashSet();
        var y = Tokens(b).ToHashSet();
        if (x.Count == 0 || y.Count == 0) return 0f;
        int inter = x.Count(y.Contains);
        return (float)inter / (x.Count + y.Count - inter);
    }

    /// <summary>Lowercase words without stop words, with simple English suffixes removed; CJK text as character pairs.</summary>
    public static List<string> Tokens(string text)
    {
        var list = new List<string>();
        var sb = new StringBuilder();

        void Flush()
        {
            if (sb.Length == 0) return;
            string w = sb.ToString();
            sb.Clear();
            if (IsCjk(w[0]))
            {
                if (w.Length == 1) list.Add(w);
                for (int i = 0; i + 1 < w.Length; i++) list.Add(w.Substring(i, 2));
                return;
            }
            if (w.Length < 3 && !w.Any(char.IsDigit)) return;
            if (StopWords.Contains(w)) return;
            list.Add(Stem(w));
        }

        int cls = 0;   // 0 = none yet, 1 = letters/digits, 2 = CJK
        foreach (char raw in text)
        {
            char c = char.ToLowerInvariant(raw);
            int now = IsCjk(c) ? 2 : char.IsLetterOrDigit(c) ? 1 : 0;
            if (now != cls) Flush();
            if (now != 0) sb.Append(c);
            cls = now;
        }
        Flush();
        return list;
    }

    private static bool IsCjk(char c) =>
        (c >= '぀' && c <= 'ヿ') || (c >= '一' && c <= '鿿') || (c >= '가' && c <= '힯');

    private static string Stem(string w)
    {
        if (w.Length > 5 && w.EndsWith("ing", StringComparison.Ordinal)) return w[..^3];
        if (w.Length > 4 && w.EndsWith("ies", StringComparison.Ordinal)) return w[..^3] + "y";
        if (w.Length > 4 && w.EndsWith("ed", StringComparison.Ordinal)) return w[..^2];
        if (w.Length > 3 && w.EndsWith('s') && !w.EndsWith("ss", StringComparison.Ordinal)) return w[..^1];
        return w;
    }
}
