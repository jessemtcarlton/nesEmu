using NesCore.Systems;

namespace NesCore;

// The Famicom 3D System: shutter glasses on the expansion port, driven by $4016 bit 1 (OUT1): 0 = the next field is for the left
// eye (left lens clear, right lens dark), 1 = for the right eye (NESdev wiki, "Famicom 3D System"). Games alternate it every frame
// in vblank, so when a frame is finished (the start of vblank) the bit still holds the eye the frame was drawn for. Supported by
// Famicom Grand Prix II: 3D Hot Rally, Highway Star (Rad Racer), JJ, Tobidase Daisakusen, Falsion, Attack Animal Gakuen,
// Cosmic Epsilon and Fuuun Shourin Ken: Ankoku no Maou. The Family BASIC keyboard also uses OUT1 (its column select): while it
// is plugged in the bit is not taken for glasses.
public sealed partial class Nes : IStereoCore
{
    /// <summary>The last picture of each eye while a game drives the 3D System (presentation only).</summary>
    [NonState] readonly ShutterGlasses _glasses = new();

    void GlassesEndFrame()
    {
        bool right = (_out4016 & 0x02) != 0 && InputConfig.Expansion != ExpansionDevice.FamilyBasicKeyboard;
        _glasses.EndFrame(right, Ppu.FrameBuffer, Ppu.Width, Ppu.Height);
    }

    /// <summary>The game drives the Famicom 3D System's shutters (alternated them within the last half second).</summary>
    public bool StereoActive => _glasses.Active;
    StereoEye IStereoCore.LastFrameEye => _glasses.LastEye;
    int IStereoCore.EyeWidth => Ppu.Width;
    int IStereoCore.EyeHeight => Ppu.Height;
    ReadOnlySpan<uint> IStereoCore.EyePicture(StereoEye eye) =>
        _glasses.Width == Ppu.Width && _glasses.Height == Ppu.Height ? _glasses.Eye(eye) : Ppu.FrameBuffer;
    bool IStereoCore.EyesAreRedMonochrome => false;
}
