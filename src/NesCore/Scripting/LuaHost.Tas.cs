using MoonSharp.Interpreter;

namespace NesCore.Scripting;

/// <summary>What a script sees of the active movie (FCEUX / BizHawk movie.* functions).</summary>
public sealed class LuaMovieInfo
{
    /// <summary>"record", "playback" or "" (no movie).</summary>
    public string Mode = "";
    public int Frame, Length;
    public uint Rerecords;
    public bool ReadOnly;
    public bool FromSavestate;
    public string Name = "";
}

// TAS functions: the lag counter of the core (Nes.LagFrame / Nes.LagCount, part of save states, the same values as the OSD) and
// movie.* with FCEUX and BizHawk names. Registered after LuaHost.Api.cs / LuaHost.Compat.cs, so these are the only definitions.
public sealed partial class LuaHost
{
    void RegisterTas(Table g)
    {
        var emu = g.Get("emu").Table ?? NewTable();
        g["emu"] = emu;
        Fn(emu, "lagged", a => B(OnNes ? _nes.LagFrame : Core.LagFrame));
        emu["islagged"] = emu["lagged"];
        Fn(emu, "lagcount", a => D(_nes.LagCount));
        Fn(emu, "setlagflag", a => { _nes.LagFrame = a[0].CastToBool(); return DynValue.Nil; });
        emu["setislagged"] = emu["setlagflag"];
        if (g.Get("FCEU").Type == DataType.Table && !ReferenceEquals(g.Get("FCEU").Table, emu))
            foreach (var n in new[] { "lagged", "islagged", "lagcount", "setlagflag", "setislagged" }) g.Get("FCEU").Table[n] = emu[n];

        var t = NewTable();
        g["movie"] = t;
        LuaMovieInfo M() => _env.Movie ?? new LuaMovieInfo();
        bool Active() => M().Mode.Length > 0;
        Fn(t, "active", a => B(Active()));
        t["isloaded"] = t["active"];
        Fn(t, "ispoweron", a => B(Active() && !M().FromSavestate));
        Fn(t, "isfromsavestate", a => B(Active() && M().FromSavestate));
        Fn(t, "mode", a => Active() ? DynValue.NewString(M().Mode) : DynValue.Nil);
        Fn(t, "framecount", a => D(Active() ? M().Frame : CoreFrameCount()));
        Fn(t, "length", a => D(M().Length));
        t["getlength"] = t["length"];
        Fn(t, "rerecordcount", a => D(M().Rerecords));
        t["getrerecordcount"] = t["rerecordcount"];
        Fn(t, "rerecordcounting", a => DynValue.Nil);
        Fn(t, "readonly", a => B(M().ReadOnly));
        t["getreadonly"] = t["readonly"];
        Fn(t, "name", a => DynValue.NewString(M().Name));
        t["getname"] = t["name"]; t["filename"] = t["name"];
        Fn(t, "stop", a => DynValue.Nil); // stopping from a script is not supported (the host owns the movie)
        t["close"] = t["stop"];
    }
}
