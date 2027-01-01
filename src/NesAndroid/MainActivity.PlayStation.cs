using Android.Content;
using NesCore.Audio;
using NesCore.Firmware;
using Ps1Core;

namespace NesAndroid;

/// <summary>Settings > PlayStation: the BIOS (BeamRacer has none of its own: the library's for the disc's region, or one file
/// imported into the app's files), fast boot, the memory card in slot 2, the pads' analog mode at start, the picture
/// enhancements and the sound interpolation.</summary>
public partial class MainActivity
{
    const int RequestPs1Bios = 181;
    const string PrefPs1FastBoot = "ps1_fast_boot", PrefPs1Interp = "ps1_interpolation";
    const string PrefPs1Precise = "ps1_precise", PrefPs1Perspective = "ps1_perspective", PrefPs1Subpixel = "ps1_subpixel";
    const string PrefPs1Scale = "ps1_scale", PrefPs1TrueColour = "ps1_true_colour", PrefPs1Widescreen = "ps1_widescreen", PrefPs1Filter = "ps1_filter",
        PrefPs1Sharp2D = "ps1_sharp_2d";
    const string PrefPs1Card2 = "ps1_card2", PrefPs1Analog = "ps1_analog", PrefPs1BuiltIn = "ps1_builtin_bios";

    string Ps1BiosPath => System.IO.Path.Combine(_host.SaveFolder, "ps1-bios.bin");

    void LoadPs1Prefs()
    {
        FirmwareIndex.OpenLocation ??= s => ContentResolver!.OpenInputStream(Android.Net.Uri.Parse(s)!);
        _host.Ps1FastBootSetting = Store.GetBoolean(PrefPs1FastBoot, false);
        _host.SetPs1Picture(Ps1PictureFromPrefs());
        _host.Ps1Card2Setting = Store.GetBoolean(PrefPs1Card2, false);
        _host.Ps1AnalogSetting = Store.GetBoolean(PrefPs1Analog, false);
        Spu.DefaultInterpolation = SampleInterpolator.FromNumber(Store.GetInt(PrefPs1Interp, 0));
        AndroidCardHost.Apply(_host, Store); // the shared memory cards and each game's choice
        Ps1BiosFile.Chosen = File.Exists(Ps1BiosPath) ? Ps1BiosPath : null; // an imported BIOS runs every region
        Ps1BiosFile.UseBuiltIn = Store.GetBoolean(PrefPs1BuiltIn, false);
    }

    /// <summary>The picture enhancements as stored (Settings > PlayStation).</summary>
    PictureOptions Ps1PictureFromPrefs() => new()
    {
        PreciseGeometry = Store.GetBoolean(PrefPs1Precise, false), PerspectiveCorrect = Store.GetBoolean(PrefPs1Perspective, false),
        SubpixelRaster = Store.GetBoolean(PrefPs1Subpixel, false), Scale = Math.Clamp(Store.GetInt(PrefPs1Scale, 1), 1, EmulatorHost.Ps1ScaleLimit),
        TrueColour = Store.GetBoolean(PrefPs1TrueColour, false), Widescreen = Store.GetBoolean(PrefPs1Widescreen, false),
        TextureFilter = Store.GetBoolean(PrefPs1Filter, false), Sharp2D = Store.GetBoolean(PrefPs1Sharp2D, true),
    };

