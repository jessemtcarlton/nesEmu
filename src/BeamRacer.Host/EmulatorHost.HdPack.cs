using NesCore;
using NesCore.HdPacks;

namespace NesEmu;

// HD packs (Mesen format, NesCore/HdPacks): discovery at ROM load, the session (PPU recording + compositor + audio), and the
// composed HD frame handed to the display under FrontLock.
public sealed partial class EmulatorHost
{
    /// <summary>View > Use HD pack. Changing it (UI thread) attaches / detaches the pack of the running game.</summary>
    public bool UseHdPacks { get; private set; } = true;
    /// <summary>Explicitly chosen pack (folder, zip or hires.txt) for a game identity (<see cref="RomName"/>); null = look in HdPacks folders.</summary>
    public Func<string, string?>? HdPackChoice;
    HdPackSession? _hd;
    /// <summary>The attached pack session (null = none).</summary>
    public HdPackSession? HdPack => _hd;
    /// <summary>One line for the status bar about the last pack load (null = nothing to say).</summary>
    public string? HdPackStatus { get; private set; }

    /// <summary>Last composed HD frame (HdW x HdH, 0xFFRRGGBB) when <see cref="HdValid"/>; read under FrontLock.</summary>
    public uint[] HdFront = [];
    public int HdW, HdH, HdScale;
    public bool HdValid;
    /// <summary>The HD picture is the console's own (a Super NES hi-res or interlaced frame at 2x, EmulatorHost.System.cs), not an
    /// HD pack's: the scanline and CRT filters draw the low-resolution <see cref="Front"/> instead, one scanline per console line.</summary>
    public bool HdIsConsolePicture;
    /// <summary>The part of <see cref="HdFront"/> a narrow Game &amp; Watch artwork's HD picture fills (its top-left, FrontFrame.PlaceNarrowHd),
    /// or 0 x 0 when the whole buffer is the picture; read under FrontLock.</summary>
    public (int W, int H) HdShownNarrow;

    /// <summary>The raw HD picture as shown (no cropping, no filter), or null when no HD frame is shown: <see cref="HdFront"/>, or
    /// only its part a narrow artwork's picture fills (screenshots).</summary>
    public uint[]? CaptureRawHd(out int w, out int h)
    {
        lock (FrontLock)
        {
            var (nw, nh) = HdShownNarrow;
            (w, h) = nw > 0 ? (nw, nh) : (HdW, HdH);
            if (!HdValid || w <= 0 || h <= 0 || HdFront.Length < HdW * HdH || w > HdW || h > HdH) return null;
            var px = new uint[w * h];
            for (int y = 0; y < h; y++) Array.Copy(HdFront, y * HdW, px, y * w, w);
            return px;
        }
    }

    /// <summary>The renderers draw the HD picture with these (drawn) options (read under FrontLock).</summary>
    public bool HdShownWith(NesCore.Display.DisplayOptions o) =>
        HdValid && !(HdIsConsolePicture && o is { Filter: NesCore.Display.FilterMode.Scanlines or NesCore.Display.FilterMode.Crt });
    uint[] _hdBack = [];

    /// <summary>Folders searched for HdPacks/&lt;rom name&gt;: next to the exe, the settings folder, next to the ROM.</summary>
    public static IEnumerable<string?> HdPackRoots(string? romPath) =>
        [AppContext.BaseDirectory, Settings.DataDir, romPath == null ? null : Path.GetDirectoryName(Path.GetFullPath(romPath))];

    /// <summary>Loads the pack for a ROM (explicit choice, else HdPacks/&lt;name&gt;); null with <see cref="HdPackStatus"/> set when none / not usable.</summary>
    HdPack? FindHdPack(string romPath, string romName)
    {
        HdPackStatus = null;
        var path = HdPackChoice?.Invoke(romName) ?? HdPackLocator.Find(HdPackRoots(romPath), romName);
        if (path == null) return null;
        try
        {
            var pack = NesCore.HdPacks.HdPack.Load(path);
            if (!pack.HasTiles && !pack.HasAudio) { pack.Dispose(); HdPackStatus = "HD pack has no tiles or audio: " + path; return null; }
            return pack;
        }
        catch (Exception ex) { HdPackStatus = "HD pack not loaded (" + ex.Message + ")"; return null; }
    }

