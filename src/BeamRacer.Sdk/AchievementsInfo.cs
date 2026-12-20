namespace BeamRacer.Sdk;

/// <summary>
/// RetroAchievements for a platform that rcheevos and the RetroAchievements server know. The game is identified by the MD5 of its
/// image without the first <see cref="PlatformInfo.ContentHeaderBytes"/> bytes (rcheevos' "whole file" hash); achievements read
/// the core's <see cref="MemoryRegionKind.Achievements"/> region, which must be laid out as rcheevos' memory map for the console.
/// </summary>
/// <param name="ConsoleId">RetroAchievements' console id (rc_consoles.h).</param>
public sealed record AchievementsInfo(int ConsoleId);
