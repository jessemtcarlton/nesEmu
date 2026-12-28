using System.Globalization;
using MoonSharp.Interpreter;
using NesCore.Systems;

namespace NesCore.Scripting;

// The per-system parts of the API on a system other than the NES (registered after RestrictToSystem, LuaHost.Systems.cs): the
// registers of each processor (emu.getregisters, memory.getregister / setregister, debugger.*register*, emu.totalexecutedcycles),
// the lag counter, rom.* (the game's ROM image), ppu.getregisters / readbyte and oam.readbyte (the video chip's state, video RAM
// and sprite RAM), and the Mesen API with the system's memory types (Mesen 2's names: snesWorkRam, gsuWorkRam, spcRam,
// gbWorkRam, gbaExtWorkRam, pceWorkRam, smsWorkRam, ...; names in the same style for the systems Mesen does not have), its
// processors (emu.cpuType), state, input, screen, save states and memory callbacks.
public sealed partial class LuaHost
{
    /// <summary>A Mesen memory type on another system: how to read and write it, and where its offset 0 is on a processor's bus
    /// (Cpu = -1: nowhere, so no memory callbacks on it).</summary>
    sealed class MesenMem
    {
        public string Name = "";
        public int Size;
        public Func<int, byte> Read = _ => 0;
        public Action<int, byte>? Write;
        /// <summary>The processor this memory type is (xxxMemory / xxxDebug) or sits on, and its address there.</summary>
        public int Cpu = -1;
        public long Base;
    }

    MesenMem[] _cMem = [];
    object? _cMemFor;
    long _lagCount;

    // ------------------------------------------------------------------ registration

    void RegisterSystemApi(Table g)
    {
        _lagCount = 0;
        _cMemFor = null;
        var emu = g.Get("emu").Table;
        RegisterCoreRegisters(g, emu);
        RegisterCoreRom(g);
        RegisterCoreVideo(g);
        RegisterCoreMesen(emu);
    }

    /// <summary>Counted after every frame on another system (the NES's counter is the core's own).</summary>
    void CountCoreLag()
    {
        if (!OnNes && Core.LagFrame) _lagCount++;
    }

    // ------------------------------------------------------------------ registers

    /// <summary>The processor and register a name means: "A" (the main processor's), "spc.A" / "spc:A" (a processor by its cpuType),
    /// or the name with a processor argument.</summary>
    (ScriptCpu Cpu, int Index) FindRegister(string name, DynValue cpuArg, string fn)
    {
        var cpus = CoreCpus;
        if (cpus.Count == 0) throw new ScriptRuntimeException($"{fn}: {ConsoleSystems.Name(Core.System)} offers no processor registers");
        int cpu = CpuArg(cpuArg, fn);
        string reg = name.Trim();
        int sep = reg.IndexOfAny(['.', ':']);
        if (sep > 0 && cpuArg.IsNil())
        {
            string type = reg[..sep];
            for (int i = 0; i < cpus.Count; i++)
                if (string.Equals(cpus[i].Type, type, StringComparison.OrdinalIgnoreCase)) { cpu = i; reg = reg[(sep + 1)..]; break; }
        }
        var c = cpus[cpu];
        for (int i = 0; i < c.Registers.Count; i++)
            if (string.Equals(c.Registers[i], reg, StringComparison.OrdinalIgnoreCase)) return (c, i);
        if (reg.Equals("pc", StringComparison.OrdinalIgnoreCase)) return (c, -1);
        throw new ScriptRuntimeException($"{fn}: no register '{reg}' on the {c.Name} ({string.Join(", ", c.Registers)})");
    }

    Table CoreRegisters(DynValue cpuArg, string fn)
    {
        var c = CoreCpus[CpuArg(cpuArg, fn)];
        var t = NewTable();
        for (int i = 0; i < c.Registers.Count; i++)
        {
            var v = D(c.Get(i));
            t[c.Registers[i]] = v;
            t[c.Registers[i].ToLowerInvariant()] = v;
        }
        if (t.Get("pc").IsNil()) t["pc"] = D(c.Pc);
        if (c.Cycles is long cy) t["cycles"] = D(cy);
        return t;
    }

