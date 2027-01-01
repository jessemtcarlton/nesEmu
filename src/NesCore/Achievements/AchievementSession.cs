using System.Collections.Concurrent;
using System.Diagnostics;
using NesCore.Achievements.Rcheevos;
using NesCore.Systems;
using static NesCore.Achievements.Rcheevos.rc;

namespace NesCore.Achievements;

public enum RaNotificationKind { Info, Error, GameLoaded, Unlocked, Mastered, Progress, LeaderboardStarted, LeaderboardFailed, LeaderboardSubmitted }

/// <summary>Something the frontend should show briefly (OSD popup / toast).</summary>
public sealed record RaNotification(RaNotificationKind Kind, string Title, string Text, string? BadgeUrl = null)
{
    /// <summary>The RetroAchievements page this is about (achievement, game or leaderboard; always an <see cref="RaLinks"/> form), or null.</summary>
    public string? Link { get; init; }
    /// <summary>An unlock, mastery or leaderboard entry earned in hardcore mode.</summary>
    public bool Hardcore { get; init; }
}

public sealed class RaAchievementView
{
    public required RaAchievementInfo Info { get; init; }
    public bool UnlockedSoftcore { get; init; }
    public bool UnlockedHardcore { get; init; }
    /// <summary>Unlocked in the mode being played (hardcore needs a hardcore unlock).</summary>
    public bool Unlocked { get; init; }
    /// <summary>The definition could not be parsed or reads outside NES memory.</summary>
    public bool Unsupported { get; init; }
    /// <summary>"3/10" or "30%" for measured achievements in progress, else "".</summary>
    public string Progress { get; init; } = "";
}

public sealed class RaLeaderboardView
{
    public required RaLeaderboardInfo Info { get; init; }
    /// <summary>Formatted current value while an attempt is running, else null.</summary>
    public string? Tracker { get; init; }
    public bool Unsupported { get; init; }
}

/// <summary>
/// RetroAchievements for one emulator instance: login, loading the set for the running ROM, evaluating it once per
/// emulated frame (<see cref="DoFrame"/>, real frames only - never run-ahead or rewind replays) and reporting unlocks,
/// leaderboard entries and rich presence, with an offline queue. Frontends gate their features on <see cref="HardcoreActive"/>.
/// Thread model: <see cref="DoFrame"/>, <see cref="Reset"/> and <see cref="OnStateLoaded"/> come from the emulation thread;
/// the rest from any thread. Network work runs on the thread pool.
/// </summary>
public sealed class AchievementSession : IDisposable
{
    readonly RaApi _api;
    readonly RaSubmitQueue _queue;
    readonly object _lock = new();
    readonly ConcurrentQueue<RaNotification> _notes = new();
    readonly CancellationTokenSource _cts = new();
    readonly SemaphoreSlim _queueSignal = new(0);
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly rc_read_memory_func_t _read = (address, buffer, n, ud) => ReadMemory((MemorySpace)ud, address, buffer, n);
    readonly rc_runtime_event_handler_t _onEvent;
    readonly List<rc_runtime_event_t> _events = new();

    // login
    public string? User { get; private set; }
    public string? Token { get; private set; }
    public int Score { get; private set; }
    public int SoftcoreScore { get; private set; }
    public bool IsLoggedIn => Token != null;
    /// <summary>The logged-in user's picture on media.retroachievements.org (built from the name, see <see cref="RaLinks.UserPic"/>).</summary>
    public string? AvatarUrl => RaLinks.UserPic(User);
    /// <summary>The logged-in user's profile page.</summary>
    public string? ProfileUrl => RaLinks.User(User);

    bool _hardcoreEnabled;
    // game
    int _generation;
    bool _loading;
    /// <summary>The system of the game being loaded or played (guarded by _lock).</summary>
    ConsoleSystem _system;
    string _hash = "";
    RaGameData? _game;
    RaSessionInfo _unlocks = new();
    rc_runtime_t? _runtime;
    bool _runtimeHardcore;
    readonly HashSet<uint> _unsupported = new();
    readonly Dictionary<uint, int> _trackers = new();
    string _richPresence = "";
    double _nextPing, _nextRichPresence;
    Task _queueTask;

    /// <summary>Raised (from any thread) when the achievement list, login or game changes.</summary>
    public event Action? Changed;
    /// <summary>Raised when hardcore was switched on during a game: the frontend must hard-reset the console.</summary>
    public event Action? ResetRequired;
    /// <summary>Raised (from any thread) after a logout, by the user or because the server refused the token: the front end
    /// removes the stored token. The argument is the user who was logged in.</summary>
    public event Action<string?>? LoggedOut;