    /// <summary>Settings > PlayStation: import a BIOS, forget it, fast boot, the slot 2 card, the analog start, the picture
    /// enhancements, the sound interpolation.</summary>
    void BindPs1Rows()
    {
        Bind("ps1-bios", () =>
        {
            Choice(RL, ["Your BIOS file", "BeamRacer's built-in"], () => Ps1BiosFile.UseBuiltIn ? 1 : 0, i =>
            {
                Store.Edit()!.PutBoolean(PrefPs1BuiltIn, i == 1)!.Apply();
                Ps1Changed();
            });
            Caption(() => "Your BIOS is recommended. BeamRacer's built-in BIOS needs no file, but fewer games run on it so far.");
        }, [PrefPs1BuiltIn]);
        Bind("ps1-bios-set", () =>
        {
            var b = PanelButton("Import a PlayStation BIOS…", Leave(PickPs1Bios));
            OnRefresh(() => b.Text = "Import a PlayStation BIOS" + (File.Exists(Ps1BiosPath) ? " (set)" : "") + "…");
            Row(b);
            Caption(() => "PlayStation discs (.cue with their track files, .ccd, .iso, .chd) open from the library folder and need your BIOS "
                + "(for example SCPH1001.BIN), or BeamRacer's built-in one (BIOS above). "
                + (File.Exists(Ps1BiosPath) ? "Imported: " + DescribePs1Bios() + "." : "None imported: a BIOS in a library folder is used, the disc's region first."));
        });
        Bind("ps1-bios-forget", () => Row(PanelButton("Forget the imported BIOS", () => { DeleteImported(Ps1BiosPath); Ps1Changed(); }, () => File.Exists(Ps1BiosPath))));
        Bind("ps1-fastboot", () => Toggle(RL, () => _host.Ps1FastBootSetting, v =>
        {
            Store.Edit()!.PutBoolean(PrefPs1FastBoot, v)!.Apply();
            Ps1Changed();
        }), [PrefPs1FastBoot]);
        // the picture enhancements apply at once (no restart): only the picture changes
        void Enhance(string pref, bool v)
        {
            Store.Edit()!.PutBoolean(pref, v)!.Apply();
            _host.SetPs1Picture(Ps1PictureFromPrefs());
        }
        var pic = () => _host.Ps1Picture;
        Bind("ps1-precise", () => Toggle(RL, () => pic().PreciseGeometry, v => Enhance(PrefPs1Precise, v),
            help: "3D vertices keep the GTE's full precision and depth, so models wobble less."), [PrefPs1Precise]);
        Bind("ps1-perspective", () => Toggle(RL, () => pic().PerspectiveCorrect, v => Enhance(PrefPs1Perspective, v), () => pic().PreciseGeometry,
            "Textures on 3D polygons follow their depth instead of warping (needs precise geometry)."), [PrefPs1Perspective]);
        Bind("ps1-subpixel", () => Toggle(RL, () => pic().SubpixelRaster, v => Enhance(PrefPs1Subpixel, v), () => pic().PreciseGeometry,
            "3D edges fall between pixels instead of snapping to them (needs precise geometry)."), [PrefPs1Subpixel]);
        Bind("ps1-scale", () => Choice(RL, ["1x (the console's)", "2x", "3x", "4x"], () => Math.Clamp(pic().Scale, 1, EmulatorHost.Ps1ScaleLimit) - 1, i =>
        {
            Store.Edit()!.PutInt(PrefPs1Scale, i + 1)!.Apply();
            _host.SetPs1Picture(Ps1PictureFromPrefs());
        }, help: "Draws the picture at 2-4 times the console's resolution. Only the picture changes."), [PrefPs1Scale]);
        Bind("ps1-truecolour", () => Toggle(RL, () => pic().TrueColour, v => Enhance(PrefPs1TrueColour, v),
            help: "Keeps 24-bit colour and leaves out the dither; off keeps the console's 15-bit look."), [PrefPs1TrueColour]);
        Bind("ps1-widescreen", () => Toggle(RL, () => pic().Widescreen, v => Enhance(PrefPs1Widescreen, v), () => pic().PreciseGeometry,
            "Shows more at the sides of 3D games at 16:9; 2D is stretched (needs precise geometry)."), [PrefPs1Widescreen]);
        Bind("ps1-filter", () => Toggle(RL, () => pic().TextureFilter, v => Enhance(PrefPs1Filter, v),
            help: "Smooths textures by blending the nearest texels. Only the picture changes."), [PrefPs1Filter]);
        Bind("ps1-sharp2d", () => Toggle(RL, () => pic().Sharp2D, v => Enhance(PrefPs1Sharp2D, v), () => pic().TextureFilter,
            "With texture filtering, sprites and 2D screens keep the console's sharp pixels."), [PrefPs1Sharp2D]);
        Bind("ps1-card2", () => Toggle(RL, () => _host.Ps1Card2Setting, v =>
        {
            Store.Edit()!.PutBoolean(PrefPs1Card2, v)!.Apply();
            LoadPs1Prefs();
            _host.ApplyPs1Pads();
        }), [PrefPs1Card2]);
        Bind("ps1-shared-cards", () => Toggle(RL, () => Store.GetBoolean(AndroidCardHost.PrefShared, false), v =>
        {
            Store.Edit()!.PutBoolean(AndroidCardHost.PrefShared, v)!.Apply();
            LoadPs1Prefs();
        }), [AndroidCardHost.PrefShared]);
        Bind("ps1-analog", () => Toggle(RL, () => _host.Ps1AnalogSetting, v =>
        {
            Store.Edit()!.PutBoolean(PrefPs1Analog, v)!.Apply();
            LoadPs1Prefs();
            _host.ApplyPs1Pads();
        }), [PrefPs1Analog]);
        Bind("ps1-interp", () => Choice(RL, SampleInterpolator.Names, () => (int)Spu.DefaultInterpolation, i =>
        {
            Store.Edit()!.PutInt(PrefPs1Interp, i)!.Apply();
            Spu.DefaultInterpolation = SampleInterpolator.FromNumber(i); // output only: a running game hears it at once
        }, help: SampleInterpolator.Tip), [PrefPs1Interp],
            reset: () => Spu.DefaultInterpolation = SampleInterpolator.FromNumber(Store.GetInt(PrefPs1Interp, 0)));
    }

    string DescribePs1Bios()
    {
        try { return Ps1Bios.FromFile(Ps1BiosPath).Model; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return "unreadable"; }
    }

    /// <summary>The BIOS or fast boot changed: a running PlayStation game starts again with it.</summary>
    void Ps1Changed()
    {
        LoadPs1Prefs();
        if (_host.IsLoaded && _host.RunningSystem == NesCore.Systems.ConsoleSystem.PlayStation) RestartConsole();
    }

    void PickPs1Bios()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        try { StartActivityForResult(intent, RequestPs1Bios); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    bool HandlePs1BiosResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != RequestPs1Bios) return false;
        if (resultCode != Result.Ok || data?.Data is not { } uri) return true;
        try
        {
            var bios = Ps1Bios.FromImage(ReadUri(uri)); // checks the size
            Directory.CreateDirectory(_host.SaveFolder);
            File.WriteAllBytes(Ps1BiosPath, bios.Image);
            Toast.MakeText(this, "PlayStation BIOS set: " + bios.Model, ToastLength.Short)!.Show();
            Ps1Changed();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Java.Lang.Exception)
        {
            Toast.MakeText(this, "PlayStation BIOS: " + ex.Message, ToastLength.Long)!.Show();
        }
        return true;
    }
}
