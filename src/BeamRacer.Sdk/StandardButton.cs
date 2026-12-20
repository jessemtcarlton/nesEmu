namespace BeamRacer.Sdk;

/// <summary>
/// The role of a button on the app's standard controller: the user's bindings for that role (keys and pad buttons, set in
/// Input &gt; Controllers) press it, so a plugin needs no binding code and gets sensible defaults. A layout that uses
/// <see cref="X"/> or <see cref="Y"/> gets a four-button diamond (A right, B bottom, X top, Y left, as on the Super NES's pad);
/// one that does not gets the NES's two buttons (B left, A right). Buttons without a role (<see cref="None"/>) are recorded in
/// movies, sent by netplay and set by scripts, but no key presses them.
/// </summary>
public enum StandardButton
{
    None,
    Up,
    Down,
    Left,
    Right,
    A,
    B,
    X,
    Y,
    L,
    R,
    Select,
    Start,
}