    public AchievementSession(RaApi api, string? queuePath)
    {
        _api = api;
        _queue = new RaSubmitQueue(queuePath);
        _onEvent = (in rc_runtime_event_t e) => _events.Add(e);
        _queueTask = Task.Run(QueueLoop);
    }

    public void Dispose()
    {
        _cts.Cancel();
        _queueSignal.Release();
        try { _queueTask.Wait(1000); }
        catch (AggregateException) { } // the queue loop ended with an error or was cancelled: nothing more to do
        _api.Dispose();
        // a request still in flight may touch these after a timed-out wait; only release them when the loop is really over
        if (_queueTask.IsCompleted) { _queueSignal.Dispose(); _cts.Dispose(); }
    }

    public bool TryDequeueNotification(out RaNotification note) => _notes.TryDequeue(out note!);
    void Notify(RaNotificationKind kind, string title, string text, string? badge = null, string? link = null, bool hardcore = false) =>
        _notes.Enqueue(new(kind, title, text, badge) { Link = link, Hardcore = hardcore });
    void RaiseChanged() { try { Changed?.Invoke(); } catch { } }

    // ------------------------------------------------------------------ hardcore

    /// <summary>The user's hardcore setting.</summary>
    public bool HardcoreEnabled
    {
        get => _hardcoreEnabled;
        set
        {
            bool needReset;
            lock (_lock)
            {
                if (_hardcoreEnabled == value) return;
                _hardcoreEnabled = value;
                needReset = value && _game != null && _game.GameId != 0;
                if (_runtime != null) RebuildRuntimeLocked();
            }
            if (value && needReset) ResetRequired?.Invoke();
            RaiseChanged();
        }
    }

    /// <summary>True while hardcore rules apply: hardcore on, logged in and a game with achievements is loaded (or
    /// loading). Frontends then refuse state loads, rewind, cheats, slow motion, frame advance, movie/TAS playback,
    /// Lua memory writes and memory editing.</summary>
    public bool HardcoreActive
    {
        get { lock (_lock) return _hardcoreEnabled && Token != null && (_loading || (_game != null && _game.GameId != 0)); }
    }

    /// <summary>Hardcore-blocked features call this to tell the user why nothing happened.</summary>
    public void NotifyBlocked(string feature) => Notify(RaNotificationKind.Info, "Hardcore mode", feature + " is disabled in hardcore mode");

    // ------------------------------------------------------------------ login

    public async Task<RaLoginResult> LoginAsync(string user, string password)
    {
        var r = await _api.LoginWithPasswordAsync(user, password, _cts.Token).ConfigureAwait(false);
        SetLogin(r);
        return r;
    }

    public async Task<RaLoginResult> LoginWithTokenAsync(string user, string token)
    {
        var r = await _api.LoginWithTokenAsync(user, token, _cts.Token).ConfigureAwait(false);
        SetLogin(r);
        return r;
    }

    void SetLogin(RaLoginResult r)
    {
        lock (_lock) { User = r.User; Token = r.Token; Score = r.Score; SoftcoreScore = r.SoftcoreScore; }
        Notify(RaNotificationKind.Info, "RetroAchievements", $"Logged in as {r.User} ({r.Score} points)");
        _queueSignal.Release();
        RaiseChanged();
    }

    /// <summary>Forgets the token and ends the game's achievements (nothing is evaluated or submitted afterwards). Unlocks
    /// still queued stay on disk under the user who earned them and are sent the next time that user logs in; they are never
    /// sent with another user's token. Logging in again (or as someone else) needs a new <see cref="LoadGameAsync(byte[], ConsoleSystem)"/>.</summary>
    public void Logout()
    {
        string? was;
        lock (_lock)
        {
            was = User;
            if (Token == null && was == null) return;
            User = Token = null;
            Score = SoftcoreScore = 0;
            UnloadLocked();
        }
        try { LoggedOut?.Invoke(was); } catch { /* a front end's handler must not break the session */ }
        RaiseChanged();
    }

    // ------------------------------------------------------------------ game

    public string GameTitle { get { lock (_lock) return _game?.Title ?? ""; } }
    public uint GameId { get { lock (_lock) return _game?.GameId ?? 0; } }
    public string RomHash { get { lock (_lock) return _hash; } }
    public string RichPresence { get { lock (_lock) return _richPresence; } }
    /// <summary>Unlocks and leaderboard entries of the logged-in user still waiting to reach the server.</summary>
    public int PendingSubmissions => User is { } u ? _queue.CountFor(u) : 0;
    /// <summary>Queued entries of every user (other users' wait until they log in again).</summary>
    public int PendingSubmissionsAllUsers => _queue.Count;

