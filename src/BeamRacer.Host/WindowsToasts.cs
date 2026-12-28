using System.Runtime.InteropServices;
using System.Xml.Linq;
using Microsoft.Win32;
using NesCore.Achievements;

namespace NesEmu;

/// <summary>
/// RetroAchievements popups as Windows notifications (toasts), for an unpackaged app and without a Windows SDK projection:
/// the WinRT toast API (Windows.UI.Notifications) is called through its vtables, as Video/MediaFoundation.cs does for Media
/// Foundation, so the target framework stays net11.0-windows.
/// <para>
/// Windows shows a toast only for a known AppUserModelID. An unpackaged app registers one per user, the documented way for
/// Windows 10 and 11: the key <c>HKCU\Software\Classes\AppUserModelId\BeamRacer.Emulator</c> with two string values,
/// <c>DisplayName</c> ("BeamRacer", the toast's header and its name in Settings &gt; System &gt; Notifications) and
/// <c>IconUri</c> (a PNG of the app icon in the settings folder). Nothing else is written. <see cref="Unregister"/> deletes the
/// key and clears BeamRacer's toasts from the notification centre; the app calls it when notifications are switched to "In the
/// game window" and from Tools &gt; RetroAchievements &gt; Notifications &gt; "Remove Windows notification registration".
/// </para>
/// <para>
/// The process's own AppUserModelID is left alone (no SetCurrentProcessExplicitAppUserModelID): the toast notifier is created
/// for the registered id, and an explicit process id would split the running window from a pinned taskbar shortcut.
/// Toasts never take the focus; Windows holds them back (into the notification centre) during full-screen games and Do not
/// disturb, so the app also shows the popup in the game window when <see cref="AcceptsNotifications"/> is false.
/// </para>
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
static unsafe class WindowsToasts
{
    /// <summary>BeamRacer's AppUserModelID for toasts.</summary>
    public const string AppId = "BeamRacer.Emulator";
    const string KeyBase = @"Software\Classes\AppUserModelId\";

