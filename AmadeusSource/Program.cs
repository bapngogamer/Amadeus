using System.Text;
using System.Threading.Channels;
using AmadeusStandalone;

// These can throw when there is no real console window (e.g. VS Code's Debug Console or redirected output)
TryConsole(() => Console.OutputEncoding = Encoding.UTF8);
TryConsole(() => Console.InputEncoding = Encoding.UTF8);
TryConsole(() => Console.Title = "AMADEUS SYSTEM // [KURISU] — STANDALONE");
if (!Console.IsOutputRedirected)
    TryConsole(Console.Clear);   // Clear first, so warnings printed while loading stay on screen

// One Kurisu at a time: two copies (say her shortcut and dotnet run) would overwrite each other's memories
using var oneInstance = new Mutex(initiallyOwned: false, @"Local\Amadeus.Kurisu");
bool isOnlyInstance;
try { isOnlyInstance = oneInstance.WaitOne(0); }
catch (AbandonedMutexException) { isOnlyInstance = true; }   // The last one crashed; nothing is running now
if (!isOnlyInstance)
{
    WriteColored("\n[AMADEUS] She's already running in another window. Close that one first (type /exit there).\n", ConsoleColor.Yellow);
    if (!Console.IsInputRedirected && !Console.IsOutputRedirected)
    {
        WriteColored("Press Enter to close this window.\n", ConsoleColor.DarkGray);
        TryConsole(() => Console.ReadLine());
    }
    return;
}

using var shutdownCts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    // First Ctrl+C: stop gracefully and save. Second Ctrl+C: let the process end immediately.
    if (shutdownCts.IsCancellationRequested) return;
    e.Cancel = true;
    shutdownCts.Cancel();
    WriteColored("\n[AMADEUS] Shutting down... (Ctrl+C again to force quit)\n", ConsoleColor.DarkYellow);
};

AtomicJsonStore.OnWarning += msg => WriteColored($"\n[WARNING] {msg}\n", ConsoleColor.Yellow);

// Started from its shortcut, her console window closes the moment the app ends, so a crash would vanish unread.
// Show what went wrong and wait for Enter first.
AppDomain.CurrentDomain.UnhandledException += (_, e) =>
{
    if (Console.IsInputRedirected || Console.IsOutputRedirected) return;
    TryConsole(() =>
    {
        WriteColored($"\n[AMADEUS] Something went wrong and she had to stop:\n{e.ExceptionObject}\n", ConsoleColor.Red);
        WriteColored("\nPress Enter to close this window.\n", ConsoleColor.DarkGray);
        Console.ReadLine();
    });
};

// One shared memory folder next to amadeus_sprites, whichever build is running
string dataDir = AmadeusPaths.ResolveDataDir(msg => WriteColored($"\n[AMADEUS] {msg}\n", ConsoleColor.DarkYellow));

await using var core = new AmadeusCore(dataDir);
AmadeusCore active = core;    // Who you're talking to: Amadeus, or Kurisu herself in Kurisu mode (AmadeusKurisuMode.cs)
AmadeusCore? labCore = null;  // Kurisu mode's Kurisu, with her own memory: made the first time the secret line is used
AmadeusLoreSeeder? labSeeder = null;
var kurisuMode = new KurisuModeSettings();   // kurisu_mode.json: the secret line and the lab's look
bool switchingMode = false;
bool atPrompt = false;        // True while "You >" is waiting for input
(int Left, int Top)? lastCursor = null;   // Console cursor at the last check (see TypingInConsole)
SpriteStage? sprite = null;   // Kurisu's VN window, if the sprites were found
VoiceService? voice = null;   // Her spoken voice (phase 3), heard through her window
EarsService? ears = null;     // Her ears: you talk, she hears (speech to text on this PC, AmadeusMic.cs)

// Lines typed in the console or in her window arrive here, in order
var inputs = Channel.CreateUnbounded<UserLine>(new UnboundedChannelOptions { SingleReader = true });

WireCore(core);

// Her replies, notes and status, from Amadeus (and from Kurisu mode's Kurisu, once she's there). Only the one you're
// talking to is heard: the other one's lines are dropped.
void WireCore(AmadeusCore c)
{
    string label = c.RealKurisu ? "Kurisu " : "Amadeus [Kurisu] ";

    c.OnSystemMessage += msg =>
    {
        WriteColored($"\n[SYSTEM] {msg}\n", ConsoleColor.DarkGray);
    };

    c.OnAmadeusReply += reply =>
    {
        if (!ReferenceEquals(c, active)) return;
        sprite?.Show(reply.Emotion, reply.Dialogue, reply.Action, Voiced(reply));   // Her face for the mood; the line typed out as she says it (aloud, in Japanese), then what she does

        Console.WriteLine();
        if (reply.Spontaneous && !reply.IsFollowUp && !reply.KeptTalking)   // Going on by herself needs no label
            WriteColored(reply.AboutScreen ? "(Kurisu glances at your screen)\n" : "(Kurisu starts talking on her own)\n", ConsoleColor.DarkGray);
        WriteColored(label, ConsoleColor.Red);
        WriteColored($"({reply.Emotion})\n", ConsoleColor.DarkYellow);

        WriteColored($"\"{reply.Dialogue}\"\n", ConsoleColor.White);

        if (!string.IsNullOrWhiteSpace(reply.Action))
            WriteColored($"[{reply.Action}]\n", ConsoleColor.DarkCyan);

        if (c.Config.ShowJapaneseSubtitle && !string.IsNullOrWhiteSpace(reply.JpText))
            WriteColored($"JP: {reply.JpText}\n", ConsoleColor.DarkGray);

        if (reply.Spontaneous && atPrompt)
        {
            // She spoke while the "You >" prompt was waiting: show it again. Anything already typed is still kept.
            Console.WriteLine();
            WriteColored("You > ", ConsoleColor.Green);
        }
    };

    c.OnScreenWatchChanged += on => sprite?.SetScreenWatchState(on);   // The ● SCREEN badge

    // Gemini is busy: she says so in character while she switches to Ollama, then keeps working on the real answer
    c.OnLinkNotice += (line, note) =>
    {
        if (!ReferenceEquals(c, active)) return;
        sprite?.Show(line.Emotion, line.Dialogue, null, Voiced(line));
        sprite?.SetThinking(true);

        Console.WriteLine();
        WriteColored($"{note}\n", ConsoleColor.DarkGray);
        WriteColored(label, ConsoleColor.Red);
        WriteColored($"({line.Emotion})\n", ConsoleColor.DarkYellow);
        WriteColored($"\"{line.Dialogue}\"\n", ConsoleColor.White);
        if (c.Config.ShowJapaneseSubtitle && !string.IsNullOrWhiteSpace(line.JpText))
            WriteColored($"JP: {line.JpText}\n", ConsoleColor.DarkGray);
    };
}

var mainSeeder = new AmadeusLoreSeeder(
    core,
    includeViktorChondriaCanon: true,
    includeFutureGadgetLabBonus: true);
mainSeeder.OnStatusMessage += msg => WriteColored($"\n{msg}\n", ConsoleColor.DarkGray);

