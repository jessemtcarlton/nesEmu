using NesCore.Media;
using Ps1Core;

namespace NesAndroid;

/// <summary>The PlayStation on Android: a disc of <see cref="DiscSource"/> read in place through its document provider (the
/// other discs of a set in the Media menu), on the user's BIOS (the library's, or one imported in Settings > PlayStation).</summary>
public sealed partial class EmulatorHost
{
    /// <summary>Skip the BIOS intro (the disc's program starts where the BIOS would show it). Applies at the next game load.</summary>
    public volatile bool Ps1FastBootSetting;
    /// <summary>A memory card in slot 2 and the pads starting in analog mode (Settings &gt; PlayStation): <see cref="ApplyPs1Pads"/>.</summary>
    public volatile bool Ps1Card2Setting, Ps1AnalogSetting;
    /// <summary>Every game uses the shared memory cards unless it chose its own (Settings &gt; PlayStation); a game's choice comes from
    /// <see cref="Ps1CardChoiceOf"/> (its name to "", "own" or "shared"). Both apply at the next start of a game.</summary>
    public volatile bool Ps1SharedCardsSetting;
    public Func<string, string>? Ps1CardChoiceOf;

    /// <summary>Puts the slot 2 card and the analog start setting on the running PlayStation (the card at once, the pads' mode at
    /// the next reset).</summary>
    public void ApplyPs1Pads()
    {
        lock (EmuLock)
            if (Ps1 is { } ps) { ps.Card2Inserted = Ps1Card2Setting; ps.PadsStartAnalog = Ps1AnalogSetting; }
    }

    /// <summary>The picture enhancements (Settings &gt; PlayStation: precise geometry, perspective-correct textures, subpixel
    /// rasterising, internal resolution, true colour, widescreen, texture filtering). They change only the picture, so they apply
    /// at once, in netplay, movies and hardcore mode too.</summary>
    public void SetPs1Picture(PictureOptions picture)
    {
        Ps1Picture = picture ?? new PictureOptions();
        lock (EmuLock) if (_core is Playstation ps) ApplyPs1Enhancements(ps);
    }

    /// <summary>The enhancements as last set (<see cref="SetPs1Picture"/>).</summary>
    public PictureOptions Ps1Picture { get; private set; } = new();

    /// <summary>Android draws at most 4 times the console's resolution (the enhanced VRAM is 32 MB there; 8x would be 128 MB).</summary>
    public const int Ps1ScaleLimit = 4;

    void ApplyPs1Enhancements(Playstation ps)
    {
        ps.ScaleLimit = Ps1ScaleLimit;
        ps.Picture = Ps1Picture;
    }

    /// <summary>The running PlayStation, or null.</summary>
    public Playstation? Ps1 => _core as Playstation;

    /// <summary>Opens the discs of <see cref="DiscSource"/>: their identity (netplay matches discs by it) and the load. Throws with
    /// nothing changed (the discs closed) when one cannot be read; the load throws <see cref="InvalidDataException"/> without a BIOS.</summary>
    (byte[] Identity, Action Load) PreparePs1Disc(out Playstation core)
    {
        var src = DiscSource ?? throw new InvalidDataException("A PlayStation disc must be opened from its folder (the cue sheet and its track files): open it from the library.");
        var discs = new List<CdImage>();
        var names = new List<(string, string)>();
        try
        {
            foreach (var (name, open) in src.Discs)
            {
                discs.Add(CdImage.Open(name, open));
                names.Add((MediaSet.DisplayName(name), name));
            }
        }
        catch { foreach (var d in discs) d.Dispose(); throw; }
        int first = Math.Clamp(src.First, 0, discs.Count - 1);
        var ps = new Playstation { FastBoot = Ps1FastBootSetting, BiosFor = r => Ps1BiosFile.Find(r), Card2Inserted = Ps1Card2Setting, PadsStartAnalog = Ps1AnalogSetting };
        ApplyPs1Enhancements(ps);
        core = ps;
        var identity = discs[0].Identity();
        return (identity, () =>
        {
            try { ps.LoadDiscs(discs, names, first); }
            catch
            {
                if (ps.Discs.Count == 0 || !ReferenceEquals(ps.Discs[0], discs[0])) foreach (var d in discs) d.Dispose();
                throw;
            }
        });
    }
}
