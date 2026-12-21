namespace NesCore.Vr;

/// <summary>An OpenXR session's state (XrSessionState, the same numbers).</summary>
public enum XrSessionState
{
    Unknown = 0,
    /// <summary>Created, the runtime is not ready for frames.</summary>
    Idle = 1,
    /// <summary>The application should begin the session.</summary>
    Ready = 2,
    /// <summary>Frames are submitted but not shown.</summary>
    Synchronized = 3,
    /// <summary>Frames are shown; input goes elsewhere (a runtime menu is open).</summary>
    Visible = 4,
    /// <summary>Frames are shown and input is the application's.</summary>
    Focused = 5,
    /// <summary>The application should end the session.</summary>
    Stopping = 6,
    /// <summary>The session will be lost (the headset went away): destroy it and try again later.</summary>
    LossPending = 7,
    /// <summary>The application should destroy the session and stop using VR.</summary>
    Exiting = 8,
}
