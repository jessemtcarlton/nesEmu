namespace NesCore.Vr;

/// <summary>What the VR session needs of the app: the pause, and a way to tell the user something. Called on the VR thread.</summary>
public interface IVrHost
{
    /// <summary>The game is paused (the app's own pause, as its menu and hotkey set it).</summary>
    bool Paused { get; set; }
    /// <summary>Shows a short message (the app's on-screen message or status bar).</summary>
    void Notify(string message);
}
