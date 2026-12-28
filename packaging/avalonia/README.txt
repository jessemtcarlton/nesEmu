BeamRacer (cross-platform app, preview) - cycle-accurate multi-system emulator (Windows, 64-bit)
==============================================================================================
Licence: MIT (LICENSE.txt). Third-party notices: THIRD-PARTY-NOTICES.txt, also under Help > Licences.

This is the cross-platform (Avalonia) desktop app, the planned replacement for BeamRacer.exe, packaged so it can be tried
on Windows. Run BeamRacer.Avalonia.exe. Nothing to install: .NET is built in. Requires Windows 10 or 11 (x64).
Differences from BeamRacer.exe are listed in the project's docs/AVALONIA.md (VR is only in BeamRacer.exe).

Portable mode
  Because portable.txt is next to BeamRacer.Avalonia.exe, settings, battery saves, save states and
  screenshots go to the UserData folder beside the exe. Delete portable.txt to use
  %AppData%\BeamRacer instead (shared with BeamRacer.exe).

  Updating: unzip the new version over the old folder (or copy BeamRacer.Avalonia.exe and
  portable.txt into it) so it keeps using the same UserData folder.

Opening games
  File > Open game… (Ctrl+O), drag a file onto the window, or File > Library to browse a folder
  of games. No games or BIOS files are included.

Help
  Help > About shows the version. The user manual is in the project's documentation (docs/site/manual).
