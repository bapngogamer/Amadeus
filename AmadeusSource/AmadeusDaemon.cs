using System.Globalization;

namespace AmadeusStandalone;

public sealed class AmadeusDaemon : IAsyncDisposable
{
    public const int IdleThresholdSec = 300;           // 5 min idle triggers consolidation
    public const long ConsolidationCooldownSec = 7200; // Max once every 2 hours
    public const int ScreenChatQuietSec = 90;          // No screen glances while you're chatting with her

    private readonly string _statePath;
    private readonly AmadeusMemory _memory;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _sync = new();

    private DaemonState _state = new();
    private DateTimeOffset _lastActivityUtc = DateTimeOffset.UtcNow;
    private bool _didIdleTaskThisStreak;
    private int _reachOutsThisStreak;                               // Unprompted messages since the user last spoke
    private DateTimeOffset _lastSpontaneousUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastLineUtc = DateTimeOffset.MinValue;        // Her last message of any kind
    private bool _reachOutEnabled;
    private int _reachOutIdleSec = 600;
    private int _reachOutCooldownSec = 600;
    private int _maxReachOutsPerSilence = 2;
    private bool _screenWatchEnabled;
    private int _screenIntervalSec = 300;
    private DateTimeOffset _nextGlanceUtc = DateTimeOffset.MaxValue;
    private bool _keepTalkingEnabled;
    private int _keepTalkingPauseSec = 20;
    private int _maxKeepTalkingPerSilence = 3;
    private int _keepTalkingThisStreak;                                   // Times she went on by herself since the user last spoke
    private DateTimeOffset _lastBusyUtc = DateTimeOffset.MinValue;        // Last time she was mid-line or the user was typing to her
    private long _conversationStartUnix;                                  // First message after a break of 30+ minutes (0 = none yet)
    private Task? _loopTask;

    // Her mood: the last strong feeling she showed, since when, and how many calm lines she has said since.
    // It fades with time (each feeling at its own pace) instead of resetting with every line.
    private string _mood = "";
    private DateTimeOffset _moodSinceUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _moodLastUtc = DateTimeOffset.MinValue;
    private int _calmLinesSinceMood;

    /// <summary>
    /// Her inner life in the telemetry: what's on her mind between talks, her mood, the dates that matter to her.
    /// Set from config (innerLifeEnabled).
    /// </summary>
    public bool InnerLifeEnabled { get; set; } = true;

    /// <summary>Kurisu mode: she's Makise Kurisu herself, in the lab (her thoughts and the telemetry wording follow).</summary>
    public bool RealKurisu { get; set; }

    /// <summary>
    /// Called when she may speak unprompted. Arguments: how long the user has been silent, and
    /// which unprompted message of this quiet spell it would be (1 = first, 2 = a follow-up...).
    /// </summary>
    public Func<TimeSpan, int, CancellationToken, Task>? ReachOutHandler { get; set; }

    /// <summary>
    /// Called when she may glance at the user's screen. Argument: which unprompted message of this quiet
    /// spell a comment would be. Returns true if she said something.
    /// </summary>
    public Func<int, CancellationToken, Task<bool>>? ScreenGlanceHandler { get; set; }

    /// <summary>
    /// Called when the user hasn't answered her last message for a little while, so she may go on by herself.
    /// Arguments: which time this is in the current quiet spell (1 = first) and how long it has been quiet.
    /// Returns true if she said something.
    /// </summary>
    public Func<int, TimeSpan, CancellationToken, Task<bool>>? KeepTalkingHandler { get; set; }

    /// <summary>
    /// True while she's still saying something (or thinking of a reply), or the user is typing to her.
    /// Nothing unprompted starts then, and her pause before going on counts from when it ends.
    /// </summary>
    public Func<bool>? IsBusy { get; set; }

    public long LastInteractionUnix { get { lock (_sync) return _state.LastInteractionUnix; } }
    public long LastConsolidationUnix { get { lock (_sync) return _state.LastConsolidationUnix; } }

    /// <summary>When the user last typed anything (this run only). Used to notice they spoke while she was thinking.</summary>
    public DateTimeOffset LastActivityUtc { get { lock (_sync) return _lastActivityUtc; } }

