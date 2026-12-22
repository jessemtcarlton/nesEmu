using NesCore;

namespace NesEmu.Viewers;

/// <summary>
/// Shares one <see cref="Debugger"/> (breakpoints, labels, CDL) between the debugger window and the Code/Data Logger window.
/// The debugger stays attached to the Nes while at least one window holds it.
/// </summary>
static class DebuggerHub
{
    static Debugger? _dbg;
    static int _refs;

    public static Debugger Acquire(EmulatorHost host)
    {
        lock (host.EmuLock)
        {
            _dbg ??= new Debugger(host.Nes);
            if (host.Nes.Debugger != _dbg) host.Nes.AttachDebugger(_dbg);
            _refs++;
            return _dbg;
        }
    }

    public static void Release(EmulatorHost host)
    {
        lock (host.EmuLock)
        {
            if (_refs > 0) _refs--;
            if (_refs > 0 || _dbg == null) return;
            if (_dbg.Broken) _dbg.Continue();
            _dbg.StopTrace();
            if (host.Nes.Debugger == _dbg) host.Nes.DetachDebugger();
        }
    }
}