    void RegisterCoreRegisters(Table g, Table emu)
    {
        if (CoreCpus.Count == 0) return; // the "only on the NES" stubs stay
        Fn(emu, "getregisters", a => DynValue.NewTable(CoreRegisters(a[0], "emu.getregisters")));
        Fn(emu, "totalexecutedcycles", a => CoreCpus[CpuArg(a[0], "emu.totalexecutedcycles")].Cycles is long cy ? D(cy) : DynValue.Nil);
        DynValue Get(CallbackArguments a, string fn)
        {
            var (c, i) = FindRegister(Str(a, 0, fn), a[1], fn);
            return D(i < 0 ? c.Pc : c.Get(i));
        }
        void Set(CallbackArguments a, string fn)
        {
            RequireWritable(fn);
            var (c, i) = FindRegister(Str(a, 0, fn), a[2], fn);
            if (i < 0 || !c.Set(i, (long)Num(a, 1, fn)))
                throw new ScriptRuntimeException($"{fn}: the {c.Name}'s {(i < 0 ? "PC" : c.Registers[i])} cannot be set from a script");
        }
        var mem = g.Get("memory").Table;
        Fn(mem, "getregister", a => Get(a, "memory.getregister"));
        Fn(mem, "setregister", a => { Set(a, "memory.setregister"); return DynValue.Nil; });
        if (g.Get("debugger").Type == DataType.Table)
        {
            var dbg = g.Get("debugger").Table;
            Fn(dbg, "getregister", a => Get(a, "debugger.getregister"));
            Fn(dbg, "setregister", a => { Set(a, "debugger.setregister"); return DynValue.Nil; });
            Fn(dbg, "getregisters", a => DynValue.NewTable(CoreRegisters(a[0], "debugger.getregisters")));
        }
        Fn(emu, "lagcount", a => D(_lagCount));
        if (g.Get("FCEU").Type == DataType.Table) g.Get("FCEU").Table["lagcount"] = emu["lagcount"];
    }

    // ------------------------------------------------------------------ rom.*

    ReadOnlyMemory<byte> CoreRom => ScriptCoreOf(Core)?.ScriptRom ?? ReadOnlyMemory<byte>.Empty;

    void RegisterCoreRom(Table g)
    {
        var rom = g.Get("rom").Table;
        DynValue Byte(CallbackArguments a, string fn, bool signed)
        {
            var r = CoreRom.Span;
            long ad = (long)Math.Floor(Num(a, 0, fn));
            if (ad < 0 || ad >= r.Length) return D(0);
            return D(signed ? (sbyte)r[(int)ad] : r[(int)ad]);
        }
        Fn(rom, "readbyte", a => Byte(a, "rom.readbyte", false));
        rom["readbyteunsigned"] = rom["readbyte"];
        Fn(rom, "readbytesigned", a => Byte(a, "rom.readbytesigned", true));
        Fn(rom, "readbyterange", a =>
        {
            var r = CoreRom.Span;
            long ad = (long)Math.Floor(Num(a, 0, "rom.readbyterange"));
            int n = Math.Clamp(Int(a, 1, "rom.readbyterange"), 0, 1 << 20);
            var t = NewTable();
            for (int i = 0; i < n; i++) t[i + 1] = D(ad + i >= 0 && ad + i < r.Length ? r[(int)(ad + i)] : 0);
            return DynValue.NewTable(t);
        });
        Fn(rom, "size", a => D(CoreRom.Length));
        Fn(rom, "gethash", a => DynValue.NewString(Core.ContentCrc.ToString("x8", CultureInfo.InvariantCulture)));
        Fn(rom, "writebyte", a => throw new ScriptRuntimeException("rom.writebyte: the ROM is read-only on " + ConsoleSystems.Name(Core.System)));
    }

    // ------------------------------------------------------------------ the video chip

    Table CoreVideoState()
    {
        var t = NewTable();
        if (ScriptCoreOf(Core) is { } sc) foreach (var (k, v) in sc.ScriptVideoState()) t[k] = D(v);
        if (t.Get("frameCount").IsNil()) t["frameCount"] = D(CoreFrameCount());
        return t;
    }