    /// <summary>RetroAchievements console ids (rcheevos' RC_CONSOLE_* numbers) of the systems BeamRacer runs.</summary>
    public static uint ConsoleId(ConsoleSystem system) => BuiltInConsoleId(system)
        ?? (Platforms.Find(system)?.Info?.Achievements is { } ra ? (uint)ra.ConsoleId : RC_CONSOLE_NINTENDO);

    /// <summary>The console id of a system BeamRacer itself runs, or null for one it doesn't (a plugin platform declares its
    /// own).</summary>
    static uint? BuiltInConsoleId(ConsoleSystem system) => system switch
    {
        ConsoleSystem.Nes => RC_CONSOLE_NINTENDO,
        ConsoleSystem.GameBoy => 4,
        ConsoleSystem.GameBoyColor => 6,
        ConsoleSystem.SuperNes => 3,
        ConsoleSystem.GameBoyAdvance => 5,
        ConsoleSystem.MasterSystem => 11,
        ConsoleSystem.GameGear => 15,
        ConsoleSystem.Sg1000 => 33,
        ConsoleSystem.VirtualBoy => 28,
        ConsoleSystem.PokemonMini => 24,
        ConsoleSystem.MegaDrive => 1,
        ConsoleSystem.Sega32X => 10,
        ConsoleSystem.SegaCd => 9,
        ConsoleSystem.PcEngine or ConsoleSystem.SuperGrafx => 8,
        ConsoleSystem.PcEngineCd => 76,
        ConsoleSystem.Commodore64 => 30,
        ConsoleSystem.Vic20 => 34,
        ConsoleSystem.Msx or ConsoleSystem.Msx2 => 29,
        ConsoleSystem.FmTowns => 58,
        _ => null,
    };

    /// <summary>RetroAchievements has achievement sets for <paramref name="system"/>'s games. The Game &amp; Watch has none: rcheevos
    /// names a console id for it (60) but docs.retroachievements.org lists no emulator support and no game hash method for it
    /// ("Emulator Support and Issues", "Game Identification"). The FM Towns likewise: rcheevos names console 58 (rc_consoles.h)
    /// but "Game Identification" gives no hash method for its discs or floppies. The Atari 400/800/XL/XE are left out
    /// too: no console id for them was verified in rcheevos. PC Engine CD discs have no hash method here yet (<see cref="GameHash"/>
    /// would fall back to the NES one), nor PlayStation discs (their hash, of the boot program named by SYSTEM.CNF, is Ps1Core's Ps1Disc.AchievementsHash; the
    /// achievements memory map RetroAchievements reads them by is not yet verified, so they stay off), nor the Saturn (its disc hash and memory map are not verified here), nor the Nintendo 64 (its hash and the RDRAM map RetroAchievements reads are not verified against public documentation here). A platform BeamRacer does not run itself is supported only when it declares an
    /// achievements console id (otherwise its games would be looked up as NES games).</summary>
    public static bool SupportsSystem(ConsoleSystem system) =>
        system is not (ConsoleSystem.GameAndWatch or ConsoleSystem.FmTowns or ConsoleSystem.Atari8Bit or ConsoleSystem.PcEngineCd or ConsoleSystem.PlayStation or ConsoleSystem.Saturn or ConsoleSystem.Nintendo64)
        && (BuiltInConsoleId(system) != null || Platforms.Find(system)?.Info?.Achievements != null);