    [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int length, out IntPtr hstring);
    [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr hstring);
    [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr classId, ref Guid iid, out IntPtr factory);
    [DllImport("combase.dll")] static extern int RoActivateInstance(IntPtr classId, out IntPtr instance);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);

    // interface ids (windows.ui.notifications.h, windows.data.xml.dom.h)
    static readonly Guid IID_IToastNotificationManagerStatics = new("50AC103F-D235-4598-BBEF-98FE4D1A3AD4");
    static readonly Guid IID_IToastNotificationManagerStatics2 = new("7AB93C52-0E48-4750-BA9D-1A4113981847");
    static readonly Guid IID_IToastNotificationFactory = new("04124B20-82C6-4229-B109-FD9ED4662B53");
    static readonly Guid IID_IToastNotification2 = new("9DFB9FD1-143A-490E-90BF-B9FBA1F27C8A");
    static readonly Guid IID_IToastNotificationHistory2 = new("3BC3D253-2F31-4092-9129-8AD5ABF067DA");
    static readonly Guid IID_IXmlDocument = new("F7F3A506-1E87-42D6-BCFB-B8C809FA5494");
    static readonly Guid IID_IXmlDocumentIO = new("6CD0E74E-EE65-4489-9EBF-CA43E87BA637");

    // ------------------------------------------------------------------ toast content

    /// <summary>
    /// The toast for a notification (ToastGeneric): the title, then the text with " - Hardcore" for hardcore unlocks, "RetroAchievements"
    /// as attribution, the badge as the app-logo image when <paramref name="imageFile"/> is a local file, and a click that opens
    /// the notification's RetroAchievements page (only <see cref="RaLinks"/> forms). Silent: the app plays its own unlock sound.
    /// </summary>
    public static string BuildXml(RaNotification n, string? imageFile)
    {
        ArgumentNullException.ThrowIfNull(n);
        var binding = new XElement("binding", new XAttribute("template", "ToastGeneric"),
            new XElement("text", new XAttribute("hint-maxLines", "2"), Clean(n.Title)));
        string text = Clean(n.Text) + (n.Hardcore && n.Kind is RaNotificationKind.Unlocked or RaNotificationKind.Mastered ? " - Hardcore" : "");
        if (text.Length > 0) binding.Add(new XElement("text", text));
        binding.Add(new XElement("text", new XAttribute("placement", "attribution"), "RetroAchievements"));
        if (imageFile != null && Path.IsPathFullyQualified(imageFile) && File.Exists(imageFile))
            binding.Add(new XElement("image", new XAttribute("placement", "appLogoOverride"), new XAttribute("src", new Uri(imageFile).AbsoluteUri)));
        var toast = new XElement("toast", new XElement("visual", binding), new XElement("audio", new XAttribute("silent", "true")));
        if (RaLinks.IsSiteLink(n.Link))
        {
            toast.Add(new XAttribute("activationType", "protocol"));
            toast.Add(new XAttribute("launch", n.Link!));
        }
        return toast.ToString(SaveOptions.DisableFormatting);
    }

    /// <summary>Text from the server, made safe for XML 1.0 (control characters dropped) and of sensible length.</summary>
    static string Clean(string s)
    {
        var chars = s.Where(c => c is '\t' or '\n' or (>= ' ' and < '\uD800') or (> '\uDFFF' and < '￾')).ToArray();
        var t = new string(chars).Trim();
        return t.Length > 300 ? t[..300] + "…" : t;
    }

    // ------------------------------------------------------------------ registration (HKCU only)

    static string Key(string appId)
    {
        if (appId.Length is 0 or > 128 || appId.Contains('\\', StringComparison.Ordinal)) throw new ArgumentException("bad AppUserModelID", nameof(appId));
        return KeyBase + appId;
    }

    /// <summary>Writes (or updates) HKCU\Software\Classes\AppUserModelId\{appId}: DisplayName and IconUri.</summary>
    public static void Register(string appId, string displayName, string iconFile)
    {
        using var k = Registry.CurrentUser.CreateSubKey(Key(appId), writable: true);
        if (k.GetValue("DisplayName") as string != displayName) k.SetValue("DisplayName", displayName, RegistryValueKind.String);
        if (k.GetValue("IconUri") as string != iconFile) k.SetValue("IconUri", iconFile, RegistryValueKind.String);
    }

    public static bool IsRegistered(string appId)
    {
        using var k = Registry.CurrentUser.OpenSubKey(Key(appId));
        return k != null;
    }

    /// <summary>The registered values (tests and the menu).</summary>
    public static (string? DisplayName, string? IconUri) Registration(string appId)
    {
        using var k = Registry.CurrentUser.OpenSubKey(Key(appId));
        return (k?.GetValue("DisplayName") as string, k?.GetValue("IconUri") as string);
    }

    /// <summary>Clears the id's toasts from the notification centre and deletes its registry key (nothing else was written).</summary>
    public static void Unregister(string appId)
    {
        string key = Key(appId);
        if (Registry.CurrentUser.OpenSubKey(key) is { } k) { k.Dispose(); ClearHistory(appId); }
        Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
    }

    /// <summary>Writes the app icon as a PNG for the registration's IconUri: the icon file's 256 px image, which an icon keeps
    /// as PNG data (no System.Drawing, so the host stays free of it).</summary>
    public static string WriteIcon(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var s = typeof(WindowsToasts).Assembly.GetManifestResourceStream("BeamRacer.ico");
        if (s == null) return file;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        byte[]? png = LargestPng(ms.ToArray());
        if (png == null) return file;
        string tmp = file + ".tmp";
        File.WriteAllBytes(tmp, png);
        File.Move(tmp, file, overwrite: true);
        return file;
    }

    /// <summary>The largest image of an icon file stored as PNG data, or null (the ICONDIR / ICONDIRENTRY layout).</summary>
    internal static byte[]? LargestPng(byte[] ico)
    {
        if (ico.Length < 6) return null;
        int count = BitConverter.ToUInt16(ico, 4), best = -1, bestSize = 0;
        for (int i = 0; i < count && 6 + 16 * (i + 1) <= ico.Length; i++)
        {
            int e = 6 + 16 * i, w = ico[e] == 0 ? 256 : ico[e];
            int size = BitConverter.ToInt32(ico, e + 8), off = BitConverter.ToInt32(ico, e + 12);
            if (off < 0 || size < 8 || (long)off + size > ico.Length) continue;
            bool isPng = ico[off] == 0x89 && ico[off + 1] == (byte)'P' && ico[off + 2] == (byte)'N' && ico[off + 3] == (byte)'G';
            if (isPng && w > bestSize) { best = i; bestSize = w; }
        }
        if (best < 0) return null;
        int be = 6 + 16 * best;
        return ico.AsSpan(BitConverter.ToInt32(ico, be + 12), BitConverter.ToInt32(ico, be + 8)).ToArray();
    }

    // ------------------------------------------------------------------ showing (UI thread: COM is initialised there)

    /// <summary>False while Windows holds notifications back: a full-screen app or game, presentation mode, quiet hours.</summary>
    public static bool AcceptsNotifications()
    {
        const int QUNS_ACCEPTS_NOTIFICATIONS = 5, QUNS_APP = 7;
        try { return SHQueryUserNotificationState(out int st) < 0 || st is QUNS_ACCEPTS_NOTIFICATIONS or QUNS_APP; }
        catch (EntryPointNotFoundException) { return true; }
    }

    /// <summary>Checks that <paramref name="xml"/> loads as a WinRT XmlDocument (what the toast platform parses). Null when it
    /// does, else the error.</summary>
    public static string? ValidateXml(string xml)
    {
        IntPtr doc = IntPtr.Zero;
        try { return LoadXml(xml, out doc) is int hr and < 0 ? $"XmlDocument.LoadXml failed (0x{hr:X8})" : null; }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return "WinRT is not available: " + e.Message; }
        finally { Release(ref doc); }
    }

    /// <summary>Shows a toast for <paramref name="appId"/>. <paramref name="suppressPopup"/> puts it straight into the notification
    /// centre without a banner (the selftest). Returns null on success, else why it could not be shown (old Windows, notifications
    /// turned off for the app or by policy, no registration).</summary>
    public static string? Show(string appId, string xml, bool suppressPopup = false, string? tag = null)
    {
        IntPtr statics = IntPtr.Zero, notifier = IntPtr.Zero, doc = IntPtr.Zero, factory = IntPtr.Zero, toast = IntPtr.Zero, toast2 = IntPtr.Zero;
        try
        {
            int hr = Factory("Windows.UI.Notifications.ToastNotificationManager", IID_IToastNotificationManagerStatics, out statics);
            if (hr < 0) return $"toast notifications are not available (0x{hr:X8})";
            using (var id = new HString(appId))
                hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Vt(statics)[7])(statics, id.Handle, &notifier); // CreateToastNotifierWithId
            if (hr < 0) return $"no toast notifier for {appId} (0x{hr:X8})";
            int setting;
            hr = ((delegate* unmanaged[Stdcall]<IntPtr, int*, int>)Vt(notifier)[8])(notifier, &setting); // get_Setting
            // unpackaged apps registered under AppUserModelId can't read their setting (ERROR_NOT_FOUND) yet show toasts: only a
            // setting that was read and says "off" stops here
            if (hr >= 0 && setting != 0)
                return setting switch
                {
                    1 => "notifications are turned off for BeamRacer (Windows Settings > System > Notifications)",
                    2 => "notifications are turned off (Windows Settings > System > Notifications)",
                    3 => "notifications are turned off by group policy",
                    _ => "notifications are turned off (setting " + setting + ")",
                };
            hr = LoadXml(xml, out doc);
            if (hr < 0) return $"the toast content was refused (0x{hr:X8})";
            hr = Factory("Windows.UI.Notifications.ToastNotification", IID_IToastNotificationFactory, out factory);
            if (hr < 0) return $"no toast factory (0x{hr:X8})";
            hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Vt(factory)[6])(factory, doc, &toast); // CreateToastNotification
            if (hr < 0) return $"the toast could not be created (0x{hr:X8})";
            if ((suppressPopup || tag != null) && Qi(toast, IID_IToastNotification2, out toast2) >= 0)
            {
                if (tag != null)
                    using (var t = new HString(tag)) _ = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Vt(toast2)[6])(toast2, t.Handle); // put_Tag
                if (suppressPopup) _ = ((delegate* unmanaged[Stdcall]<IntPtr, byte, int>)Vt(toast2)[10])(toast2, 1); // put_SuppressPopup
            }
            hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Vt(notifier)[6])(notifier, toast); // Show
            return hr < 0 ? $"Windows refused the toast (0x{hr:X8})" : null;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return "WinRT is not available: " + e.Message;
        }
        finally
        {
            Release(ref toast2); Release(ref toast); Release(ref factory); Release(ref doc); Release(ref notifier); Release(ref statics);
        }
    }

    /// <summary>How many of <paramref name="appId"/>'s toasts are in the notification centre; -1 when that can't be read.</summary>
    public static int HistoryCount(string appId)
    {
        IntPtr history = IntPtr.Zero, history2 = IntPtr.Zero, list = IntPtr.Zero;
        try
        {
            if (History(out history) < 0 || Qi(history, IID_IToastNotificationHistory2, out history2) < 0) return -1;
            int hr;
            using (var id = new HString(appId))
                hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Vt(history2)[7])(history2, id.Handle, &list); // GetHistoryWithId
            if (hr < 0) return -1;
            uint size;
            hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint*, int>)Vt(list)[7])(list, &size); // IVectorView.get_Size
            return hr < 0 ? -1 : (int)size;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return -1; }
        finally { Release(ref list); Release(ref history2); Release(ref history); }
    }

    /// <summary>Removes <paramref name="appId"/>'s toasts from the notification centre (best effort).</summary>
    public static void ClearHistory(string appId)
    {
        IntPtr history = IntPtr.Zero;
        try
        {
            if (History(out history) < 0) return;
            using var id = new HString(appId);
            _ = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Vt(history)[12])(history, id.Handle); // ClearWithId
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { /* no WinRT: nothing to clear */ }
        finally { Release(ref history); }
    }

    static int History(out IntPtr history)
    {
        history = IntPtr.Zero;
        IntPtr statics2 = IntPtr.Zero;
        try
        {
            int hr = Factory("Windows.UI.Notifications.ToastNotificationManager", IID_IToastNotificationManagerStatics2, out statics2);
            if (hr < 0) return hr;
            IntPtr h;
            hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Vt(statics2)[6])(statics2, &h); // get_History
            history = hr < 0 ? IntPtr.Zero : h;
            return hr;
        }
        finally { Release(ref statics2); }
    }

    static int LoadXml(string xml, out IntPtr doc)
    {
        doc = IntPtr.Zero;
        IntPtr inst = IntPtr.Zero, io = IntPtr.Zero;
        try
        {
            int hr;
            using (var cls = new HString("Windows.Data.Xml.Dom.XmlDocument")) hr = RoActivateInstance(cls.Handle, out inst);
            if (hr < 0) return hr;
            if ((hr = Qi(inst, IID_IXmlDocumentIO, out io)) < 0) return hr;
            using (var text = new HString(xml)) hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Vt(io)[6])(io, text.Handle); // LoadXml
            if (hr < 0) return hr;
            return Qi(inst, IID_IXmlDocument, out doc);
        }
        finally { Release(ref io); Release(ref inst); }
    }

    // ------------------------------------------------------------------ WinRT plumbing

    /// <summary>An HSTRING for the length of a call.</summary>
    readonly struct HString : IDisposable
    {
        public readonly IntPtr Handle;
        public HString(string s) => Marshal.ThrowExceptionForHR(WindowsCreateString(s, s.Length, out Handle));
        public void Dispose() { if (Handle != IntPtr.Zero) _ = WindowsDeleteString(Handle); }
    }

    static int Factory(string cls, Guid iid, out IntPtr factory)
    {
        using var h = new HString(cls);
        return RoGetActivationFactory(h.Handle, ref iid, out factory);
    }

    static IntPtr* Vt(IntPtr p) => *(IntPtr**)p;

    static int Qi(IntPtr p, Guid iid, out IntPtr result)
    {
        IntPtr r;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)Vt(p)[0])(p, &iid, &r);
        result = hr < 0 ? IntPtr.Zero : r;
        return hr;
    }

    static void Release(ref IntPtr p)
    {
        if (p == IntPtr.Zero) return;
        var q = p; p = IntPtr.Zero;
        _ = ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Vt(q)[2])(q);
    }
}
