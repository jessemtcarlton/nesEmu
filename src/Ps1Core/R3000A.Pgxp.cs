namespace Ps1Core;

// Precise geometry (Pgxp.cs): the tags of the GTE's precise vertices follow the words the CPU moves. Every hook in Execute is
// behind one test of Pg (null while the enhancement is off). Nothing here changes a register, memory or a cycle count.
public sealed partial class R3000A
{
    /// <summary>The precise-geometry tables while that enhancement is on (null: off).</summary>
    [NonState] internal Pgxp? Pg;

    /// <summary>A register move (ADDU / OR with r0, ADDIU / ORI of 0): <paramref name="rd"/> takes <paramref name="rs"/>'s tag;
    /// any other result into rd keeps whatever tag it had, which fails the word test unless the value is the same.</summary>
    void PgMove(int rd, int rs)
    {
        if (rd != 0) Pg!.RegTag[rd] = Pg.RegTag[rs];
    }

    /// <summary>LW: the register takes the tag of the word loaded.</summary>
    void PgLoad(int rt, uint a)
    {
        if (rt != 0) Pg!.RegTag[rt] = Pg.MemTag(a);
    }

    /// <summary>SW: the word stored takes the register's tag; a store to GP0 hands it to the GPU with the word.</summary>
    void PgStoreBegin(int rt, uint a)
    {
        var pg = Pg!;
        int tag = pg.RegTag[rt];
        pg.SetMemTag(a, tag);
        pg.Incoming = tag;
    }
}
