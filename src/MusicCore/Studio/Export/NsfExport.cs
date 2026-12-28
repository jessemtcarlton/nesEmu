using NesCore.ChipStudio;
using NesCore.Nsf;

namespace MusicCore.Studio.Export;

/// <summary>
/// An NSF of a 2A03 register log (NESdev wiki "NSF"): a small player of BeamRacer's own at $8000 (bank 0) that, once per play
/// call, writes the next frame's writes from a stream in the bank-switched window at $9000 ($5FF9): each write as the address's
/// high byte, low byte and the value; 00h ends a frame; FFh goes back to the loop point. The play rate in the header is the log's
/// frame rate, and the header names the expansion chips the log's variant has. Times are rounded to whole frames.
/// </summary>
public static class NsfExport
{
    const int Bank = 0x1000;
    /// <summary>The largest NSF written (256 banks of 4 KB).</summary>
    public const int MaxBytes = 256 * Bank;

    /// <summary>The NSF for <paramref name="log"/> (a 2A03 log) played <paramref name="frameHz"/> frames a second, looping to
    /// <paramref name="loopFrame"/> (-1: to the start).</summary>
    public static byte[] Build(RegisterLog log, double frameHz, string title = "", string author = "", string copyright = "", long loopFrame = -1)
    {
        ArgumentNullException.ThrowIfNull(log);
        if (log.Chip != ChipKind.Apu2A03) throw new ArgumentException("An NSF holds 2A03 music only.", nameof(log));
        if (!(frameHz is >= 1 and <= 1000)) throw new ArgumentOutOfRangeException(nameof(frameHz));
        long Frame(long t) => (long)Math.Floor(t * frameHz / log.TickHz + 1e-9);
        long frames = Math.Max(1, Frame(log.Length) + 1);
        if (log.Writes.Count > 0) frames = Math.Max(frames, Frame(log.Writes[^1].Time) + 1);
        var stream = new List<byte>();
        long loopOffset = 0;
        int w = 0;
        foreach (var x in log.Initial) Put(stream, x);
        for (long f = 0; f < frames; f++)
        {
            if (f == Math.Max(0, loopFrame)) loopOffset = stream.Count;
            while (w < log.Writes.Count && Frame(log.Writes[w].Time) <= f) Put(stream, log.Writes[w++]);
            stream.Add(0x00);
            if (Bank + stream.Count + 1 > MaxBytes) throw new InvalidDataException($"The music is too long for an NSF ({MaxBytes >> 10} KB).");
        }
        stream.Add(0xFF);
        var code = Player(loopOffset);
        int banks = 1 + (stream.Count + Bank - 1) / Bank;
        var data = new byte[banks * Bank];
        code.CopyTo(data, 0);
        stream.CopyTo(data, Bank);
        byte[] bankRegs = [0, 1, 0, 0, 0, 0, 0, 0];
        return NsfFile.BuildNsf(data, 0x8000, 0x8000, PlayAddress, 1, 1, title, author, copyright,
            (NsfChips)(log.Variant & (int)(NsfChips.Vrc6 | NsfChips.Mmc5 | NsfChips.N163 | NsfChips.Sunsoft5B | NsfChips.Fds)), bankRegs,
            ntscSpeed: (int)Math.Round(1e6 / frameHz), palSpeed: (int)Math.Round(1e6 / frameHz));
    }

    static void Put(List<byte> s, RegisterWrite x)
    {
        int a = x.Register;
        if (a is < 0x4000 or > 0xFFFF) return; // logical registers (none are made by the drivers or the taps)
        s.Add((byte)(a >> 8)); s.Add((byte)a); s.Add(x.Value);
    }

    const ushort PlayAddress = 0x8010;

    /// <summary>The player: INIT at $8000, PLAY at $8010, the byte reader after it. Zero page $F0-$F1 the stream pointer, $F2 the
    /// window's bank, $F3-$F4 the address being written.</summary>
    static byte[] Player(long loopOffset)
    {
        int loopBank = 1 + (int)(loopOffset / Bank), loopPtr = 0x9000 + (int)(loopOffset % Bank);
        var c = new List<byte>();
        void B(params int[] b) { foreach (int x in b) c.Add((byte)x); }
        // INIT ($8000): window bank 1 at $9000, the pointer at $9000
        B(0xA9, 0x01, 0x85, 0xF2, 0x8D, 0xF9, 0x5F, 0xA9, 0x00, 0x85, 0xF0, 0xA9, 0x90, 0x85, 0xF1, 0x60);
        // PLAY ($8010)
        int getb = 0x8000 + 0x40;
        int next = 0x8000 + c.Count;
        B(0x20, getb & 0xFF, getb >> 8);       // next: JSR getb
        B(0xF0, 0x00);                          //       BEQ done (patched)
        int beqDone = c.Count - 1;
        B(0xC9, 0xFF);                          //       CMP #$FF
        B(0xF0, 0x00);                          //       BEQ loop (patched)
        int beqLoop = c.Count - 1;
        B(0x85, 0xF4);                          //       STA $F4
        B(0x20, getb & 0xFF, getb >> 8);       //       JSR getb
        B(0x85, 0xF3);                          //       STA $F3
        B(0x20, getb & 0xFF, getb >> 8);       //       JSR getb
        B(0xA0, 0x00, 0x91, 0xF3);              //       LDY #0; STA ($F3),Y
        B(0x4C, next & 0xFF, next >> 8);       //       JMP next
        c[beqDone] = (byte)(c.Count - (beqDone + 1));
        B(0x60);                                // done: RTS
        c[beqLoop] = (byte)(c.Count - (beqLoop + 1));
        B(0xA9, loopBank, 0x85, 0xF2, 0x8D, 0xF9, 0x5F);           // loop: the loop point's bank
        B(0xA9, loopPtr & 0xFF, 0x85, 0xF0, 0xA9, loopPtr >> 8, 0x85, 0xF1);
        B(0x4C, next & 0xFF, next >> 8);
        if (c.Count > 0x40) throw new InvalidOperationException("The NSF player outgrew its space.");
        while (c.Count < 0x40) c.Add(0xEA);
        // getb ($8040): A = the next byte (flags set from it), the pointer moved on, the window's next bank at $A000
        B(0xA0, 0x00, 0xB1, 0xF0, 0xAA);                 // LDY #0; LDA ($F0),Y; TAX
        B(0xE6, 0xF0, 0xD0, 0x00);                       // INC $F0; BNE ret (patched)
        int bne1 = c.Count - 1;
        B(0xE6, 0xF1, 0xA5, 0xF1, 0xC9, 0xA0, 0xD0, 0x00); // INC $F1; LDA $F1; CMP #$A0; BNE ret (patched)
        int bne2 = c.Count - 1;
        B(0xA9, 0x90, 0x85, 0xF1);                       // LDA #$90; STA $F1
        B(0xE6, 0xF2, 0xA5, 0xF2, 0x8D, 0xF9, 0x5F);     // INC $F2; LDA $F2; STA $5FF9
        c[bne1] = (byte)(c.Count - (bne1 + 1));
        c[bne2] = (byte)(c.Count - (bne2 + 1));
        B(0x8A, 0x60);                                    // ret: TXA; RTS
        return [.. c];
    }
}
