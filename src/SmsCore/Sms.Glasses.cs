using NesCore;
using NesCore.Systems;

namespace SmsCore;

// The Master System's 3-D glasses (SegaScope 3-D) plug into the card slot and are driven by writes to $FFF8 (the hardware ignores
// the low two address bits, so $FFF8-$FFFB): bit 0 = 1 opens the left shutter (right one dark), 0 the right shutter (SMS Power,
// "3D Glasses"). The address is RAM as well, so the write also lands in RAM. Games switch the shutters every frame in vblank;
// the eye selected when a frame is finished is the eye it was drawn for. There is no way to detect the glasses: a game drives
// them by alternating the bit (ShutterGlasses), which ordinary games never do there. Master System / Mark III only.
public sealed partial class Sms : IStereoCore
{
    /// <summary>The last picture of each eye while a game drives the glasses (presentation only).</summary>
    [NonState] readonly ShutterGlasses _glasses = new();
    /// <summary>The last write to $FFF8-$FFFB selected the right eye. Not state: games write it every frame.</summary>
    [NonState] bool _glassesRight;

    /// <summary>The game drives the 3-D glasses (alternated the shutters within the last half second).</summary>
    public bool StereoActive => _glasses.Active && Model == SmsModel.MasterSystem;
    StereoEye IStereoCore.LastFrameEye => StereoActive ? _glasses.LastEye : StereoEye.None;
    int IStereoCore.EyeWidth => _glasses.Width > 0 ? _glasses.Width : FrameWidth;
    int IStereoCore.EyeHeight => _glasses.Height > 0 ? _glasses.Height : FrameHeight;
    ReadOnlySpan<uint> IStereoCore.EyePicture(StereoEye eye) => _glasses.Width > 0 ? _glasses.Eye(eye) : FrameBuffer;
    bool IStereoCore.EyesAreRedMonochrome => false;
}
