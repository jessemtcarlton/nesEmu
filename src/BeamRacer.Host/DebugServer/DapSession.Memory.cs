using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace NesEmu.DebugServer;

// disassemble, readMemory and writeMemory: a processor's address space through its side-effect-free reads, or one of the console's
// memory spaces ("r3:0x0").
public sealed partial class DapSession
{
    const int MaxRead = 1 << 16;

    void ReadMemory(JsonObject req, JsonObject args)
    {
        var t = TargetOrThrow();
        var (cpu, region, at) = ParseRef((string?)args["memoryReference"]);
        at += (long?)args["offset"] ?? 0;
        int count = Math.Clamp((int?)args["count"] ?? 0, 0, MaxRead);
        var data = new byte[count];
        int unreadable = 0, start = 0;
        long first = at;
        lock (t.Lock)
        {
            if (region >= 0)
            {
                if (region >= t.Regions.Count) throw new ArgumentException($"no memory space r{region}");
                var r = t.Regions[region];
                // bytes before the space are unreadable; PeekBlock leaves the ones after it 0 and says how many it read
                if (at < 0) start = (int)Math.Min(count, -at);
                long from = at + start;
                int n = from < r.Size ? r.PeekBlock((int)from, data.AsSpan(start)) : 0;
                unreadable = count - start - n;
                count = start + n;
            }
            else
            {
                if (cpu >= t.Cpus.Count) throw new ArgumentException($"no processor {cpu}");
                var dc = t.Cpus[cpu];
                long limit = dc.AddressBits >= 63 ? long.MaxValue : 1L << dc.AddressBits;
                int n = 0;
                if (at < 0) { start = (int)Math.Min(count, -at); }
                for (int i = start; i < count && at + i < limit; i++, n++) data[i] = dc.Peek(at + i);
                unreadable = count - start - n;
                count = start + n;
            }
        }
        first += start; // bytes before address 0 are left out: the data starts at the first readable one
        var body = new JsonObject
        {
            ["address"] = Hex(first),
            ["data"] = Convert.ToBase64String(data, start, count - start),
        };
        if (unreadable > 0) body["unreadableBytes"] = unreadable;
        Respond(req, body);
    }

    void WriteMemory(JsonObject req, JsonObject args)
    {
        var t = TargetOrThrow();
        if (_host.Refusal is { } refusal) throw new InvalidOperationException(refusal);
        var (cpu, region, at) = ParseRef((string?)args["memoryReference"]);
        at += (long?)args["offset"] ?? 0;
        byte[] data;
        try { data = Convert.FromBase64String((string?)args["data"] ?? ""); }
        catch (FormatException) { throw new FormatException("the data is not base64"); }
        if (data.Length > MaxRead) throw new ArgumentException($"at most {MaxRead} bytes a write");
        lock (t.Lock)
        {
            if (region >= 0)
            {
                if (region >= t.Regions.Count) throw new ArgumentException($"no memory space r{region}");
                var r = t.Regions[region];
                if (!r.CanWrite) throw new InvalidOperationException($"{r.Name} cannot be written");
                if (at < 0 || at + data.Length > r.Size) throw new ArgumentException($"the write runs outside {r.Name}");
                r.PokeBlock((int)at, data);
            }
            else if (!t.WriteMemory(cpu, at, data)) throw new InvalidOperationException("This processor's memory cannot be written here (use a memory space from the Memory scope)");
        }
        Respond(req, new JsonObject { ["bytesWritten"] = data.Length });
        Event("invalidated", new JsonObject { ["areas"] = new JsonArray("variables") });
    }

    void Disassemble(JsonObject req, JsonObject args)
    {
        var t = TargetOrThrow();
        var (cpu, region, at) = ParseRef((string?)args["memoryReference"]);
        if (region >= 0) throw new ArgumentException("disassembly needs a processor address");
        if (cpu >= t.Cpus.Count) throw new ArgumentException($"no processor {cpu}");
        at += (long?)args["offset"] ?? 0;
        int skip = (int?)args["instructionOffset"] ?? 0;
        int count = Math.Clamp((int?)args["instructionCount"] ?? 0, 0, 4096);
        var list = new JsonArray();
        lock (t.Lock)
        {
            var dc = t.Cpus[cpu];
            long limit = dc.AddressBits >= 63 ? long.MaxValue : 1L << dc.AddressBits;
            int unit = dc.Disassembler.Name switch { "ARM7TDMI" => (dc.DisasmMode & NesCore.Inspect.Cpu.DisasmArm7.Thumb) != 0 ? 2 : 4, "68000" or "SH-2" or "V810" or "Jaguar GPU" or "Jaguar DSP" => 2, _ => 1 };
            // backwards: there is no reliable way to decode backwards on these sets, so start an estimated distance before and
            // decode forwards (the IDE asks again as the user scrolls)
            long pos = at;
            if (skip < 0) pos = at + (long)skip * (unit == 1 ? 2 : unit);
            else for (int i = 0; i < skip && pos < limit; i++) pos += Math.Max(unit, dc.Disassemble(pos).Length);
            pos -= pos % unit;
            for (int i = 0; i < count; i++)
            {
                if (pos < 0 || pos >= limit)
                {
                    list.Add(new JsonObject { ["address"] = Hex(Math.Max(0, pos)), ["instruction"] = "??", ["presentationHint"] = "invalid" });
                    pos += unit;
                    continue;
                }
                var line = dc.Disassemble(pos);
                int len = Math.Max(1, line.Length);
                var bytes = new StringBuilder();
                for (int b = 0; b < len; b++) { if (b > 0) bytes.Append(' '); bytes.Append(dc.Peek(pos + b).ToString("X2", CultureInfo.InvariantCulture)); }
                var o = new JsonObject { ["address"] = Hex(pos), ["instructionBytes"] = bytes.ToString(), ["instruction"] = line.Text };
                long rom = t.RomOffsetOf(cpu, pos);
                if (t.Symbols.SymbolAt(pos, rom) is { } sym) o["symbol"] = sym.Name;
                if (t.Symbols.LineAt(pos, rom) is { } loc)
                {
                    o["location"] = new JsonObject { ["path"] = loc.File, ["name"] = Path.GetFileName(loc.File) };
                    o["line"] = loc.Line;
                }
                list.Add(o);
                pos += len;
            }
        }
        Respond(req, new JsonObject { ["instructions"] = list });
    }
}
