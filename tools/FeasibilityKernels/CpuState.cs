using System.Runtime.Intrinsics;

namespace Feasibility;

/// <summary>Register numbers in <see cref="CpuState.R"/> beyond the guest's general registers (0-31).</summary>
public static class Reg
{
    public const int Hi = 32, Lo = 33, Link = 34, Ctr = 35, Cr = 36, Macl = 38, N = 48, Z = 49, C = 50, V = 51, T = 52, Fcc = 53;
    /// <summary>Decoder temporaries.</summary>
    public const int T0 = 56, T1 = 57, T2 = 58, T3 = 59, T4 = 60, T5 = 61;
    /// <summary>Always zero (MIPS r0 reads come here; nothing writes it).</summary>
    public const int Zero = 63;
    /// <summary>The accumulator in S and V.</summary>
    public const int Acc = 32;
}

/// <summary>The guest CPU's registers and counters, shared by the interpreter and the recompiled blocks.</summary>
public sealed class CpuState
{
    /// <summary>Integer registers (low 64 bits for 128-bit R5900 registers).</summary>
    public readonly ulong[] R = new ulong[64];
    /// <summary>Upper 64 bits of the R5900's 128-bit registers.</summary>
    public readonly ulong[] RHi = new ulong[32];
    /// <summary>Double-precision FPRs (VR4300 COP1, PowerPC).</summary>
    public readonly double[] F = new double[32];
    /// <summary>Single-precision FPRs (SH-4 FR0-15 and XF0-15, R5900 COP1) and the accumulator.</summary>
    public readonly float[] S = new float[33];
    /// <summary>4 x float vector registers (VU0 VF) and the accumulator.</summary>
    public readonly Vector128<float>[] V = new Vector128<float>[33];
    /// <summary>Gekko paired-single registers (ps0, ps1).</summary>
    public readonly Vector128<double>[] P = new Vector128<double>[32];
    /// <summary>Gekko graphics quantisation registers.</summary>
    public readonly uint[] Gqr = new uint[8];

    public uint Pc;
    /// <summary>CPU cycles (bus wait states are counted separately, in <see cref="GuestBus.Waits"/>).</summary>
    public long Cycles;
    public long Instructions;
    /// <summary>When HI/LO become readable (MIPS multiply / divide latency).</summary>
    public long HiLoReady;

    /// <summary>A copy of everything a program can change (tests compare interpreter and recompiler).</summary>
    public string Fingerprint()
    {
        var h = new HashCode();
        // the decoders' temporaries (56-61) are scratch: the recompiler need not write them back
        for (int i = 0; i < Reg.T0; i++) h.Add(R[i]);
        foreach (ulong x in RHi) h.Add(x);
        foreach (double x in F) h.Add(BitConverter.DoubleToInt64Bits(x));
        foreach (float x in S) h.Add(BitConverter.SingleToInt32Bits(x));
        foreach (var x in V) h.Add(x.AsUInt32().GetHashCode());
        foreach (var x in P) h.Add(x.AsUInt64().GetHashCode());
        h.Add(Pc);
        h.Add(Instructions);
        return h.ToHashCode().ToString("X8", System.Globalization.CultureInfo.InvariantCulture);
    }
}