    void RegisterCoreVideo(Table g)
    {
        var ppu = g.Get("ppu").Table;
        Fn(ppu, "getregisters", a => DynValue.NewTable(CoreVideoState()));
        ppu["getstate"] = ppu["getregisters"];
        MemorySpace? Space(MemoryKind kind) => Core.Memory.FirstOrDefault(m => m.Kind == kind);
        Fn(ppu, "readbyte", a =>
        {
            var s = Space(MemoryKind.VideoRam) ?? throw new ScriptRuntimeException("ppu.readbyte: no video RAM on " + ConsoleSystems.Name(Core.System));
            int ad = Int(a, 0, "ppu.readbyte");
            return D((uint)ad < (uint)s.Size ? s.Peek(ad) : 0);
        });
        Fn(ppu, "writebyte", a =>
        {
            RequireWritable("ppu.writebyte");
            var s = Space(MemoryKind.VideoRam) ?? throw new ScriptRuntimeException("ppu.writebyte: no video RAM on " + ConsoleSystems.Name(Core.System));
            int ad = Int(a, 0, "ppu.writebyte");
            if ((uint)ad < (uint)s.Size && s.CanWrite) s.Poke(ad, (byte)Int(a, 1, "ppu.writebyte"));
            return DynValue.Nil;
        });
        var oam = g.Get("oam").Table;
        Fn(oam, "readbyte", a =>
        {
            var s = Space(MemoryKind.Oam) ?? throw new ScriptRuntimeException("oam.readbyte: no sprite RAM on " + ConsoleSystems.Name(Core.System));
            int ad = Int(a, 0, "oam.readbyte");
            return D((uint)ad < (uint)s.Size ? s.Peek(ad) : 0);
        });
    }

    // ------------------------------------------------------------------ Mesen memory types

    /// <summary>Mesen 2's names for the memory spaces of the systems it has (space name -> memType name, by system family).</summary>
    static IEnumerable<(string Space, string Type)> MesenAliases(ConsoleSystem s) => s switch
    {
        ConsoleSystem.SuperNes =>
        [
            ("wram", "snesWorkRam"), ("sram", "snesSaveRam"), ("vram", "snesVideoRam"), ("oam", "snesSpriteRam"), ("cgram", "snesCgRam"),
            ("aram", "spcRam"), ("iram", "sa1InternalRam"),
        ],
        ConsoleSystem.GameBoy or ConsoleSystem.GameBoyColor =>
        [
            ("wram", "gbWorkRam"), ("save", "gbCartRam"), ("hram", "gbHighRam"), ("vram", "gbVideoRam"), ("oam", "gbSpriteRam"),
        ],
        ConsoleSystem.GameBoyAdvance =>
        [
            ("iwram", "gbaIntWorkRam"), ("ewram", "gbaExtWorkRam"), ("save", "gbaSaveRam"), ("vram", "gbaVideoRam"), ("oam", "gbaSpriteRam"),
            ("palette", "gbaPaletteRam"),
        ],
        ConsoleSystem.PcEngine or ConsoleSystem.SuperGrafx or ConsoleSystem.PcEngineCd =>
        [
            ("ram", "pceWorkRam"), ("bram", "pceSaveRam"), ("cdram", "pceCdromRam"), ("vram", "pceVideoRam"), ("vram2", "pceVideoRamVdc2"),
            ("palette", "pcePaletteRam"),
        ],
        ConsoleSystem.MasterSystem or ConsoleSystem.GameGear or ConsoleSystem.Sg1000 =>
        [
            ("ram", "smsWorkRam"), ("cartram", "smsCartRam"), ("vram", "smsVideoRam"), ("cram", "smsPaletteRam"),
        ],
        _ => [],
    };

    /// <summary>The memType prefix of a system: Mesen 2's where Mesen has the system (its main processor's cpuType otherwise).</summary>
    string MesenPrefix(ConsoleSystem s) => s switch
    {
        ConsoleSystem.SuperNes => "snes",
        ConsoleSystem.GameBoy or ConsoleSystem.GameBoyColor => "gb",
        ConsoleSystem.GameBoyAdvance => "gba",
        ConsoleSystem.PcEngine or ConsoleSystem.SuperGrafx or ConsoleSystem.PcEngineCd => "pce",
        ConsoleSystem.MasterSystem or ConsoleSystem.GameGear or ConsoleSystem.Sg1000 => "sms",
        _ => CoreCpus.Count > 0 ? CoreCpus[0].Type : SystemId(s),
    };

