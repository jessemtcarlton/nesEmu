namespace GbCore;

/// <summary>
/// BeamRacer's own boot programs for the Game Boy (256 bytes) and the Game Boy Color (2304 bytes), written for this project
/// (src/GbCore/Boot/*.s, assembled by <c>NesTest gbboot build</c> into GbBootRoms.Data.cs; docs/cleanroom/GBBOOT.md). They show
/// a short BeamRacer intro and hand over to the cartridge in the documented post-boot state, the same one
/// <see cref="GameBoy.Load"/> sets up when no boot ROM is given. They do not show or check the Nintendo logo.
/// </summary>
public static partial class GbBootRoms
{
    /// <summary>The Game Boy boot program (a copy; pass it to <see cref="GameBoy.Load"/>).</summary>
    public static byte[] Dmg => (byte[])DmgImage.Clone();

    /// <summary>The Game Boy Color boot program (a copy).</summary>
    public static byte[] Cgb => (byte[])CgbImage.Clone();

    /// <summary>The built-in boot program for a cartridge on <paramref name="model"/> (Auto: Color for cartridges that support it,
    /// like <see cref="GameBoy.RequestedModel"/>).</summary>
    public static byte[] For(GbModel model, bool cartSupportsCgb) =>
        model == GbModel.Cgb || (model == GbModel.Auto && cartSupportsCgb) ? Cgb : Dmg;
}
