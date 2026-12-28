using GbCore;
using NesCore;
using NesCore.NetplayContent;
using NesCore.Systems;

namespace NesAndroid;

// Netplay's game (protocol 8, NesCore/Netplay.Content.cs): what this side announces when it hosts, and how a joiner loads the
// host's game. A game received from the host, or patched with a patch the user did not keep, is "ephemeral": it has no SaveBase,
// so no battery save, disk save, state, cheat or RAM watch file, screenshot name, recent entry or achievement lookup is made for
// it (its battery RAM stays in memory), the bytes are not kept for a reload, and it is closed when the session ends.
public sealed unsafe partial class EmulatorHost
{
    /// <summary>Name shown for an ephemeral game (one from a netplay host, see above), or null.</summary>
    public string? EphemeralName { get; private set; }
    /// <summary>True while an ephemeral game runs.</summary>
    public bool EphemeralGame => EphemeralName != null;
    /// <summary>Raised (any thread) after netplay loaded or closed a game: the activity refreshes its title and menus.</summary>
    public event Action? NetplayGameChanged;
    /// <summary>The document uris of the game netplay loaded from the library (and of a kept patch), for the activity's "running game"
    /// state; null for an ephemeral game or the game that was already running.</summary>
    public (string Rom, string? Patch)? NetplayGameUris { get; private set; }

    /// <summary>Host: the game to announce (from the last loaded file and patch, so a joiner gets the patch; Android never offers the
    /// game file itself).</summary>
    public NetplayHostGame? CreateHostGame()
    {
        lock (EmuLock)
        {
            if (!_core.IsLoaded || GameImage is not { } image) return null;
            if (SnesActive && Snes.Msu != null) throw new NetplayException(Snes.MsuMedia!.NetplayRefusal); // EmulatorHost.SnesMsu.cs
            var last = _lastRom;
            return NetplayHostGame.Create(_core.System, _core.ContentCrc, image, last?.Data, last?.Name ?? RomName ?? "game.nes", last?.Patch, last?.PatchName);
        }
    }

    /// <summary>Joiner: loads the host's game (the netplay session's worker, before the session starts). <paramref name="identityName"/>
    /// and <paramref name="keptPatchName"/> name a game matched in the library (its saves are its own), at <paramref name="romUri"/>
    /// and <paramref name="keptPatchUri"/>; an ephemeral one gets none.</summary>
    public IConsoleCore LoadNetplayGame(NetplayGameLoad load, string? identityName, string? romUri, string? keptPatchName, string? keptPatchUri)
    {
        ArgumentNullException.ThrowIfNull(load);
        MsuMedia = null; // a netplay game runs without its MSU-1 files (EmulatorHost.SnesMsu.cs)
        var o = load.Offer;
        GbModel? model = RomFiles.IsGameBoy(o.System) ? o.System == ConsoleSystem.GameBoyColor ? GbModel.Cgb : GbModel.Dmg : null;
        if (load.Ephemeral)
        {
            string name = (o.Title.Length > 0 ? o.Title : Path.GetFileNameWithoutExtension(o.FileName)) + (load.Received ? " (from the netplay host)" : " (patched for this session)");
            LoadRom(load.Image, o.FileName, null, null, name, model);
        }
        else if (load.Patch != null && keptPatchName != null && load.Base != null)
            LoadRom(GameContent.Rebuild(load.Base.Raw, o), o.FileName, load.Patch, keptPatchName, null, model, identityName ?? o.FileName); // the loader applies the kept patch: same image, the patched game's identity
        else if (load.Base != null)
            LoadRom(load.Image, o.FileName, null, null, null, model, identityName ?? o.FileName);
        else // the game running now, on the host's model
        {
            string? eph = EphemeralName, id = RomName;
            LoadRom(load.Image, o.FileName, null, null, eph, model, eph == null ? id ?? o.FileName : null);
        }
        NetplayGameUris = !load.Ephemeral && load.Base != null && romUri != null ? (romUri, keptPatchName != null ? keptPatchUri : null) : null;
        NetplayGameChanged?.Invoke();
        return _core;
    }

    /// <summary>Closes an ephemeral game (its session ended or never started). Nothing of it is kept.</summary>
    public void CloseEphemeralGame()
    {
        lock (EmuLock)
        {
            if (EphemeralName == null) return;
            StopMovieLocked();
            Lua.Stop();
            if (!NesActive) LeaveCartCore(); // the NES was emptied when the other console's game came in
            else { AttachHdPackLocked(null); NsfLeave(); Nes.Eject(); }
            EphemeralName = null; PatchStatus = null; RomName = null; PatchName = null; GameTitle = null; NetplayGameUris = null;
            _lastRom = null;
            ResetRewind();
            new Span<uint>(_pix, W * H).Clear();
            _redraw = true;
        }
        Achievements?.UnloadGame();
        Notice?.Invoke("Netplay: the game from the session was closed (it was kept in memory for the session only)");
        NetplayGameChanged?.Invoke();
    }
}
