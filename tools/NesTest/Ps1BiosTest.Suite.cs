using System.Buffers.Binary;
using System.Text;
using NesCore.Media;
using Ps1Core;

/// <summary>ps1bios: the event, thread, interrupt, boot, file, memory card, font and save state checks.</summary>
static partial class Ps1BiosTest
{
    const uint EvDisabled = 0x1000, EvBusy = 0x2000, EvReady = 0x4000;

    static uint EvCb(Psx m, uint handle) => Peek32(m, 0x80000120) + (handle & 0xFFFF) * 0x1C;

    // ------------------------------------------------------------------ events

    static void Events(Ps1Bios bios, Ps1Bios? user)
    {
        var cases = new List<Case>
        {
            new("OpenEvent gives F1000000h + a free EvCB, disabled", m =>
            {
                uint h = B(m, 0x08, 0xF0001234, 0x10, 0x2000, 0);
                uint e = EvCb(m, h);
                return (h & 0xFFFF0000) == 0xF1000000 && Peek32(m, e) == 0xF0001234 && Peek32(m, e + 4) == EvDisabled && Peek32(m, e + 8) == 0x10
                    && Peek32(m, e + 12) == 0x2000 ? 1u : 0u;
            }, 1),
            new("EnableEvent, DeliverEvent (mode 2000h): ready; TestEvent gives 1 once", m =>
            {
                uint h = B(m, 0x08, 0xF0001235, 0x20, 0x2000, 0);
                B(m, 0x0C, h);
                bool busy = Peek32(m, EvCb(m, h) + 4) == EvBusy;
                uint t0 = B(m, 0x0B, h);
                B(m, 0x07, 0xF0001235, 0x20);
                bool ready = Peek32(m, EvCb(m, h) + 4) == EvReady;
                uint t1 = B(m, 0x0B, h), t2 = B(m, 0x0B, h);
                return busy && ready && t0 == 0 && t1 == 1 && t2 == 0 && Peek32(m, EvCb(m, h) + 4) == EvBusy ? 1u : 0u;
            }, 1),
            new("DeliverEvent of another spec leaves it busy", m =>
            {
                uint h = B(m, 0x08, 0xF0001236, 0x20, 0x2000, 0);
                B(m, 0x0C, h);
                B(m, 0x07, 0xF0001236, 0x40);
                return Peek32(m, EvCb(m, h) + 4);
            }, EvBusy),
            new("WaitEvent of a ready event gives 1 and makes it busy; of a disabled one 0", m =>
            {
                uint h = B(m, 0x08, 0xF0001237, 0x20, 0x2000, 0);
                uint w0 = B(m, 0x0A, h);
                B(m, 0x0C, h);
                B(m, 0x07, 0xF0001237, 0x20);
                uint w1 = B(m, 0x0A, h);
                return w0 == 0 && w1 == 1 && Peek32(m, EvCb(m, h) + 4) == EvBusy ? 1u : 0u;
            }, 1),
            new("DisableEvent, then a delivery is ignored", m =>
            {
                uint h = B(m, 0x08, 0xF0001238, 0x20, 0x2000, 0);
                B(m, 0x0C, h);
                B(m, 0x0D, h);
                B(m, 0x07, 0xF0001238, 0x20);
                return Peek32(m, EvCb(m, h) + 4);
            }, EvDisabled),
            new("mode 1000h: DeliverEvent calls the function and the event stays busy", m =>
            {
                Code_(m, Code, "fn:\n lui t0, 0x8010\n lw t1, 0x200(t0)\n nop\n addiu t1, t1, 1\n jr ra\n sw t1, 0x200(t0)");
                Poke32(m, Buf + 0x200, 0);
                uint h = B(m, 0x08, 0xF0001239, 0x20, 0x1000, Code);
                B(m, 0x0C, h);
                B(m, 0x07, 0xF0001239, 0x20);
                B(m, 0x07, 0xF0001239, 0x20);
                return Peek32(m, Buf + 0x200) == 2 && Peek32(m, EvCb(m, h) + 4) == EvBusy ? 1u : 0u;
            }, 1),
            new("UnDeliverEvent makes a ready event busy", m =>
            {
                uint h = B(m, 0x08, 0xF000123A, 0x20, 0x2000, 0);
                B(m, 0x0C, h);
                B(m, 0x07, 0xF000123A, 0x20);
                B(m, 0x20, 0xF000123A, 0x20);
                return Peek32(m, EvCb(m, h) + 4);
            }, EvBusy),
            new("CloseEvent frees the EvCB (the next OpenEvent reuses it)", m =>
            {
                uint h = B(m, 0x08, 0xF000123B, 0x20, 0x2000, 0);
                uint c = B(m, 0x09, h);
                uint h2 = B(m, 0x08, 0xF000123C, 0x20, 0x2000, 0);
                return c == 1 && h2 == h && Peek32(m, EvCb(m, h)) == 0xF000123C ? 1u : 0u;
            }, 1),
            new("OpenEvent with every EvCB in use gives -1", m =>
            {
                uint last = 0;
                for (int i = 0; i < 20; i++) last = B(m, 0x08, 0xF0002000, 1, 0x2000, 0);
                return last;
            }, 0xFFFFFFFF),
        };
        RunCases("event", cases, bios, user);
    }

