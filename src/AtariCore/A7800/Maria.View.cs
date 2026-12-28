using NesCore;
using NesCore.Systems;

namespace AtariCore;

// The layer switches (ILayerControl on Atari7800): the direct objects or the character objects (indirect mode) left out of the
// picture. The line buffer is console state, so it keeps every object; with a view on, the objects shown are also written to a
// copy (not state) that the picture is made from. DMA, its CPU time and the display list interrupts stay the chip's.
public sealed partial class Maria
{
    internal static readonly string[] ViewLayerList = ["direct objects", "character objects"];

    [NonState] LayerView _view;
    /// <summary>The line buffer as the view shows it, or null while the view is the console's picture.</summary>
    [NonState] byte[]? _viewBuf;

    internal LayerView View
    {
        get => _view;
        set
        {
            _view = value.Within(ViewLayerList.Length, 0, 0);
            if (_view.IsDefault) _viewBuf = null;
            else if (_viewBuf == null) { _viewBuf = new byte[Width]; Array.Copy(Buffer, _viewBuf, Width); }
        }
    }

    /// <summary>The line buffer the picture is made from.</summary>
    internal byte[] ShownBuffer => _viewBuf ?? Buffer;

    /// <summary>A line without DMA: nothing in the buffer.</summary>
    internal void ClearLine()
    {
        Array.Clear(Buffer);
        if (_viewBuf != null) Array.Clear(_viewBuf);
    }

    void ViewPut(int x, int n, byte v)
    {
        if (_view.Hides(_lKind)) return;
        for (int i = 0; i < n; i++) _viewBuf![x + i] = v;
    }
}
