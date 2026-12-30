using GbCore;
using NesCore;
using NesCore.NetplayContent;
using NesCore.Systems;

namespace NesEmu;

// Netplay's game (protocol 8, NesCore/Netplay.Content.cs): what this side announces when it hosts, and how a joiner loads the
// host's game from memory. A game received from the host, or patched with a patch the user did not keep, is "ephemeral": RomPath
// stays null, so no battery save, disk save, save state, cheat or RAM watch file, recent-files or library entry, thumbnail or
// achievement lookup is made for it (they all key on RomPath), its battery RAM lives in memory only, and it is closed when the
// session ends.
public sealed partial class EmulatorHost
{
    /// <summary>Name shown for an ephemeral game (one from a netplay host, see above), or null.</summary>
    public string? EphemeralName { get; private set; }
    /// <summary>True while an ephemeral game runs.</summary>
    public bool EphemeralGame => EphemeralName != null;

    /// <summary>Host: the game to announce, from the file the running game was opened from (re-read so that a patch next to it or
    /// inside its zip is found as the loader found it). <paramref name="offerRom"/>: the user confirmed for this session that they may
    /// share the file (never for a game that itself came from a netplay host).</summary>
    public NetplayHostGame CreateHostGame(bool offerRom, NoIntroDat? dat)
    {
        byte[] image; uint crc; ConsoleSystem system;
        string? path = RomPath, patch = PatchPath;
        lock (EmuLock)
        {
            image = GameImage ?? throw new NetplayException("Load a ROM first");
            crc = _core.ContentCrc; system = _core.System;
            if (SnesActive && Snes.Msu != null) throw new NetplayException(Snes.MsuMedia!.NetplayRefusal); // EmulatorHost.SnesMsu.cs
        }
        byte[]? file = null, patchBytes = null;
        try
        {
            // a disc: its identity (never a CD image's hundreds of MB); a floppy or cartridge: the file
            if (path != null) file = system is ConsoleSystem.SegaCd or ConsoleSystem.PlayStation || (system == ConsoleSystem.FmTowns && RomFiles.IsCdName(path)) ? image
                : new FileInfo(path).Length <= Math.Max(NetplayGameOffer.MaxRomBytes(system), 64 << 20) ? File.ReadAllBytes(path) : null;
            if (patch != null) patchBytes = File.ReadAllBytes(patch);
        }
        catch (IOException) { file = null; patchBytes = null; } // moved or locked since it was opened: the running image is announced as it is
        catch (UnauthorizedAccessException) { file = null; patchBytes = null; }
        string ext = RomFiles.Extensions(system)[0];
        string name = path ?? (EphemeralName is { } e ? NetplayGameOffer.SafeFileName(e) + ext : "game" + ext);
        return NetplayHostGame.Create(system, crc, image, file, name, patchBytes, patch == null ? null : Path.GetFileName(patch), dat, offerRom && !EphemeralGame);
    }

    /// <summary>Joiner: loads the host's game from memory (called by the netplay session's worker, before the session starts). A
    /// game matched in the library keeps that file's identity (and a kept patch's), so its saves are its own; an ephemeral one gets
    /// none. Returns the core that runs it. Throws like <see cref="LoadRom"/>.</summary>
    public IConsoleCore LoadNetplayGame(NetplayGameLoad load, string? keptPatchPath)
    {
        try { return LoadNetplayGameFile(load, keptPatchPath); }
        finally { RaiseFaultNotice(); } // as LoadRom: a fault notice the pre-saves recorded is raised even when the load throws
    }

