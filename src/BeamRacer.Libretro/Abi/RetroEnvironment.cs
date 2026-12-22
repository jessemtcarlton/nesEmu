namespace BeamRacer.Libretro.Abi;

/// <summary>The environment commands of the libretro API (libretro.h, <c>RETRO_ENVIRONMENT_*</c>) that BeamRacer's cores send
/// and its test host answers. Values as in the public header; <see cref="Experimental"/> is or-ed into the experimental ones.</summary>
public static class RetroEnvironment
{
    public const uint Experimental = 0x10000;
    public const uint SetRotation = 1, GetOverscan = 2, GetCanDupe = 3, SetMessage = 6, Shutdown = 7, SetPerformanceLevel = 8,
        GetSystemDirectory = 9, SetPixelFormat = 10, SetInputDescriptors = 11, SetKeyboardCallback = 12, SetDiskControlInterface = 13,
        SetHwRender = 14, GetVariable = 15, SetVariables = 16, GetVariableUpdate = 17, SetSupportNoGame = 18, GetLibretroPath = 19,
        SetFrameTimeCallback = 21, SetAudioCallback = 22, GetRumbleInterface = 23, GetInputDeviceCapabilities = 24,
        GetLogInterface = 27, GetPerfInterface = 28, GetLocationInterface = 29, GetCoreAssetsDirectory = 30, GetSaveDirectory = 31,
        SetSystemAvInfo = 32, SetProcAddressCallback = 33, SetSubsystemInfo = 34, SetControllerInfo = 35,
        SetMemoryMaps = 36 | Experimental, SetGeometry = 37, GetUsername = 38, GetLanguage = 39,
        GetCurrentSoftwareFramebuffer = 40 | Experimental, SetSupportAchievements = 42 | Experimental, SetSerializationQuirks = 44,
        GetVfsInterface = 45 | Experimental, GetLedInterface = 46 | Experimental, GetAudioVideoEnable = 47 | Experimental,
        GetFastForwarding = 49 | Experimental, GetTargetRefreshRate = 50 | Experimental, GetInputBitmasks = 51 | Experimental,
        GetCoreOptionsVersion = 52, SetCoreOptions = 53, SetCoreOptionsIntl = 54, SetCoreOptionsDisplay = 55,
        GetPreferredHwRender = 56, GetDiskControlInterfaceVersion = 57, SetDiskControlExtInterface = 58,
        GetMessageInterfaceVersion = 59, SetMessageExt = 60, GetInputMaxUsers = 61, SetAudioBufferStatusCallback = 62,
        SetMinimumAudioLatency = 63, SetFastForwardingOverride = 64, SetContentInfoOverride = 65, GetGameInfoExt = 66,
        SetCoreOptionsV2 = 67, SetCoreOptionsV2Intl = 68, SetCoreOptionsUpdateDisplayCallback = 69, SetVariable = 70,
        GetThrottleState = 71 | Experimental, GetSavestateContext = 72 | Experimental, GetJitCapable = 74;
}
