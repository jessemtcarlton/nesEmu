using MoonSharp.Interpreter;

namespace NesCore.Scripting;

/// <summary>What a script sees of the active movie (FCEUX / BizHawk movie.* functions). Null members = no movie.</summary>
public sealed class LuaMovieInfo
{
    /// <summary>"record", "playback" or "" (no movie).</summary>
    public string Mode = "";
    public int Frame, Length;
    public uint Rerecords;
    public bool ReadOnly;
    public string Name = "";
}

// TAS functions: emu.lagged(), emu.lagcount(), emu.setlagflag()-free read side, movie.* basics. Kept apart from LuaHost.Api.cs.
public sealed partial class LuaHost
{
    void RegisterTas(Table g)
    {
        var emu = g.Get("emu").Table ?? NewTable();
        g["emu"] = emu;
        Fn(emu, "lagged", a => B(_nes.LagFrame));
        Fn(emu, "islagged", a => B(_nes.LagFrame));
        Fn(emu, "lagcount", a => D(_nes.LagCount));

        var t = g.Get("movie").Table ?? NewTable();
        g["movie"] = t;
        LuaMovieInfo M() => _env.Movie ?? new LuaMovieInfo();
        Fn(t, "active", a => B(M().Mode.Length > 0));
        Fn(t, "isloaded", a => B(M().Mode.Length > 0));
        Fn(t, "mode", a => M().Mode.Length > 0 ? DynValue.NewString(M().Mode) : DynValue.Nil);
        Fn(t, "framecount", a => D(M().Mode.Length > 0 ? M().Frame : _nes.Ppu.FrameCount));
        Fn(t, "length", a => D(M().Length));
        Fn(t, "rerecordcount", a => D(M().Rerecords));
        Fn(t, "getrerecordcount", a => D(M().Rerecords));
        Fn(t, "readonly", a => B(M().ReadOnly));
        Fn(t, "getreadonly", a => B(M().ReadOnly));
        Fn(t, "name", a => DynValue.NewString(M().Name));
        Fn(t, "filename", a => DynValue.NewString(M().Name));
    }
}