    /// <summary>Generic memType suffixes for space names (every system gets prefix + suffix, beside Mesen's own names).</summary>
    static string SpaceSuffix(string name) => name switch
    {
        "ram" or "wram" => "WorkRam", "sram" or "save" or "cartram" => "SaveRam", "vram" => "VideoRam", "vram2" => "VideoRam2",
        "cram" or "palette" or "cgram" => "PaletteRam", "oam" or "sprite" => "SpriteRam", "z80ram" => "Z80Ram", "vsram" => "VsRam",
        "prgram" => "PrgRam", "wordram" => "WordRam", "bram" => "BackupRam", "sdram" => "SdRam", "eeprom" => "Eeprom", "cmos" => "Cmos",
        "iram" => "InternalRam", "hram" => "HighRam", "aram" => "ApuRam", "ewram" => "ExtWorkRam", "iwram" => "IntWorkRam",
        "cdram" => "CdRam", "rom" => "Rom", "wram-banks" => "WorkRamBanks",
        _ => string.Concat(name.Split('-', '_', ' ').Where(p => p.Length > 0).Select(p => char.ToUpperInvariant(p[0]) + p[1..])),
    };

    /// <summary>The running core's Mesen memory types (made again when the core's spaces or processors change).</summary>
    MesenMem[] CoreMesenMem()
    {
        var spaces = Core.Memory;
        var cpus = CoreCpus;
        if (_cMemFor is (object a, object b) && ReferenceEquals(a, spaces) && ReferenceEquals(b, cpus)) return _cMem;
        var list = new List<MesenMem>();
        var sys = Core.System;
        string p = MesenPrefix(sys);
        void Add(string name, MemorySpace s, int cpu = -1, long baseAddr = 0)
        {
            if (list.Any(m => m.Name == name)) return;
            var sp = s;
            list.Add(new MesenMem
            {
                Name = name, Size = s.Size, Read = i => (uint)i < (uint)sp.Size ? sp.Peek(i) : (byte)0,
                Write = s.CanWrite ? (i, v) => { if ((uint)i < (uint)sp.Size) sp.Poke(i, v); } : null, Cpu = cpu, Base = baseAddr,
            });
        }
        // the processors' buses: the main one is the core's bus space, the others are read through the processor
        var bus = spaces.FirstOrDefault(m => m.Kind == MemoryKind.Bus);
        string mainType = cpus.Count > 0 ? cpus[0].Type : p;
        if (bus != null)
        {
            foreach (var n in new[] { mainType + "Memory", mainType + "Debug", p + "Memory", p + "Debug" }) Add(n, bus, 0, 0);
        }
        for (int i = 1; i < cpus.Count; i++)
        {
            var c = cpus[i];
            int ci = i;
            long size = Math.Min(c.MaxAddress + 1, int.MaxValue);
            foreach (var n in new[] { c.Type + "Memory", c.Type + "Debug" })
                list.Add(new MesenMem { Name = n, Size = (int)size, Read = a => cpus[ci].Peek(a) ?? 0, Cpu = ci, Base = 0 });
        }
        // the game's ROM
        if (CoreRom.Length > 0)
            list.Add(new MesenMem { Name = p + "PrgRom", Size = CoreRom.Length, Read = i => CoreRom.Span is var r && (uint)i < (uint)r.Length ? r[i] : (byte)0 });
        // Mesen's names, then prefix + suffix for every space
        int CpuOf(string type) { for (int i = 0; i < cpus.Count; i++) if (cpus[i].Type == type) return i; return -1; }
        foreach (var (spaceName, type) in MesenAliases(sys))
            if (spaces.FirstOrDefault(m => m.Name == spaceName) is { } s)
                Add(type, s, OnMainBus(s) ? 0 : -1, s.BaseAddress);
        if (sys == ConsoleSystem.SuperNes && CpuOf("gsu") is int gsu and >= 0 && spaces.FirstOrDefault(m => m.Name == "sram") is { } gram)
            Add("gsuWorkRam", gram, gsu, 0x700000); // the Super FX's game RAM: 70:0000 on the chip's bus
        if (sys == ConsoleSystem.SuperNes && CpuOf("sa1") is int sa1 and >= 0 && spaces.FirstOrDefault(m => m.Name == "iram") is { } iram)
            Add("sa1InternalRam", iram, sa1, 0x3000);
        if (sys == ConsoleSystem.SuperNes && CpuOf("spc") is int spc and >= 0 && spaces.FirstOrDefault(m => m.Name == "aram") is { } aram)
            Add("spcRam", aram, spc, 0);
        foreach (var s in spaces)
        {
            if (s.Kind is MemoryKind.Achievements or MemoryKind.Bus) continue;
            Add(p + SpaceSuffix(s.Name), s, OnMainBus(s) ? 0 : -1, s.BaseAddress);
        }
        _cMemFor = (spaces, cpus);
        return _cMem = [.. list];
    }

