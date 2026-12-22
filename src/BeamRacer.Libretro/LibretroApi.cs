using System.Runtime.InteropServices;
using BeamRacer.Libretro.Abi;

namespace BeamRacer.Libretro;

/// <summary>
/// A libretro core's functions as a frontend calls them: read from a core DLL's exports (<see cref="FromLibrary"/>) or taken
/// from this assembly's own <see cref="Exports"/> (<see cref="InProcess"/>, which runs the very code the NativeAOT DLL exports
/// without building it). NesTest's libretro host and its tests use it.
/// </summary>
public sealed unsafe class LibretroApi
{
    public delegate* unmanaged<uint> ApiVersion;
    public delegate* unmanaged<delegate* unmanaged<uint, void*, byte>, void> SetEnvironment;
    public delegate* unmanaged<delegate* unmanaged<void*, uint, uint, nuint, void>, void> SetVideoRefresh;
    public delegate* unmanaged<delegate* unmanaged<short, short, void>, void> SetAudioSample;
    public delegate* unmanaged<delegate* unmanaged<short*, nuint, nuint>, void> SetAudioSampleBatch;
    public delegate* unmanaged<delegate* unmanaged<void>, void> SetInputPoll;
    public delegate* unmanaged<delegate* unmanaged<uint, uint, uint, uint, short>, void> SetInputState;
    public delegate* unmanaged<void> Init, Deinit, Reset, Run, UnloadGame, CheatReset;
    public delegate* unmanaged<RetroSystemInfo*, void> GetSystemInfo;
    public delegate* unmanaged<RetroSystemAvInfo*, void> GetSystemAvInfo;
    public delegate* unmanaged<uint, uint, void> SetControllerPortDevice;
    public delegate* unmanaged<nuint> SerializeSize;
    public delegate* unmanaged<void*, nuint, byte> Serialize, Unserialize;
    public delegate* unmanaged<RetroGameInfo*, byte> LoadGame;
    public delegate* unmanaged<uint> GetRegion;
    public delegate* unmanaged<uint, void*> GetMemoryData;
    public delegate* unmanaged<uint, nuint> GetMemorySize;

    /// <summary>Where the functions came from (a DLL path, or "in-process").</summary>
    public string Source { get; private init; } = "";

    /// <summary>This assembly's exports, called in-process.</summary>
    public static LibretroApi InProcess() => new()
    {
        Source = "in-process",
        ApiVersion = &Exports.ApiVersion, SetEnvironment = &Exports.SetEnvironment, SetVideoRefresh = &Exports.SetVideoRefresh,
        SetAudioSample = &Exports.SetAudioSample, SetAudioSampleBatch = &Exports.SetAudioSampleBatch, SetInputPoll = &Exports.SetInputPoll,
        SetInputState = &Exports.SetInputState, Init = &Exports.Init, Deinit = &Exports.Deinit, Reset = &Exports.Reset, Run = &Exports.Run,
        UnloadGame = &Exports.UnloadGame, CheatReset = &Exports.CheatReset, GetSystemInfo = &Exports.GetSystemInfo,
        GetSystemAvInfo = &Exports.GetSystemAvInfo, SetControllerPortDevice = &Exports.SetControllerPortDevice,
        SerializeSize = &Exports.SerializeSize, Serialize = &Exports.Serialize, Unserialize = &Exports.Unserialize,
        LoadGame = &Exports.LoadGame, GetRegion = &Exports.GetRegion, GetMemoryData = &Exports.GetMemoryData, GetMemorySize = &Exports.GetMemorySize,
    };

    /// <summary>The exports of a loaded core DLL (<see cref="NativeLibrary.Load(string)"/>); throws
    /// <see cref="EntryPointNotFoundException"/> when one is missing.</summary>
    public static LibretroApi FromLibrary(IntPtr lib, string path)
    {
        void* F(string name) => (void*)NativeLibrary.GetExport(lib, name);
        return new LibretroApi
        {
            Source = path,
            ApiVersion = (delegate* unmanaged<uint>)F("retro_api_version"),
            SetEnvironment = (delegate* unmanaged<delegate* unmanaged<uint, void*, byte>, void>)F("retro_set_environment"),
            SetVideoRefresh = (delegate* unmanaged<delegate* unmanaged<void*, uint, uint, nuint, void>, void>)F("retro_set_video_refresh"),
            SetAudioSample = (delegate* unmanaged<delegate* unmanaged<short, short, void>, void>)F("retro_set_audio_sample"),
            SetAudioSampleBatch = (delegate* unmanaged<delegate* unmanaged<short*, nuint, nuint>, void>)F("retro_set_audio_sample_batch"),
            SetInputPoll = (delegate* unmanaged<delegate* unmanaged<void>, void>)F("retro_set_input_poll"),
            SetInputState = (delegate* unmanaged<delegate* unmanaged<uint, uint, uint, uint, short>, void>)F("retro_set_input_state"),
            Init = (delegate* unmanaged<void>)F("retro_init"),
            Deinit = (delegate* unmanaged<void>)F("retro_deinit"),
            Reset = (delegate* unmanaged<void>)F("retro_reset"),
            Run = (delegate* unmanaged<void>)F("retro_run"),
            UnloadGame = (delegate* unmanaged<void>)F("retro_unload_game"),
            CheatReset = (delegate* unmanaged<void>)F("retro_cheat_reset"),
            GetSystemInfo = (delegate* unmanaged<RetroSystemInfo*, void>)F("retro_get_system_info"),
            GetSystemAvInfo = (delegate* unmanaged<RetroSystemAvInfo*, void>)F("retro_get_system_av_info"),
            SetControllerPortDevice = (delegate* unmanaged<uint, uint, void>)F("retro_set_controller_port_device"),
            SerializeSize = (delegate* unmanaged<nuint>)F("retro_serialize_size"),
            Serialize = (delegate* unmanaged<void*, nuint, byte>)F("retro_serialize"),
            Unserialize = (delegate* unmanaged<void*, nuint, byte>)F("retro_unserialize"),
            LoadGame = (delegate* unmanaged<RetroGameInfo*, byte>)F("retro_load_game"),
            GetRegion = (delegate* unmanaged<uint>)F("retro_get_region"),
            GetMemoryData = (delegate* unmanaged<uint, void*>)F("retro_get_memory_data"),
            GetMemorySize = (delegate* unmanaged<uint, nuint>)F("retro_get_memory_size"),
        };
    }
}
