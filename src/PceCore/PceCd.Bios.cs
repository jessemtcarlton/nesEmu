using NesCore;

namespace PceCore;

// What the game asked of the System Card and of the drive: the BIOS routines it called (BeamRacer's card names each one at
// 18F0h on the way in) and the drive commands it sent. Statistics for the compat sweep and the BIOS-use list, not console state.
public sealed partial class PceCd
{
    /// <summary>Calls of each BIOS routine (<see cref="SystemCard.Routines"/>'s order) since the disc was loaded.</summary>
    [NonState] public readonly int[] BiosCalls = new int[SystemCard.Routines.Length];
    /// <summary>Commands sent to the drive, by opcode.</summary>
    [NonState] public readonly int[] DriveCommands = new int[256];
    /// <summary>Told once for each routine that is called but not implemented by BeamRacer's card (the emulation thread).</summary>
    [NonState] public Action<string>? Log;
    /// <summary>The program counter of the last call into the BIOS (the caller's JSR, as far as the stack says).</summary>
    [NonState] public int LastCallFrom;

    void NoteBiosCall(byte n)
    {
        if (n >= BiosCalls.Length) return;
        if (BiosCalls[n]++ == 0 && SystemCard.NotImplemented.Contains(SystemCard.Routines[n]))
            Log?.Invoke($"System Card: {SystemCard.Routines[n]} (E0{3 * n:X2}h) is not implemented; it returned A = 0.");
    }

    void NoteCommand(byte op) => DriveCommands[op]++;

    /// <summary>The routines called so far, as "name x count" pairs.</summary>
    public string BiosUse()
    {
        var parts = new List<string>();
        for (int i = 0; i < BiosCalls.Length; i++)
            if (BiosCalls[i] > 0) parts.Add(SystemCard.Routines[i] + (SystemCard.NotImplemented.Contains(SystemCard.Routines[i]) ? "!" : "") + "x" + BiosCalls[i]);
        return string.Join(' ', parts);
    }
}
