namespace BeamRacer.Sdk;

/// <summary>A game the core cannot run (an unsupported mapper, a damaged header): the message is shown to the user as it is, so
/// write it for them ("This game needs the expansion module, which Glimmer does not emulate.").</summary>
public sealed class PlatformContentException : Exception
{
    public PlatformContentException(string message) : base(message) { }
    public PlatformContentException(string message, Exception inner) : base(message, inner) { }
    public PlatformContentException() { }
}
