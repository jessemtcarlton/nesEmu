namespace NesCore.Vr;

/// <summary>An event from the VR runtime: a session state change, or the runtime going away.</summary>
public readonly record struct XrEvent(bool InstanceLossPending, XrSessionState State)
{
    /// <summary>The session changed to <paramref name="state"/>.</summary>
    public static XrEvent Session(XrSessionState state) => new(false, state);
    /// <summary>The runtime is about to go away (XrEventDataInstanceLossPending).</summary>
    public static readonly XrEvent InstanceLoss = new(true, XrSessionState.Unknown);
}
