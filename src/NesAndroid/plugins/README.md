# Plugins built into the Android app

Put a BeamRacer platform plugin's DLL here (for example `Glimmer.dll` from `samples/SamplePlatform`) and build the app: the
build references it, keeps it whole when trimming, checks that it was built for this app's plugin SDK (a build error says
what to do when not), and the app registers its platforms at start-up. Remove the DLL and build again to take it out.

The Android app never loads code at run time (Google Play does not allow downloading executable code, and the app is trimmed
and compiled ahead of time), so adding or removing a plugin always means building, signing and installing the APK again. A
plugin you put in an app you publish must have a licence that allows it. See docs/PLUGINS.md, "Android".

Everything in this folder except this README is ignored by git.