string memoryLine;
try
{
    await core.InitializeAsync(shutdownCts.Token);
    await mainSeeder.InitializeAsync(shutdownCts.Token);
    kurisuMode = await KurisuModeSettings.LoadAsync(core.DataDir, shutdownCts.Token);

    var memStats = await core.Memory.GetStatsAsync(shutdownCts.Token);
    var memDetail = await core.Memory.GetDetailStatsAsync(shutdownCts.Token);
    string? userName = await core.Memory.GetUserNameAsync(shutdownCts.Token);
    memoryLine = $"{memStats.EpisodicCount - memDetail.Lore} about {userName ?? "you"}, {memDetail.Lore} from her lab days " +
                 $"({memStats.VectorCount} searchable by meaning){(memDetail.HasRecap ? ", recap of your last talk" : "")}";
}
catch (OperationCanceledException)
{
    return;   // Ctrl+C during startup
}

PrintBanner(core, memoryLine);

// Local mode: start loading the model now, so her greeting doesn't wait as long
if (IsLocalMode(core))
    _ = core.AiClient.WarmUpOllamaAsync(shutdownCts.Token);

// First-boot interactive key setup if Cloud mode has no key yet
if (!IsLocalMode(core) && string.IsNullOrWhiteSpace(core.Config.GeminiApiKey))
{
    WriteColored("\n[FIRST BOOT] No Gemini API key found in config.json.\n", ConsoleColor.Yellow);
    WriteColored($"Config path: {core.ConfigPath}\n", ConsoleColor.DarkGray);
    WriteColored("Paste your Gemini API key now (or type 'local' to switch to Ollama): ", ConsoleColor.Cyan);

    string? entry = Console.ReadLine()?.Trim();
    if (!string.IsNullOrWhiteSpace(entry))
    {
        if (entry.Equals("local", StringComparison.OrdinalIgnoreCase))
        {
            core.Config.ProviderMode = "Local";
            await core.SaveConfigAsync(shutdownCts.Token);
            WriteColored($"Switched to local Ollama ({core.Config.OllamaChatModel}).\n", ConsoleColor.Green);
        }
        else if (entry.StartsWith('/') || entry.Any(char.IsWhiteSpace))
        {
            // Don't save a command or a pasted sentence as the key
            WriteColored("That doesn't look like an API key. Not saved; add it to config.json and use /reload.\n", ConsoleColor.Yellow);
        }
        else
        {
            core.Config.GeminiApiKey = entry;
            await core.SaveConfigAsync(shutdownCts.Token);
            WriteColored("API key saved to config.json. Neural link ready.\n", ConsoleColor.Green);
        }
    }
}

// Her window opens after the key prompt, so it doesn't take the keyboard away from it
sprite = await SpriteStage.StartAsync(core.DataDir, msg => WriteColored($"\n[SPRITE] {msg}\n", ConsoleColor.DarkGray));
if (sprite is not null)
{
    sprite.InputSubmitted += text => inputs.Writer.TryWrite(new UserLine(text, FromWindow: true));
    sprite.ContinueRequested += () => inputs.Writer.TryWrite(new UserLine("", FromWindow: true));   // Enter on an empty line
    sprite.ScreenWatchToggleRequested += () => _ = ToggleScreenWatchAsync();   // Ctrl+Alt+K or the menu
    sprite.SetScreenWatchState(core.Config.ScreenWatchEnabled);

    // Her voice loads in the background (a few seconds); until then her lines wait briefly for it
    voice = VoiceService.Start(core.DataDir, msg => WriteColored($"\n[VOICE] {msg}\n",
        msg.StartsWith("Her voice is ready", StringComparison.Ordinal) ? ConsoleColor.DarkGray : ConsoleColor.Yellow));
    sprite.AttachVoice(voice);
    if (RestoreAmadeusVoice()) await kurisuMode.SaveAsync(core.DataDir);   // Closed in Kurisu mode last time: she always starts as Amadeus
    if (!sprite.LoginPending) PrintWindowOpen(sprite);
}

// Her ears load in the background too (the speech model takes a second). They're always on: she listens whenever
// it's your turn, with or without her window, and nothing on screen shows the microphone.
ears = EarsService.Start(core.DataDir, msg => WriteColored($"\n[EARS] {msg}\n", ConsoleColor.DarkGray));
WireEars(ears);

// She doesn't start talking on her own behind the login screen, while her window is still showing a line, or while you're typing to her
// ...nor while you're talking to her
// ...and the side of Kurisu mode you're not talking to stays quiet
core.AppBusy = () => !ReferenceEquals(active, core) || AppBusyNow();

// Auto-seed any pending canon memories on boot (runs cleanly before first prompt)
await mainSeeder.SeedPendingLoreAsync(forceReset: false, ct: shutdownCts.Token);

// When Ollama is her brain or her backup: is it running, and are her models installed?
try
{
    if (await core.AiClient.CheckOllamaSetupAsync(shutdownCts.Token) is { } ollamaWarning)
        WriteColored($"\n[OLLAMA] {ollamaWarning}\n", ConsoleColor.Yellow);
}
catch (OperationCanceledException)
{
    // Ctrl+C during startup
}

// The Amadeus login screen (login.json in the data folder): she wakes up once you've logged in there
if (sprite is { LoginPending: true })
{
    WriteColored("\n[AMADEUS] Log in on the Amadeus screen to wake her up.\n", ConsoleColor.DarkGray);
    bool loggedIn;
    try
    {
        loggedIn = await sprite.WaitForLoginAsync().WaitAsync(shutdownCts.Token);
    }
    catch (OperationCanceledException)
    {
        loggedIn = false;   // Ctrl+C at the login screen
    }
    if (!loggedIn)
    {
        voice?.Dispose();
        sprite.Dispose();
        WriteColored("\n[AMADEUS] Login cancelled. Disconnecting Amadeus.\n", ConsoleColor.DarkYellow);
        return;
    }
    WriteColored("[AMADEUS] Access granted.\n", ConsoleColor.DarkGray);
    PrintWindowOpen(sprite);
}

WriteColored("\nType a message to talk to Kurisu, press Enter on an empty line to let her go on, or /help for commands.\n", ConsoleColor.DarkGray);
if (core.Config.KeepTalkingEnabled)
    WriteColored("If you don't answer, she may keep talking on her own after a short pause (/keeptalking off to stop).\n", ConsoleColor.DarkGray);
if (core.Config.ProactiveEnabled)
    WriteColored($"She may speak first after {core.Config.ProactiveIdleMinutes} minutes of quiet (/proactive off to disable).\n", ConsoleColor.DarkGray);
if (core.Config.ScreenWatchEnabled)
    WriteColored($"{core.DescribeScreenWatch()}\n", ConsoleColor.DarkYellow);
if (ears is not null)
    WriteColored(File.Exists(ears.ModelPath)
        ? "She can hear you: just talk to her when it's your turn. /listen help for more.\n"
        : "Talk to her with your voice: /listen setup downloads the speech model once (then it all stays on this PC).\n",
        ConsoleColor.DarkGray);

// From here on the console is read on its own thread, so her window can be typed in at the same time
StartConsoleReader(inputs.Writer, windowCanType: () => sprite is { InputInWindow: true });