    /// <summary>The game hash RetroAchievements identifies a ROM by: NES and FDS images without their 16-byte header
    /// (rc_hash_nes); Game Boy, Game Boy Color, Game Boy Advance, SG-1000, Master System, Game Gear, Virtual Boy and Pokémon Mini the MD5 of the whole ROM file; Super NES the MD5 of the file
    /// without its first 512 bytes when its size is 512 more than a multiple of 8 KiB (a copier header), else of the whole file
    /// (docs.retroachievements.org, "Game Identification"); the Mega Drive the MD5 of the ROM as the 68000 sees it (an .smd dump
    /// de-interleaved and without its header: the hosts pass that image); the 32X the MD5 of the whole file (rc_hash.c); the Sega CD the MD5 of the first 512 bytes of the first data sector; PC Engine and SuperGrafx HuCards the MD5 of the file without its first 512 bytes
    /// when its size is 512 more than a multiple of 128 KiB (a copier header), else of the whole file.</summary>
    public static string GameHash(byte[] romFile, ConsoleSystem system)
    {
        ArgumentNullException.ThrowIfNull(romFile);
        return system switch
        {
            ConsoleSystem.GameBoy or ConsoleSystem.GameBoyColor or ConsoleSystem.GameBoyAdvance
                or ConsoleSystem.Sg1000 or ConsoleSystem.MasterSystem or ConsoleSystem.GameGear or ConsoleSystem.MegaDrive or ConsoleSystem.Sega32X
                or ConsoleSystem.VirtualBoy or ConsoleSystem.PokemonMini
                or ConsoleSystem.Commodore64 or ConsoleSystem.Vic20 => rc_hash_buffer(romFile), // the whole file (rcheevos hashes C64 disks so)
            // the Sega CD: the first 512 bytes of the first data track's first sector (the hosts pass the disc's identity, which holds it)
            ConsoleSystem.SegaCd => rc_hash_buffer(Media.CdImage.IsIdentity(romFile) ? Media.CdImage.BootSector(romFile)[..512] : (ReadOnlySpan<byte>)romFile.AsSpan(0, Math.Min(512, romFile.Length))),
            ConsoleSystem.Msx or ConsoleSystem.Msx2 => rc_hash_buffer(romFile), // the whole file ("MSX / MSX2 uses the MD5 checksums of each disk"; cartridges likewise, unverified)
            ConsoleSystem.SuperNes => rc_hash_buffer(romFile.Length % 8192 == 512 ? romFile.AsSpan(512) : romFile),
            ConsoleSystem.PcEngine or ConsoleSystem.SuperGrafx => rc_hash_buffer(romFile.Length % 0x20000 == 512 ? romFile.AsSpan(512) : romFile),
            _ when Platforms.Find(system) is { Info: not null } p => rc_hash_buffer(romFile.AsSpan(Platforms.ContentHeaderLength(p, romFile))), // a plugin platform: rcheevos' whole-file hash (less a dump header)
            _ => rc_hash_nes(romFile),
        };
    }

    /// <summary>Size of the RetroAchievements memory map of a system (the core's <see cref="MemoryKind.Achievements"/> space).</summary>
    public static uint MemoryMapSize(ConsoleSystem system) => system switch
    {
        ConsoleSystem.GameBoy => 0x10000,
        ConsoleSystem.GameBoyColor => 0x16000,
        ConsoleSystem.SuperNes => 0x40000, // work RAM at 0, cartridge RAM at $20000 (up to 128 KiB)
        ConsoleSystem.GameBoyAdvance => 0x58000, // IWRAM at 0, EWRAM at $8000, save memory at $48000 (64 KiB)
        ConsoleSystem.MasterSystem or ConsoleSystem.GameGear => 0xA000, // system RAM at 0, cartridge RAM at $2000 (32 KiB)
        ConsoleSystem.Sg1000 => 0x6000, // RAM at 0, expansion RAM at $400, $2000 and $4000
        // WRAM (64 KiB) at 0, game pak RAM (8 KiB) at $10000: the VbCore "achievements" space. Not verified against
        // RetroAchievements' documentation (its pages do not describe the Virtual Boy's memory map)
        ConsoleSystem.VirtualBoy => 0x12000,
        // the CPU's first 8 KiB as rcheevos maps them (consoleinfo.c: "BIOS RAM" 0-$FFF, "System RAM" $1000-$1FFF): the BIOS at
        // 0, the 4 KiB RAM at $1000, each at its own CPU address (the PmCore "achievements" space)
        ConsoleSystem.PokemonMini => 0x2000,
        ConsoleSystem.MegaDrive => 0x20000, // 68000 RAM at 0 (bytes of each word swapped), save RAM at $10000
        ConsoleSystem.Sega32X => 0x50000, // 68000 RAM at 0, the 32X's SDRAM at $10000 (both with the bytes of each word swapped)
        ConsoleSystem.SegaCd => 0xB0000, // 68000 RAM at 0, program RAM at $10000, Word RAM's first 128 KiB at $90000 (rcheevos consoleinfo.c)
        ConsoleSystem.PcEngine or ConsoleSystem.SuperGrafx or ConsoleSystem.PcEngineCd => 0x42800, // work RAM at 0, CD RAM at $2000, Super System Card RAM at $12000, backup RAM at $42000
        ConsoleSystem.Commodore64 or ConsoleSystem.Vic20 => 0x10000, // the 64 KB of RAM (under the ROMs and I/O)
        ConsoleSystem.Msx or ConsoleSystem.Msx2 => 0x10000, // the 64 KB of RAM as the CPU sees it with all RAM selected (unverified: RA's docs do not describe the map)
        _ when Platforms.IsPlugin(system) => uint.MaxValue, // a plugin platform: its core's achievements space decides (reads past it give 0)
        _ => RaNesMemory.Size,
    };