    /// <summary>The space sits at its base address on the main processor's bus (not on the PC Engine, whose spaces have physical
    /// addresses while its hooks see the HuC6280's logical ones).</summary>
    bool OnMainBus(MemorySpace s) =>
        s.BaseAddress > 0 && CoreCpus.Count > 0 && !RomFiles.IsPcEngineFamily(Core.System) && s.BaseAddress + (long)s.Size - 1 <= CoreCpus[0].MaxAddress;

    MesenMem CoreMem(CallbackArguments a, int i, string fn)
    {
        var mem = CoreMesenMem();
        if (a[i].IsNil()) return mem.Length > 0 ? mem[0] : throw new ScriptRuntimeException($"emu.{fn}: {ConsoleSystems.Name(Core.System)} has no CPU memory");
        int t = Int(a, i, fn);
        if ((uint)t >= (uint)mem.Length) throw new ScriptRuntimeException($"emu.{fn}: unknown memory type {t} on {ConsoleSystems.Name(Core.System)}");
        return mem[t];
    }

    static long CoreMemRead(MesenMem m, long addr, int n)
    {
        long v = 0;
        for (int k = 0; k < n; k++) v |= (long)m.Read((int)(addr + k)) << (8 * k);
        return v;
    }

    void CoreMemWrite(MesenMem m, long addr, int n, long v, string fn)
    {
        RequireWritable("emu." + fn);
        if (m.Write == null) throw new ScriptRuntimeException($"emu.{fn}: memory type {m.Name} is read-only");
        for (int k = 0; k < n; k++) m.Write((int)(addr + k), (byte)(v >> (8 * k)));
    }

    // ------------------------------------------------------------------ the Mesen API