// She says hello first (set greetOnStartup to false in config.json to turn this off)
if (core.Config.GreetOnStartup)
{
    WriteColored("\n[AMADEUS] Establishing link...\n", ConsoleColor.DarkGray);
    sprite?.SetThinking(true);
    try
    {
        // Say why if she couldn't be reached at all (staying quiet by choice leaves no error)
        if (!await core.GreetAsync(shutdownCts.Token) && !string.IsNullOrEmpty(core.AiClient.LastError))
            WriteColored($"\n[Connection Error] {core.AiClient.LastError}\n", ConsoleColor.Red);
    }
    catch (OperationCanceledException)
    {
        // Ctrl+C while connecting: the loop below exits straight away
    }
    finally
    {
        sprite?.SetThinking(false);
    }
}

bool promptShown = false;   // The "You >" prompt is still on screen
while (!shutdownCts.IsCancellationRequested)
{
    if (!promptShown)
    {
        Console.WriteLine();
        WriteColored("You > ", ConsoleColor.Green);
    }
    promptShown = false;
    atPrompt = true;
    UserLine entry;
    try
    {
        entry = await inputs.Reader.ReadAsync(shutdownCts.Token);
    }
    catch (Exception ex) when (ex is OperationCanceledException or ChannelClosedException)
    {
        break;   // Ctrl+C, or no way left to type
    }
    finally
    {
        atPrompt = false;
    }

    string input = entry.Text.Trim();
    if (entry.Spoken && input.Length > 0)
    {
        if (entry.FromWindow) Console.WriteLine();
        WriteColored("(said) ", ConsoleColor.DarkGray);   // Heard through the mic
        WriteColored($"{input}\n", ConsoleColor.Gray);
    }
    else if (entry.FromWindow && input.Length > 0)
        WriteColored($"{input}\n", ConsoleColor.Gray);   // Typed in her window: show it here too

    // Enter on an empty line (here or in her window): her next message comes now, or she keeps talking
    if (input.Length == 0)
    {
        bool lineWaiting = active.HasLinesWaiting;
        if (lineWaiting)
        {
            promptShown = true;   // Her next line comes right away and brings its own "You >" prompt
        }
        else
        {
            if (entry.FromWindow) Console.WriteLine();
            WriteColored("...listening...", ConsoleColor.DarkGray);
            sprite?.SetThinking(true);
        }
        try
        {
            await active.ContinueAsync(shutdownCts.Token);
        }
        catch (OperationCanceledException)
        {
            break;
        }
        catch (Exception ex)
        {
            WriteColored($"\n[ERROR] {ex.Message}\n", ConsoleColor.Red);
        }
        finally
        {
            if (!lineWaiting) sprite?.SetThinking(false);
        }
        continue;
    }

    // The secret line (kurisu_mode.json): Amadeus <-> Kurisu herself, in the lab. It's never sent to her.
    bool inLab = ReferenceEquals(active, labCore);
    if (!inLab ? kurisuMode.IsSecretLine(input) : kurisuMode.IsReturnLine(input))
    {
        await SwitchModeAsync(toKurisu: !inLab);
        continue;
    }

    if (input.Equals("/secret", StringComparison.OrdinalIgnoreCase) || input.StartsWith("/secret ", StringComparison.OrdinalIgnoreCase))
    {
        await HandleSecretCommandAsync(input.Length > 7 ? input[7..].Trim() : "");
        continue;
    }

    if (input.Equals("/exit", StringComparison.OrdinalIgnoreCase) ||
        input.Equals("/quit", StringComparison.OrdinalIgnoreCase))
    {
        break;
    }

    if (input.Equals("/listen", StringComparison.OrdinalIgnoreCase) || input.StartsWith("/listen ", StringComparison.OrdinalIgnoreCase))
    {
        active.Daemon.NoteActivity();
        string reply = ears?.HandleCommand(input.Length > 7 ? input[7..].Trim() : "") ?? "Her ears aren't available.";
        WriteColored($"\n[EARS] {reply}\n", ConsoleColor.DarkGray);
        continue;
    }

    if (input.StartsWith("/voice", StringComparison.OrdinalIgnoreCase))
    {
        active.Daemon.NoteActivity();
        HandleVoiceCommand(input.Length > 6 ? input[6..].Trim() : "");
        continue;
    }

    if (input.StartsWith("/sprite", StringComparison.OrdinalIgnoreCase))
    {
        active.Daemon.NoteActivity();
        HandleSpriteCommand(sprite, input.Length > 7 ? input[7..].Trim() : "");
        continue;
    }

    if (input.Equals("/login", StringComparison.OrdinalIgnoreCase) || input.StartsWith("/login ", StringComparison.OrdinalIgnoreCase))
    {
        active.Daemon.NoteActivity();
        HandleLoginCommand(sprite, input.Length > 6 ? input[6..].Trim() : "");
        continue;
    }

    if (input.StartsWith("/seed", StringComparison.OrdinalIgnoreCase))
    {
        var seeder = ReferenceEquals(active, labCore) && labSeeder is not null ? labSeeder : mainSeeder;
        string arg = input.Length > 5 ? input[5..].Trim().ToLowerInvariant() : "";
        if (arg == "fgl")
        {
            seeder.IncludeFutureGadgetLabBonus = true;
            WriteColored("[LoreSeeder] Future Gadget Lab bonus pack enabled.\n", ConsoleColor.Cyan);
            await seeder.SeedPendingLoreAsync(forceReset: false, ct: shutdownCts.Token);
        }
        else if (arg == "reset")
        {
            await seeder.SeedPendingLoreAsync(forceReset: true, ct: shutdownCts.Token);
        }
        else
        {
            int added = await seeder.SeedPendingLoreAsync(forceReset: false, ct: shutdownCts.Token);
            if (added == 0)
                WriteColored("[LoreSeeder] All enabled lore entries are already seeded. Use '/seed fgl' to add Future Gadget Lab lore.\n", ConsoleColor.DarkGray);
        }
        continue;
    }

    try
    {
        if (await active.TryHandleSlashCommandAsync(input, shutdownCts.Token))
            continue;

        sprite?.ShowUserLine(input);   // Your line in the textbox, then "..." while she thinks
        WriteColored("...transmitting...", ConsoleColor.DarkGray);
        try
        {
            await active.SendMessageAsync(input, shutdownCts.Token);
        }
        finally
        {
            sprite?.SetThinking(false);
        }
    }
    catch (OperationCanceledException)
    {
        break;
    }
    catch (Exception ex)
    {
        // e.g. a data file locked by another program: report it and keep the session alive
        WriteColored($"\n[ERROR] {ex.Message}\n", ConsoleColor.Red);
    }
}

ears?.Dispose();
if (RestoreAmadeusVoice())   // Closing in Kurisu mode: Amadeus's voice and filter are back for next time
{
    try { await kurisuMode.SaveAsync(core.DataDir); }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Restored at the next start instead */ }
}
voice?.Dispose();
sprite?.Dispose();
if (labCore is not null) await labCore.DisposeAsync();   // Her memory in the lab is saved too
WriteColored("\n[AMADEUS] Disconnecting Amadeus. State saved.\n", ConsoleColor.DarkYellow);

// She doesn't start talking on her own behind the login screen, while her window is still showing a line, while
// you're typing to her, or while you're talking to her
bool AppBusyNow() =>
    (sprite is { } s && (s.LoginPending || s.IsSpeaking || s.HasDraft)) || TypingInConsole()
    || (ears is { } e && e.Listener.UserTalking);

