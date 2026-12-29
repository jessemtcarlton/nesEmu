using NesCore.HdPacks;
using NesCore.Systems;

namespace SmsCore;

/// <summary>HD packs: the VDP's tile capture (<see cref="SmsVdp.HdTiles"/>), mode 4 only.</summary>
public sealed partial class Sms : IHdTileCore
{
    /// <inheritdoc/>
    public HdTileCapture? HdTiles { get => Vdp.HdTiles; set => Vdp.HdTiles = value; }

    /// <inheritdoc/>
    public string HdPackSystem => Model == SmsModel.GameGear ? "gg" : "sms";
}