    void RegisterCoreMesen(Table emu)
    {
        string sys = ConsoleSystems.Name(Core.System);
        var mem = CoreMesenMem();
        emu["memType"] = StrictEnum("memType", mem.Select((m, i) => (m.Name, i)),
            $"{sys} memory types: {string.Join(", ", mem.Select(m => m.Name))}");
        emu["cpuType"] = StrictEnum("cpuType", CoreCpuTypes(), $"{sys} processors: {string.Join(", ", CoreCpus.Select(c => c.Type))}");

        // ---- memory
        void Reader(string name, int n, Func<long, long> sign)
            => Fn(emu, name, a => { var m = CoreMem(a, 1, name); long v = CoreMemRead(m, (long)Math.Floor(Num(a, 0, name)), n); return D(a[2].CastToBool() ? sign(v) : v); });
        Reader("read", 1, v => (sbyte)v); Reader("readWord", 2, v => (short)v); Reader("readDword", 4, v => (int)v);
        emu["read8"] = emu["read"]; emu["read16"] = emu["readWord"]; emu["read32"] = emu["readDword"]; emu["readDWord"] = emu["readDword"];
        void Writer(string name, int n)
            => Fn(emu, name, a => { var m = CoreMem(a, 2, name); CoreMemWrite(m, (long)Math.Floor(Num(a, 0, name)), n, (long)Num(a, 1, name), name); return DynValue.Nil; });
        Writer("write", 1); Writer("writeWord", 2); Writer("writeDword", 4);
        emu["write8"] = emu["write"]; emu["write16"] = emu["writeWord"]; emu["write32"] = emu["writeDword"]; emu["writeDWord"] = emu["writeDword"];
        Fn(emu, "getMemorySize", a => D(CoreMem(a, 0, "getMemorySize").Size));

        // ---- memory callbacks on the system's processors
        Fn(emu, "addMemoryCallback", a => D(AddCoreMesenMemory(a)));
        Fn(emu, "removeMemoryCallback", a => RemoveMesenRef(a));

        // ---- state
        Fn(emu, "getState", a => DynValue.NewTable(CoreMesenState()));
        Fn(emu, "setState", a =>
        {
            var t = a[0].Type == DataType.Table ? a[0].Table : throw BadArg(0, "setState", "table", a[0]);
            RequireWritable("emu.setState");
            SetCoreMesenState(t);
            return DynValue.Nil;
        });

        // ---- input (Mesen ports count from 0; button names are the system's, any case)
        Fn(emu, "getInput", a =>
        {
            var t = CorePadTable(Int(a, 0, "getInput", 0) + 1, "", false);
            var low = NewTable();
            foreach (var pair in t.Pairs) if (pair.Key.Type == DataType.String) low[pair.Key.String.ToLowerInvariant()] = pair.Value;
            return DynValue.NewTable(low);
        });
        Fn(emu, "setInput", a =>
        {
            if (_env.NetplayActive) throw new ScriptRuntimeException("emu.setInput is disabled during netplay");
            if (_env.WriteBlocked() is { } why) throw new ScriptRuntimeException("emu.setInput is " + why);
            Table t; int port;
            if (a[0].Type == DataType.Table) { t = a[0].Table; port = Int(a, 1, "setInput", 0); }
            else { port = Int(a, 0, "setInput"); t = a[1].Type == DataType.Table ? a[1].Table : throw BadArg(1, "setInput", "table", a[1]); }
            SetCorePort(port + 1, t);
            return DynValue.Nil;
        });

        // ---- the screen (the system's picture pixels)
        Fn(emu, "getScreenSize", a =>
        {
            var t = NewTable();
            t["width"] = D(PictureWidth); t["height"] = D(PictureHeight);
            return DynValue.NewTable(t);
        });
        Fn(emu, "getDrawSurfaceSize", a =>
        {
            int surface = Int(a, 0, "getDrawSurfaceSize", _surface);
            int sc = surface == 1 ? _hudScale : 1;
            var t = NewTable();
            t["width"] = D(PictureWidth * sc); t["height"] = D(PictureHeight * sc);
            t["visibleWidth"] = D(PictureWidth * sc); t["visibleHeight"] = D(PictureHeight * sc);
            var ov = NewTable(); ov["top"] = D(0); ov["bottom"] = D(0); ov["left"] = D(0); ov["right"] = D(0);
            t["overscan"] = ov;
            return DynValue.NewTable(t);
        });
        Fn(emu, "getPixel", a =>
        {
            int x = Int(a, 0, "getPixel"), y = Int(a, 1, "getPixel");
            if ((uint)x >= (uint)PictureWidth || (uint)y >= (uint)PictureHeight) return D(0);
            return D(PicturePixel(x, y, "emu.getPixel") & 0xFFFFFF);
        });
        Fn(emu, "getScreenBuffer", a =>
        {
            int w = PictureWidth, h = PictureHeight;
            var vals = new DynValue[w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) vals[y * w + x] = D(PicturePixel(x, y, "emu.getScreenBuffer") & 0xFFFFFF);
            return DynValue.NewTable(_script!, vals);
        });
        Fn(emu, "setScreenBuffer", a =>
        {
            var t = a[0].Type == DataType.Table ? a[0].Table : throw BadArg(0, "setScreenBuffer", "table", a[0]);
            int w = PictureWidth, h = PictureHeight;
            var px = new uint[w * h];
            for (int i = 0; i < px.Length; i++)
            {
                var v = t.Get(i + 1);
                px[i] = v.Type == DataType.Number ? MesenColor(v, 0, "setScreenBuffer", 0) : 0;
            }
            _draw.Add(new OverlayCmd { Kind = OverlayKind.Image, Space = OverlaySpace.Nes, X1 = 0, Y1 = 0, X2 = w, Y2 = h, Pixels = px, ImageW = w, ImageH = h });
            return DynValue.Nil;
        });
        Fn(emu, "takeScreenshot", a =>
        {
            int w = PictureWidth, h = PictureHeight;
            var px = new uint[w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) px[y * w + x] = PicturePixel(x, y, "emu.takeScreenshot") | 0xFF000000;
            using var ms = new MemoryStream();
            Display.PngWriter.Write(ms, px, w, h);
            return DynValue.NewString(BytesToLua(ms.ToArray()));
        });

        // ---- misc
        Fn(emu, "getRomInfo", a =>
        {
            var t = NewTable();
            t["name"] = DynValue.NewString(_env.RomName);
            t["fileName"] = DynValue.NewString(_env.RomName);
            t["path"] = DynValue.NewString("");
            t["consoleType"] = DynValue.NewString(sys);
            t["crc32"] = D(Core.ContentCrc);
            t["prgChrCrc32Hash"] = D(Core.ContentCrc);
            t["size"] = D(CoreRom.Length);
            return DynValue.NewTable(t);
        });
        Fn(emu, "reset", a =>
        {
            RequireWritable("emu.reset");
            Core.Reset();
            foreach (var f in _onReset.ToArray()) { if (_script == null) break; CallFn(f); }
            return DynValue.Nil;
        });
        Fn(emu, "createSavestate", a => DynValue.NewString(BytesToLua(Core.SaveState())));
        emu["saveSavestate"] = emu["createSavestate"];
        Fn(emu, "loadSavestate", a => { LoadCoreState(LuaToBytes(Str(a, 0, "loadSavestate")), "loadSavestate"); return B(true); });
        Fn(emu, "saveSavestateAsync", a => { _mesenSlots[Int(a, 0, "saveSavestateAsync")] = Core.SaveState(); return DynValue.Nil; });
        Fn(emu, "loadSavestateAsync", a =>
        {
            if (!_mesenSlots.TryGetValue(Int(a, 0, "loadSavestateAsync"), out var d)) return B(false);
            LoadCoreState(d, "loadSavestateAsync");
            return B(true);
        });
        Fn(emu, "getSavestateData", a => _mesenSlots.TryGetValue(Int(a, 0, "getSavestateData"), out var d) ? DynValue.NewString(BytesToLua(d)) : DynValue.NewString(""));
        Fn(emu, "clearSavestateData", a => { _mesenSlots.Remove(Int(a, 0, "clearSavestateData")); return DynValue.Nil; });
    }