    // ------------------------------------------------------------------ threads

    static void Threads(Ps1Bios bios)
    {
        var m = AtShell(bios);
        uint tcb = Peek32(m, 0x80000110);
        uint pcb = Peek32(m, 0x80000108);
        Check(Peek32(m, pcb) == tcb && Peek32(m, tcb) == 0x4000, "the PCB points at TCB 0, which is in use");
        // a thread that writes a mark and changes back to thread 0
        Code_(m, Code, """
            thread:
                    lui t0, 0x8010
                    addiu t1, zero, 0x55
                    sw t1, 0x300(t0)
            @loop:  lui a0, 0xFF00
                    addiu t1, zero, 0x10
                    addiu t2, zero, 0xB0
                    jalr t2
                    nop
                    lui t0, 0x8010
                    lw t1, 0x300(t0)
                    nop
                    addiu t1, t1, 0x11
                    sw t1, 0x300(t0)
                    b @loop
                    nop
            """);
        Poke32(m, Buf + 0x300, 0);
        uint h = B(m, 0x0E, Code, 0x801E0000, 0x80123450);
        uint t = tcb + (h & 0xFFFF) * 0xC0;
        Check(h == 0xFF000001 && Peek32(m, t) == 0x4000 && Peek32(m, t + 0x88) == Code && Peek32(m, t + 8 + 29 * 4) == 0x801E0000
            && Peek32(m, t + 8 + 28 * 4) == 0x80123450, $"OpenTh gives FF000001h, a used TCB with pc, sp, fp and gp ({h:X8})");
        uint r = B(m, 0x10, h);
        Check(r == 1 && Peek32(m, Buf + 0x300) == 0x55 && Peek32(m, pcb) == tcb, $"ChangeTh runs the thread, which changes back; the caller gets 1 ({r:X8}, mark {Peek32(m, Buf + 0x300):X})");
        B(m, 0x10, h);
        Check(Peek32(m, Buf + 0x300) == 0x66, "a second ChangeTh resumes the thread after its own ChangeTh");
        uint c = B(m, 0x0F, h);
        Check(c == 1 && Peek32(m, t) == 0x1000, "CloseTh frees the TCB");
        uint full = 0;
        for (int i = 0; i < 5; i++) full = B(m, 0x0E, Code, 0x801E0000, 0);
        Check(full == 0xFFFFFFFF, "OpenTh with every TCB in use gives -1");
    }

    // ------------------------------------------------------------------ exceptions and interrupts