// ------------------------------------------------------------------------
// Kurisu mode (AmadeusKurisuMode.cs): the secret line switches from Amadeus to Makise Kurisu herself, in the lab, and
// back. The screen glitches, and on the other side her look, her voice, her persona and her memory are the lab's.
// ------------------------------------------------------------------------
async Task SwitchModeAsync(bool toKurisu)
{
    if (switchingMode) return;
    switchingMode = true;
    try
    {
        active.Daemon.NoteActivity();   // Nothing more on her own from the side that's going away
        sprite?.StopVoice();
        Task look = sprite?.SwitchLookAsync(toKurisu ? kurisuMode : null) ?? Task.CompletedTask;

        var to = toKurisu ? await GetLabCoreAsync() : core;
        await to.ReloadConfigAsync(shutdownCts.Token);   // config.json is shared: the other side may have changed it
        SwitchVoiceFor(toKurisu);
        await kurisuMode.SaveAsync(core.DataDir, shutdownCts.Token);
        to.Daemon.NoteActivity();
        active = to;
        TryConsole(() => Console.Title = toKurisu ? "KURISU // FUTURE GADGET LAB" : "AMADEUS SYSTEM // [KURISU] — STANDALONE");

        await look;
        WriteColored(toKurisu
            ? "\n[KURISU MODE] On. You're in the lab with Kurisu herself. The same line brings Amadeus back (/secret for settings).\n"
            : "\n[KURISU MODE] Off. Amadeus is back.\n", ConsoleColor.DarkGray);

        if (!kurisuMode.Greet) return;
        sprite?.SetThinking(true);
        try
        {
            string? situation = toKurisu
                ? null
                : "The Amadeus connection just came back after a strange glitch scrambled the screen for a moment.";
            if (!await to.GreetAsync(shutdownCts.Token, situation) && !string.IsNullOrEmpty(to.AiClient.LastError))
                WriteColored($"\n[Connection Error] {to.AiClient.LastError}\n", ConsoleColor.Red);
        }
        finally
        {
            sprite?.SetThinking(false);
        }
    }
    catch (OperationCanceledException)
    {
        // Closing
    }
    catch (Exception ex)
    {
        WriteColored($"\n[KURISU MODE] The switch went wrong: {ex.Message}\n", ConsoleColor.Red);
    }
    finally
    {
        switchingMode = false;
    }
}

// Kurisu herself, made the first time: her own memory folder (memoryFolder in kurisu_mode.json), the same config.json
async Task<AmadeusCore> GetLabCoreAsync()
{
    if (labCore is not null) return labCore;
    var c = new AmadeusCore(Path.Combine(core.DataDir, kurisuMode.MemoryFolder), core.ConfigPath, realKurisu: true);
    WireCore(c);
    c.AppBusy = () => !ReferenceEquals(active, c) || AppBusyNow();
    await c.InitializeAsync(shutdownCts.Token);

    var s = new AmadeusLoreSeeder(c, includeViktorChondriaCanon: true, includeFutureGadgetLabBonus: true);
    s.OnStatusMessage += msg => WriteColored($"\n{msg}\n", ConsoleColor.DarkGray);
    await s.InitializeAsync(shutdownCts.Token);
    await s.SeedPendingLoreAsync(forceReset: false, ct: shutdownCts.Token);

    labSeeder = s;
    labCore = c;
    return c;
}

// Her voice in the lab: kurisu_mode.json's voice and filter ("kurisu", "clean"). Amadeus's are kept there until she's back.
void SwitchVoiceFor(bool toKurisu)
{
    if (voice is null) return;
    if (!toKurisu)
    {
        RestoreAmadeusVoice();
        return;
    }
    if (kurisuMode.RestoreVoice.Length == 0 && kurisuMode.RestorePreset.Length == 0)
    {
        kurisuMode.RestoreVoice = voice.CurrentVoice.Name;
        kurisuMode.RestorePreset = voice.CurrentPreset.Name;
    }
    if (kurisuMode.Voice.Length > 0 && voice.SetVoice(kurisuMode.Voice) == VoiceSwitch.Unknown)
        WriteColored($"\n[KURISU MODE] There's no voice called \"{kurisuMode.Voice}\" (kurisu_mode.json), so her voice stays as it was.\n", ConsoleColor.Yellow);
    if (kurisuMode.VoicePreset.Length > 0 && !voice.SetPreset(kurisuMode.VoicePreset))
        WriteColored($"\n[KURISU MODE] There's no filter called \"{kurisuMode.VoicePreset}\" (kurisu_mode.json).\n", ConsoleColor.Yellow);
}

// Amadeus's voice and filter as they were before Kurisu mode. True if there was something to put back.
bool RestoreAmadeusVoice()
{
    if (voice is null || (kurisuMode.RestoreVoice.Length == 0 && kurisuMode.RestorePreset.Length == 0)) return false;
    if (kurisuMode.RestoreVoice.Length > 0) voice.SetVoice(kurisuMode.RestoreVoice);
    if (kurisuMode.RestorePreset.Length > 0) voice.SetPreset(kurisuMode.RestorePreset);
    kurisuMode.RestoreVoice = "";
    kurisuMode.RestorePreset = "";
    return true;
}

// "/secret [line <text>|back <text>|back same|bg auto|bg <file>|glitch on|off|reload]": not in /help, on purpose
async Task HandleSecretCommandAsync(string args)
{
    string[] words = args.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    string cmd = words.Length > 0 ? words[0].ToLowerInvariant() : "";
    string rest = words.Length > 1 ? words[1] : "";
    string message;
    bool changed = true;
    switch (cmd)
    {
        case "line" when rest.Length > 0 && KurisuModeSettings.Canon(rest).Length > 0:
            kurisuMode.SecretLine = rest;
            message = $"Secret line set: \"{rest}\".";
            break;
        case "back" when rest.Equals("same", StringComparison.OrdinalIgnoreCase):
            kurisuMode.ReturnLine = "";
            message = "The secret line switches back too.";
            break;
        case "back" when rest.Length > 0 && KurisuModeSettings.Canon(rest).Length > 0:
            kurisuMode.ReturnLine = rest;
            message = $"Line back to Amadeus set: \"{rest}\".";
            break;
        case "bg" when rest.Length > 0:
            kurisuMode.Background = rest;
            message = rest.Equals("auto", StringComparison.OrdinalIgnoreCase)
                ? $"The lab follows the time of day ({kurisuMode.BackgroundDay}, {kurisuMode.BackgroundEvening}, {kurisuMode.BackgroundNight})."
                : $"The lab is always {rest} (/secret bg auto for the time of day).";
            break;
        case "glitch" when rest.ToLowerInvariant() is "on" or "off":
            kurisuMode.Glitch = rest.Equals("on", StringComparison.OrdinalIgnoreCase);
            message = $"Glitch {(kurisuMode.Glitch ? "on" : "off")}.";
            break;
        case "reload":
            kurisuMode = await KurisuModeSettings.LoadAsync(core.DataDir, shutdownCts.Token);
            message = "Reloaded kurisu_mode.json.";
            changed = false;
            break;
        case "":
            changed = false;
            message = $"Kurisu mode is {(ReferenceEquals(active, labCore) ? "ON" : "off")}. Secret line: \"{kurisuMode.SecretLine}\"; " +
                      $"back: {(kurisuMode.ReturnLine.Length > 0 ? $"\"{kurisuMode.ReturnLine}\"" : "the same line")}. " +
                      $"Lab: {(kurisuMode.Background.Equals("auto", StringComparison.OrdinalIgnoreCase) ? "by the time of day" : kurisuMode.Background)} (F9 on her tries the others). " +
                      $"Voice {kurisuMode.Voice}, filter {kurisuMode.VoicePreset}. Her memory there: {Path.Combine(core.DataDir, kurisuMode.MemoryFolder)}\n" +
                      "/secret line <text> | back <text>|same | bg auto|<file> | glitch on|off | reload. All of it is in " +
                      KurisuModeSettings.PathIn(core.DataDir);
            break;
        default:
            changed = false;
            message = "Usage: /secret [line <text>|back <text>|back same|bg auto|bg <file>|glitch on|off|reload]";
            break;
    }
    if (changed)
    {
        kurisuMode.Normalize();
        await kurisuMode.SaveAsync(core.DataDir, shutdownCts.Token);
        if (ReferenceEquals(active, labCore)) sprite?.RefreshKurisuLook(kurisuMode);
    }
    WriteColored($"\n[KURISU MODE] {message}\n", ConsoleColor.DarkGray);
}