    void LoadCoreState(byte[] data, string fn)
    {
        RequireWritable("emu." + fn);
        if (_inBus) throw new ScriptRuntimeException("emu." + fn + " cannot be used from memory callbacks");
        if (_env.StateLoadBlocked() is { } why) throw new ScriptRuntimeException("emu." + fn + ": " + why);
        try { Core.LoadState(data); }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IOException)
        { throw new ScriptRuntimeException("emu." + fn + ": not a valid save state (" + ex.Message + ")"); }
        _env.StateLoaded();
        foreach (var f in _onLoad.ToArray()) { if (_script == null) break; CallFn(f, false, D(-1)); }
    }

    /// <summary>Mesen's setInput on another system: the keys are the layout's button names (any case); unknown keys are ignored,
    /// as Mesen does.</summary>
    void SetCorePort(int port, Table t)
    {
        var layout = Core.Input;
        if (port < 1 || port > Math.Min(layout.Ports.Count, _corePadMask.Length)) return;
        var names = layout.Ports[port - 1].Buttons;
        foreach (var pair in t.Pairs)
        {
            if (pair.Key.Type != DataType.String || pair.Value.IsNil()) continue;
            int bit = -1;
            for (int i = 0; i < names.Count; i++) if (string.Equals(names[i], pair.Key.String, StringComparison.OrdinalIgnoreCase)) { bit = i; break; }
            if (bit < 0) continue;
            uint m = 1u << bit;
            _corePadMask[port - 1] |= m;
            if (pair.Value.CastToBool()) _corePadBits[port - 1] |= m; else _corePadBits[port - 1] &= ~m;
            _corePadSet = true;
        }
    }

    Table CoreMesenState()
    {
        var t = NewTable();
        var cpus = CoreCpus;
        for (int i = 0; i < cpus.Count; i++)
        {
            var c = cpus[i];
            var sub = NewTable();
            for (int r = 0; r < c.Registers.Count; r++) sub[c.Registers[r].ToLowerInvariant()] = D(c.Get(r));
            if (sub.Get("pc").IsNil()) sub["pc"] = D(c.Pc);
            if (c.Cycles is long cy) sub["cycleCount"] = D(cy);
            t[c.Type] = sub;
            if (i == 0) t["cpu"] = sub;
            foreach (var pair in sub.Pairs)
            {
                t[c.Type + "." + pair.Key.String] = pair.Value;
                if (i == 0) t["cpu." + pair.Key.String] = pair.Value;
            }
        }
        var ppu = CoreVideoState();
        t["ppu"] = ppu;
        foreach (var pair in ppu.Pairs) t["ppu." + pair.Key.String] = pair.Value;
        t["frameCount"] = D(CoreFrameCount());
        t["consoleType"] = DynValue.NewString(ConsoleSystems.Name(Core.System));
        t["region"] = DynValue.NewString(Core.RegionName);
        return t;
    }

    void SetCoreMesenState(Table t)
    {
        var cpus = CoreCpus;
        for (int i = 0; i < cpus.Count; i++)
        {
            var c = cpus[i];
            for (int r = 0; r < c.Registers.Count; r++)
            {
                string k = c.Registers[r].ToLowerInvariant();
                DynValue v = t.Get(c.Type + "." + k);
                if (v.IsNil() && t.Get(c.Type).Type == DataType.Table) v = t.Get(c.Type).Table.Get(k);
                if (v.IsNil() && i == 0) v = t.Get("cpu." + k);
                if (v.IsNil() && i == 0 && t.Get("cpu").Type == DataType.Table) v = t.Get("cpu").Table.Get(k);
                if (v.CastToNumber() is double d && d != c.Get(r)) c.Set(r, (long)d);
            }
        }
    }

    /// <summary>emu.addMemoryCallback(fn, type, start, [end], [cpuType], [memType]) on another system: fn(address, value) on the
    /// processor's reads, writes or instructions. A memory type of a processor's bus picks that processor; a RAM type that sits
    /// at a known place on a bus (snesWorkRam at 7E:0000, gsuWorkRam at the Super FX's 70:0000, ...) takes offsets in it.</summary>
    int AddCoreMesenMemory(CallbackArguments a)
    {
        const string fn = "addMemoryCallback";
        var f = Callable(a, 0, fn);
        int type = Int(a, 1, fn);
        long lo = (long)Math.Floor(Num(a, 2, fn)), hi = a[3].IsNil() ? lo : (long)Math.Floor(Num(a, 3, fn));
        if (hi < lo) (lo, hi) = (hi, lo);
        RequireBusHooks("emu." + fn);
        int cpu = CpuArg(a[4], "emu." + fn);
        long offset = 0;
        if (!a[5].IsNil())
        {
            var m = CoreMem(a, 5, fn);
            if (m.Cpu < 0) throw new ScriptRuntimeException($"emu.{fn}: memory type {m.Name} is not on a processor's bus here (hook its CPU address instead)");
            if (a[4].IsNil()) cpu = m.Cpu;
            else if (cpu != m.Cpu) throw new ScriptRuntimeException($"emu.{fn}: memory type {m.Name} is on the {CoreCpus[m.Cpu].Name}, not the {CoreCpus[cpu].Name}");
            offset = m.Base;
        }
        var c = CoreCpus[cpu];
        if (type is 0 or 1 && !c.HasBus) throw new ScriptRuntimeException($"emu.{fn}: the {c.Name} has no bus to watch (exec callbacks only)");
        long max = c.MaxAddress;
        lo = Math.Clamp(lo + offset, 0, max); hi = Math.Clamp(hi + offset, lo, max);
        var h = new Hook { Lo = lo, Hi = hi, Cpu = cpu, Fn = f, Style = HookStyle.Mesen, Offset = (int)offset };
        switch (type)
        {
            case 0: _rd = _rd.Append(h).ToArray(); RebuildRw(1); break;
            case 1: _wr = _wr.Append(h).ToArray(); RebuildRw(2); break;
            case 2: _ex = _ex.Append(h).ToArray(); RebuildExec(); break;
            default: throw new ScriptRuntimeException($"emu.{fn}: unknown callback type {type} (read 0, write 1, exec 2)");
        }
        return MesenRef(() => RemoveHook(h));
    }
}