    static void Interrupts(Ps1Bios bios, Ps1Bios? user)
    {
        var cases = new List<Case>
        {
            new("EnterCriticalSection after ExitCriticalSection gives 1, a second time 0", m =>
            {
                Code_(m, Code, " addiu a0, zero, 2\n syscall\n addiu a0, zero, 1\n syscall\n move t3, v0\n addiu a0, zero, 1\n syscall\n sll t3, t3, 4\n jr ra\n or v0, v0, t3");
                return Run(m, Code);
            }, 0x10),
            new("the vertical blank: an event F2000003h/2 becomes ready with interrupts on", m =>
            {
                C(m, 0x0A, 3, 1); // the vblank handler acknowledges and returns
                uint h = B(m, 0x08, 0xF2000003, 2, 0x2000, 0);
                B(m, 0x0C, h);
                Code_(m, Code, " addiu a0, zero, 2\n syscall\n lui t0, 0x1F80\n addiu t1, zero, 1\n sw t1, 0x1074(t0)\n jr ra\n nop");
                Run(m, Code);
                m.RunFrame();
                m.RunFrame();
                uint got = B(m, 0x0B, h);
                Code_(m, Code, " addiu a0, zero, 1\n syscall\n jr ra\n nop");
                Run(m, Code);
                return got;
            }, 1),
            new("timer 2 at its target: event F2000002h/2 (init_timer, enable_timer_irq)", m =>
            {
                C(m, 0x0A, 2, 1);
                uint h = B(m, 0x08, 0xF2000002, 2, 0x2000, 0);
                B(m, 0x0C, h);
                B(m, 0x02, 2, 0x100, 0x1000);
                B(m, 0x04, 2);
                Code_(m, Code, " addiu a0, zero, 2\n syscall\n jr ra\n nop");
                Run(m, Code);
                m.RunFrame();
                uint got = B(m, 0x0B, h);
                B(m, 0x05, 2);
                Code_(m, Code, " addiu a0, zero, 1\n syscall\n jr ra\n nop");
                Run(m, Code);
                return got;
            }, 1),
            new("SysEnqIntRP at priority 0: the element's first function runs on each interrupt, before the vblank handler", m =>
            {
                // element: next, func2, func1, pad; func1 counts and returns 0
                Code_(m, Code, "f1:\n lui t0, 0x8010\n lw t1, 0x400(t0)\n nop\n addiu t1, t1, 1\n sw t1, 0x400(t0)\n jr ra\n move v0, zero");
                uint el = Buf + 0x410;
                Poke32(m, Buf + 0x400, 0);
                C(m, 0x0A, 3, 1);
                Poke32(m, el, 0); Poke32(m, el + 4, 0); Poke32(m, el + 8, Code); Poke32(m, el + 12, 0);
                C(m, 0x02, 0, el);
                Code_(m, Code + 0x100, " addiu a0, zero, 2\n syscall\n lui t0, 0x1F80\n addiu t1, zero, 1\n sw t1, 0x1074(t0)\n jr ra\n nop");
                Run(m, Code + 0x100);
                for (int f = 0; f < 3; f++) m.RunFrame();
                Code_(m, Code + 0x100, " addiu a0, zero, 1\n syscall\n jr ra\n nop");
                Run(m, Code + 0x100);
                C(m, 0x03, 0, el);
                uint n = Peek32(m, Buf + 0x400);
                return n >= 3 ? 1u : n; // at least the three vertical blanks (other interrupts count too)
            }, 1),
            new("an unknown SYSCALL delivers F0000010h/4000h", m =>
            {
                uint h = B(m, 0x08, 0xF0000010, 0x4000, 0x2000, 0);
                B(m, 0x0C, h);
                Code_(m, Code, " addiu a0, zero, 0x77\n syscall\n jr ra\n nop");
                Run(m, Code);
                return B(m, 0x0B, h);
            }, 1),
            new("ReturnFromException keeps the registers (an interrupt in a loop that checks them)", m =>
            {
                Code_(m, Code, """
                            addiu a0, zero, 2
                            syscall
                            lui t0, 0x1F80
                            addiu t1, zero, 1
                            sw t1, 0x1074(t0)
                            lui s0, 0x1234
                            ori s0, s0, 0x5678
                            lui s1, 0x2000
                    @loop:  addiu s1, s1, -1
                            bne s0, s0, @bad
                            nop
                            lui t2, 0x1234
                            ori t2, t2, 0x5678
                            bne s0, t2, @bad
                            nop
                            bgtz s1, @loop
                            nop
                            addiu a0, zero, 1
                            syscall
                            jr ra
                            addiu v0, zero, 1
                    @bad:   addiu a0, zero, 1
                            syscall
                            jr ra
                            move v0, zero
                    """);
                C(m, 0x0A, 3, 1);
                // a bounded run: about four frames of the loop, then the result
                var c = m.Cpu;
                c.R[29] = Stack; c.R[31] = Stop; c.Jump(Code);
                c.BeforeInstruction = p => p != Stop;
                for (int f = 0; f < 4; f++) m.RunFrame();
                c.R[17] = 1; // end the loop
                for (int f = 0; f < 2 && c.Pc != Stop; f++) m.RunFrame();
                c.BeforeInstruction = null;
                return c.Pc == Stop ? c.R[2] : 0xDEADDEAD;
            }, 1),
        };
        RunCases("interrupt", cases, bios, user);
    }

    // ------------------------------------------------------------------ a synthetic disc

