namespace NesCore.Systems;

/// <summary>A plugin's core threw where it must not (running a frame, saving a state, ...): the game is stopped and the message
/// shown; the app carries on. <see cref="Exception.InnerException"/> is what the plugin threw.</summary>
public sealed class PluginFaultException : Exception
{
    public PluginFaultException(string message, Exception inner) : base(message, inner) { }
    public PluginFaultException(string message) : base(message) { }
    public PluginFaultException() { }
}
