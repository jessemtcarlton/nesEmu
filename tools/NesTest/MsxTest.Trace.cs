using System.Globalization;
using MsxCore;
using NesCore.Systems;

// msxshot --trace: where a game goes, by address only (no ROM bytes, no disassembly): the BIOS entries it calls, its bank and
// slot changes, and the last addresses it ran.
static partial class MsxTest
{
    sealed class Trace
    {
        readonly Dictionary<int, (int Count, long First)> _calls = [];
        readonly List<string> _events = [];
        readonly ushort[] _ring = new ushort[64];
        readonly byte[] _banks = new byte[4];
        int _ringAt;
        ushort _prevPc;
        byte _slots;
        int _subSlots;
        bool _ramRun;
        long _lastFrame = -1;
        int _workRuns, _iffChanges, _nops, _slides, _slideAt;
        string _slideFrom = "";
        bool _iff;
        string _hooks = "";

        readonly HashSet<int> _lowReads = [];
        readonly Dictionary<int, int> _ins = [];
        Msx? _m;
        int _watchWrites;

        /// <summary>An address whose writes are listed (--watch), -1 for none.</summary>
        public int Watch = -1;

        /// <summary>The bus: OUT to the slot register and the game's reads of the BIOS's first bytes (data, not code).</summary>
        public void Bus(int a, int v)
        {
            var m = _m!;
            ushort pc = m.Cpu.PC;
            if (a >= 0x20000) { _ins.TryGetValue(a & 0xFF, out int n); _ins[a & 0xFF] = n + 1; return; }
            if (v >= 0 && a == Watch && _watchWrites++ < 8) Add(m.Frames, $"write to {a:X4} at PC {pc:X4} (slot of its page {m.SlotOfPage(a >> 14):X})");
            if (a == 0x100A8) Add(m.Frames, $"OUT A8h,{v:X2} at PC {pc:X4}");
            else if (a == 0xFFFF && v >= 0 && pc >= 0x4000) Add(m.Frames, $"subslot write {v:X2} at PC {pc:X4}");
            else if (v < 0 && a < 0x0160 && pc >= 0x4000 && m.SlotOfPage(0) == 0 && _lowReads.Add(a))
                Add(m.Frames, $"game reads BIOS byte {a:X4} at PC {pc:X4}");
            else if (v < 0 && (a is >= 0xF341 and <= 0xF344 or >= 0xFCC1 and <= 0xFCC8 or 0xFFFF) && pc is >= 0x4000 and < 0xF380 && _lowReads.Add(a))
                Add(m.Frames, $"game reads slot variable {a:X4} at PC {pc:X4}");
        }

        public void Attach(Msx m)
        {
            _m = m;
            m.StepProbe = Step;
            m.BusProbe = Bus;
        }

        public void Step(Msx m)
        {
            ushort pc = m.Cpu.PC;
            long frame = m.Frames;
            if (pc < 0x0160 && _prevPc >= 0x4000 && m.SlotOfPage(0) == 0)
            {
                _calls.TryGetValue(pc, out var c);
                _calls[pc] = (c.Count + 1, c.Count == 0 ? frame : c.First);
                if (c.Count == 0) Add(frame, $"first call of {pc:X4} (SP {m.Cpu.SP:X4}) after {Recent(8)}");
            }
            if (m.Cpu.Iff1 != _iff && _iffChanges < 60 && frame > 0)
            {
                _iffChanges++;
                Add(frame, $"interrupts {(m.Cpu.Iff1 ? "on" : "off")} at PC {pc:X4} after {Recent(6)}");
            }
            _iff = m.Cpu.Iff1;
            if (frame != _lastFrame)
            {
                _lastFrame = frame;
                // the hooks (FD9Ah-FFC9h, 5 bytes each) not left as RET: which ones the game set
                var set = new List<string>();
                for (int h = 0xFD9A; h < 0xFFCA; h += 5) if (m.Peek((ushort)h) != 0xC9) set.Add(h.ToString("X4", CultureInfo.InvariantCulture));
                string hooks = string.Join(" ", set);
                if (hooks != _hooks) { _hooks = hooks; Add(frame, "hooks set: " + (hooks.Length == 0 ? "none" : hooks)); }
            }
            if (pc is >= 0xF300 and < 0xF400 && _prevPc is < 0xF300 or >= 0xF400 && _workRuns < 8)
            {
                _workRuns++;
                Add(frame, $"runs in the work area at {pc:X4} (SP {m.Cpu.SP:X4}) after {Recent(8)}");
            }
            // a slide through empty memory (opcode 00h, NOP, 32 in a row): where it began and what ran before it
            if (pc != _prevPc)
            {
                if (m.Peek(pc) == 0)
                {
                    if (_nops++ == 0) { _slideAt = pc; _slideFrom = Recent(8); }
                    if (_nops == 32 && _slides++ < 8) Add(frame, $"slides through 00h bytes from {_slideAt:X4} (SP {m.Cpu.SP:X4}) after {_slideFrom}");
                }
                else _nops = 0;
            }
            if (pc != _prevPc) { _ring[_ringAt] = pc; _ringAt = (_ringAt + 1) % _ring.Length; }
            _prevPc = pc;
            if (!_ramRun && pc >= 0xC000) { _ramRun = true; Add(frame, $"first run in page 3 at {pc:X4}"); }
            if (m.PrimarySlots != _slots || m.SubSlots[3] != _subSlots)
            {
                _slots = m.PrimarySlots;
                _subSlots = m.SubSlots[3];
                Add(frame, $"slots {m.SlotOfPage(0):X}/{m.SlotOfPage(1):X}/{m.SlotOfPage(2):X}/{m.SlotOfPage(3):X} at PC {pc:X4}");
            }
            if (m.Cart is { } cart && !cart.Banks.AsSpan().SequenceEqual(_banks))
            {
                cart.Banks.CopyTo(_banks, 0);
                Add(frame, $"banks {_banks[0]:X2} {_banks[1]:X2} {_banks[2]:X2} {_banks[3]:X2} ({cart.Mapper}) at PC {pc:X4}");
            }
        }

