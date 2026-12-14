namespace NesCore;

/// <summary>
/// NES Zapper light gun. Frontends set <see cref="AimX"/>/<see cref="AimY"/> (NES pixel coordinates, or -1 for off-screen)
/// and call <see cref="Fire"/> to pull the trigger for a few frames.
/// Output bits (OR-ed into the controller port read): D3 = light sense (0 = light detected), D4 = trigger (1 = pulled).
/// Light model: the photodiode sees the pixels around the aim point if the PPU beam has drawn them within the last
/// <see cref="DecayLines"/> scanlines and they are bright enough (luminance &gt;= <see cref="Threshold"/>).
/// </summary>
public sealed class Zapper : IInputDevice
{
    readonly Nes _nes;
    public volatile int AimX = -1, AimY = -1;
    /// <summary>Photodiode persistence in scanlines.</summary>
    public int DecayLines = 20;
    public int Radius = 2;
    public int Threshold = 0x90;
    volatile int _triggerUntilFrame = -1;

    public Zapper(Nes nes) { _nes = nes; }

    public void Strobe(bool level) { }
    public byte Peek() => Read();

    /// <summary>Sets aim and trigger from the per-frame host input (see <see cref="PortInput"/>).</summary>
    public void Update(in PortInput p)
    {
        if (p.Has(PortInput.FlagZapperAim)) { AimX = p.ZapperX; AimY = p.ZapperY; } else AimX = AimY = -1;
        if (p.Has(PortInput.FlagTrigger)) Fire(1); else Release();
    }

    /// <summary>Pull the trigger; it stays pulled for the given number of frames.</summary>
    public void Fire(int frames = 3) => _triggerUntilFrame = (int)_nes.Ppu.FrameCount + Math.Max(1, frames);
    public void Release() => _triggerUntilFrame = -1;
    public bool TriggerPulled => (int)_nes.Ppu.FrameCount < _triggerUntilFrame;

    public bool LightSensed()
    {
        int ax = AimX, ay = AimY;
        if (ax < 0 || ay < 0 || ax >= Ppu.Width || ay >= Ppu.Height) return false;
        var ppu = _nes.Ppu;
        int now = ppu.Scanline * 341 + ppu.Dot;
        int window = DecayLines * 341;
        var fb = ppu.FrameBuffer;
        int y0 = Math.Max(0, ay - Radius), y1 = Math.Min(Ppu.Height - 1, ay + Radius);
        int x0 = Math.Max(0, ax - Radius), x1 = Math.Min(Ppu.Width - 1, ax + Radius);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                int age = now - (y * 341 + x + 1);
                if (age < 0 || age > window) continue; // not drawn yet this frame, or decayed
                uint c = fb[y * Ppu.Width + x];
                int lum = (int)(((c >> 16) & 0xFF) * 77 + ((c >> 8) & 0xFF) * 150 + (c & 0xFF) * 29) >> 8;
                if (lum >= Threshold) return true;
            }
        return false;
    }

    /// <summary>Bits for D3/D4 of the port read.</summary>
    public byte Read() => (byte)((LightSensed() ? 0 : 0x08) | (TriggerPulled ? 0x10 : 0));
}