    /// <summary>Starts loading the achievement set for a NES ROM image (the file as loaded, header included). Returns at once.</summary>
    public Task LoadGameAsync(byte[] romFile) => LoadGameAsync(romFile, ConsoleSystem.Nes);

    /// <summary>Starts loading the achievement set for a ROM image of <paramref name="system"/> (the file as loaded, unzipped and
    /// patched). Returns at once.</summary>
    public Task LoadGameAsync(byte[] romFile, ConsoleSystem system)
    {
        if (!SupportsSystem(system))
        {
            bool loggedIn;
            lock (_lock) { UnloadLocked(); _system = system; loggedIn = Token != null; }
            RaiseChanged();
            if (loggedIn) Notify(RaNotificationKind.Info, "RetroAchievements", $"Achievements aren't available for {ConsoleSystems.Name(system)} games");
            return Task.CompletedTask;
        }
        string hash = GameHash(romFile, system);
        int gen;
        string? user, token;
        bool hardcore;
        lock (_lock)
        {
            UnloadLocked();
            gen = ++_generation;
            _hash = hash;
            _system = system;
            user = User; token = Token; hardcore = _hardcoreEnabled;
            _loading = token != null;
        }
        RaiseChanged();
        if (user == null || token == null) return Task.CompletedTask;
        if (Platforms.Find(system) is { IsBuiltIn: false, Info.Achievements: null })
        {
            lock (_lock) if (gen == _generation) _loading = false; // a plugin platform without RetroAchievements: nothing to look up
            RaiseChanged();
            return Task.CompletedTask;
        }
        return Task.Run(() => LoadGameCoreAsync(gen, user, token, hash, hardcore));
    }

    async Task LoadGameCoreAsync(int gen, string user, string token, string hash, bool hardcore)
    {
        try
        {
            var game = await _api.GetGameDataAsync(user, token, hash, _cts.Token).ConfigureAwait(false);
            if (game.GameId == 0)
            {
                lock (_lock) { if (gen != _generation) return; _loading = false; _game = game; }
                Notify(RaNotificationKind.Info, "RetroAchievements", "This ROM has no achievements (unrecognised hash " + hash + ")");
                RaiseChanged();
                return;
            }
            var session = await _api.StartSessionAsync(user, token, game.GameId, hardcore, hash, _cts.Token).ConfigureAwait(false);
            string title;
            int total, have, points;
            bool hc;
            lock (_lock)
            {
                if (gen != _generation) return;
                _loading = false;
                _game = game;
                _unlocks = session;
                RebuildRuntimeLocked();
                _nextPing = _clock.Elapsed.TotalSeconds + 30;
                hc = _runtimeHardcore;
                var core = game.Achievements.Where(a => a.Flags == 3).ToList();
                total = core.Count;
                have = core.Count(a => IsUnlockedLocked(a.Id));
                points = core.Sum(a => a.Points);
                title = game.Title;
            }
            Notify(RaNotificationKind.GameLoaded, title,
                $"{have} of {total} achievements unlocked ({points} points) - {(hc ? "HARDCORE mode" : "softcore mode")}",
                game.ImageIconUrl.Length > 0 ? game.ImageIconUrl : null, RaLinks.Game(game.GameId), hc);
        }
        catch (RaApiException e)
        {
            lock (_lock) { if (gen != _generation) return; _loading = false; }
            Notify(RaNotificationKind.Error, "RetroAchievements", "Could not load achievements: " + e.Message);
            if (e.Code is "invalid_credentials" or "expired_token" or "access_denied") Logout();
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            lock (_lock) { if (gen != _generation) return; _loading = false; }
            Notify(RaNotificationKind.Error, "RetroAchievements", "Could not load achievements: " + e.Message);
        }
        RaiseChanged();
    }

    public void UnloadGame()
    {
        lock (_lock) UnloadLocked();
        RaiseChanged();
    }

    void UnloadLocked()
    {
        _generation++;
        _loading = false;
        _game = null;
        _runtime = null;
        _unlocks = new RaSessionInfo();
        _unsupported.Clear();
        _trackers.Clear();
        _richPresence = "";
        _hash = "";
    }

    bool IsUnlockedLocked(uint id) => _runtimeHardcore || _hardcoreEnabled
        ? _unlocks.HardcoreUnlocks.Contains(id)
        : _unlocks.Unlocks.Contains(id) || _unlocks.HardcoreUnlocks.Contains(id);

