namespace NesEmu;

/// <summary>The MSU-1 add-on's files of a Super NES game (its folder, or its zip): the game's MSU-1 data file and PCM tracks are
/// read beside the game as the game asks for them (<see cref="SnesCore.SnesMsuMedia"/>). Netplay can't check that both players have
/// the same files, so a game with them is not hosted and a joiner plays without them.</summary>
public sealed partial class EmulatorHost
{
}