    IConsoleCore LoadNetplayGameFile(NetplayGameLoad load, string? keptPatchPath)
    {
        ArgumentNullException.ThrowIfNull(load);
        var o = load.Offer;
        bool again = load.Base == null && !load.Received; // the game running now, again (on the host's model)
        string? path = load.Ephemeral ? null : again ? RomPath : load.Base!.Candidate.Key;
        string? patchPath = load.Ephemeral ? null : again ? PatchPath : keptPatchPath;
        string? eph = load.Ephemeral
            ? (o.Title.Length > 0 ? o.Title : Path.GetFileNameWithoutExtension(o.FileName)) + (load.Received ? " (from the netplay host)" : " (patched for this session)")
            : again ? EphemeralName : null;
        if (Platforms.Find(o.System) is { IsBuiltIn: false } plugin)
        {
            InstallPlugin(plugin, load.Image, o.FileName, path, patchPath, eph, null); // settings marked per game and the BIOS must match the host's (docs/PLUGINS.md)
            return _core;
        }
        if (RomFiles.IsGameBoy(o.System))
        {
            // the host's hardware (Color or not), no boot ROM: the start state comes from the host anyway
            InstallGameBoy(load.Image, o.System == ConsoleSystem.GameBoyColor ? GbModel.Cgb : GbModel.Dmg, null, path, patchPath, eph, null);
            return Gb;
        }
        if (o.System == ConsoleSystem.SuperNes)
        {
            InstallSnes(load.Image, null, path, patchPath, eph, null, netplay: true); // the video standard comes with the host's state; no MSU-1 files (SnesMsu.cs)
            return Snes;
        }
        if (o.System == ConsoleSystem.GameBoyAdvance)
        {
            // the BIOS is not in the state: both sides must run the same one (the built-in one unless both have chosen theirs)
            InstallGba(load.Image, GbaCore.GbaBiosFile.ForGame(path), path, patchPath, eph, null);
            return Gba;
        }
        if (RomFiles.IsSega8(o.System))
        {
            InstallSms(load.Image, o.System, o.FileName, path, patchPath, eph, null); // region and FM unit come with the host's state
            return Sms;
        }
        if (o.System is ConsoleSystem.PcEngine or ConsoleSystem.SuperGrafx)
        {
            InstallPce(load.Image, o.System == ConsoleSystem.SuperGrafx, o.FileName, path, patchPath, eph, null); // region and pads come with the host's state
            return Pce;
        }
        if (RomFiles.IsMsx(o.System))
        {
            // the machine is the host's (its system); the region and the FM unit come with the host's state
            InstallMsx(o.System, path != null ? File.ReadAllBytes(path) : load.Image, o.FileName, path, patchPath, patchPath == null ? null : File.ReadAllBytes(patchPath), eph, true);
            return _core;
        }
        if (RomFiles.IsCommodore(o.System))
        {
            InstallCbm(o.System, path != null ? File.ReadAllBytes(path) : load.Image, o.FileName, path, patchPath, patchPath == null ? null : File.ReadAllBytes(patchPath), eph); // a disk set travels as its first disk
            return _core;
        }
        if (o.System == ConsoleSystem.Atari8Bit)
        {
            InstallA8(path != null ? File.ReadAllBytes(path) : load.Image, o.FileName, path, patchPath, patchPath == null ? null : File.ReadAllBytes(patchPath), eph); // a disk set travels as its first disk
            return _core;
        }
        if (o.System == ConsoleSystem.PlayStation)
        {
            // a disc is never sent: both sides open their own copy (matched by its identity, as the Sega CD's)
            if (path == null) throw new InvalidDataException("PlayStation discs are not sent over netplay: open the same disc on both sides");
            InstallPs1(path);
            return _core;
        }
        if (o.System == ConsoleSystem.FmTowns)
        {
            // a CD's tracks are not sent: both sides open their own copy (a floppy set travels as its first disk)
            if (path == null) throw new InvalidDataException("FM Towns games are not sent over netplay: open the same CD or floppy image on both sides");
            InstallTowns(path, null);
            return _core;
        }
        if (o.System == ConsoleSystem.VirtualBoy)
        {
            InstallVb(load.Image, path, patchPath, eph, null); // the display mode is each player's own (not emulated state)
            return Vb;
        }
        if (o.System == ConsoleSystem.PokemonMini)
        {
            // the start state names the host's BIOS (IBiosCore): the core switches to it when this side has it
            InstallPm(load.Image, PmCore.PmBios.ForGame(path), path, patchPath, eph, null);
            return Pm;
        }
        if (o.System == ConsoleSystem.GameAndWatch)
        {
            InstallGw(load.Image, path, patchPath, eph, null);
            return Gw;
        }
        if (o.System == ConsoleSystem.SegaCd)
        {
            // a disc is never sent: the joiner plays its own copy, found by the disc's identity (NetplayGameMatcher)
            if (path == null) throw new InvalidDataException("A Sega CD game can't be received over netplay: each player needs their own copy of the disc.");
            InstallMcd(path, eph);
            return Md;
        }
        if (RomFiles.IsMegaDriveFamily(o.System))
        {
            InstallMd(load.Image, o.FileName, path, patchPath, eph, null); // the region and the pads come with the host's state
            return Md;
        }
        Cartridge cart;
        // a bare file name: no patch is looked for next to it, and file-name rules (the PAL tag) read the host's name
        lock (EmuLock) cart = Cartridge.Load(Nes, load.Image, o.FileName);
        InstallCartridge(cart, null, path, patchPath, eph);
        return Nes;
    }

    /// <summary>Closes an ephemeral game (the session it came with ended, or never started). Nothing of it is kept.</summary>
    public void CloseEphemeralGame()
    {
        lock (EmuLock)
        {
            if (EphemeralName == null) return;
            StopMovieLocked();
            Tas?.Stop(_core); Tas = null;
            Lua.Stop();
            if (!NesActive) LeaveCartCore(); // the NES was emptied when the other console's game came in
            else { AttachHdPackLocked(null); Nes.Eject(); }
            EphemeralName = null; PatchStatus = null;
            ResetRewind();
            lock (FrontLock) Array.Clear(Front);
            Interlocked.Exchange(ref FramesRun, 0);
        }
        ClearAudio();
        Achievements?.UnloadGame();
        Notice?.Invoke("Netplay: the game from the session was closed (it was kept in memory for the session only)");
    }
}
