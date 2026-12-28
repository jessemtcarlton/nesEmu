namespace MusicCore.Studio;

/// <summary>
/// One instance of a core's chip class inside a <see cref="SoundChip"/>: fed register writes, asked for one sample at a time at
/// <see cref="SoundChip.Rate"/>. <see cref="Feed"/> decides per write whether it belongs to the channels kept (the others' writes
/// are left out, or a shared register's bits for them are masked), keeping whatever address latch the chip has.
/// </summary>
public abstract class ChipInstance
{
    /// <summary>A write, applied if it belongs to a channel in <paramref name="keep"/> (bit per channel) or to every channel.</summary>
    public abstract void Feed(int register, byte value, int keep);

    /// <summary>The next sample, about -1 to 1 per side.</summary>
    public abstract void Sample(out float left, out float right);

    /// <summary>True when bit <paramref name="channel"/> of <paramref name="keep"/> is set.</summary>
    protected static bool Kept(int keep, int channel) => channel < 0 || (keep >> channel & 1) != 0;
}