    /// <summary>An ISO 9660 image: "PLAYSTATION" in the volume descriptor, a root directory and one subdirectory, and the
    /// files given (path with one optional directory, contents).</summary>
    static byte[] Iso(params (string Path, byte[] Data)[] files)
    {
        int sectors = 24 + files.Sum(f => (f.Data.Length + 2047) / 2048 + 1);
        var data = new byte[sectors * 2048];
        var pvd = data.AsSpan(16 * 2048, 2048);
        pvd[0] = 1; "CD001"u8.CopyTo(pvd[1..]); "PLAYSTATION"u8.CopyTo(pvd[8..]);
        static int Record(Span<byte> at, int lba, int size, string name, bool dir)
        {
            int len = 33 + name.Length + (name.Length % 2 == 0 ? 1 : 0);
            at[0] = (byte)len;
            BinaryPrimitives.WriteInt32LittleEndian(at[2..], lba);
            BinaryPrimitives.WriteInt32LittleEndian(at[10..], size);
            at[25] = (byte)(dir ? 2 : 0);
            at[32] = (byte)name.Length;
            Encoding.ASCII.GetBytes(name).CopyTo(at[33..]);
            return len;
        }
        const int root = 20, sub = 21;
        Record(pvd[156..], root, 2048, "\0", true);
        int rp = 0, sp = 0, next = 24;
        rp += Record(data.AsSpan(root * 2048 + rp), root, 2048, "\0", true);
        rp += Record(data.AsSpan(root * 2048 + rp), root, 2048, "\u0001", true);
        string? subName = files.Select(f => f.Path.Contains('\\') ? f.Path[..f.Path.IndexOf('\\')] : null).FirstOrDefault(n => n != null);
        if (subName != null)
        {
            rp += Record(data.AsSpan(root * 2048 + rp), sub, 2048, subName, true);
            sp += Record(data.AsSpan(sub * 2048 + sp), sub, 2048, "\0", true);
            sp += Record(data.AsSpan(sub * 2048 + sp), root, 2048, "\u0001", true);
        }
        foreach (var (path, bytes) in files)
        {
            bool inSub = path.Contains('\\');
            string name = (inSub ? path[(path.IndexOf('\\') + 1)..] : path) + ";1";
            if (inSub) sp += Record(data.AsSpan(sub * 2048 + sp), next, bytes.Length, name, false);
            else rp += Record(data.AsSpan(root * 2048 + rp), next, bytes.Length, name, false);
            bytes.CopyTo(data, next * 2048);
            next += (bytes.Length + 2047) / 2048 + 1;
        }
        return data;
    }

    static CdImage Disc(params (string Path, byte[] Data)[] files) => CdImage.FromIso("test.iso", new MemoryStream(Iso(files)));

