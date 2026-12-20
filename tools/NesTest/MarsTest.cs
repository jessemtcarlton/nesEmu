// marstest <rom> [--frames N] [--trace] [--shot <png>] [--input]
//   One 32X game on the Mega Drive core with its 32X: runs N frames (default 300), then prints the state of both SH-2s and
//   the 68000 and the 32X's registers; --trace prints the 68000's accesses to the 32X's registers during the first frames (a
//   black-box view of the cartridge's own start-up code); --shot saves the last picture.
static class MarsTest
{
    public static int Run(string[] a)
    {
        if (a.Length < 2) { Console.WriteLine("marstest <rom> [--frames N] [--trace] [--shot <png>] [--input]"); return 2; }
        string rom = a[1];
        int frames = 300;
        bool trace = false, input = false;
        string? shot = null;
        for (int i = 2; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--frames": frames = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--trace": trace = true; break;
                case "--input": input = true; break;
                case "--shot": shot = a[++i]; break;
            }
        }
        var md = MdTest.Boot(rom, discard: true);
        var mars = md.Mars;
        if (mars == null) { Console.WriteLine("not a 32X game"); return 1; }
        if (trace) md.MarsTrace = (w, addr, v) => Console.WriteLine($"  f{md.FrameCount} 68k {(w ? "W" : "R")} {addr:X6} {(w ? "=" : "->")} {v:X4}  PC {md.Cpu.PC:X6}  SH {mars.Master.PC:X8}/{mars.Slave.PC:X8}");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int f = 0; f < frames; f++)
        {
            if (input) md.SetButtons(0, MdTest.ScriptedInput(f));
            md.RunFrame();
            if (trace && f == 20) md.MarsTrace = null;
        }
        double ms = sw.Elapsed.TotalMilliseconds / frames;
        Console.WriteLine($"{Path.GetFileName(rom)}: {frames} frames, {ms:F2} ms/frame");
        Console.WriteLine($"68000 PC {md.Cpu.PC:X6} SR {md.Cpu.SR:X4}  master PC {mars.Master.PC:X8} SR {mars.Master.SR:X3} sleeping {mars.Master.Sleeping}  slave PC {mars.Slave.PC:X8} SR {mars.Slave.SR:X3}");
        Console.WriteLine($"  instructions: master {mars.Master.Instructions}, slave {mars.Slave.Instructions}");
        Console.WriteLine("  " + mars.Describe());
        if (shot != null) GbaTest.SavePng(shot, md.FrameBuffer, md.FrameWidth, md.FrameHeight);
        return 0;
    }
}
