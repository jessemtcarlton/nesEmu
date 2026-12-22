namespace NesCore.Vr;

/// <summary>What a call into the VR runtime came to, as <see cref="XrSessionMachine"/> needs to know it.</summary>
public enum XrCallResult
{
    /// <summary>Done.</summary>
    Ok,
    /// <summary>No OpenXR runtime is installed or active (XR_ERROR_RUNTIME_UNAVAILABLE, no loader and no runtime manifest).</summary>
    RuntimeUnavailable,
    /// <summary>The runtime has no headset now (XR_ERROR_FORM_FACTOR_UNAVAILABLE: switched off, unplugged, asleep).</summary>
    HeadsetUnavailable,
    /// <summary>The session is gone (XR_ERROR_SESSION_LOST).</summary>
    SessionLost,
    /// <summary>The runtime is gone (XR_ERROR_INSTANCE_LOST).</summary>
    InstanceLost,
    /// <summary>Anything else: <see cref="IXrRuntime.Error"/> says what.</summary>
    Failed,
}