// Her ears and the app: what she hears becomes your next line
void WireEars(EarsService e)
{
    e.VoiceAudible = () => voice?.PlayingNow ?? false;
    e.Busy = () => sprite is { } s && (s.IsSpeaking || s.IsThinking || s.LoginPending);
    e.Heard += (text, _) =>
    {
        if (e.Settings.AutoSend)
        {
            inputs.Writer.TryWrite(new UserLine(text, FromWindow: sprite is not null, Spoken: true));
        }
        else if (sprite is not null)
        {
            sprite.SetDraft(text);
            WriteColored($"\n[EARS] Heard: \"{text}\" (it's in her input line: Enter sends it)\n", ConsoleColor.DarkGray);
        }
        else
        {
            WriteColored($"\n[EARS] Heard: \"{text}\" (review mode: type it or /listen send auto)\n", ConsoleColor.DarkGray);
        }
    };
    e.Listener.Notice += msg => WriteColored($"\n[EARS] {msg}\n", ConsoleColor.DarkGray);   // Console only, never her window
}

// "/voice [on|off|speaker <name>|effect 0-100|volume 0-100|smooth on|off|test|reload]": her spoken voice
void HandleVoiceCommand(string args)
{
    if (voice is null)
    {
        WriteColored("\n[VOICE] Her voice needs her window (amadeus_sprites wasn't found).\n", ConsoleColor.DarkGray);
        return;
    }
    string[] words = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    string cmd = words.Length > 0 ? words[0].ToLowerInvariant() : "";
    int? number = words.Length > 1 && int.TryParse(words[1].TrimEnd('%'), out int n) ? n : null;
    string message;
    switch (cmd)
    {
        case "on":
            bool wasReady = voice.Ready;
            voice.SetEnabled(true);
            message = wasReady
                ? "Voice on."
                : "Voice on. Loading her voice now: a [VOICE] line will say when it's ready, or why not (/voice shows the status).";
            break;
        case "off":
            voice.SetEnabled(false);
            message = "Voice off. Her mouth follows the text again.";
            break;
        case "effect" when number is not null:
            voice.SetEffect(number.Value);
            message = $"Filter \"{voice.CurrentPreset.Name}\" now at {voice.Settings.Effect}% (100 = as designed, 0 = her clean voice). It applies from her next line.";
            break;
        case "preset" when words.Length > 1:
            message = voice.SetPreset(words[1])
                ? $"Filter set to \"{voice.CurrentPreset.Name}\": {voice.CurrentPreset.About}. It applies from her next line (/voice test to hear it)."
                : $"There's no filter called \"{words[1]}\". {PresetList()}";
            break;
        case "preset":
            message = $"Filter now: \"{voice.CurrentPreset.Name}\" at {voice.Settings.Effect}%. {PresetList()}";
            break;
        case "compare":
            if (!voice.Ready)
            {
                message = $"Her voice isn't ready yet ({voice.EngineState}).";
                break;
            }
            _ = VoiceCompareAsync();
            message = "Making one test line (a few seconds), then she says it once with each filter, named in her textbox...";
            break;
        case "bench":
            if (!voice.Ready)
            {
                message = $"Her voice isn't ready yet ({voice.EngineState}).";
                break;
            }
            _ = VoiceBenchAsync();
            message = "Speed test: she makes the same short line with a few different thread counts (about half a minute). " +
                      "Her replies wait until it's done.";
            break;
        case "engine" when words.Length > 1:
            message = voice.SetEngine(words[1])
                ? $"Engine set to {voice.Settings.Engine}. It applies the next time she starts." +
                  (VoiceService.CpuHasAvx512 ? "" : " (This CPU has no AVX-512, so she'll use the basic AVX2 engine anyway.)")
                : "Usage: /voice engine [auto|avx2|avx512]";
            break;
        case "volume" when number is not null:
            voice.SetVolume(number.Value);
            message = $"Volume set to {voice.Settings.Volume}.";
            break;
        case "smooth" when words.Length > 1 && words[1].ToLowerInvariant() is "on" or "off":
            voice.SetSmooth(words[1].Equals("on", StringComparison.OrdinalIgnoreCase));
            message = voice.Settings.Smooth
                ? "Smooth lines on: she starts a line once she can say all of it without stopping halfway " +
                  "(when her voice is slow to make, she starts later)."
                : "Smooth lines off: she starts as soon as her first sentence is ready, and may stop between sentences " +
                  "while the rest is being made.";
            break;
        case "smooth":
            message = $"Smooth lines are {(voice.Settings.Smooth ? "on" : "off")}. Usage: /voice smooth on|off";
            break;
        case "speaker" when words.Length > 1:
            message = voice.SetVoice(words[1]) switch
            {
                VoiceSwitch.Unknown => $"There's no voice called \"{words[1]}\". {VoiceList()}",
                VoiceSwitch.Same => $"She's already speaking with her {voice.CurrentVoice.Name} voice.",
                VoiceSwitch.NextLine => $"Her {voice.CurrentVoice.Name} voice ({voice.CurrentVoice.About}) from her next line.",
                _ => $"Switching to her {voice.CurrentVoice.Name} voice ({voice.CurrentVoice.About}). It loads like at her start: " +
                     "a [VOICE] line says when it's ready."
            };
            break;
        case "speaker":
            message = $"Her voice now: {voice.CurrentVoice.Name} ({voice.CurrentVoice.About}). {VoiceList()}";
            break;
        case "reload":
            voice.Reload();
            message = voice.Ready
                ? "Reloaded voice_settings.json and voice_readings.txt (a new voice, folder or voice file is picked up right away)."
                : "Reloaded voice_settings.json and voice_readings.txt, and trying to load her voice again.";
            break;
        case "test":
            sprite?.Show("neutral", VoiceService.TestLineEnglish, null, VoiceService.TestLineJapanese);
            message = voice.Ready ? "Test line sent." : $"Test line sent; her voice is {voice.EngineState}.";
            break;
        case "":
            message = voice.Describe();
            break;
        default:
            message = "Usage: /voice [on|off|speaker <name>|preset <name>|compare|effect <0-100>|volume <0-100>|smooth on|off|bench|engine auto|avx2|test|reload]. " +
                      "Other settings are in voice_settings.json.";
            break;
    }
    WriteColored($"\n[VOICE] {message}\n", ConsoleColor.DarkGray);

    string PresetList() =>
        "Filters: " + string.Join("; ", voice.ComparePresets.Select(p => $"{p.Name} ({p.About})")) +
        ". /voice compare plays them all on one line.";

    string VoiceList() =>
        "Her voices: " + string.Join("; ", VoiceChoice.All.Select(v => $"{v.Name} ({v.About})")) +
        ". Pick one with /voice speaker <name>.";
}