    /// <summary>A PS-X EXE: text at 80010000h (the words given), bss, the stack given (0 for SYSTEM.CNF's).</summary>
    static byte[] Exe(uint[] code, uint gp, uint stack, uint bss, uint bssSize, int pad = 0)
    {
        int text = Math.Max(0x800, (code.Length * 4 + pad + 0x7FF) & ~0x7FF);
        var exe = new byte[0x800 + text];
        "PS-X EXE"u8.CopyTo(exe);
        BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(0x10), 0x80010000);
        BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(0x14), gp);
        BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(0x18), 0x80010000);
        BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(0x1C), (uint)text);
        BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(0x28), bss);
        BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(0x2C), bssSize);
        BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(0x30), stack);
        for (int i = 0; i < code.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(exe.AsSpan(0x800 + i * 4), code[i]);
        for (int i = code.Length * 4; i < text; i++) exe[0x800 + i] = (byte)(i * 7);
        return exe;
    }

    /// <summary>Boots <paramref name="disc"/> on <paramref name="bios"/> until the CPU reaches 80010000h.</summary>
    static (Playstation Ps, bool At, int Frames) BootTo(Ps1Bios bios, CdImage disc, int max = 4000)
    {
        var ps = new Playstation { BiosFor = _ => bios };
        ps.LoadDiscs([disc], [("test", "test.iso")], 0);
        var m = ps.Machine;
        m.Cpu.BeforeInstruction = pc => pc != 0x80010000;
        int f = 0;
        while (f < max && m.Cpu.Pc != 0x80010000) { ps.RunFrame(); f++; }
        m.Cpu.BeforeInstruction = null;
        return (ps, m.Cpu.Pc == 0x80010000, f);
    }

    static void DiscBoot(Ps1Bios bios, Ps1Bios? user)
    {
        uint[] loop = [0x1000FFFF, 0];
        var exe = Exe(loop, 0x80020000, 0, 0x80018000, 0x100, pad: 5000);
        var cnf = Encoding.ASCII.GetBytes("BOOT = cdrom:\\GAME\\MAIN.EXE;1 hello\r\nTCB = 8\r\nEVENT = 20\r\nSTACK = 801FFE00\r\n");
        var disc = Disc(("SYSTEM.CNF", cnf), ("GAME\\MAIN.EXE", exe));
        var (ps, at, frames) = BootTo(bios, disc);
        var m = ps.Machine;
        Check(at, $"disc boot: SYSTEM.CNF's BOOT file (in a directory) starts at its entry ({frames} frames)");
        if (at)
        {
            Check(m.Cpu.R[29] == 0x801FFE00 && m.Cpu.R[30] == 0x801FFE00 && m.Cpu.R[28] == 0x80020000,
                $"disc boot: sp = fp = SYSTEM.CNF's STACK, gp from the header (sp {m.Cpu.R[29]:X8}, gp {m.Cpu.R[28]:X8})");
            Check(Peek32(m, 0x80000114) == 8 * 0xC0 && Peek32(m, 0x80000124) == 0x20 * 0x1C, "disc boot: TCB = 8 and EVENT = 20h set the tables");
            Check(PeekStr(m, 0x80000180) == "hello", $"disc boot: the BOOT line's argument at 180h (\"{PeekStr(m, 0x80000180)}\")");
            bool body = true;
            for (int i = 8; i < 6000; i += 97) body &= m.Peek8(0x80010000 + (uint)i) == exe[0x800 + i];
            bool bss = true;
            for (uint i = 0; i < 0x100; i += 4) bss &= Peek32(m, 0x80018000 + i) == 0;
            Check(body && bss, "disc boot: the program's text is in RAM and its bss is cleared");
            Check((m.Cpu.Sr & 0x401) == 0x401 || (m.Cpu.Sr & 1) == 1, $"disc boot: interrupts on at the entry (SR {m.Cpu.Sr:X8})");
        }
        if (user != null)
        {
            var (ups, uat, uframes) = BootTo(user, Disc(("SYSTEM.CNF", cnf), ("GAME\\MAIN.EXE", exe)), 6000);
            var um = ups.Machine;
            if (!uat) Diffs.Add("disc boot: the user's BIOS did not reach the synthetic disc's entry (its licence check, unverified)");
            else if (at)
            {
                foreach (int r in new[] { 28, 29, 30, 31, 4, 5 })
                    if (um.Cpu.R[r] != m.Cpu.R[r]) Diffs.Add($"disc boot: R{r} at the entry: user {um.Cpu.R[r]:X8}, built-in {m.Cpu.R[r]:X8}");
                if ((um.Cpu.Sr & 0xFFFF) != (m.Cpu.Sr & 0xFFFF)) Diffs.Add($"disc boot: SR at the entry: user {um.Cpu.Sr:X8}, built-in {m.Cpu.Sr:X8}");
                Console.WriteLine($"        (the user's BIOS reached the entry in {uframes} frames, the built-in in {frames})");
            }
        }
        // without SYSTEM.CNF: PSX.EXE
        var (_, at2, _) = BootTo(bios, Disc(("PSX.EXE", Exe(loop, 0, 0x801FFF00, 0, 0))));
        Check(at2, "disc boot: without SYSTEM.CNF, PSX.EXE");
        var ps4 = new Playstation { BiosFor = _ => bios };
        ps4.LoadBiosOnly();
        for (int f = 0; f < 120; f++) ps4.RunFrame();
        Check(!ps4.Machine.Gpu.DisplayOff, "no disc: the shell's screen is on");
    }

    // ------------------------------------------------------------------ files on the CD

    static void Files(Ps1Bios bios, Ps1Bios? user)
    {
        var big = new byte[5000];
        for (int i = 0; i < big.Length; i++) big[i] = (byte)(i * 13 + 5);
        var disc = Disc(("ROOT.TXT", Encoding.ASCII.GetBytes("root file")), ("DATA\\BIG.BIN", big), ("DATA\\B2.BIN", [1, 2, 3]));
        uint name = Buf, dst = Buf2, dir = Buf + 0x800;
        var cases = new List<Case>
        {
            new("open cdrom:\\DATA\\BIG.BIN;1 gives a handle of 2 or more", m => { PokeStr(m, name, "cdrom:\\DATA\\BIG.BIN;1"); return B(m, 0x32, name, 1) >= 2 ? 1u : 0u; }, 1),
            new("read 3000 bytes", m =>
            {
                PokeStr(m, name, "cdrom:\\DATA\\BIG.BIN;1");
                uint fd = B(m, 0x32, name, 1);
                uint n = B(m, 0x34, fd, dst, 3000);
                B(m, 0x36, fd);
                return n;
            }, 3000, m => PeekBytes(m, Buf2, 3000).SequenceEqual(big.AsSpan(0, 3000).ToArray())),
            new("lseek to 4000 and read past the end gives what is left", m =>
            {
                PokeStr(m, name, "cdrom:\\DATA\\BIG.BIN;1");
                uint fd = B(m, 0x32, name, 1);
                uint p = B(m, 0x33, fd, 4000, 0);
                uint n = B(m, 0x34, fd, dst, 2048);
                B(m, 0x36, fd);
                return p == 4000 ? n : 0xBAD;
            }, 1000, m => PeekBytes(m, Buf2, 1000).SequenceEqual(big.AsSpan(4000).ToArray())),
            new("open of a missing file gives -1", m => { PokeStr(m, name, "cdrom:\\NONE.BIN;1"); return B(m, 0x32, name, 1); }, 0xFFFFFFFF),
            new("firstfile / nextfile in DATA (*)", m =>
            {
                PokeStr(m, name, "cdrom:\\DATA\\*");
                var got = new List<string>();
                uint r = B(m, 0x42, name, dir);
                for (int i = 0; i < 5 && r != 0; i++) { got.Add(PeekStr(m, dir, 20) + "/" + Peek32(m, dir + 0x18)); r = B(m, 0x43, dir); }
                return string.Join(",", got) == "BIG.BIN;1/5000,B2.BIN;1/3" ? 1u : 0u;
            }, 1),
            new("CdGetLbn and CdReadSector", m =>
            {
                PokeStr(m, name, "\\DATA\\BIG.BIN;1");
                uint lbn = A(m, 0xA4, name);
                uint n = A(m, 0xA5, 2, lbn, dst);
                return n;
            }, 2, m => PeekBytes(m, Buf2, 4096).AsSpan(0, 4096).SequenceEqual(big.Concat(new byte[4096]).Take(4096).ToArray())),
            new("Load (A 42h) of a missing EXE gives 0", m => { PokeStr(m, name, "cdrom:\\NONE.EXE;1"); return A(m, 0x42, name, Buf + 0x900); }, 0),
        };
        var m = AtShell(bios, disc);
        var u = user != null ? AtShell(user, Disc(("ROOT.TXT", Encoding.ASCII.GetBytes("root file")), ("DATA\\BIG.BIN", big), ("DATA\\B2.BIN", [1, 2, 3]))) : null;
        foreach (var c in cases)
        {
            uint got = c.Do(m);
            bool after = c.After?.Invoke(m) ?? true;
            Check(got == c.Want && after, $"file: {c.Name} = {got:X8}" + (got == c.Want ? "" : $" (want {c.Want:X8})") + (after ? "" : ", memory wrong"));
            if (u != null)
            {
                uint ug = c.Do(u);
                bool ua = c.After?.Invoke(u) ?? true;
                if (ug != got || ua != after) Diffs.Add($"file {c.Name}: user BIOS {ug:X8}{(ua ? "" : " (memory differs)")}, built-in {got:X8}");
            }
        }
    }

    // ------------------------------------------------------------------ memory cards

    /// <summary>The card functions started as a game starts them (InitCard, StartCard, _bu_init).</summary>
    static void CardsOn(Psx m)
    {
        B(m, 0x4A, 0);
        B(m, 0x4B);
        A(m, 0x55);
        // interrupts on, the vertical blank enabled (as a game's library does)
        Code_(m, Code + 0x800, " addiu a0, zero, 2\n syscall\n lui t0, 0x1F80\n lw t1, 0x1074(t0)\n nop\n ori t1, t1, 1\n sw t1, 0x1074(t0)\n jr ra\n nop");
        Run(m, Code + 0x800);
    }

    static void Cards(Ps1Bios bios, Ps1Bios? user)
    {
        var m = AtShell(bios);
        Ps1Kernel.FormatCard(m.Sio.Cards.AsSpan(0, Sio.CardSize)); // before _bu_init, which then clears the card's fresh flag
        CardsOn(m);
        var save = new byte[0x2000];
        for (int i = 0; i < save.Length; i++) save[i] = (byte)(i * 31 + 7);
        "SC"u8.CopyTo(save);
        PokeBytes(m, Buf2, save);
        PokeStr(m, Buf, "bu00:BESLUS-99999TEST");
        uint fd = B(m, 0x32, Buf, 0x200 | (1u << 16));
        Check(fd >= 2 && fd < 16, $"card: open with create (1 block) gives a handle ({fd:X})");
        uint w = B(m, 0x35, fd, Buf2, 0x2000);
        B(m, 0x36, fd);
        var card = m.Sio.Cards;
        Check(w == 0x2000 && card[0x80] == 0x51 && BinaryPrimitives.ReadUInt32LittleEndian(card.AsSpan(0x84)) == 0x2000
            && card[0x88] == 0xFF && card[0x89] == 0xFF && Encoding.ASCII.GetString(card, 0x8A, 20).StartsWith("BESLUS-99999TEST", StringComparison.Ordinal)
            && card.AsSpan(0x2000, 0x2000).SequenceEqual(save), "card: the file is in block 1 and its directory frame as psx-spx lays it out");
        byte x = 0;
        for (int i = 0; i < 0x7F; i++) x ^= card[0x80 + i];
        Check(card[0xFF] == x && card[0] == 'M' && card[1] == 'C', "card: the directory frame's checksum, the MC header");
        PokeBytes(m, Buf2, new byte[0x2000]);
        fd = B(m, 0x32, Buf, 1);
        uint rd = B(m, 0x34, fd, Buf2, 0x2000);
        B(m, 0x36, fd);
        Check(rd == 0x2000 && PeekBytes(m, Buf2, 0x2000).SequenceEqual(save), "card: the file reads back");
        PokeStr(m, Buf + 0x100, "bu00:*");
        uint d = B(m, 0x42, Buf + 0x100, Buf + 0x200);
        Check(d == Buf + 0x200 && PeekStr(m, Buf + 0x200) == "BESLUS-99999TEST" && Peek32(m, Buf + 0x218) == 0x2000 && B(m, 0x43, Buf + 0x200) == 0,
            "card: firstfile finds it with its size; nextfile ends");
        PokeStr(m, Buf + 0x100, "bu00:BESLUS-99999NEW");
        Check(B(m, 0x44, Buf, Buf + 0x100) == 1 && Encoding.ASCII.GetString(card, 0x8A, 16) == "BESLUS-99999NEW\0", "card: rename");
        Check(B(m, 0x45, Buf + 0x100) == 1 && card[0x80] == 0xA1, "card: erase marks the entry deleted (A1h)");
        Check(B(m, 0x46, Buf + 0x100) == 1 && card[0x80] == 0x51, "card: undelete");
        uint s = B(m, 0x4E, 0, 200, Buf2); // a frame of block 3, which no file uses
        for (int f = 0; f < 4; f++) m.RunFrame();
        Check(s == 1 && card.AsSpan(200 * 128, 128).SequenceEqual(save.AsSpan(0, 128)), "card: write_card_sector (B 4Eh) writes a frame");
        PokeBytes(m, Buf2 + 0x1000, new byte[128]);
        s = B(m, 0x4F, 0, 200, Buf2 + 0x1000);
        for (int f = 0; f < 4; f++) m.RunFrame();
        Check(s == 1 && PeekBytes(m, Buf2 + 0x1000, 128).SequenceEqual(save.AsSpan(0, 128).ToArray()), "card: read_card_sector (B 4Fh) reads it back");
        if (user == null) { Console.WriteLine("        (no --bios: the card was not read by the user's BIOS)"); return; }
        // the same card in the user's BIOS: the file must be there and read back
        var u = AtShell(user);
        card.CopyTo(u.Sio.Cards, 0); // in the slot before the card functions start (they read the directory then)
        CardsOn(u);
        for (int f = 0; f < 60; f++) u.RunFrame();
        PokeStr(u, Buf, "bu00:BESLUS-99999NEW");
        PokeBytes(u, Buf2, new byte[0x2000]);
        uint ufd = B(u, 0x32, Buf, 1);
        uint urd = ufd < 16 ? B(u, 0x34, ufd, Buf2, 0x2000) : 0;
        if (ufd < 16) B(u, 0x36, ufd);
        Check(urd == 0x2000 && PeekBytes(u, Buf2, 0x2000).SequenceEqual(save), $"card: a file the built-in BIOS wrote reads back in the user's BIOS ({ufd:X}, {urd:X})");
        // and the other way: the user's BIOS writes, the built-in reads
        var save2 = save.Select(b => (byte)(b ^ 0x5A)).ToArray();
        PokeBytes(u, Buf2, save2);
        PokeStr(u, Buf, "bu00:BESLUS-88888USER");
        ufd = B(u, 0x32, Buf, 0x200 | (1u << 16));
        uint uw = ufd < 16 ? B(u, 0x35, ufd, Buf2, 0x2000) : 0;
        if (ufd < 16) B(u, 0x36, ufd);
        for (int f = 0; f < 30; f++) u.RunFrame();
        var m2 = AtShell(bios);
        u.Sio.Cards.CopyTo(m2.Sio.Cards, 0);
        CardsOn(m2);
        PokeStr(m2, Buf, "bu00:BESLUS-88888USER");
        uint fd2 = B(m2, 0x32, Buf, 1);
        uint rd2 = fd2 < 16 ? B(m2, 0x34, fd2, Buf2, 0x2000) : 0;
        Check(uw == 0x2000 && rd2 == 0x2000 && PeekBytes(m2, Buf2, 0x2000).SequenceEqual(save2),
            $"card: a file the user's BIOS wrote reads back in the built-in BIOS ({uw:X}, {rd2:X})");
    }

    // ------------------------------------------------------------------ fonts

    static void Fonts(Ps1Bios bios)
    {
        var img = bios.Image;
        static int Ink(ReadOnlySpan<byte> g) { int n = 0; foreach (var b in g) n += System.Numerics.BitOperations.PopCount(b); return n; }
        int a = Ps1Kanji.Offset(0x8260, out _); // full-width A, set 2
        int kanji = Ps1Kanji.Offset(0x889F, out _); // the first level 1 kanji, set 3
        Check(Ink(img.AsSpan(Ps1BuiltInBios.Charset2 + a, 30)) > 10, "font: Krom2RawAdd's full-width A has a glyph in set 2");
        Check(Ink(img.AsSpan(Ps1BuiltInBios.Charset3 + kanji, 30)) > 20, "font: the first kanji has a glyph in set 3");
        Check(Ink(img.AsSpan(Ps1BuiltInBios.Charset4 + ('A' - 0x20) * 15, 15)) > 5 && Ink(img.AsSpan(Ps1BuiltInBios.Charset4, 15)) == 0
            && Ink(img.AsSpan(Ps1BuiltInBios.Charset4 + 15, 15)) > 0, "font: set 4 has the 8x15 ASCII glyphs from the space on");
        Check(Encoding.ASCII.GetString(img, Ps1BuiltInBios.VersionOffset, 9) == "BeamRacer", "the version text at BFC7FF32h");
    }

    // ------------------------------------------------------------------ save states and determinism

    static uint Hash(Psx m)
    {
        uint h = 2166136261;
        foreach (var b in m.Ram) h = (h ^ b) * 16777619;
        foreach (var r in m.Cpu.R) h = (h ^ r) * 16777619;
        return h ^ (uint)m.Cycles;
    }

    static void States(Ps1Bios bios)
    {
        // a program that calls the kernel each frame (VSync-like: TestEvent on the vblank event, then a file read)
        var exe = Exe([0x1000FFFF, 0], 0, 0x801FFF00, 0, 0);
        CdImage D() => Disc(("SYSTEM.CNF", Encoding.ASCII.GetBytes("BOOT = cdrom:\\PSX.EXE;1\r\n")), ("PSX.EXE", exe));
        uint run1, run2;
        {
            var ps = new Playstation { BiosFor = _ => bios };
            ps.LoadDiscs([D()], [("t", "t.iso")], 0);
            for (int f = 0; f < 200; f++) ps.RunFrame();
            run1 = Hash(ps.Machine);
        }
        {
            var ps = new Playstation { BiosFor = _ => bios };
            ps.LoadDiscs([D()], [("t", "t.iso")], 0);
            for (int f = 0; f < 200; f++) ps.RunFrame();
            run2 = Hash(ps.Machine);
        }
        Check(run1 == run2, "determinism: two boots are the same after 200 frames");
        {
            // states taken every other frame while the boot program loads (about 50 sectors, so most of them in the middle of
            // a read: the kernel's own work in progress must be in the state), each played on for 20 frames both ways
            var big = Exe([0x1000FFFF, 0], 0, 0x801FFF00, 0, 0, pad: 100_000);
            var ps = new Playstation { BiosFor = _ => bios };
            ps.LoadDiscs([Disc(("SYSTEM.CNF", Encoding.ASCII.GetBytes("BOOT = cdrom:\\PSX.EXE;1\r\n")), ("PSX.EXE", big))], [("t", "t.iso")], 0);
            var m = ps.Machine;
            int bad = 0, taken = 0;
            for (int f = 0; f < 40 && m.Kernel.BootedAt == 0; f += 2)
            {
                ps.RunFrame();
                ps.RunFrame();
                var st = ps.SaveState();
                for (int k = 0; k < 20; k++) ps.RunFrame();
                uint a = Hash(m);
                ps.LoadState(st);
                for (int k = 0; k < 20; k++) ps.RunFrame();
                if (Hash(m) != a) bad++;
                taken++;
                ps.LoadState(st);
            }
            Check(bad == 0 && taken >= 5, $"save state: {taken} states taken while the boot program loads play on the same ({bad} differ)");
        }
    }
}
