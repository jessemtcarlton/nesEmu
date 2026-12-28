using NesCore.Inspect.Strict;

namespace SmsCore;

// Strict-hardware rules of the Master System, Game Gear and SG-1000 (NesCore.Inspect.Strict): the work RAM read before it is written
// (C000-DFFF, mirrored at E000-FFFF) and the sprite limit of the VDP (eight a line in mode 4, Sega's Software Reference Manual for the
// Master System, "Sprites"; four in the TMS9918A's modes, the TMS9918A data manual's "fifth sprite"), of the sprites before the
// table's end marker (Y = $D0). Reading these changes nothing.
public sealed partial class Sms : IStrictHardware
{
    public StrictRules CreateStrictRules() => new SmsStrictRules(this);

    sealed class SmsStrictRules(Sms sms) : StrictRules
    {
        public override int RamSize(int cpu) => 0x2000;
        public override long RamIndex(int cpu, long address) => address >= 0xC000 ? address & 0x1FFF : -1;
        readonly Func<int, bool> _listed = sms.Vdp.InspectListed;

        public override void Frame(StrictMonitor m)
        {
            if (sms.Vdp.DisplayOn) SpriteLines(m, sms, sms.FrameHeight, sms.Vdp.InspectSpritesPerLine, "VDP", _listed); // display enabled (VDP register 1 bit 6)
        }
    }
}