    /// <summary>(Re)creates the runtime for the current mode: locked core achievements, leaderboards (hardcore only, as
    /// rc_client does) and rich presence.</summary>
    void RebuildRuntimeLocked()
    {
        _runtime = null;
        _trackers.Clear();
        if (_game == null || _game.GameId == 0) return;
        var rt = new rc_runtime_t();
        _runtimeHardcore = _hardcoreEnabled;
        foreach (var a in _game.Achievements)
        {
            if (a.Flags != 3 || IsUnlockedLocked(a.Id)) continue;
            if (rc_runtime_activate_achievement(rt, a.Id, a.MemAddr) != RC_OK) _unsupported.Add(a.Id);
        }
        if (_runtimeHardcore)
        {
            foreach (var l in _game.Leaderboards)
                if (rc_runtime_activate_lboard(rt, l.Id, l.Mem) != RC_OK) _unsupported.Add(l.Id | 0x8000_0000);
        }
        if (_game.RichPresencePatch.Length > 0)
            rc_runtime_activate_richpresence(rt, _game.RichPresencePatch);

        // anything reading past the console's map can never work (rc_client_validate_addresses): $FFFF on the NES and Game Boy,
        // $15FFF on the Game Boy Color (work RAM banks 2-7 above $FFFF)
        uint size = MemoryMapSize(_system);
        rc_runtime_validate_addresses(rt, (in rc_runtime_event_t e) =>
        {
            if (e.type == RC_RUNTIME_EVENT_ACHIEVEMENT_DISABLED) _unsupported.Add(e.id);
            else if (e.type == RC_RUNTIME_EVENT_LBOARD_DISABLED) _unsupported.Add(e.id | 0x8000_0000);
        }, a => a < size);
        _runtime = rt;
    }

    // ------------------------------------------------------------------ per frame (emulation thread)

    /// <summary>rc_read_memory_func_t over a core's achievement memory map: reads up to <paramref name="numBytes"/> bytes; returns
    /// how many were in range.</summary>
    static uint ReadMemory(MemorySpace space, uint address, Span<byte> buffer, uint numBytes)
    {
        if (address >= (uint)space.Size) return 0;
        if (numBytes > (uint)space.Size - address) numBytes = (uint)space.Size - address;
        for (uint i = 0; i < numBytes; i++) buffer[(int)i] = space.Peek((int)(address + i));
        return numBytes;
    }

    /// <summary>Evaluates the achievement set against the frame just emulated, reading the core's
    /// <see cref="MemoryKind.Achievements"/> memory map. Call once per real frame only.</summary>
    public void DoFrame(IConsoleCore core)
    {
        ArgumentNullException.ThrowIfNull(core);
        if (core.FindMemory(MemoryKind.Achievements) is not { } memory) return; // a core without a RetroAchievements memory map
        string? pingRp = null, pingUser = null, pingToken = null;
        uint pingGame = 0;
        bool pingHardcore = false;
        string pingHash = "";
        lock (_lock)
        {
            var rt = _runtime;
            if (rt == null) return;
            _events.Clear();
            rc_runtime_do_frame(rt, _onEvent, _read, memory);
            foreach (var e in _events) HandleEventLocked(rt, e);

            double now = _clock.Elapsed.TotalSeconds;
            if (now >= _nextRichPresence)
            {
                _nextRichPresence = now + 1;
                _richPresence = rc_runtime_get_richpresence(rt, _read, memory);
            }
            if (now >= _nextPing && _game != null)
            {
                _nextPing = now + 120;
                pingRp = _richPresence; pingGame = _game.GameId; pingHardcore = _runtimeHardcore; pingHash = _hash;
                pingUser = User; pingToken = Token;
            }
        }
        if (pingRp != null && pingUser is { } u && pingToken is { } t)
            _ = Task.Run(async () =>
            {
                try { await _api.PingAsync(u, t, pingGame, pingRp, pingHardcore, pingHash, _cts.Token).ConfigureAwait(false); }
                catch { /* the next ping will do */ }
            });
    }

