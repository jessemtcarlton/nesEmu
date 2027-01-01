using N64Core;
using NesCore.Inspect.Cpu;
using NesCore.Systems;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// The selftest's Nintendo 64 pass: BeamRacer's own test cartridge (N64TestCartridge, written here in the .v64 byte order and
    /// zipped as .z64) opened through the main window; the system, the per-system menus with Emulation &gt; Nintendo 64, the
    /// cartridge's program running (its counter in RDRAM), the processor debugger's VR4300 and RSP, the viewers, and a save state.
    /// </summary>
    static int Nintendo64SelfTest(MainForm form, EmulatorHost host, string outDir, Action<Form, string> shot)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: n64: FAIL " + what); } }
        var z64 = N64TestCartridge.Build();
        string v64 = Path.Combine(outDir, "n64test.v64"), zip = Path.Combine(outDir, "n64test.zip");
        File.WriteAllBytes(v64, N64TestCartridge.InOrder(z64, wordSwapped: false));
        using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
        using (var w = z.CreateEntry("n64test.z64").Open()) w.Write(z64);
        try
        {
            _selftestErrors = new();
            if (!OpenAndRun(form, host, zip, 30)) { Check(false, "open " + zip); return 98; }
            Check(host.RunningSystem == ConsoleSystem.Nintendo64, "a zipped .z64 runs on the Nintendo 64");
            if (!OpenAndRun(form, host, v64, 120)) { Check(false, "open " + v64); return 98; }
            Check(host.RunningSystem == ConsoleSystem.Nintendo64 && host.N64 != null, "a byte-swapped .v64 runs on the Nintendo 64");
            Check(SystemMenusScoped(form, host, out var scopeWhy), "n64: " + scopeWhy); // Program.CloseGame.cs
            uint count;
            lock (host.EmuLock) count = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(host.N64!.Machine.Rdram.AsSpan(0x7000));
            Check(count > 0, $"the cartridge's program runs (its counter at RDRAM 7000h: {count})");
            var cpus = (host.Core as ICpuDebugger)?.DebugCpus;
            Check(cpus is { Count: 2 } && cpus[0].Name == "VR4300" && cpus[1].Name == "RSP", "the processor debugger lists the VR4300 and the RSP");
            Check(host.Core is NesCore.Inspect.ILayerInspector and NesCore.Inspect.ITileInspector, "the framebuffer and TMEM viewers have the console");
            shot(form, "n64-main");
            host.SaveState(9);
            long saved = host.FrameCounter;
            RunFrames(host, 60);
            host.LoadState(9);
            Check(host.FrameCounter == saved, "load state restores the frame");
            Check(_selftestErrors.Count == 0, "no errors");
        }
        finally { _selftestErrors = null; host.Paused = true; }
        Console.WriteLine($"selftest: n64 pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 99;
    }
}