// /voice compare: one test line, made once, then played through every filter in turn
async Task VoiceCompareAsync()
{
    try
    {
        var raw = await voice!.MakeRawAsync(VoiceService.TestLineJapanese);
        if (raw is null)
        {
            WriteColored("\n[VOICE] The test line couldn't be made (see the [VOICE] messages above).\n", ConsoleColor.Yellow);
        }
        else
        {
            foreach (var preset in voice.ComparePresets)
                sprite?.ShowVoiced("neutral", $"Filter: {preset.Name}. ({preset.About})", voice.CreateFromRaw(raw, preset));
            WriteColored("\n[VOICE] Playing the filters in order: " + string.Join(", ", voice.ComparePresets.Select(p => p.Name)) +
                         ". Pick one with /voice preset <name>, and set its strength with /voice effect <0-100>.\n", ConsoleColor.DarkGray);
        }
    }
    catch (Exception ex)
    {
        WriteColored($"\n[VOICE] Compare failed: {ex.Message}\n", ConsoleColor.Yellow);
    }
    if (atPrompt) WriteColored("\nYou > ", ConsoleColor.Green);
}

// /voice bench: finds the fastest thread count on this PC
async Task VoiceBenchAsync()
{
    try
    {
        string result = await voice!.BenchAsync();
        WriteColored($"\n[VOICE] {result}\n", ConsoleColor.DarkGray);
    }
    catch (Exception ex)
    {
        WriteColored($"\n[VOICE] Speed test failed: {ex.Message}\n", ConsoleColor.Yellow);
    }
    if (atPrompt) WriteColored("\nYou > ", ConsoleColor.Green);
}

// Typing in the console moves the cursor past "You > ". Her quiet timer checks every few seconds, so this is true
// while you're in the middle of typing a line here (Windows console only; anything else just says no).
bool TypingInConsole()
{
    if (!atPrompt || !OperatingSystem.IsWindows() || Console.IsOutputRedirected)
    {
        lastCursor = null;
        return false;
    }
    try
    {
        var pos = Console.GetCursorPosition();
        bool moved = lastCursor is { } previous && previous != pos;
        lastCursor = pos;
        return moved;
    }
    catch (Exception ex) when (ex is IOException or PlatformNotSupportedException or InvalidOperationException)
    {
        return false;
    }
}

// Ctrl+Alt+K / the window menu: flip screen glances
async Task ToggleScreenWatchAsync()
{
    try
    {
        await active.SetScreenWatchAsync(!active.Config.ScreenWatchEnabled, shutdownCts.Token);
        if (atPrompt) WriteColored("\nYou > ", ConsoleColor.Green);
    }
    catch (OperationCanceledException)
    {
        // Closing
    }
    catch (Exception ex)
    {
        WriteColored($"\n[ERROR] Could not switch screen glances: {ex.Message}\n", ConsoleColor.Red);
    }
}

static bool IsLocalMode(AmadeusCore core) =>
    (core.Config.ProviderMode ?? "").Trim().Equals("Local", StringComparison.OrdinalIgnoreCase);

