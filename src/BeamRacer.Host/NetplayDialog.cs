using System.Globalization;
using NesCore;
using NesCore.Library;
using NesCore.NetplayContent;
using NesCore.Systems;

namespace NesEmu;

/// <summary>The netplay Host / Join dialog's model and texts, the statistics lines and the session speeds, shared by both desktop
/// apps (MainForm.Movie.cs, the cross-platform AppCommands.Netplay.cs).</summary>
public static class NetplayDialog
{
    public static readonly string[] PlayerChoices =
        ["2 players", "3 players (needs Four Score / multitap)", "4 players (needs Four Score / multitap)", "5 players (Super NES, PC Engine multitap)",
            "6 players (PlayStation multitaps)", "7 players (PlayStation multitaps)", "8 players (PlayStation multitaps)"];
    public static readonly string[] ModeChoices =
        [$"Rollback (up to {NetplaySession.DefaultMaxRollback} frames, recommended)", "Rollback, deep (up to 15 frames, slow PCs stutter)", "Delay-based lockstep (no rollback)"];
    public const string ShareText = "Send the game to players who don't have it. I have the right to share this file (e.g. homebrew or my own work).";

    public const string AddressTip = "The host's IP address, optionally with a port (host:port).";
    public const string PortTip = "The port players connect to (default 7845).";
    public const string PlayersTip = "Three or more players need a game that supports a Four Score or multitap.";
    public const string ModeTip = "Rollback hides lag by re-running frames; delay-based waits for every player's input.";
    public const string DelayTip = "Frames of delay before your input counts. Auto picks it from the ping.";
    public const string SpeedTip = "Every player runs at this speed (50-300%); below 100% is off in hardcore mode.";
    public const string ShareTip = "Offer the game to players who lack it; you confirm each time that you may share it.";
    public const string TurnAwayTip = "Free the places of players who joined but are not ready.";
    public const string SessionSpeedTip = "Every player runs at this speed (the music keeps its pitch). Only the host can change it.";
    public const string DatTip = "A folder of No-Intro .dat files: netplay names games by them. Read only.";
    public static string GoTip(bool host) => host ? "Start the session and wait for players." : "Connect to the host.";
    public static string CancelTip(bool host) => host ? "Stop waiting, or close the window." : "Stop connecting, or close the window.";

    /// <summary>The input delay choices: Auto, then 0 to <see cref="NetplaySession.MaxDelay"/> frames (index - 1 = frames, -1 auto).</summary>
    public static string[] DelayChoices() =>
        ["Auto (from ping)", .. Enumerable.Range(0, NetplaySession.MaxDelay + 1).Select(i => i + " frame" + (i != 1 ? "s" : ""))];

    /// <summary>The speed presets the dialog offers.</summary>
    public static string[] SpeedChoices() => [.. NetplaySession.SpeedPresets.Select(s => s + "%")];

    /// <summary>The session speeds of Netplay &gt; Session speed.</summary>
    public static readonly int[] SessionSpeeds = [50, .. NetplaySession.SpeedPresets, 250, 300];

    /// <summary>Why a session speed is not offered now (after " - "), or "".</summary>
    public static string SessionSpeedBlock(NetplaySession? np, int percent) =>
        np is null ? " - not in netplay" : np.Role != NetplayRole.Host ? " - only the host can change it" : np.AnyHardcore && percent < 100 ? " - off in hardcore mode" : "";

    /// <summary>The rollback window of a netcode choice.</summary>
    public static int RollbackWindow(int mode) => mode switch { 0 => NetplaySession.DefaultMaxRollback, 1 => NetplaySession.MaxRollbackLimit, _ => 0 };

    /// <summary>The speed box's percentage, or the error to show.</summary>
    public static string? ParseSpeed(string? text, bool hardcore, out int percent)
    {
        if (!int.TryParse((text ?? "").Trim().TrimEnd('%'), NumberStyles.Integer, CultureInfo.InvariantCulture, out percent))
            return $"Speed: a percentage, {NetplaySession.MinSpeed}-{NetplaySession.MaxSpeed}";
        return NetplaySession.SpeedError(percent, hardcore);
    }

