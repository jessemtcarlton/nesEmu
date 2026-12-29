namespace NesCore.Inspect;

/// <summary>A background layer's map size, where the console shows it and the window over it.</summary>
public struct LayerInfo
{
    /// <summary>Name for the viewer.</summary>
    public string Name;
    /// <summary>Width and height of the whole map image in pixels.</summary>
    public int MapWidth;
    public int MapHeight;
    /// <summary>Top-left of the visible screen inside the map (scroll registers).</summary>
    public int ScrollX;
    public int ScrollY;
    /// <summary>Size of the visible screen in pixels.</summary>
    public int ViewWidth;
    public int ViewHeight;
    /// <summary>The console draws this layer now (false when its enable bit is clear).</summary>
    public bool Enabled;
    /// <summary>A window is drawn over this layer (for a window layer: this layer is the window).</summary>
    public bool WindowEnabled;
    /// <summary>Screen position of the window's top-left corner (as the console computes it).</summary>
    public int WindowX;
    public int WindowY;
    /// <summary>Side of a block sharing one attribute entry in pixels (the NES: 32), or 0 when the layer has none.</summary>
    public int AttributeBlock;
    /// <summary>Where the top-left of the visible screen sits in the core's picture (FrameBuffer), in its pixels: 0, 0 for a
    /// console whose picture is the screen; the size of the left and top border on the Commodores and the Atari computers.</summary>
    public int FrameX;
    public int FrameY;
    /// <summary>One line the viewer shows under the map (the NES: mirroring and the background pattern table); may be empty.</summary>
    public string Note;
}
