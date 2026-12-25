using NesCore.Systems;

namespace NesEmu;

// Enhancements of the other consoles (NesCore.Systems.Enhancements), at the end of each system's Emulation menu: "Remove sprite
// limit", "Overclock CPU" and, for the handhelds with a colour LCD, "Colour correction". Off by default. Kept per family in
// Settings.Enhancements; the host hands the running core its family's set before each pass of frames (EnhancementGate).
public sealed partial class MainForm
{
    /// <summary>The saved settings as the host's set (at start).</summary>
    void LoadEnhancementSettings()
    {
        var set = EnhancementSet.Empty;
        foreach (var f in EnhancementSet.All)
            set = set.With(f, Enhancements.Parse(_settings.Enhancements.GetValueOrDefault(EnhancementSet.Key(f))));
        Host.EnhancementSettings = set;
    }

    void SetEnhancements(EnhancementFamily family, Enhancements value)
    {
        Host.EnhancementSettings = Host.EnhancementSettings.With(family, value);
        string text = value.ToText();
        if (text.Length == 0) _settings.Enhancements.Remove(EnhancementSet.Key(family));
        else _settings.Enhancements[EnhancementSet.Key(family)] = text;
        _settings.Save();
    }

    /// <summary>Adds the family's enhancement items to its menu: a separator, then what the family offers.</summary>
    void AddEnhancementItems(ToolStripMenuItem menu, EnhancementFamily family)
    {
        var offered = EnhancementSet.OfferedBy(family);
        menu.DropDownItems.Add(new ToolStripSeparator());
        Enhancements Now() => Host.EnhancementSettings[family];
        ToolStripMenuItem? sprites = null, colour = null;
        if ((offered & EnhancementKinds.NoSpriteLimit) != 0)
        {
            sprites = new ToolStripMenuItem("Remove sprite &limit (less flicker)", null, (_, _) => SetEnhancements(family, Now() with { NoSpriteLimit = !Now().NoSpriteLimit }))
            {
                ToolTipText = "Draws every sprite past the console's limit: less flicker. Only the picture changes.",
            };
            menu.DropDownItems.Add(sprites);
        }
        var oc = new ToolStripMenuItem("&Overclock CPU (reduce slowdown)")
        {
            ToolTipText = "Extra CPU time each frame: games slow down less. A few misbehave. Off in hardcore mode.",
        };
        var ocItems = new List<(int Percent, ToolStripMenuItem Item)>();
        foreach (int p in Enhancements.OverclockSteps)
        {
            int percent = p;
            var it = new ToolStripMenuItem(percent == 0 ? "&Off (the real console)" : $"+{percent}% CPU time", null, (_, _) => SetEnhancements(family, Now() with { Overclock = percent }));
            ocItems.Add((percent, it));
            oc.DropDownItems.Add(it);
        }
        menu.DropDownItems.Add(oc);
        if ((offered & EnhancementKinds.ColourCorrection) != 0)
        {
            colour = new ToolStripMenuItem("&Colour correction (LCD colours)", null, (_, _) => SetEnhancements(family, Now() with { ColourCorrection = !Now().ColourCorrection }))
            {
                ToolTipText = family == EnhancementFamily.GameBoy
                    ? "Game Boy Color games in the colours of its screen: softer, less saturated."
                    : "Game Boy Advance games in its unlit screen's colours: darker mid tones, softer.",
            };
            menu.DropDownItems.Add(colour);
        }
        menu.DropDownOpening += (_, _) =>
        {
            var e = Now();
            bool netplay = Host.NetplayActive, hardcore = Host.Hardcore, movie = Host.Movies.Active; // a movie sets the overclock and the sprite limit
            if (sprites != null)
            {
                sprites.Checked = e.NoSpriteLimit;
                sprites.Enabled = !netplay && !movie;
                sprites.Text = "Remove sprite &limit (less flicker)" + (sprites.Enabled ? "" : " - off in netplay and movies");
            }
            foreach (var (p, it) in ocItems) it.Checked = p == e.Overclock;
            // the running game's core may not take it (the 32X and the Sega CD: their work is not the 68000's)
            bool runs = !(Host.IsLoaded && Host.Core is IEnhancedCore ec && EnhancementSet.FamilyOf(Host.Core.System) == family
                && (ec.Offered & EnhancementKinds.Overclock) == 0);
            oc.Enabled = !netplay && !hardcore && !movie && runs;
            oc.Text = "&Overclock CPU (reduce slowdown)" + (movie ? " - not while a movie plays or records" : netplay ? " - not in netplay" : hardcore ? " - off in hardcore mode" : !runs ? " - not for this game's system"
                : e.Overclock > 0 ? $": +{e.Overclock}%" : "");
            if (colour != null) colour.Checked = e.ColourCorrection;
        };
    }
}