    /// <summary>The intro of the dialog: the host's addresses and what players need, or what a joiner enters.</summary>
    public static string Intro(bool host) => host
        ? "Your IP addresses (LAN): " + (NetplayAddress.LocalAddresses() is { Count: > 0 } l ? string.Join(", ", l) : "unknown") + "\nFor internet play, forward the UDP port on your router and give your public IP to the players. They need the same game (any dump). Sending the game can be offered to players who lack it. You are player 1."
        : "Enter the host's IP (host:port optional). Any dump of the host's game works, from your library or recent files. The host's patch, if it plays with one, is sent to you. Controller 1 becomes the player number the host gives you (2-4).";

    /// <summary>The status line while hosting: what is announced.</summary>
    public static string Announcing(NetplayHostGame game)
    {
        ArgumentNullException.ThrowIfNull(game);
        return "Announcing " + game.Offer.Describe() + (game.Offer.Patch != null ? " with the patch \"" + game.Offer.Patch.Name + "\"" : "") + (game.Offer.RomOffered ? ", game offered" : "");
    }

    /// <summary>Netplay &gt; Statistics: one line per figure.</summary>
    public static string Statistics(NetplaySession? np, Region region)
    {
        if (np == null) return "Not connected.";
        return string.Join("\n",
        [
            $"Player          {np.PlayerIndex + 1} of {np.PlayerCount}{(np.Role == NetplayRole.Host ? " (host)" : "")}",
            $"Playing with    {np.PeerName}",
            $"Ping            {np.RttMs:0} ms",
            $"Input delay     {np.Delay} frame{(np.Delay != 1 ? "s" : "")}",
            "Netcode         " + (np.MaxRollback > 0 ? $"rollback, window {np.MaxRollback} frames" : "delay-based lockstep"),
            $"Session speed   {np.SpeedPercent}%{(np.Pal60 && region != Region.Ntsc ? ", PAL at 60 Hz" : "")} ({np.SessionFps:0.00} fps)" + (np.PendingSpeed is { } ps ? $", {ps.Speed}% from frame {ps.Frame}" : ""),
            $"Rollback now    {np.RecentRollbackFrames:0.00} frames/frame (last {np.LastRollbackFrames})",
            $"Rollbacks       {np.Rollbacks} ({np.ResimulatedFrames} frames re-run, deepest {np.MaxRollbackFramesSeen})",
            $"Rollback cost   {np.AvgRollbackMs:0.0} ms avg, {np.MaxRollbackMs:0.0} ms worst",
            $"Frame advantage {np.FrameAdvantage:+0.0;-0.0}" + (np.FrameTimeScale > 1.001 ? $" (slowing {(np.FrameTimeScale - 1) * 100:0.0}%)" : ""),
            $"Stalls          {np.StallCount}",
            $"Frame           {np.Frame} (confirmed {np.ConfirmedFrame})",
            $"Packets         {np.PacketsSent} sent, {np.PacketsReceived} received",
            np.DesyncFrame >= 0 ? $"DESYNC at frame {np.DesyncFrame}!" : $"In sync ({np.HashesCompared} checks)",
        ]);
    }

    /// <summary>The question when the host offers its game.</summary>
    public static string ReceiveQuestion(NetplayGameOffer offer)
    {
        ArgumentNullException.ThrowIfNull(offer);
        return "The host offers you its copy of the game:\n\n" +
            $"Game:\t{offer.Describe()}\nFile:\t{offer.FileName}\nSystem:\t{ConsoleSystems.Name(offer.System)}\nSize:\t{NetplaySession.SizeText(offer.ImageSize)} ({offer.ImageSize:N0} bytes)\n" +
            $"SHA-256:\t{Convert.ToHexStringLower(offer.ImageSha256)}\n\n" +
            "Accept it? It is kept in memory for this session only: nothing of it is saved (no battery save either), and it is closed when the session ends.\n\n" +
            "Only accept games you may play, for example homebrew the host made.";
    }

    /// <summary>The question when the host plays with a patch.</summary>
    public static string KeepPatchQuestion(NetplayGameOffer offer)
    {
        ArgumentNullException.ThrowIfNull(offer);
        var p = offer.Patch!;
        return $"The host plays {offer.Describe()} with the patch \"{p.Name}\" ({p.Format}, {NetplaySession.SizeText(p.Size)}). " +
            "It was applied to your copy of the game and checked against the host's.\n\n" +
            "Keep the patch?\n\nYes: it is saved in BeamRacer's data folder (not next to your ROMs) and the patched game gets its own library entry and saves.\n" +
            "No: use it for this session only (nothing is saved, the game is closed when the session ends).";
    }
}