        string Recent(int n)
        {
            var r = new List<string>();
            for (int i = n; i >= 1; i--) r.Add(_ring[(_ringAt - i + _ring.Length) % _ring.Length].ToString("X4", CultureInfo.InvariantCulture));
            return string.Join(" ", r);
        }

        void Add(long frame, string what)
        {
            if (_events.Count < 400) _events.Add($"  f{frame,5}: {what}");
        }

        public void Print()
        {
            Console.WriteLine("BIOS entries called from the game (entry: count, first frame):");
            foreach (var (pc, c) in _calls.OrderBy(k => k.Key))
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {pc:X4}: {c.Count} (f{c.First})"));
            Console.WriteLine("I/O reads (port: count): " + string.Join(" ", _ins.OrderBy(k => k.Key).Select(k => string.Create(CultureInfo.InvariantCulture, $"{k.Key:X2}:{k.Value}"))));
            Console.WriteLine("events:");
            foreach (var e in _events) Console.WriteLine(e);
            var last = new List<string>();
            for (int i = 0; i < _ring.Length; i++) last.Add(_ring[(_ringAt + i) % _ring.Length].ToString("X4", CultureInfo.InvariantCulture));
            Console.WriteLine("last addresses: " + string.Join(" ", last));
        }
    }
}

static partial class MsxTest
{
    /// <summary>msxmapscan &lt;dir&gt; [--frames N]: for each MegaROM in a folder (zips or .rom files), the board detected, the
    /// detector's evidence, and the writes that reached the cartridge in the first N frames (default 900), counted by 2 KB area
    /// of 4000h-BFFFh (exact 8000h / A000h / 77FFh writes counted apart): a black-box way to see which bank registers a game
    /// really uses.</summary>
    public static int MapScanCmd(string[] a)
    {
        if (a.Length < 2) { Console.WriteLine("msxmapscan <dir> [--frames N]"); return 2; }
        int frames = 900;
        for (int i = 2; i < a.Length; i++) if (a[i] == "--frames") frames = int.Parse(a[++i], CultureInfo.InvariantCulture);
        foreach (var f in Directory.GetFiles(a[1]).Order(StringComparer.Ordinal))
        {
            Msx m;
            try { m = Boot(f); }
            catch (InvalidDataException e) { Console.WriteLine($"{Path.GetFileName(f)}: {e.Message}"); continue; }
            if (m.Cart is not { } cart || cart.Mapper == MsxMapper.Plain) continue;
            var content = MsxContent.Open(File.ReadAllBytes(f), f);
            var (k, s, a8, a16) = MsxCartridge.Evidence(content.Data);
            var areas = new int[16];
            int exact8000 = 0, exactA000 = 0, at77ff = 0;
            cart.WriteProbe = (addr, v) =>
            {
                if (addr < 0x4000 || addr >= 0xC000) return;
                areas[(addr - 0x4000) >> 11]++;
                if (addr == 0x8000) exact8000++;
                if (addr == 0xA000) exactA000++;
                if (addr == 0x77FF) at77ff++;
            };
            var mapper0 = cart.Mapper;
            Frames(m, frames, fr => { var x = new InputFrame(); byte b = DiffTest.DefaultInput(fr); x[0] = b; x[1] = b; return x; });
            var sb = new System.Text.StringBuilder();
            for (int r = 0; r < 16; r++) if (areas[r] > 0) sb.Append(CultureInfo.InvariantCulture, $" {0x40 + r * 8:X2}:{areas[r]}");
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{Path.GetFileNameWithoutExtension(f)} | {content.Data.Length / 1024} KB | {mapper0}->{cart.Mapper} | ev K{k} S{s} A8:{a8} A16:{a16} | writes{sb} | x8000:{exact8000} xA000:{exactA000} 77FF:{at77ff}"));
        }
        return 0;
    }
}
