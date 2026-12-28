using System.Reflection;

namespace NesCore;

/// <summary>
/// The build's version, stamped by Directory.Build.props: <c>1.0.&lt;build&gt;+&lt;commit&gt;</c>, where the build number is the
/// git commit count and the commit its short hash (<c>-modified</c> when built with uncommitted changes), so an app's About
/// names the exact commit. Shared by every front end's About.
/// </summary>
public static class BuildInfo
{
    static readonly string Informational =
        typeof(BuildInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "1.0.0+unknown";

    /// <summary>The version shown to users, such as 1.0.587.</summary>
    public static string Version => Informational.Split('+')[0];

    /// <summary>The build number: the git commit count (0 without git).</summary>
    public static int Build => int.TryParse(Version.Split('.').LastOrDefault(), out int n) ? n : 0;

    /// <summary>The short commit hash, such as c30bed5, with -modified for a build of uncommitted changes; "unknown" without git.</summary>
    public static string Commit => Informational.Contains('+', StringComparison.Ordinal) ? Informational[(Informational.IndexOf('+', StringComparison.Ordinal) + 1)..] : "unknown";

    /// <summary>Whether the commit can be looked up (a real hash, not "unknown").</summary>
    public static bool HasCommit => Commit != "unknown";

    /// <summary>The commit's page in the public repository, or null without one.</summary>
    public static string? CommitUrl => HasCommit ? "https://github.com/jessemtcarlton/nesEmu/commit/" + Commit.Replace("-modified", "", StringComparison.Ordinal) : null;

    /// <summary>One line for About and logs: "BeamRacer 1.0.587 (build 587, commit c30bed5)".</summary>
    public static string Line => $"BeamRacer {Version} (build {Build}, commit {Commit})";

    /// <summary>The About text both apps show: version, build, commit, runtime and OS.</summary>
    public static string AboutText(string app) =>
        $"BeamRacer {Version}\n{app}\n\nBuild {Build}\nCommit {Commit}\n.NET {Environment.Version}\n{System.Runtime.InteropServices.RuntimeInformation.OSDescription}\n\n"
        + "A cycle-accurate multi-system emulator. MIT licence; see Licences for the third-party notices.";
}
