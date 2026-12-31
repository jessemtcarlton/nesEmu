namespace M68kCore;

/// <summary>
/// An optional side of an <see cref="IM68kBus"/>: the memory the 68000 may fetch instructions from without calling the bus. The
/// CPU asks once per 2 KB page (the 24-bit address shifted right by <see cref="M68k.CodePageBits"/>) and keeps the answer until
/// the bus calls <see cref="M68k.InvalidateCode()"/>: a bank switch, a change of what is mapped there, a hook that wants to see
/// fetches. Writes to the memory need no call, since the CPU reads the live array.
/// </summary>
public interface IM68kCodePages
{
    /// <summary>The array behind <paramref name="page"/> when every word fetch from it is a plain read that
    /// <see cref="IM68kBus.Read16"/> would return as <c>array[offset + o] &lt;&lt; 8 | array[offset + o + 1]</c> for the page's
    /// byte offset <c>o</c>: no wait states, no side effects, no hook to tell. Null when fetches must go through the bus.</summary>
    /// <param name="page">The page number (address >> <see cref="M68k.CodePageBits"/>).</param>
    /// <param name="offset">The array index of the page's first byte.</param>
    byte[]? CodePage(int page, out int offset);
}
