using System.Diagnostics;
using NesCore.Systems;
using SmsCore;

// The compat sweep's runner for the Sega 8-bit core (SG-1000, Master System, Game Gear).
static partial class CompatTest
{
    /// <summary>Scripted pad for the Sega consoles: button 1 taps (Start on the Game Gear; Pause would pause the game), button 2
    /// taps, then walk right.</summary>
    internal static byte SmsScriptedInput(int f, SmsModel model)
    {
        byte b = 0;
        int t = f % 600;
        if (f >= 240 && t is >= 0 and < 8) b |= model == SmsModel.GameGear ? Sms.ButtonStart : Sms.Button1;
        if (f >= 240 && t is >= 150 and < 158) b |= Sms.Button1;
        if (f >= 240 && t is >= 300 and < 308) b |= Sms.Button2;
        if (f >= 900 && t is >= 100 and < 260) b |= Sms.ButtonRight;
        return b;
    }

    static Result RunSms(string rom, ConsoleSystem sys, int frames, double seconds, string? shots, Stopwatch sw)
    {
        string sysName = sys switch { ConsoleSystem.Sg1000 => "SG", ConsoleSystem.GameGear => "GG", _ => "SMS" };
        var sms = new Sms { DiscardOutput = false };
        try
        {
            var (data, name) = SmsTest.ReadRom(rom, sys);
            sms.Load(data, SmsTest.ModelOf(sys), name);
        }
        catch (Exception ex) { return new Result(rom, sysName, "", 0, -1, "loadfail", ex.GetType().Name + ": " + ex.Message, 0, 0, 0, 0, 0, 0, 0, 0, sw.Elapsed.TotalSeconds); }
        string hw = (sms.Japanese ? "J-" : "") + (sms.Pal ? "PAL" : "NTSC") + "/" + sms.Mapper;
        if (frames <= 0) frames = (int)Math.Round(seconds * sms.FrameRate);
        var layers = LayerCheck.For(sms);
        var p = new Probe();
        string status = "ok", detail = "";
        int stuckSince = -1;
        try
        {
            for (int f = 0; f < frames; f++)
            {
                sms.SetButtons(0, SmsScriptedInput(f, sms.Model));
                layers?.Before();
                sms.RunFrame();
                layers?.After();
                p.After(sms.FrameBuffer, sms.FrameWidth * sms.FrameHeight, sms.ReadSamples, true);
                bool stuck = sms.Cpu.Halted && !sms.Cpu.Iff1;
                if (!stuck) stuckSince = -1;
                else if (stuckSince < 0) stuckSince = f;
            }
        }
        catch (Exception ex) { status = "exception"; detail = ex.GetType().Name + ": " + ex.Message; }
        if (status == "ok" && stuckSince >= 0 && frames - stuckSince >= 300) { status = "hang"; detail = $"HALT with interrupts off since frame {stuckSince} PC=${sms.Cpu.PC:X4}"; }
        return Finish(rom, sysName, hw, sms.ContentCrc, (int)sms.Mapper, status, detail, sms.FrameBuffer, sms.FrameWidth, sms.FrameHeight, p, frames, shots, sw, layers);
    }
}
