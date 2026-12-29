namespace CommodoreCore;

public sealed partial class Vic20
{
    protected override string DebugCpuName => "6502";
    protected override int DebugLine => Vic.Line;
}