/// <summary>
/// The joiner's side of netplay's game search (protocol 8), for both desktop apps: the recent files, the patched games and the
/// library folder are offered by content; the questions go to <c>ask</c> (text, title; on any thread, answered on the UI thread);
/// <c>loaded</c> runs on the UI thread's behalf after the game is loaded (the kept patch remembered by the caller).
/// </summary>
public sealed class NetplayJoinProvider(EmulatorHost host, Settings settings, NoIntroDat? dat, Func<string, string, Task<bool>> ask, Action<NetplayGameLoad, string?> loaded)
    : INetplayGameProvider
{
    public NoIntroDat? Dat { get; } = dat;
    public bool CanReceiveRom => true;

    public (byte[] Image, ConsoleSystem System)? Loaded
    {
        get { lock (host.EmuLock) return host.IsLoaded && host.GameImage is { } img ? (img, host.RunningSystem) : null; }
    }

    public IEnumerable<NetplayCandidate> Candidates(NetplayGameOffer offer, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(offer);
        static NetplayCandidate? Make(string path, int tier, long size = -1, uint? crc = null)
        {
            try
            {
                if (!File.Exists(path)) return null;
                return new NetplayCandidate { Name = Path.GetFileName(path), Key = Path.GetFullPath(path), Tier = tier, Size = size >= 0 ? size : new FileInfo(path).Length, ContentCrc = crc, Open = () => File.OpenRead(path),
                    OpenDisc = RomFiles.IsCdName(path) ? () => NesCore.Media.CdImage.Open(path) : null };
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
        }
        var list = new List<NetplayCandidate>();
        foreach (var item in settings.RecentFiles.ToList())
            if (Make(PatchedGame.DecodeRecent(item).rom, 0) is { } c) list.Add(c);
        foreach (var g in settings.PatchedGames.ToList())
            if (Make(g.Rom, 0) is { } c) list.Add(c);
        if (settings.Library.EffectiveFolder is { } folder && Directory.Exists(folder))
        {
            RomIndex idx;
            try { idx = RomIndex.Load(folder, readHeaders: false, ct); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return list; }
            // the index's CRC without header is a hint that rules files out unread (not for a game with a trainer: it covers that too)
            bool hint = offer.Prefix.Length <= 16;
            foreach (var e in idx.Entries)
                if (e.FullPath is { } p && Make(p, 1, -1, hint ? e.Crc32NoHeader : null) is { } c) list.Add(c);
        }
        return list;
    }

    public async Task<bool> AcceptRomAsync(NetplayGameOffer offer, CancellationToken ct) =>
        await ask(NetplayDialog.ReceiveQuestion(offer), "BeamRacer - netplay: receive the game?").WaitAsync(ct).ConfigureAwait(false);

    public async Task<bool> KeepPatchAsync(NetplayGameOffer offer, CancellationToken ct) =>
        await ask(NetplayDialog.KeepPatchQuestion(offer), "BeamRacer - netplay: keep the patch?").WaitAsync(ct).ConfigureAwait(false);

    public IConsoleCore Load(NetplayGameLoad load)
    {
        ArgumentNullException.ThrowIfNull(load);
        string? kept = load.Patch != null && load.KeepPatch && load.Base != null ? SavePatch(load) : null;
        var core = host.LoadNetplayGame(load, kept);
        loaded(load, kept);
        return core;
    }

    /// <summary>Stores a kept patch in the data folder's netplay-patches (an existing identical file is reused; a different one with
    /// the same name gets " (2)" etc.). The name is the host's, made safe; the path is checked to stay inside that folder.</summary>
    static string SavePatch(NetplayGameLoad load)
    {
        string dir = Path.GetFullPath(Settings.NetplayPatchDir);
        Directory.CreateDirectory(dir);
        string name = load.PatchFileName, stem = Path.GetFileNameWithoutExtension(name), ext = Path.GetExtension(name);
        for (int i = 1; i < 1000; i++)
        {
            string p = Path.GetFullPath(Path.Combine(dir, i == 1 ? name : $"{stem} ({i}){ext}"));
            if (!p.StartsWith(dir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Bad patch file name");
            if (File.Exists(p))
            {
                if (File.ReadAllBytes(p).AsSpan().SequenceEqual(load.Patch)) return p;
                continue;
            }
            NesCore.Sync.SaveSync.WriteAtomic(p, load.Patch!);
            return p;
        }
        throw new IOException("Too many patches named " + name);
    }
}
