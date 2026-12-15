using System.Diagnostics;
using System.Security.Cryptography;

namespace NesCore.HdPacks;

/// <summary>
/// An HD pack attached to a running <see cref="Nes"/>: turns on the PPU's per-pixel recording, owns the compositor and the
/// audio device, and applies the pack's options. Hosts call <see cref="Render"/> after a frame (emulation thread) and
/// <see cref="Dispose"/> to detach (restores the PPU to zero-cost mode).
/// </summary>
public sealed class HdPackSession : IDisposable
{
    public readonly HdPack Pack;
    public readonly HdFrameInfo Capture;
    public readonly HdRenderer Renderer;
    public readonly HdAudio? Audio;
    readonly Nes _nes;
    readonly bool _prevSpriteLimit;
    bool _disposed;
    public int OutW => Renderer.OutW;
    public int OutH => Renderer.OutH;
    public int Scale => Renderer.Scale;
    /// <summary>Milliseconds the last <see cref="Render"/> took.</summary>
    public double LastRenderMs { get; private set; }

    public HdPackSession(Nes nes, HdPack pack)
    {
        _nes = nes; Pack = pack;
        Capture = new HdFrameInfo(pack.WatchedAddresses);
        Renderer = new HdRenderer(pack);
        _prevSpriteLimit = nes.Ppu.RemoveSpriteLimit;
        if ((pack.Options & HdPackOptions.DisableSpriteLimit) != 0) nes.Ppu.RemoveSpriteLimit = true;
        nes.Ppu.HdCapture = pack.HasTiles ? Capture : null;
        if (pack.HasAudio)
        {
            Audio = new HdAudio(pack, nes);
            nes.HdAudio = Audio;
            nes.Apu.HdMix = Audio;
        }
    }

    /// <summary>The pack replaces graphics (else it is audio-only and the normal picture is shown).</summary>
    public bool HasGraphics => Pack.HasTiles;

    /// <summary>Composes the last recorded frame into <paramref name="output"/> (OutW x OutH). False if no frame was recorded yet.</summary>
    public bool Render(uint[] output)
    {
        if (!Capture.Valid || !HasGraphics) return false;
        long t0 = Stopwatch.GetTimestamp();
        Renderer.Render(Capture, _nes.Ppu.ColorTable512, _nes.Ppu.FrameBuffer, output);
        LastRenderMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        return true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_nes.Ppu.HdCapture == Capture) _nes.Ppu.HdCapture = null;
        if ((Pack.Options & HdPackOptions.DisableSpriteLimit) != 0) _nes.Ppu.RemoveSpriteLimit = _prevSpriteLimit;
        if (_nes.HdAudio == Audio) _nes.HdAudio = null;
        if (_nes.Apu.HdMix == Audio) _nes.Apu.HdMix = null;
        Audio?.Dispose();
        Pack.Dispose();
    }
}

/// <summary>Finds a game's HD pack (Mesen layout: HdPacks/&lt;ROM file name without extension&gt;/hires.txt or HdPacks/&lt;name&gt;.zip).</summary>
public static class HdPackLocator
{
    /// <summary>First pack for <paramref name="romName"/> under any of <paramref name="baseDirs"/>/HdPacks (folder, then zip).</summary>
    public static string? Find(IEnumerable<string?> baseDirs, string romName)
    {
        foreach (var b in baseDirs)
        {
            if (string.IsNullOrEmpty(b)) continue;
            var root = Path.Combine(b, "HdPacks");
            if (!Directory.Exists(root)) continue;
            var dir = Path.Combine(root, romName);
            if (File.Exists(Path.Combine(dir, "hires.txt"))) return dir;
            var zip = Path.Combine(root, romName + ".zip");
            if (File.Exists(zip)) return zip;
        }
        return null;
    }

    /// <summary>Lower-case SHA-1 of PRG ROM + CHR ROM (Mesen's ROM hash; CHR RAM excluded), used by &lt;supportedRom&gt; and &lt;patch&gt;.</summary>
    public static string PrgChrSha1(Cartridge cart)
    {
        using var sha = SHA1.Create();
        sha.TransformBlock(cart.Prg, 0, cart.Prg.Length, null, 0);
        var chr = cart.ChrIsRam ? [] : cart.Chr;
        sha.TransformFinalBlock(chr, 0, chr.Length);
        return Convert.ToHexStringLower(sha.Hash!);
    }

    public static string Sha1(byte[] data) => Convert.ToHexStringLower(SHA1.HashData(data));
}