static void HandleSpriteCommand(SpriteStage? sprite, string arg)
{
    if (sprite is null)
    {
        WriteColored("\n[SPRITE] The sprite window is off. See sprite_settings.json in the data folder, then restart.\n", ConsoleColor.DarkGray);
        return;
    }

    // "/sprite lower 20": she stands 20% of her height lower behind the textbox (Shift + mouse wheel on her does the same)
    string[] words = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    if (words.Length > 0 && words[0].Equals("lower", StringComparison.OrdinalIgnoreCase))
    {
        string lowerMessage;
        if (words.Length > 1 && int.TryParse(words[1], out int percent))
        {
            int lower = Math.Clamp(percent, 0, SpriteStage.MaxLowerPercent);
            sprite.SetLowerPercent(lower);
            lowerMessage = lower == 0
                ? "She stands where she used to, with the textbox over her waist."
                : $"She now stands {lower}% of her height lower behind the textbox.";
        }
        else
        {
            lowerMessage = $"She stands {sprite.LowerPercent}% of her height lower behind the textbox. " +
                           $"/sprite lower <0-{SpriteStage.MaxLowerPercent}> changes it (0 = as before), or Shift + mouse wheel on her.";
        }
        WriteColored($"\n[SPRITE] {lowerMessage}\n", ConsoleColor.DarkGray);
        return;
    }

    // "/sprite live2d [on|off|reload|model <path>|bg <colour or picture>|bg off]": her Live2D model instead of the sprites
    if (words.Length > 0 && words[0].Equals("live2d", StringComparison.OrdinalIgnoreCase))
    {
        string sub = words.Length > 1 ? words[1].ToLowerInvariant() : "";
        string live2dMessage;
        switch (sub)
        {
            case "on":
                sprite.SetLive2D(true);
                live2dMessage = "Live2D on. Loading her model; if it can't load, she keeps her sprites and the reason appears here.";
                break;
            case "off":
                sprite.SetLive2D(false);
                live2dMessage = "Live2D off. She's back to her sprites.";
                break;
            case "reload":
                sprite.ReloadLive2D();
                live2dMessage = "Reloading her Live2D model.";
                break;
            case "model" when words.Length > 2:
                string model = string.Join(' ', words.Skip(2));
                sprite.SetLive2DModel(model);
                live2dMessage = $"Her Live2D model is now {model} (inside the amadeus_live2d folder).";
                break;
            case "bg" or "background" when words.Length > 2:
                string background = string.Join(' ', words.Skip(2));
                sprite.SetLive2DBackground(background);
                live2dMessage = background.Equals("off", StringComparison.OrdinalIgnoreCase) || background.Equals("none", StringComparison.OrdinalIgnoreCase)
                    ? "Her Live2D picture is see-through again."
                    : $"Her Live2D picture now has {background} behind her. /sprite live2d bg off takes it away.";
                break;
            default:
                live2dMessage = sprite.Live2DStatus() +
                                " Usage: /sprite live2d [on|off|reload|model <path inside amadeus_live2d>|bg <colour or picture>|bg off]";
                break;
        }
        WriteColored($"\n[SPRITE] {live2dMessage}\n", ConsoleColor.DarkGray);
        return;
    }

    // "/sprite full [on|off|bg <name>|grey <colour>|fit fill|letterbox|text <size|auto>|box <30-100>|up <n>|bar ...|taskbar ...|title ...|code ...]": the Amadeus screen
    if (words.Length > 0 && (words[0].Equals("full", StringComparison.OrdinalIgnoreCase) || words[0].Equals("fullscreen", StringComparison.OrdinalIgnoreCase)))
    {
        WriteColored($"\n[SPRITE] {FullScreenCommand(sprite, words.Skip(1).ToArray())}\n", ConsoleColor.DarkGray);
        return;
    }

    // "/sprite menu [strip|list]": the game's icon strip, or icons with their names (no word = switch)
    if (words.Length > 0 && words[0].Equals("menu", StringComparison.OrdinalIgnoreCase))
    {
        string style = words.Length > 1 ? words[1].ToLowerInvariant() : sprite.MenuStyle == "list" ? "strip" : "list";
        if (style is not ("strip" or "list"))
        {
            WriteColored("\n[SPRITE] Usage: /sprite menu [strip|list]\n", ConsoleColor.DarkGray);
            return;
        }
        sprite.SetMenuStyle(style);
        WriteColored(style == "strip"
            ? "\n[SPRITE] Right-click now shows the game's icon strip (Up/Down to choose, Enter to open, Backspace to close).\n"
            : "\n[SPRITE] Right-click now shows the icons with their names.\n", ConsoleColor.DarkGray);
        return;
    }

    string message;
    switch (arg.ToLowerInvariant())
    {
        case "":
            bool show = !sprite.IsVisible;
            sprite.SetVisible(show);
            message = show ? "Showing Kurisu." : "Hiding Kurisu. Type /sprite show to bring her back.";
            break;
        case "show": sprite.SetVisible(true); message = "Showing Kurisu."; break;
        case "hide": sprite.SetVisible(false); message = "Hiding Kurisu. Type /sprite show to bring her back."; break;
        case "near": sprite.SetDistance("L"); message = "Close up."; break;
        case "mid": sprite.SetDistance("M"); message = "Waist up."; break;
        case "far": sprite.SetDistance("S"); message = "Full body."; break;
        case "top":
            bool onTop = !sprite.AlwaysOnTop;
            sprite.SetAlwaysOnTop(onTop);
            message = onTop ? "She now stays on top of other windows." : "She no longer stays on top.";
            break;
        case "textbox":
            bool box = !sprite.TextboxEnabled;
            sprite.SetTextboxEnabled(box);
            message = box ? "Textbox on." : "Textbox off (her lines are still here in the console).";
            break;
        case "input":
            bool typeThere = !sprite.InputInWindow;
            sprite.SetInputInWindow(typeThere);
            message = typeThere ? "You can type to her in her window now (and here)." : "Typing in her window is off. Type here in the console.";
            break;
        case "config":
            sprite.OpenConfigScreen();
            message = "Opening CONFIG (also on her right-click menu). Arrow keys and Enter change it, Del restores the defaults, Backspace closes it.";
            break;
        case "backlog":
        case "log":
            sprite.OpenBacklogScreen();
            message = "Opening the BACKLOG (also on her right-click menu). Arrow keys, Q / E or the mouse wheel scroll it, Backspace closes it.";
            break;
        case "actions":
            bool acts = !sprite.ShowActions;
            sprite.SetShowActions(acts);
            message = acts
                ? "Her actions now appear in the textbox after her lines, dimmed, with her mouth closed."
                : "Her actions are no longer shown in the textbox (they're still here in the console).";
            break;
        default:
            message = "Usage: /sprite [show|hide|near|mid|far|top|textbox|input|actions|config|backlog|lower <0-50>|menu strip|menu list|live2d|full]. Drag her with the mouse, Ctrl + wheel to resize, Shift + wheel to move her down or up, right-click for the game menu, F11 for full screen.";
            break;
    }
    WriteColored($"\n[SPRITE] {message}\n", ConsoleColor.DarkGray);
}

// "/sprite full ...": full screen on the game's Amadeus screen (F11 or Alt+Enter on her, or right-click > FULL SCREEN)
static string FullScreenCommand(SpriteStage sprite, string[] words)
{
    string sub = words.Length > 0 ? words[0].ToLowerInvariant() : "";
    string rest = string.Join(' ', words.Skip(1)).Trim();
    const string usage = "Usage: /sprite full [on|off|bg window|grey|plain|<picture>|<colour>|grey <colour>|fit fill|letterbox|text <10-72|auto>|box <30-100>|up <-20 to 50>|up bottom|bar on|off|bar <colour>|taskbar show|hide|title <text>|title default|code on|off|code <20-300>]";
    switch (sub)
    {
        case "":
            bool on = !sprite.IsFullScreen;
            sprite.ToggleFullScreenNow();   // Like F11: for now
            return on ? "Full screen. F11 or Alt+Enter on her switches back; F9 changes the background."
                : sprite.StartsFullScreen ? "Her window on the desktop, for now (she still starts full screen; /sprite full off changes that)."
                : "Back to her window on the desktop.";
        case "on":
            sprite.SetFullScreen(true);
            return "Full screen, and she starts full screen from now on. F11 or Alt+Enter on her switches for the moment; F9 changes the background.";
        case "off":
            sprite.SetFullScreen(false);
            return "Her window on the desktop, and she starts there from now on (/sprite full on undoes it).";
        case "bg" or "background" when rest.Length > 0:
            if (sprite.CheckBackground(rest) is { } problem) return problem;
            sprite.SetFullScreenBackground(rest);
            return $"Full-screen background: {rest}.";
        case "grey" or "gray" or "color" or "colour":
            sprite.SetFullScreenBackground("grey");
            if (rest.Length > 0) sprite.SetWindowColor(rest);
            return rest.Length > 0
                ? $"The bezel with {rest} inside it. /sprite full bg window brings back the grid and binary code."
                : "The bezel with grey inside. /sprite full grey <colour> changes the grey (e.g. #6E7077, #4A4C52, gray); /sprite full bg window brings back the grid.";
        case "fit" when rest.ToLowerInvariant() is "fill" or "letterbox":
            bool letterbox = rest.Equals("letterbox", StringComparison.OrdinalIgnoreCase);
            sprite.SetFullScreenFit(letterbox);
            return letterbox ? "The background keeps the game's 16:9 shape, with black bars." : "The background fills the whole screen.";
        case "text" when rest.Equals("auto", StringComparison.OrdinalIgnoreCase) || double.TryParse(rest, out _):
            double size = rest.Equals("auto", StringComparison.OrdinalIgnoreCase) ? 0 : Math.Clamp(double.Parse(rest), 10, 72);
            sprite.SetFullScreenTextSize(size);
            return size > 0 ? $"Full-screen text size: {size:0}." : "Full-screen text: the game's size for this screen.";
        case "box" when int.TryParse(rest, out int percent):
            sprite.SetFullScreenTextboxWidth(Math.Clamp(percent, 30, 100));
            return $"The full-screen textbox is {Math.Clamp(percent, 30, 100)}% of the screen wide.";
        case "up" when rest.Equals("bottom", StringComparison.OrdinalIgnoreCase):
            sprite.SetFullScreenTextboxUp(FullScreenSettings.MinTextboxUpPercent);
            return "The full-screen textbox is at the very bottom of the screen. /sprite full up 0 puts it back in its usual place.";
        case "up" when rest.Length == 0 || int.TryParse(rest, out _):
            int up = rest.Length == 0 ? 0 : Math.Clamp(int.Parse(rest), FullScreenSettings.MinTextboxUpPercent, FullScreenSettings.MaxTextboxUpPercent);
            sprite.SetFullScreenTextboxUp(up);
            return (up switch
            {
                0 => "The full-screen textbox is in its usual place, a little above the bottom (on the bezel's edge when there's a bezel).",
                > 0 => $"The full-screen textbox is {up}% of the screen higher than its usual place.",
                _ => $"The full-screen textbox is {-up}% of the screen lower than its usual place (never lower than the bottom of the screen)."
            }) + " Ctrl + Shift + mouse wheel on her moves it too.";
        case "bar" or "titlebar" when rest.ToLowerInvariant() is "on" or "off":
            bool barOn = rest.Equals("on", StringComparison.OrdinalIgnoreCase);
            sprite.SetFullScreenTitleBar(barOn);
            return barOn
                ? "Full screen has its grey title bar, with the taskbar in view, like a maximized window."
                : "Full screen without the title bar: the Amadeus screen covers the whole screen, taskbar too (/sprite full bar on brings the bar back).";
        case "bar" or "titlebar" when rest.Length > 0:
            if (!Backgrounds.TryColour(rest, out _)) return $"\"{rest}\" isn't a colour. Try #606268, #4A4C52, gray or dimgray.";
            sprite.SetTitleBarColor(rest);
            return $"Title bar colour: {rest} (/sprite full bar {FullScreenSettings.DefaultTitleBarColor} is the first grey).";
        case "taskbar" when rest.ToLowerInvariant() is "show" or "hide" or "on" or "off":
            bool showTaskbar = rest.ToLowerInvariant() is "show" or "on";
            sprite.SetFullScreenTaskbar(showTaskbar);
            return showTaskbar ? "The taskbar stays in view under full screen, like under a maximized window."
                : "Full screen covers the taskbar too (/sprite full taskbar show brings it back).";
        case "code" or "binary" when rest.ToLowerInvariant() is "on" or "off":
            bool codeOn = rest.Equals("on", StringComparison.OrdinalIgnoreCase);
            sprite.SetLiveCode(codeOn);
            return codeOn
                ? "The live binary code runs behind her: what you say types into the left column, what she says into the right one (fast while she thinks)." + sprite.LiveCodeNote()
                : "No live binary code behind her (/sprite full code on brings it back).";
        case "code" or "binary" when int.TryParse(rest.TrimEnd('%'), out int codePercent):
            codePercent = Math.Clamp(codePercent, FullScreenSettings.MinLiveCodeBrightness, FullScreenSettings.MaxLiveCodeBrightness);
            sprite.SetLiveCode(null, codePercent);
            return $"Live code brightness: {codePercent}% (100 is like the game's binary; /sprite full code off hides it)." + sprite.LiveCodeNote();
        case "title":
            bool defaultTitle = rest.Length == 0 || rest.Equals("default", StringComparison.OrdinalIgnoreCase);
            sprite.SetFullScreenTitle(defaultTitle ? "" : rest);
            return defaultTitle ? "The title bar shows the window's own title (Amadeus [Kurisu])." : $"Title in the middle of the bar: {rest}.";
        default:
            return $"{sprite.FullScreenStatus()} {usage}";
    }
}

