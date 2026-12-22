using System.Runtime.InteropServices;
using BeamRacer.Libretro.Abi;

namespace BeamRacer.Libretro;

/// <summary>
/// The libretro API as C functions (libretro.h): exported by name from the NativeAOT DLL, and callable in-process through
/// <see cref="LibretroApi.InProcess"/> (NesTest lrtest). Each one forwards to <see cref="RetroCore"/>. No exception may cross into the
/// frontend's C code (it would end the frontend's process), so every entry point catches everything, logs it and answers as a
/// failed call does.
/// </summary>
public static unsafe class Exports
{
    static void Guard(Action a, string where)
    {
        try { a(); }
        catch (Exception e) { Fail(where, e); } // the C boundary: see the class comment
    }

    static void Fail(string where, Exception e) => Frontend.Log(3, $"{where}: {e.GetType().Name}: {e.Message}");

    [UnmanagedCallersOnly(EntryPoint = "retro_api_version")]
    public static uint ApiVersion() => 1;

    [UnmanagedCallersOnly(EntryPoint = "retro_set_environment")]
    public static void SetEnvironment(delegate* unmanaged<uint, void*, byte> cb)
    {
        Frontend.Environment = cb;
        Guard(RetroCore.Announce, "retro_set_environment");
    }

    [UnmanagedCallersOnly(EntryPoint = "retro_set_video_refresh")]
    public static void SetVideoRefresh(delegate* unmanaged<void*, uint, uint, nuint, void> cb) => Frontend.VideoRefresh = cb;

    [UnmanagedCallersOnly(EntryPoint = "retro_set_audio_sample")]
    public static void SetAudioSample(delegate* unmanaged<short, short, void> cb) => Frontend.AudioSample = cb;

    [UnmanagedCallersOnly(EntryPoint = "retro_set_audio_sample_batch")]
    public static void SetAudioSampleBatch(delegate* unmanaged<short*, nuint, nuint> cb) => Frontend.AudioSampleBatch = cb;

    [UnmanagedCallersOnly(EntryPoint = "retro_set_input_poll")]
    public static void SetInputPoll(delegate* unmanaged<void> cb) => Frontend.InputPoll = cb;

    [UnmanagedCallersOnly(EntryPoint = "retro_set_input_state")]
    public static void SetInputState(delegate* unmanaged<uint, uint, uint, uint, short> cb) => Frontend.InputState = cb;

    [UnmanagedCallersOnly(EntryPoint = "retro_init")]
    public static void Init() => Guard(CoreFactory.RegisterPlugins, "retro_init");

    [UnmanagedCallersOnly(EntryPoint = "retro_deinit")]
    public static void Deinit() => Guard(RetroCore.Shutdown, "retro_deinit");

    [UnmanagedCallersOnly(EntryPoint = "retro_get_system_info")]
    public static void GetSystemInfo(RetroSystemInfo* info)
    {
        if (info != null) Guard(() => RetroCore.SystemInfo(info), "retro_get_system_info");
    }

    [UnmanagedCallersOnly(EntryPoint = "retro_get_system_av_info")]
    public static void GetSystemAvInfo(RetroSystemAvInfo* info)
    {
        if (info != null && RetroCore.Current is { } c) Guard(() => c.AvInfo(info), "retro_get_system_av_info");
    }

    [UnmanagedCallersOnly(EntryPoint = "retro_set_controller_port_device")]
    public static void SetControllerPortDevice(uint port, uint device) => RetroCore.SetDevice(port, device);

    [UnmanagedCallersOnly(EntryPoint = "retro_reset")]
    public static void Reset()
    {
        if (RetroCore.Current is { } c) Guard(c.Reset, "retro_reset");
    }

    [UnmanagedCallersOnly(EntryPoint = "retro_run")]
    public static void Run()
    {
        if (RetroCore.Current is { } c) Guard(c.Run, "retro_run");
    }

    [UnmanagedCallersOnly(EntryPoint = "retro_serialize_size")]
    public static nuint SerializeSize() => (nuint)(RetroCore.Current?.StateSize ?? 0);

    [UnmanagedCallersOnly(EntryPoint = "retro_serialize")]
    public static byte Serialize(void* data, nuint size)
    {
        if (data == null || RetroCore.Current is not { } c || size > int.MaxValue) return 0;
        try { return c.Serialize(new Span<byte>(data, (int)size)) ? (byte)1 : (byte)0; }
        catch (Exception e) { Fail("retro_serialize", e); return 0; } // the C boundary
    }

    [UnmanagedCallersOnly(EntryPoint = "retro_unserialize")]
    public static byte Unserialize(void* data, nuint size)
    {
        if (data == null || RetroCore.Current is not { } c || size > int.MaxValue) return 0;
        try { return c.Unserialize(new ReadOnlySpan<byte>(data, (int)size)) ? (byte)1 : (byte)0; }
        catch (Exception e) { Fail("retro_unserialize", e); return 0; } // the C boundary
    }

    /// <summary>Cheat codes are not taken here: frontends' cheats write the memory of retro_get_memory_data / the memory map,
    /// which the mirrors hand to the core before each frame.</summary>
    [UnmanagedCallersOnly(EntryPoint = "retro_cheat_reset")]
    public static void CheatReset() { }

    [UnmanagedCallersOnly(EntryPoint = "retro_cheat_set")]
    public static void CheatSet(uint index, byte enabled, byte* code) { }

    [UnmanagedCallersOnly(EntryPoint = "retro_load_game")]
    public static byte LoadGame(RetroGameInfo* game)
    {
        try { return RetroCore.Load(game) ? (byte)1 : (byte)0; }
        catch (Exception e) { Fail("retro_load_game", e); return 0; } // the C boundary
    }

    [UnmanagedCallersOnly(EntryPoint = "retro_load_game_special")]
    public static byte LoadGameSpecial(uint type, RetroGameInfo* info, nuint num) => 0;

    [UnmanagedCallersOnly(EntryPoint = "retro_unload_game")]
    public static void UnloadGame() => Guard(RetroCore.Unload, "retro_unload_game");

    [UnmanagedCallersOnly(EntryPoint = "retro_get_region")]
    public static uint GetRegion() => RetroCore.Current?.Region ?? 0;

    [UnmanagedCallersOnly(EntryPoint = "retro_get_memory_data")]
    public static void* GetMemoryData(uint id) => RetroCore.Current?.Memory(id) is { } m ? (void*)m.Pointer : null;

    [UnmanagedCallersOnly(EntryPoint = "retro_get_memory_size")]
    public static nuint GetMemorySize(uint id) => (nuint)(RetroCore.Current?.Memory(id)?.Size ?? 0);
}
