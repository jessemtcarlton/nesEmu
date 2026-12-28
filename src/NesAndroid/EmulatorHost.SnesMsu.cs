using SnesCore;

namespace NesAndroid;

/// <summary>The MSU-1 files beside the Super NES game being opened (the activity sets it for the load: they are documents beside the
/// game in its library folder, or the zip's entries). Netplay games never get them: a joiner plays without them, and a host whose game
/// has them refuses to host (<see cref="SnesMsuMedia.NetplayRefusal"/>).</summary>
public partial class EmulatorHost
{
    /// <summary>Set by the activity for the duration of a load (null otherwise).</summary>
    public SnesMsuMedia? MsuMedia;
}
