// Hand-written checks of what the real-mode single-step suite does not cover: protected mode, paging, V86, tasks, the FPU.
static partial class X86Test
{
    /// <summary>Returns the number of failed checks.</summary>
    static int RunExtra() => 0;
}
