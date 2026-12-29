using Android.Content;
using NesCore.Display;

namespace NesAndroid;

/// <summary>Persistence of <see cref="DisplayOptions"/> in the app's SharedPreferences.</summary>
public static class DisplayPrefs
{
    const string Prefs = "nesemu", Key = "display";

    /// <summary>The look the app had before display options existed: 4:3 letterbox, no integer scaling, nearest.</summary>
    public static DisplayOptions Default => new() { Aspect = AspectMode.Stretch43, IntegerScaling = false, Filter = FilterMode.Nearest };

    public static DisplayOptions Load(Context c) =>
        DisplayOptions.Parse(c.GetSharedPreferences(Prefs, FileCreationMode.Private)!.GetString(Key, null), Default);

    /// <summary>Renderer: OpenGL ES 3 shaders (default) or the Canvas fallback.</summary>
    public static bool LoadGl(Context c) => c.GetSharedPreferences(Prefs, FileCreationMode.Private)!.GetBoolean("renderer_gl", true);
    public static void SaveGl(Context c, bool v) => c.GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!.PutBoolean("renderer_gl", v)!.Apply();
    /// <summary>Lock emulation to the display refresh (vsync + audio rate control).</summary>
    public static bool LoadVsync(Context c) => c.GetSharedPreferences(Prefs, FileCreationMode.Private)!.GetBoolean("vsync_lock", true);
    public static void SaveVsync(Context c, bool v) => c.GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!.PutBoolean("vsync_lock", v)!.Apply();

    public static void Save(Context c, DisplayOptions o) =>
        c.GetSharedPreferences(Prefs, FileCreationMode.Private)!.Edit()!.PutString(Key, o.Serialize())!.Apply();
}