    /// <summary>
    /// Called by LoadRom outside the emulation lock: finds the pack, rejects it if it declares other ROMs, and applies its
    /// &lt;patch&gt; for this ROM (reloading the cartridge with the patch). Returns the (possibly patched) cartridge.
    /// </summary>
    Cartridge PrepareHdPack(Cartridge cart, string path, string? patchPath, out HdPack? pack)
    {
        pack = UseHdPacks ? FindHdPack(path, RomNameFor(path, patchPath)) : null;
        if (pack == null) return cart;
        string sha = HdPackLocator.PrgChrSha1(cart);
        if (pack.RejectsRom(sha))
        {
            HdPackStatus = "HD pack " + Path.GetFileName(pack.Location) + " is for another version of this game (SHA-1 " + sha + ")";
            pack.Dispose(); pack = null;
            return cart;
        }
        if (patchPath == null && pack.FindPatch(sha) is { } p)
        {
            try
            {
                lock (EmuLock) cart = Cartridge.Load(Nes, File.ReadAllBytes(path), path, p.Data, p.Name);
            }
            catch (Exception ex) { HdPackStatus = "HD pack patch " + p.Name + " not applied: " + ex.Message; }
        }
        return cart;
    }

    /// <summary>Attaches a prepared pack (under EmuLock, after the cartridge is in).</summary>
    void AttachHdPackLocked(HdPack? pack)
    {
        _hd?.Dispose(); _hd = null;
        lock (FrontLock) HdValid = false;
        if (pack == null) return;
        _hd = new HdPackSession(Nes, pack);
        string name = Path.GetFileName(pack.Location.TrimEnd('\\', '/'));
        HdPackStatus ??= $"HD pack: {name} ({pack.Scale}x, {pack.Tiles.Count} tiles{(pack.Backgrounds.Count > 0 ? $", {pack.Backgrounds.Count} backgrounds" : "")}"
                         + $"{(pack.HasAudio ? $", {pack.Bgm.Count + pack.Sfx.Count} audio tracks" : "")}{(pack.Warnings.Count > 0 ? $", {pack.Warnings.Count} warnings" : "")})";
    }

    /// <summary>Turns HD packs on/off, or reloads the current game's pack after a new choice (UI thread). Patches only apply when the ROM is loaded.</summary>
    public void SetHdPacks(bool on)
    {
        UseHdPacks = on;
        if (!NesActive) { ReloadTileHd(); return; } // EmulatorHost.HdTiles.cs
        HdPack? pack = null;
        if (on && RomPath != null) pack = FindHdPack(RomPath, RomName);
        lock (EmuLock)
        {
            if (on && pack != null && pack.RejectsRom(HdPackLocator.PrgChrSha1(Nes.Cart!)))
            {
                HdPackStatus = "HD pack " + Path.GetFileName(pack.Location) + " is for another version of this game";
                pack.Dispose(); pack = null;
            }
            AttachHdPackLocked(pack);
            if (!on) HdPackStatus = "HD packs off";
            else if (pack == null) HdPackStatus ??= "No HD pack for " + RomName;
        }
    }

    /// <summary>Emulation thread, after a completed frame that is going to be presented: composes the HD picture.</summary>
    bool ComposeHd()
    {
        if (!NesActive) return ComposeTileHd(); // EmulatorHost.HdTiles.cs
        FeedNesRecording(); // Record HD pack (EmulatorHost.HdTiles.cs)
        var hd = _hd;
        if (hd == null || !hd.HasGraphics) return false;
        int n = hd.OutW * hd.OutH;
        if (_hdBack.Length != n) _hdBack = new uint[n];
        bool ok;
        lock (EmuLock) ok = hd.Render(_hdBack);
        if (!ok) return false;
        lock (FrontLock)
        {
            (HdFront, _hdBack) = (_hdBack, HdFront);
            HdW = hd.OutW; HdH = hd.OutH; HdScale = hd.Scale;
            HdValid = true; HdIsConsolePicture = false;
        }
        return true;
    }
}
