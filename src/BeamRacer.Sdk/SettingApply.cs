namespace BeamRacer.Sdk;

/// <summary>When a changed setting takes effect.</summary>
public enum SettingApply
{
    /// <summary>At the next game load; the app offers to power-cycle a running game now. Use it for anything that changes
    /// emulation (region, model, accuracy options): such settings are fixed for a game session, so movies and netplay stay in step.</summary>
    NextLoad,
    /// <summary>At once, through <see cref="IPlatformCore.SettingsChanged"/> (sound filters, colours: never emulation).</summary>
    Immediately,
}