// "/login [on|off|reset|user <name>]": the Amadeus login screen before she wakes up
static void HandleLoginCommand(SpriteStage? sprite, string arg)
{
    if (sprite is null)
    {
        WriteColored("\n[LOGIN] The login screen is part of her window, which is off.\n", ConsoleColor.DarkGray);
        return;
    }

    string[] words = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    string sub = words.Length > 0 ? words[0].ToLowerInvariant() : "";
    string message;
    switch (sub)
    {
        case "on":
            sprite.SetLoginEnabled(true);
            message = "The Amadeus login screen shows when she starts.";
            break;
        case "off":
            sprite.SetLoginEnabled(false);
            message = "No login screen from the next start (your user ID and password are kept for /login on).";
            break;
        case "reset":
            sprite.ResetLoginPassword();
            message = "Password forgotten. The next login chooses a new user ID and password (empty = none).";
            break;
        case "user" when words.Length > 1:
            string user = string.Join(' ', words.Skip(1));
            sprite.SetLoginUser(user);
            message = $"User ID: {user}.";
            break;
        default:
            message = sprite.LoginStatus() + " Usage: /login [on|off|reset|user <name>]. " +
                      "It's a front door, not a safe: her memory files aren't encrypted.";
            break;
    }
    WriteColored($"\n[LOGIN] {message}\n", ConsoleColor.DarkGray);
}

static void PrintWindowOpen(SpriteStage sprite) =>
    WriteColored(sprite.InputInWindow
        ? "Kurisu's window is open. Type to her there or here (/sprite for options, F11 on her switches full screen).\n"
        : "Kurisu's window is open (/sprite for options, F11 on her switches full screen).\n", ConsoleColor.DarkGray);

// Reads the console on a background thread. When the console has no input (closed, or VS Code's Debug Console),
// the app keeps running if her window's input line can still be used; otherwise it ends.
static void StartConsoleReader(ChannelWriter<UserLine> writer, Func<bool> windowCanType)
{
    var thread = new Thread(() =>
    {
        try
        {
            while (true)
            {
                string? line = Console.ReadLine();
                if (line is null) break;
                writer.TryWrite(new UserLine(line, FromWindow: false));
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            // No usable console input
        }

        if (!windowCanType()) writer.TryComplete();
    })
    {
        IsBackground = true,   // Never keeps the app open on exit
        Name = "Console input"
    };
    thread.Start();
}

static void PrintBanner(AmadeusCore core, string memoryLine)
{
    WriteColored("============================================================\n", ConsoleColor.DarkRed);
    WriteColored("  VIKTOR CHONDRIA UNIVERSITY // AMADEUS SYSTEM [STANDALONE] \n", ConsoleColor.Red);
    WriteColored("  Subject: Makise Kurisu   |   Core: 3-Tier Vector Memory   \n", ConsoleColor.DarkYellow);
    WriteColored("============================================================\n", ConsoleColor.DarkRed);
    WriteColored($"Data Directory : {core.DataDir}\n", ConsoleColor.DarkGray);
    WriteColored($"Provider Mode  : {core.Config.ProviderMode}\n", ConsoleColor.DarkGray);
    WriteColored($"Memories       : {memoryLine}\n", ConsoleColor.DarkGray);
    WriteColored("New: she starts full screen on the Amadeus screen (F11 or Alt+Enter on her switches to her desktop window; F9 = next background) and the Amadeus login screen (/login).\n", ConsoleColor.DarkGray);
}

// What her voice says for one of her lines: jp_text with her [sigh] / [nv] sound cues still in it
static string Voiced(AmadeusReply line) => line.JpVoice.Length > 0 ? line.JpVoice : line.JpText;

static void TryConsole(Action action)
{
    try { action(); }
    catch (Exception ex) when (ex is IOException or PlatformNotSupportedException or InvalidOperationException)
    {
        // Cosmetic only: keep running without it
    }
}

static void WriteColored(string text, ConsoleColor color)
{
    var prev = Console.ForegroundColor;
    Console.ForegroundColor = color;
    Console.Write(text);
    Console.ForegroundColor = prev;
}

// One line from the user, typed in the console or in her window, or said aloud (her ears)
record UserLine(string Text, bool FromWindow, bool Spoken = false);