    void HandleEventLocked(rc_runtime_t rt, rc_runtime_event_t e)
    {
        var game = _game!;
        switch (e.type)
        {
            case RC_RUNTIME_EVENT_ACHIEVEMENT_TRIGGERED:
            {
                var a = game.Achievements.Find(x => x.Id == e.id);
                rc_runtime_deactivate_achievement(rt, e.id);
                if (a == null || IsUnlockedLocked(a.Id)) break;
                _unlocks.Unlocks.Add(a.Id);
                if (_runtimeHardcore) _unlocks.HardcoreUnlocks.Add(a.Id);
                if (User != null)
                {
                    _queue.Add(new RaPendingSubmit
                    {
                        Kind = "award", User = User, Id = a.Id, Hardcore = _runtimeHardcore, Hash = _hash, WhenUtc = DateTime.UtcNow, Title = a.Title,
                    });
                    _queueSignal.Release();
                }
                Notify(RaNotificationKind.Unlocked, "Achievement unlocked: " + a.Title, $"{a.Description} ({a.Points} points)", a.BadgeUrl,
                    RaLinks.Achievement(a.Id), _runtimeHardcore);
                var core = game.Achievements.Where(x => x.Flags == 3).ToList();
                if (core.Count > 0 && core.All(x => IsUnlockedLocked(x.Id)))
                    Notify(RaNotificationKind.Mastered, (_runtimeHardcore ? "Mastered " : "Completed ") + game.Title,
                        $"All {core.Count} achievements ({core.Sum(x => x.Points)} points)", game.ImageIconUrl.Length > 0 ? game.ImageIconUrl : null,
                        RaLinks.Game(game.GameId), _runtimeHardcore);
                ThreadPool.QueueUserWorkItem(_ => RaiseChanged());
                break;
            }
            case RC_RUNTIME_EVENT_ACHIEVEMENT_PROGRESS_UPDATED:
            {
                var a = game.Achievements.Find(x => x.Id == e.id);
                if (a != null)
                    Notify(RaNotificationKind.Progress, a.Title, rc_runtime_format_achievement_measured(rt, e.id), a.BadgeUrl);
                break;
            }
            case RC_RUNTIME_EVENT_ACHIEVEMENT_DISABLED:
                _unsupported.Add(e.id);
                break;
            case RC_RUNTIME_EVENT_LBOARD_DISABLED:
                _unsupported.Add(e.id | 0x8000_0000);
                _trackers.Remove(e.id);
                break;
            case RC_RUNTIME_EVENT_LBOARD_STARTED:
            {
                var l = game.Leaderboards.Find(x => x.Id == e.id);
                _trackers[e.id] = e.value;
                if (l != null && !l.Hidden) Notify(RaNotificationKind.LeaderboardStarted, "Leaderboard attempt started", l.Title + (l.Description.Length > 0 ? " - " + l.Description : ""));
                break;
            }
            case RC_RUNTIME_EVENT_LBOARD_UPDATED:
                _trackers[e.id] = e.value;
                break;
            case RC_RUNTIME_EVENT_LBOARD_CANCELED:
            {
                _trackers.Remove(e.id);
                var l = game.Leaderboards.Find(x => x.Id == e.id);
                if (l != null && !l.Hidden) Notify(RaNotificationKind.LeaderboardFailed, "Leaderboard attempt failed", l.Title);
                break;
            }
            case RC_RUNTIME_EVENT_LBOARD_TRIGGERED:
            {
                _trackers.Remove(e.id);
                var l = game.Leaderboards.Find(x => x.Id == e.id);
                if (l == null || !_runtimeHardcore) break;
                if (User != null)
                {
                    _queue.Add(new RaPendingSubmit
                    {
                        Kind = "lboard", User = User, Id = l.Id, Hardcore = true, Score = e.value, Hash = _hash, WhenUtc = DateTime.UtcNow, Title = l.Title,
                    });
                    _queueSignal.Release();
                }
                if (!l.Hidden)
                    Notify(RaNotificationKind.LeaderboardSubmitted, "Leaderboard: " + l.Title, "Submitted " + FormatLeaderboardValue(l, e.value),
                        game.ImageIconUrl.Length > 0 ? game.ImageIconUrl : null, RaLinks.Leaderboard(l.Id), true);
                break;
            }
        }
    }

    public static string FormatLeaderboardValue(RaLeaderboardInfo l, int value) => rc_format_value(value, rc_parse_format(l.Format));

    /// <summary>Console reset (power/reset): restart every hit count, as rc_client_reset does.</summary>
    public void Reset()
    {
        lock (_lock)
        {
            if (_runtime != null) rc_runtime_reset(_runtime);
            _trackers.Clear();
        }
    }

    /// <summary>A save state was loaded or the game rewound (softcore only; hardcore forbids both). Hit counts and
    /// deltas from the abandoned timeline are meaningless, so start over; already-unlocked achievements stay unlocked.</summary>
    public void OnStateLoaded() => Reset();

    // ------------------------------------------------------------------ UI snapshots

