using System.Globalization;
using Android.Content;
using Android.Text;
using NesCore.Achievements;

namespace NesAndroid;

/// <summary>
/// The RetroAchievements account, shared by the menu panel and the achievements screen: the login dialog (the password is sent
/// once; only the API token is kept, in the app's private preferences), log out (the stored token is removed), switch user,
/// the "user - mode - points" line and opening RetroAchievements.org pages in the browser.
/// </summary>
static class RaAccount
{
    const string Prefs = "nesemu";
    public const string PrefUser = "ra_user", PrefToken = "ra_token";

    static ISharedPreferences Store(Context c) => c.GetSharedPreferences(Prefs, FileCreationMode.Private)!;

    public static string StoredUser(Context c) => Store(c).GetString(PrefUser, "") ?? "";
    public static string StoredToken(Context c) => Store(c).GetString(PrefToken, "") ?? "";

    /// <summary>Removes the stored token (the user name stays as the login dialog's suggestion).</summary>
    public static void ForgetToken(Context c) => Store(c).Edit()!.Remove(PrefToken)!.Apply();

    /// <summary>"Tester · hardcore · 1,234 points (56 softcore)", or "Not logged in".</summary>
    public static string UserLine(AchievementSession? s)
    {
        if (s?.IsLoggedIn != true) return "Not logged in";
        string pts = s.Score.ToString("N0", CultureInfo.CurrentCulture) + " points" +
                     (s.SoftcoreScore > 0 ? " (" + s.SoftcoreScore.ToString("N0", CultureInfo.CurrentCulture) + " softcore)" : "");
        return $"{s.User} · {(s.HardcoreEnabled ? "hardcore" : "softcore")} · {pts}";
    }

    /// <summary>Opens one of the fixed RetroAchievements.org page forms (<see cref="RaLinks.IsSiteLink"/>) with ACTION_VIEW.
    /// Anything else is refused.</summary>
    public static void Open(Context c, string? url)
    {
        if (!RaLinks.IsSiteLink(url)) return;
        try { c.StartActivity(new Intent(Intent.ActionView, Android.Net.Uri.Parse(url))); }
        catch (ActivityNotFoundException) { Toast.MakeText(c, "No browser to open " + url, ToastLength.Short)!.Show(); }
    }

    /// <summary>Logs out: the session forgets the token and ends the game's achievements; the stored token is removed.
    /// Unlocks still queued stay with the user who earned them.</summary>
    public static void Logout(Context c, AchievementSession s)
    {
        s.Logout();
        ForgetToken(c);
    }

    /// <summary>The login dialog. <paramref name="loggedIn"/> runs on the UI thread after a successful login.</summary>
    public static void ShowLogin(Activity a, AchievementSession s, Action loggedIn)
    {
        float d = a.Resources!.DisplayMetrics!.Density;
        var box = new LinearLayout(a) { Orientation = Android.Widget.Orientation.Vertical };
        box.SetPadding((int)(20 * d), (int)(8 * d), (int)(20 * d), 0);
        var user = new EditText(a) { Hint = "Username", Text = s.IsLoggedIn ? "" : StoredUser(a) };
        UiUtil.StyleInput(a, user); // the control tokens (NesCore.Branding.ControlTokens)
        user.SetSingleLine(true);
        var pass = new EditText(a) { Hint = "Password", InputType = InputTypes.ClassText | InputTypes.TextVariationPassword };
        UiUtil.StyleInput(a, pass); // the control tokens (NesCore.Branding.ControlTokens)
        pass.SetSingleLine(true);
        var note = new TextView(a) { Text = "The password is sent once to retroachievements.org to get a login token; only the token is saved.", TextSize = 12 };
        box.AddView(user); box.AddView(pass); box.AddView(note);
        var dlg = new AlertDialog.Builder(a)!.SetTitle("RetroAchievements login")!.SetView(box)!
            .SetPositiveButton("Log in", (_, _) => { })! // replaced below so a failed login keeps the dialog open
            .SetNegativeButton("Cancel", (_, _) => { })!.Create()!;
        dlg.Show();
        FocusRing.Attach(dlg);
        var ok = dlg.GetButton((int)DialogButtonType.Positive)!;
        ok.Click += async (_, _) =>
        {
            string u = user.Text?.Trim() ?? "", pw = pass.Text ?? "";
            if (u.Length == 0 || pw.Length == 0) { note.Text = "Enter your username and password."; return; }
            ok.Enabled = false;
            note.Text = "Logging in…";
            try
            {
                await s.LoginAsync(u, pw);
                Store(a).Edit()!.PutString(PrefUser, s.User)!.PutString(PrefToken, s.Token)!.Apply();
                pass.Text = "";
                dlg.Dismiss();
                loggedIn();
            }
            catch (Exception ex) when (ex is RaApiException or HttpRequestException or TaskCanceledException)
            {
                note.Text = "Login failed: " + ex.Message;
                ok.Enabled = true;
            }
        };
    }
}
