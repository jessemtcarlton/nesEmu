namespace CommodoreCore;

public sealed partial class C64
{
    protected override Drive1541? DebugDrive => TrueDrive;
    protected override string DebugCpuName => "6510";
    protected override int DebugLine => Vic.Line;
}
