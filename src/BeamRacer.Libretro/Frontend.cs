using System.Runtime.InteropServices;
using System.Text;
using BeamRacer.Libretro.Abi;

namespace BeamRacer.Libretro;

/// <summary>
/// The frontend's callbacks as the libretro API hands them to a core (retro_set_environment and the other retro_set_*), and
/// small helpers around the environment call. libretro has one core per process image, so these are process-wide.
/// </summary>
public static unsafe class Frontend
{
    public static delegate* unmanaged<uint, void*, byte> Environment;
    public static delegate* unmanaged<void*, uint, uint, nuint, void> VideoRefresh;
    public static delegate* unmanaged<short, short, void> AudioSample;
    public static delegate* unmanaged<short*, nuint, nuint> AudioSampleBatch;
    public static delegate* unmanaged<void> InputPoll;
    public static delegate* unmanaged<uint, uint, uint, uint, short> InputState;
    static delegate* unmanaged<int, byte*, void> _log;

    /// <summary>Calls the environment callback; false when there is none or the frontend does not know the command.</summary>
    public static bool Env(uint cmd, void* data) => Environment != null && Environment(cmd, data) != 0;

    /// <summary>Asks for the frontend's log function (RETRO_ENVIRONMENT_GET_LOG_INTERFACE).</summary>
    public static void AttachLog()
    {
        IntPtr fn = 0;
        _log = Env(RetroEnvironment.GetLogInterface, &fn) ? (delegate* unmanaged<int, byte*, void>)fn : null;
    }

    /// <summary>Writes a line to the frontend's log (level 0 debug .. 3 error); "%" is doubled, the text is no format string.</summary>
    public static void Log(int level, string message)
    {
        if (_log == null) return;
        var bytes = Encoding.UTF8.GetBytes("[BeamRacer] " + message.Replace("%", "%%", StringComparison.Ordinal) + "\n\0");
        fixed (byte* p = bytes) _log(level, p);
    }

    /// <summary>A directory the frontend names (system or save directory), or null.</summary>
    public static string? Directory(uint cmd)
    {
        byte* p = null;
        return Env(cmd, &p) && p != null ? Marshal.PtrToStringUTF8((IntPtr)p) : null;
    }

    /// <summary>The value of a core option (RETRO_ENVIRONMENT_GET_VARIABLE), or null when the frontend has none.</summary>
    public static string? Variable(string key)
    {
        var k = Encoding.UTF8.GetBytes(key + "\0");
        fixed (byte* kp = k)
        {
            var v = new RetroVariable { Key = (IntPtr)kp };
            return Env(RetroEnvironment.GetVariable, &v) && v.Value != 0 ? Marshal.PtrToStringUTF8(v.Value) : null;
        }
    }

    /// <summary>Forgets every callback (retro_deinit).</summary>
    public static void Clear()
    {
        Environment = null; VideoRefresh = null; AudioSample = null; AudioSampleBatch = null; InputPoll = null; InputState = null; _log = null;
    }
}
