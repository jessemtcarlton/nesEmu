using System.Text;

namespace NesCore.Help;

/// <summary>Heading anchors as GitHub makes them, so a link written for the documentation site lands on the same heading in
/// the apps.</summary>
public static class HelpAnchors
{
    /// <summary>A heading's anchor: lower case, letters, digits, '-' and '_' kept, spaces to '-', everything else dropped.
    /// The second heading with the same anchor gets "-1", the third "-2" (<see cref="Unique"/>).</summary>
    public static string Slug(string heading)
    {
        var sb = new StringBuilder(heading.Length);
        foreach (char ch in heading.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch) || ch is '-' or '_') sb.Append(ch);
            else if (ch == ' ') sb.Append('-');
        }
        return sb.ToString();
    }

    /// <summary>The anchor for a heading on a page that has the anchors in <paramref name="seen"/> already (GitHub's numbering).</summary>
    public static string Unique(string slug, Dictionary<string, int> seen)
    {
        if (!seen.TryGetValue(slug, out int n)) { seen[slug] = 1; return slug; }
        seen[slug] = n + 1;
        return slug + "-" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
}