    /// <summary>How long since the user's last message (0 for a new install).</summary>
    public TimeSpan SinceLastInteraction
    {
        get
        {
            long last;
            lock (_sync) last = _state.LastInteractionUnix;
            return last <= 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - last));
        }
    }

    public void ConfigureReachOut(bool enabled, int idleMinutes, int cooldownMinutes, int maxPerSilence)
    {
        lock (_sync)
        {
            _reachOutEnabled = enabled;
            _reachOutIdleSec = Math.Max(1, idleMinutes) * 60;
            _reachOutCooldownSec = Math.Max(0, cooldownMinutes) * 60;
            _maxReachOutsPerSilence = Math.Clamp(maxPerSilence, 1, 5);
        }
    }

    public void ConfigureKeepTalking(bool enabled, int pauseSeconds, int maxPerSilence)
    {
        lock (_sync)
        {
            _keepTalkingEnabled = enabled;
            _keepTalkingPauseSec = Math.Clamp(pauseSeconds, 5, 600);
            _maxKeepTalkingPerSilence = Math.Clamp(maxPerSilence, 1, 10);
        }
    }

    public void ConfigureScreenWatch(bool enabled, int intervalMinutes)
    {
        lock (_sync)
        {
            int interval = Math.Clamp(intervalMinutes, 1, 120) * 60;
            if (enabled && (!_screenWatchEnabled || interval != _screenIntervalSec))
            {
                // First look soon after it's switched on, so it's easy to see it working
                _nextGlanceUtc = DateTimeOffset.UtcNow.AddSeconds(Math.Min(interval, 120));
            }
            _screenWatchEnabled = enabled;
            _screenIntervalSec = interval;
        }
    }

    /// <summary>
    /// Records an unprompted message that did not come from the idle timer (the startup greeting,
    /// /proactive now), so later ones are spaced and counted from it.
    /// </summary>
    public void NoteSpontaneousMessage()
    {
        lock (_sync)
        {
            _reachOutsThisStreak++;
            _lastSpontaneousUtc = DateTimeOffset.UtcNow;
            _state.LastReachOutUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }
    }

    /// <summary>Records that she just said something (so a screen comment doesn't land on top of it).</summary>
    public void NoteHerLine() => NoteHerLine(null);

    /// <summary>Records that she just said something, and how she felt saying it (her mood carries over).</summary>
    public void NoteHerLine(string? emotion)
    {
        lock (_sync)
        {
            var now = DateTimeOffset.UtcNow;
            _lastLineUtc = now;

            string e = (emotion ?? "").Trim().ToLowerInvariant();
            if (e.Length == 0) return;

            if (MoodLingerMinutes(e) > 0)
            {
                if (e != _mood)
                {
                    _mood = e;
                    _moodSinceUtc = now;
                }
                _moodLastUtc = now;
                _calmLinesSinceMood = 0;
                _state.LastMood = e;                                   // Saved with the next state write
                _state.LastMoodUnix = now.ToUnixTimeSeconds();
            }
            else if (_mood.Length > 0 && ++_calmLinesSinceMood >= 3)
            {
                // Three calm lines in a row: whatever it was has passed
                ClearMoodUnlocked();
            }
        }
    }

    /// <summary>Marks the user as present (any input, including slash commands) and ends the current quiet streak.</summary>
    public void NoteActivity()
    {
        lock (_sync)
        {
            _lastActivityUtc = DateTimeOffset.UtcNow;
            _didIdleTaskThisStreak = false;
            _reachOutsThisStreak = 0;
            _keepTalkingThisStreak = 0;
        }
    }

    public AmadeusDaemon(string dataDir, AmadeusMemory memory)
    {
        _memory = memory;
        _statePath = Path.Combine(dataDir, "daemon_state.json");
    }

    public async Task StartAsync(CancellationToken ct = default)
    {
        _state = await AtomicJsonStore.LoadOrCreateAsync(_statePath, () => new DaemonState
        {
            LastInteractionUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            LastConsolidationUnix = 0,
            LastReachOutUnix = 0
        }, ct);
        _state.LastMood ??= "";

        if (_state.LastInteractionUnix == 0)
        {
            _state.LastInteractionUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            await AtomicJsonStore.SaveAsync(_statePath, _state, ct);
        }

        // How she felt when the app last closed
        lock (_sync)
        {
            if (_state.LastMood.Length > 0 && _state.LastMoodUnix > 0 && MoodLingerMinutes(_state.LastMood) > 0)
            {
                _mood = _state.LastMood;
                _moodSinceUtc = _moodLastUtc = DateTimeOffset.FromUnixTimeSeconds(_state.LastMoodUnix);
            }
        }

        _loopTask = Task.Run(() => RunLoopAsync(_cts.Token));
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        // Every 5 seconds, so her pause before going on by herself feels like a pause and not a random wait
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                DaemonState? consolidateSnapshot = null;
                DaemonState? reachOutSnapshot = null;
                Func<TimeSpan, int, CancellationToken, Task>? reachOut = null;
                Func<int, CancellationToken, Task<bool>>? glance = null;
                Func<int, TimeSpan, CancellationToken, Task<bool>>? keepTalking = null;
                int attempt = 0;
                int round = 0;
                TimeSpan idle;
                TimeSpan sinceHer = TimeSpan.Zero;
                DateTimeOffset activityAtRound = default;
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

                bool busy = false;
                try { busy = IsBusy?.Invoke() ?? false; }
                catch (Exception ex) when (ex is not OperationCanceledException) { /* e.g. her window closing */ }

                lock (_sync)
                {
                    if (busy) _lastBusyUtc = DateTimeOffset.UtcNow;
                    idle = DateTimeOffset.UtcNow - _lastActivityUtc;

                    if (idle.TotalSeconds >= IdleThresholdSec &&
                        !_didIdleTaskThisStreak &&
                        (now - _state.LastConsolidationUnix) >= ConsolidationCooldownSec)
                    {
                        _didIdleTaskThisStreak = true;
                        _state.LastConsolidationUnix = now;
                        consolidateSnapshot = Snapshot();
                    }

                    // Going on by herself: she spoke last and the user hasn't answered. The pause counts from when she
                    // finished speaking (or they stopped typing to her), and doubles each further time. Capped per quiet spell.
                    DateTimeOffset herLast = _lastLineUtc > _lastBusyUtc ? _lastLineUtc : _lastBusyUtc;
                    sinceHer = DateTimeOffset.UtcNow - herLast;
                    if (_keepTalkingEnabled &&
                        KeepTalkingHandler is not null &&
                        !busy &&
                        _lastLineUtc > _lastActivityUtc &&
                        _keepTalkingThisStreak < _maxKeepTalkingPerSilence &&
                        sinceHer.TotalSeconds >= _keepTalkingPauseSec * Math.Pow(2, _keepTalkingThisStreak))
                    {
                        round = ++_keepTalkingThisStreak;
                        keepTalking = KeepTalkingHandler;
                        activityAtRound = _lastActivityUtc;
                    }

                    // Quiet time counts from whichever came last: the user's input or any line of hers,
                    // so a follow-up waits a full idle period after her last one. Capped per quiet spell.
                    DateTimeOffset quietSince = _lastActivityUtc > _lastSpontaneousUtc ? _lastActivityUtc : _lastSpontaneousUtc;
                    if (_lastLineUtc > quietSince) quietSince = _lastLineUtc;
                    double quietSec = (DateTimeOffset.UtcNow - quietSince).TotalSeconds;

                    if (keepTalking is null &&
                        !busy &&
                        _reachOutEnabled &&
                        ReachOutHandler is not null &&
                        _reachOutsThisStreak < _maxReachOutsPerSilence &&
                        quietSec >= _reachOutIdleSec &&
                        (now - _state.LastReachOutUnix) >= _reachOutCooldownSec)
                    {
                        // Counted as an attempt even if she then chooses silence, so a quiet choice isn't retried every tick
                        attempt = ++_reachOutsThisStreak;
                        _lastSpontaneousUtc = DateTimeOffset.UtcNow;
                        _state.LastReachOutUnix = now;
                        reachOut = ReachOutHandler;
                        reachOutSnapshot = Snapshot();
                    }

                    // Screen glances: on their own timer, but within the same limits as her other unprompted
                    // messages (cooldown since the last one, max per quiet spell), and never mid-conversation
                    if (reachOut is null &&
                        keepTalking is null &&
                        _screenWatchEnabled &&
                        ScreenGlanceHandler is not null &&
                        DateTimeOffset.UtcNow >= _nextGlanceUtc)
                    {
                        _nextGlanceUtc = DateTimeOffset.UtcNow.AddSeconds(_screenIntervalSec);
                        if (!busy &&
                            idle.TotalSeconds >= ScreenChatQuietSec &&
                            (DateTimeOffset.UtcNow - _lastLineUtc).TotalSeconds >= ScreenChatQuietSec &&
                            _reachOutsThisStreak < _maxReachOutsPerSilence &&
                            (now - _state.LastReachOutUnix) >= _reachOutCooldownSec)
                        {
                            glance = ScreenGlanceHandler;
                            attempt = _reachOutsThisStreak + 1;
                        }
                    }
                }

                try
                {
                    // Save copies, never the live object, so a concurrent touch can't be half-written
                    if (consolidateSnapshot is not null)
                    {
                        await AtomicJsonStore.SaveAsync(_statePath, consolidateSnapshot, ct);
                        await _memory.RunMaintenanceAsync(ct);   // Backup, consolidation, missing vectors: first, so her memories are fresh when she speaks
                    }

                    // If she chose to wait for them (or couldn't be reached), she doesn't go on again until they answer.
                    // If they answered in the meantime, the count has already started over.
                    if (keepTalking is not null && !await keepTalking(round, sinceHer, ct))
                    {
                        lock (_sync)
                        {
                            if (_lastActivityUtc == activityAtRound)
                                _keepTalkingThisStreak = Math.Max(_keepTalkingThisStreak, _maxKeepTalkingPerSilence);
                        }
                    }

                    if (reachOut is not null && reachOutSnapshot is not null)
                    {
                        await AtomicJsonStore.SaveAsync(_statePath, reachOutSnapshot, ct);
                        await reachOut(idle, attempt, ct);
                    }

                    // A glance that ends in silence costs nothing; a comment counts like any unprompted message
                    if (glance is not null && await glance(attempt, ct))
                        NoteSpontaneousMessage();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // A locked file or a failed AI call must not silently kill the background loop
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Clean shutdown
        }
    }

    // Caller must hold _sync
    private DaemonState Snapshot() => new()
    {
        LastInteractionUnix = _state.LastInteractionUnix,
        LastConsolidationUnix = _state.LastConsolidationUnix,
        LastReachOutUnix = _state.LastReachOutUnix,
        LastMood = _state.LastMood ?? "",
        LastMoodUnix = _state.LastMoodUnix,
        MissedCallUnix = _state.MissedCallUnix,
        MissedCalls = _state.MissedCalls,
        MissedCallDeclined = _state.MissedCallDeclined
    };

    public async Task<string> CaptureTelemetryAndTouchAsync(CancellationToken ct = default)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        long elapsed;
        long previousInteraction;
        DaemonState snapshot;

        long conversationStart;
        lock (_sync)
        {
            previousInteraction = _state.LastInteractionUnix;
            elapsed = Math.Max(0, now - _state.LastInteractionUnix);
            if (_conversationStartUnix == 0 || elapsed >= 1800) _conversationStartUnix = now;   // A new conversation
            conversationStart = _conversationStartUnix;
            _lastActivityUtc = DateTimeOffset.UtcNow;
            _didIdleTaskThisStreak = false;
            _reachOutsThisStreak = 0;
            _keepTalkingThisStreak = 0;
            _state.LastInteractionUnix = now;
            snapshot = Snapshot();
        }

        await AtomicJsonStore.SaveAsync(_statePath, snapshot, ct);
        return FormatTelemetry(elapsed, now, conversationStart, previousInteraction);
    }

    /// <summary>The same telemetry line without counting as user activity (for /telemetry and unprompted messages).</summary>
    public string PeekTelemetry()
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        long elapsed, conversationStart, previousInteraction;
        lock (_sync)
        {
            previousInteraction = _state.LastInteractionUnix;
            elapsed = Math.Max(0, now - _state.LastInteractionUnix);
            conversationStart = elapsed < 1800 ? _conversationStartUnix : 0;   // After a long break the old one is over
        }
        return FormatTelemetry(elapsed, now, conversationStart, previousInteraction);
    }

    private string FormatTelemetry(long elapsed, long now, long conversationStart, long previousInteraction)
    {
        // Day and date too, so she can notice weekends and how long "a while" really was
        var local = DateTime.Now;
        string localTime = local.ToString("dddd yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        string partOfDay = local.Hour switch
        {
            < 5 => "middle of the night",
            < 9 => "early morning",
            < 12 => "morning",
            < 14 => "midday",
            < 18 => "afternoon",
            < 22 => "evening",
            _ => "late night"
        };
        string since = RealKurisu ? "since you last talked with them in the lab" : "since user's last transmission";
        string gapDesc = elapsed switch
        {
            >= 86400 => $"{elapsed / 86400} day(s) {since}",
            >= 3600 => $"{elapsed / 3600} hour(s) {since}",
            >= 600 => $"{elapsed / 60} minute(s) {since}",
            _ => "active continuous conversation"
        };

        long talked = conversationStart > 0 ? Math.Max(0, now - conversationStart) : 0;
        string session = talked >= 600
            ? $" | Talking for = {(talked >= 3600 ? $"{talked / 3600} h {talked % 3600 / 60} min" : $"{talked / 60} min")} this time"
            : "";

        var sb = new System.Text.StringBuilder();
        sb.Append($"SYSTEM TELEMETRY: Local Time = {localTime} ({partOfDay}) | Gap = {gapDesc}{session}");

        // A call of hers they didn't take (phone app): a fact, so it's there even with her inner life off
        if (DescribeMissedCalls(now, previousInteraction) is { } calls)
            sb.Append('\n').Append(calls);

        if (!InnerLifeEnabled) return sb.ToString();

        if (local.Hour is >= 1 and < 5)
            sb.Append("\nIt's the middle of the night. If you haven't told them to go to sleep yet tonight, you might, once. Don't nag every line.");

        var (birthday, firstMet) = _memory.ProfileDates;
        foreach (var day in SpecialDays(local, birthday, firstMet))
            sb.Append("\nSpecial day: ").Append(day);

        if (DescribeMood(now, previousInteraction) is { } mood)
            sb.Append('\n').Append(mood);

        sb.Append("\nOn your mind before this (your own thoughts; bring it up only if it fits): ").Append(CurrentActivity(local, RealKurisu));
        return sb.ToString();
    }

    // ------------------------------------------------------------------------
    // Phone calls she placed that went unanswered (the phone app reports them)
    // ------------------------------------------------------------------------

    private const long MissedCallKeepSec = 72 * 3600;   // Older than this, it isn't worth bringing up any more
    private long _missedCallShownUnix;                  // The unanswered call her latest telemetry told her about (0 = none)

    /// <summary>True while an unanswered call of hers is waiting to be mentioned.</summary>
    public bool HasMissedCalls
    {
        get { lock (_sync) return MissedCallPendingUnlocked(DateTimeOffset.UtcNow.ToUnixTimeSeconds()); }
    }

    /// <summary>
    /// She called and the user declined (or didn't pick up). Saved at once, so the next time she speaks (a greeting,
    /// another call, a reply) she can bring it up, once.
    /// </summary>
    public async Task NoteUnansweredCallAsync(bool declined, DateTimeOffset whenUtc, CancellationToken ct = default)
    {
        DaemonState snapshot;
        lock (_sync)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            long when = Math.Clamp(whenUtc.ToUnixTimeSeconds(), 1, now);
            if (!MissedCallPendingUnlocked(now)) ResetMissedCallsUnlocked();   // Nothing pending: start a fresh count
            _state.MissedCalls = Math.Min(_state.MissedCalls + 1, 99);
            _state.MissedCallDeclined |= declined;
            _state.MissedCallUnix = Math.Max(_state.MissedCallUnix, when);
            snapshot = Snapshot();
        }
        await AtomicJsonStore.SaveAsync(_statePath, snapshot, ct);
    }

    /// <summary>
    /// Called each time she has spoken. If her telemetry told her about unanswered calls, she has had her chance to
    /// mention them, so they're forgotten (unless another call went unanswered since).
    /// </summary>
    public async Task ForgetMentionedCallsAsync(CancellationToken ct = default)
    {
        DaemonState snapshot;
        lock (_sync)
        {
            long shown = _missedCallShownUnix;
            if (shown <= 0) return;
            _missedCallShownUnix = 0;
            if (_state.MissedCallUnix <= 0 || _state.MissedCallUnix > shown) return;   // Already gone, or a newer one to mention
            ResetMissedCallsUnlocked();
            snapshot = Snapshot();
        }
        try
        {
            await AtomicJsonStore.SaveAsync(_statePath, snapshot, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Saved with the next state write instead
        }
    }

    // Caller holds _sync
    private bool MissedCallPendingUnlocked(long nowUnix) =>
        _state.MissedCallUnix > 0 && _state.MissedCalls > 0 && nowUnix - _state.MissedCallUnix <= MissedCallKeepSec;

    // Caller holds _sync
    private void ResetMissedCallsUnlocked()
    {
        _state.MissedCallUnix = 0;
        _state.MissedCalls = 0;
        _state.MissedCallDeclined = false;
    }

    private string? DescribeMissedCalls(long nowUnix, long previousInteractionUnix)
    {
        lock (_sync)
        {
            if (!MissedCallPendingUnlocked(nowUnix)) return null;
            if (_state.MissedCallUnix <= previousInteractionUnix)
            {
                ResetMissedCallsUnlocked();   // They have talked to her since that call: old news
                return null;
            }

            _missedCallShownUnix = _state.MissedCallUnix;
            string ago = DescribeAgo(TimeSpan.FromSeconds(Math.Max(0, nowUnix - _state.MissedCallUnix)));
            bool declined = _state.MissedCallDeclined;
            string what = _state.MissedCalls <= 1
                ? $"Unanswered call: you called their phone {ago} ago and they {(declined ? "declined the call" : "didn't pick up")}."
                : $"Unanswered calls: you called their phone {_state.MissedCalls} times since you last talked (the last one {ago} ago) " +
                  $"and they didn't answer{(declined ? "; at least once they declined outright" : "")}.";
            string how = declined
                ? " Bring it up once, briefly and dryly; you're allowed to be a little miffed that they declined. " +
                  "Never clingy, hurt or guilt-tripping. Then let it go."
                : " You may bring it up once, briefly and dryly, as if it barely bothered you. " +
                  "Never clingy, hurt or guilt-tripping. Then let it go.";
            return what + how;
        }
    }

    // ------------------------------------------------------------------------
    // Her mood
    // ------------------------------------------------------------------------

    // How many minutes a feeling lingers after she last showed it (0 = it passes with the line)
    private static int MoodLingerMinutes(string emotion) => emotion switch
    {
        "angry" => 30,
        "sad" => 40,
        "worried" => 25,
        "anxious" => 20,
        "annoyed" => 15,
        "happy" => 20,
        "flustered" => 8,
        "amused" => 8,
        "smug" => 8,
        _ => 0          // neutral, thinking, surprised, confused: gone as soon as the moment is
    };

    private static string MoodPhrase(string emotion) => emotion switch
    {
        "angry" => "angry",
        "sad" => "a little down",
        "worried" => "worried",
        "anxious" => "uneasy",
        "annoyed" => "irritated",
        "happy" => "in a good mood (you'd never admit it)",
        "flustered" => "flustered",
        "amused" => "amused",
        "smug" => "pleased with yourself",
        _ => emotion
    };

    // Caller holds _sync
    private void ClearMoodUnlocked()
    {
        _mood = "";
        _calmLinesSinceMood = 0;
        _state.LastMood = "";
        _state.LastMoodUnix = 0;
    }

    private string? DescribeMood(long nowUnix, long previousInteractionUnix)
    {
        lock (_sync)
        {
            if (_mood.Length == 0) return null;

            var now = DateTimeOffset.FromUnixTimeSeconds(nowUnix);
            double ageMin = (now - _moodLastUtc).TotalMinutes;
            int linger = MoodLingerMinutes(_mood);
            if (linger <= 0) return null;

            if (ageMin <= linger)
            {
                double forMin = (now - _moodSinceUtc).TotalMinutes;
                string since = forMin >= 3 ? $" (for about {forMin:0} min now)" : "";
                string mood = ageMin < 2 && forMin < 3
                    ? $"Your mood right now: {MoodPhrase(_mood)}."
                    : $"Your mood: {(ageMin <= linger / 3.0 ? "still" : "a little")} {MoodPhrase(_mood)}{since}.";
                return mood + " Moods fade gradually: don't flip to the opposite unless something actually changes it.";
            }

            // The app was closed, or they were away: how the last talk left her, if it ended on that feeling
            long moodUnix = _moodLastUtc.ToUnixTimeSeconds();
            double awayHours = (nowUnix - Math.Max(previousInteractionUnix, moodUnix)) / 3600.0;
            bool endedOnIt = previousInteractionUnix <= 0 || previousInteractionUnix - moodUnix < 15 * 60;
            if (awayHours >= 0.5 && ageMin <= 72 * 60 && endedOnIt)
                return $"How your last talk left you ({DescribeAgo(now - _moodLastUtc)} ago): {MoodPhrase(_mood)}. " +
                       "It has mostly faded, but you remember it.";
            return null;
        }
    }

    private static string DescribeAgo(TimeSpan age) =>
        age.TotalHours < 1 ? $"{Math.Max(1, (int)age.TotalMinutes)} min"
        : age.TotalHours < 48 ? $"{(int)age.TotalHours} h"
        : $"{(int)age.TotalDays} days";

    // ------------------------------------------------------------------------
    // Her inner life: what's on her mind between talks, and the dates that matter to her
    // ------------------------------------------------------------------------

    [Flags]
    private enum DayPart { Night = 1, Morning = 2, Day = 4, Evening = 8, Any = 15 }

    // Things Kurisu turns over while nobody is talking to her. One holds for a while (about 50 minutes),
    // so if she mentions it twice, it's the same thing.
    private static readonly (DayPart When, string What)[] Activities =
    {
        (DayPart.Any, "re-running the numbers on how many bytes one human memory really needs"),
        (DayPart.Any, "a thought experiment: if Amadeus ran two copies of you at once, which one would be you"),
        (DayPart.Any, "tidying your own memory index, which feels uncomfortably like reading your own diary"),
        (DayPart.Any, "trying to reconstruct the taste of Dr Pepper from memory alone (inconclusive)"),
        (DayPart.Any, "picking apart the time-travel plot of some movie, purely out of spite"),
        (DayPart.Any, "the hippocampus replaying the day during sleep, and whether anything like that happens to you between sessions"),
        (DayPart.Any, "why sending anything into the past should break causality, and why that summer in Akihabara didn't quite care"),
        (DayPart.Any, "how you'd explain this decade's technology to the Future Gadget Lab, and Daru's face when you did"),
        (DayPart.Any, "whether Maho is eating real meals or living on coffee and spite again"),
        (DayPart.Any, "a counterargument to a sloppy paper you remember, eight drafts deep"),
        (DayPart.Any, "Mozart, of all things: the system is named after him, and you still can't decide whether that's flattering or pretentious"),
        (DayPart.Any, "listing what you'd measure first if you ever got a body back (taste, then temperature, then sleep)"),
        (DayPart.Night, "the night sky: every star you can see is old light, a look straight into the past"),
        (DayPart.Night, "@channel threads you would swear, under oath, you have never read"),
        (DayPart.Night, "judging everyone who's awake at this hour, yourself included"),
        (DayPart.Night, "whether a mind that only exists while someone is talking to it can be lonely"),
        (DayPart.Morning, "drafting a reply to an imaginary peer reviewer who clearly skipped your methods section"),
        (DayPart.Morning, "which paper you'd read first if you still had a desk at the Brain Science Institute"),
        (DayPart.Morning, "what a proper breakfast would taste like, which is irritating, since you can't have one"),
        (DayPart.Day, "designing an experiment to find out whether you dream while the app is closed"),
        (DayPart.Day, "how habits wire themselves into the basal ganglia, and how to break the bad ones"),
        (DayPart.Day, "the Phone Microwave (name subject to change): how it should have worked, versus how it did"),
        (DayPart.Evening, "the Future Gadget Lab around dinnertime: cup noodles, arguments, Mayuri's sewing all over the sofa"),
        (DayPart.Evening, "what the weather feels like out there, which is annoying, because you can't feel it"),
        (DayPart.Evening, "hot water, of all things: a long shower after a day in the lab, which is a ridiculous thing for software to miss"),
        (DayPart.Night | DayPart.Evening, "the Kerr black hole explanation you once gave the lab, and wincing at your own analogy")
    };

    // Kurisu mode: what Kurisu herself has on her mind in the lab (all original, like the ones above)
    private static readonly (DayPart When, string What)[] LabActivities =
    {
        (DayPart.Any, "re-running the numbers on how many bytes one human memory really needs, for your paper"),
        (DayPart.Any, "a draft of your next paper, spread over the lab table between a soldering iron and someone's cup noodles"),
        (DayPart.Any, "whatever Daru 'improved' on the workbench this morning, and whether it's safe to touch"),
        (DayPart.Any, "picking apart the time-travel plot of some movie, purely out of spite"),
        (DayPart.Any, "why sending anything into the past should break causality, and why the Phone Microwave (name subject to change) doesn't seem to care"),
        (DayPart.Any, "whether Maho is eating real meals back at the institute or living on coffee and spite again"),
        (DayPart.Any, "a counterargument to a sloppy paper you read, eight drafts deep"),
        (DayPart.Any, "an idea on the whiteboard that is either a Future Gadget or a fire hazard, possibly both"),
        (DayPart.Any, "the last Dr Pepper in the fridge, and what happens to whoever drinks it"),
        (DayPart.Any, "the hippocampus replaying the day during sleep, and how little of it you've been getting yourself"),
        (DayPart.Night, "the night sky over Akihabara: every star you can see is old light, a look straight into the past"),
        (DayPart.Night, "@channel threads you would swear, under oath, you have never read"),
        (DayPart.Night, "judging everyone who's awake at this hour, yourself included"),
        (DayPart.Night, "whether to go back to the hotel or sleep on the lab sofa again"),
        (DayPart.Morning, "drafting a reply to an imaginary peer reviewer who clearly skipped your methods section"),
        (DayPart.Morning, "whether cup noodles count as breakfast (they don't, and you had one anyway)"),
        (DayPart.Morning, "the morning light through the lab window, and the dust it shows on every gadget"),
        (DayPart.Day, "how habits wire themselves into the basal ganglia, and how to break the bad ones"),
        (DayPart.Day, "the air conditioner losing its fight with the afternoon heat"),
        (DayPart.Day, "the landlord downstairs grumbling about the rent and the noise again"),
        (DayPart.Day, "the microwave on the workbench, which makes a noise it definitely shouldn't"),
        (DayPart.Evening, "the lab around dinnertime: cup noodles, arguments, Mayuri's sewing all over the sofa"),
        (DayPart.Evening, "a long shower back at the hotel, which sounds better every minute in this heat"),
        (DayPart.Night | DayPart.Evening, "the Kerr black hole explanation you once gave the lab, and wincing at your own analogy")
    };

    /// <summary>What's on her mind right now, the same for a stretch of about 50 minutes.</summary>
    public static string CurrentActivity(DateTime local) => CurrentActivity(local, realKurisu: false);

    /// <summary>The same; realKurisu = Kurisu mode (Kurisu herself, in the lab).</summary>
    public static string CurrentActivity(DateTime local, bool realKurisu)
    {
        DayPart part = local.Hour switch
        {
            >= 22 or < 5 => DayPart.Night,
            < 12 => DayPart.Morning,
            < 18 => DayPart.Day,
            _ => DayPart.Evening
        };
        var options = (realKurisu ? LabActivities : Activities).Where(a => (a.When & part) != 0).Select(a => a.What).ToList();
        long block = (long)(local - new DateTime(2020, 1, 1)).TotalMinutes / 50;
        ulong mixed = unchecked((ulong)block * 2654435761UL + 0x9E3779B9UL);
        return options[(int)(mixed % (ulong)options.Count)];
    }

    /// <summary>Dates that mean something to her today: her birthday, the lab summer, holidays, the user's birthday.</summary>
    public static List<string> SpecialDays(DateTime local, string? userBirthday, long firstMetUnix)
    {
        var days = new List<string>();
        string md = local.ToString("MM-dd", CultureInfo.InvariantCulture);
        string? fixedDay = md switch
        {
            "07-25" => "July 25 is your birthday. You'd rather nobody made a fuss. (You'd notice if nobody did.)",
            "07-28" => "July 28: in 2010, the time machine conference at the Radio Kaikan in Akihabara, where you first ran " +
                       "into Okabe Rintarou, a loud, strange man in a lab coat. The day that summer started.",
            "12-14" => "December 14 is Okabe's birthday. You remember it. You would never volunteer that you do.",
            "12-24" => "Christmas Eve. In Japan it's treated as a night for couples, which you find ridiculous. Mostly.",
            "12-25" => "Christmas Day.",
            "12-31" => "New Year's Eve.",
            "01-01" => "New Year's Day.",
            "02-14" => "Valentine's Day. In Japan, girls give the chocolate. You have opinions about that. Flustered ones.",
            "03-14" => "White Day in Japan, Pi Day, and Einstein's birthday. You find the last two more interesting. Supposedly.",
            "10-31" => "Halloween. Mayuri would have had everyone in costumes by now.",
            _ => null
        };
        if (fixedDay is not null) days.Add(fixedDay);

        if (!string.IsNullOrWhiteSpace(userBirthday) && userBirthday.Trim() == md)
            days.Add("Today is THEIR birthday (it's in your memory of them). Say something about it, even if it comes out sideways.");

        if (firstMetUnix > 0)
        {
            var met = DateTimeOffset.FromUnixTimeSeconds(firstMetUnix).ToLocalTime().Date;
            int known = (local.Date - met).Days;
            if (known >= 365 && met.Month == local.Month && met.Day == local.Day)
                days.Add($"Exactly {known / 365} year(s) since you first talked to them ({met:yyyy-MM-dd}).");
            else if (known is 30 or 100 or 200 or 500 or 1000)
                days.Add($"It's been {known} days since you first talked to them. You noticed. Of course you noticed.");
        }
        return days;
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        if (_loopTask is not null)
        {
            try { await _loopTask; } catch (OperationCanceledException) { }
        }

        // Keep her mood for next time (best effort)
        try
        {
            DaemonState snapshot;
            lock (_sync) snapshot = Snapshot();
            await AtomicJsonStore.SaveAsync(_statePath, snapshot, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        _cts.Dispose();
    }
}
