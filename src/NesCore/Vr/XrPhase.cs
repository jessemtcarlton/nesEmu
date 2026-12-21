namespace NesCore.Vr;

/// <summary>Where <see cref="XrSessionMachine"/> is.</summary>
public enum XrPhase
{
    /// <summary>Not using VR (before the start, after the end).</summary>
    Off,
    /// <summary>Creating the instance and session.</summary>
    Starting,
    /// <summary>There is no OpenXR runtime: the machine has stopped (<see cref="XrSessionMachine.NoRuntimeMessage"/>).</summary>
    NoRuntime,
    /// <summary>The runtime has no headset (switched off): asking again every few seconds.</summary>
    WaitingForHeadset,
    /// <summary>A session exists; the runtime has not asked for frames yet (or stopped asking).</summary>
    Idle,
    /// <summary>The session runs: frames go to the headset.</summary>
    Running,
    /// <summary>The user ended VR: waiting for the runtime to let the session go.</summary>
    Stopping,
    /// <summary>The machine stopped on an error (<see cref="XrSessionMachine.Status"/>).</summary>
    Failed,
}
