namespace PmCore;

/// <summary>Thrown when <see cref="PmBiosMode.Original"/> is chosen and no BIOS file is found. The BIOS is never bundled.</summary>
public sealed class PmBiosMissingException : Exception
{
    /// <summary>An exception with the default message.</summary>
    public PmBiosMissingException() : base("No original Pokémon Mini BIOS (bios.min) was found") { }

    /// <summary>An exception with <paramref name="message"/>.</summary>
    public PmBiosMissingException(string message) : base(message) { }

    /// <summary>An exception with <paramref name="message"/> and its cause.</summary>
    public PmBiosMissingException(string message, Exception inner) : base(message, inner) { }
}