    public List<RaAchievementView> GetAchievements()
    {
        lock (_lock)
        {
            var list = new List<RaAchievementView>();
            if (_game == null) return list;
            foreach (var a in _game.Achievements)
            {
                if (a.Flags != 3) continue;
                list.Add(new RaAchievementView
                {
                    Info = a,
                    UnlockedSoftcore = _unlocks.Unlocks.Contains(a.Id) || _unlocks.HardcoreUnlocks.Contains(a.Id),
                    UnlockedHardcore = _unlocks.HardcoreUnlocks.Contains(a.Id),
                    Unlocked = IsUnlockedLocked(a.Id),
                    Unsupported = _unsupported.Contains(a.Id),
                    Progress = _runtime != null ? rc_runtime_format_achievement_measured(_runtime, a.Id) : "",
                });
            }
            return list;
        }
    }

    public List<RaLeaderboardView> GetLeaderboards()
    {
        lock (_lock)
        {
            var list = new List<RaLeaderboardView>();
            if (_game == null) return list;
            foreach (var l in _game.Leaderboards)
            {
                if (l.Hidden) continue;
                list.Add(new RaLeaderboardView
                {
                    Info = l,
                    Tracker = _trackers.TryGetValue(l.Id, out int v) ? FormatLeaderboardValue(l, v) : null,
                    Unsupported = _unsupported.Contains(l.Id | 0x8000_0000),
                });
            }
            return list;
        }
    }

    /// <summary>Running leaderboard attempts, formatted, for an on-screen tracker.</summary>
    public List<string> GetActiveTrackers()
    {
        lock (_lock)
        {
            var list = new List<string>();
            if (_game == null) return list;
            foreach (var (id, v) in _trackers)
                if (_game.Leaderboards.Find(x => x.Id == id) is { Hidden: false } l)
                    list.Add(FormatLeaderboardValue(l, v));
            return list;
        }
    }

    // ------------------------------------------------------------------ submission queue

    async Task QueueLoop()
    {
        double wait = 120, failBackoff = 0.5;
        while (!_cts.IsCancellationRequested)
        {
            try { await _queueSignal.WaitAsync(TimeSpan.FromSeconds(wait), _cts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }

            string? user, token;
            lock (_lock) { user = User; token = Token; }
            if (user == null || token == null) { wait = 120; continue; }

            bool retryLater = false;
            foreach (var item in _queue.Snapshot())
            {
                if (_cts.IsCancellationRequested) return;
                // logged out (or switched user) since the loop started: nothing more goes out with the old token
                lock (_lock) if (!string.Equals(Token, token, StringComparison.Ordinal) || !string.Equals(User, user, StringComparison.Ordinal)) break;
                if (!string.Equals(item.User, user, StringComparison.OrdinalIgnoreCase)) continue;
                // the first attempt goes out as a live unlock; retries (and entries from an earlier run) say how long ago it happened
                uint late = item.Attempts > 0 ? (uint)Math.Max(1, (DateTime.UtcNow - item.WhenUtc).TotalSeconds) : 0;
                item.Attempts++;
                try
                {
                    if (item.Kind == "lboard")
                        await _api.SubmitLeaderboardAsync(user, token, item.Id, item.Score, item.Hash, late, _cts.Token).ConfigureAwait(false);
                    else
                    {
                        var r = await _api.AwardAchievementAsync(user, token, item.Id, item.Hardcore, item.Hash, late, _cts.Token).ConfigureAwait(false);
                        if (!r.AlreadyUnlocked && r.Score > 0) lock (_lock) { Score = r.Score; SoftcoreScore = r.SoftcoreScore; }
                    }
                    _queue.Remove(item);
                    if (late > 0) Notify(RaNotificationKind.Info, "RetroAchievements", $"Submitted offline {(item.Kind == "lboard" ? "leaderboard entry" : "unlock")}: {item.Title}");
                }
                catch (RaApiException e) when (e.Retryable)
                {
                    retryLater = true;
                    break;
                }
                catch (RaApiException e)
                {
                    _queue.Remove(item);
                    Notify(RaNotificationKind.Error, "RetroAchievements", $"Server rejected {item.Title}: {e.Message}");
                    if (e.Code is "invalid_credentials" or "expired_token" or "access_denied") { Logout(); break; }
                }
                catch (OperationCanceledException) { return; }
            }
            // retry with exponential backoff (1 s doubling to 120 s); otherwise sleep until something is queued
            if (retryLater) wait = failBackoff = Math.Min(120, failBackoff * 2);
            else { failBackoff = 0.5; wait = 120; }
        }
    }
}
