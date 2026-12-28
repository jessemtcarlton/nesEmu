using NesCore.Systems;
using PceCore;
using SmsCore;

/// <summary>inspecttest on the other cores' viewer interfaces (phase 2, step 2): the games they run the checks of
/// InspectTest.Systems.cs on.</summary>
static partial class InspectTest
{
    static void AddOtherGames(List<ViewerGame> games)
    {
        AddFile(games, "sms vdptest", Path.Combine(_root, "testroms", "sms", "vdptest", "VDPTEST.sms"), (d, n) => LoadSms(d, n, SmsModel.MasterSystem), 120, 0x08C00DA5);
        AddFile(games, "sms Sonic", Path.Combine(RomSets, "Sega - Master System - Mark III", "Sonic The Hedgehog (USA, Europe, Brazil) (En).zip"), (d, n) => LoadSms(d, n, SmsModel.MasterSystem), 900, 0xCDCA0EC7);
        AddFile(games, "gg Sonic", Path.Combine(RomSets, "Sega - Game Gear", "Sonic The Hedgehog (Japan, USA) (En).zip"), (d, n) => LoadSms(d, n, SmsModel.GameGear), 900, 0xA6F0DEC4);
        AddFile(games, "sg-1000 Bomb Jack", Path.Combine(RomSets, "Sega - SG-1000", "Bomb Jack (Japan, Australia) (Ja).zip"), (d, n) => LoadSms(d, n, SmsModel.Sg1000), 600, 0xBB8FFB13);
        AddFile(games, "pce Bonk", Path.Combine(RomSets, "NEC - PC Engine - TurboGrafx-16", "Bonk's Adventure (USA).zip"), (d, n) => LoadPce(d, n, false), 900, 0xDA417529);
        AddFile(games, "pce R-Type", Path.Combine(RomSets, "NEC - PC Engine - TurboGrafx-16", "R-Type (USA).zip"), (d, n) => LoadPce(d, n, false), 900, 0x9344AB54);
        AddFile(games, "sgx Daimakaimura", Path.Combine(RomSets, "NEC - PC Engine SuperGrafx", "Daimakaimura (Japan).zip"), (d, n) => LoadPce(d, n, true), 900, 0x3A5B1DCC);
    }

    static IConsoleCore LoadSms(byte[] data, string fileName, SmsModel model)
    {
        var system = model switch { SmsModel.GameGear => ConsoleSystem.GameGear, SmsModel.Sg1000 => ConsoleSystem.Sg1000, _ => ConsoleSystem.MasterSystem };
        var image = RomImage.Read(data, fileName, RomFiles.Extensions(system));
        var s = new Sms { SampleRate = 48000 };
        s.Load(image.Image, model, image.Name);
        return s;
    }

    static IConsoleCore LoadPce(byte[] data, string fileName, bool superGrafx)
    {
        var image = RomImage.Read(data, fileName, RomFiles.Extensions(superGrafx ? ConsoleSystem.SuperGrafx : ConsoleSystem.PcEngine));
        var p = new Pce { SampleRate = 48000 };
        p.Load(image.Image, superGrafx, image.Name);
        return p;
    }
}
