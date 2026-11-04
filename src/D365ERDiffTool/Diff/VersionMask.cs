using System.Text;

namespace D365ERDiffTool.Diff;

/// <summary>
/// Neutralises the revision number of a <i>referenced</i> object, so a comparison counts what a
/// configuration does rather than which revision of a model it happens to be built against.
/// <para>
/// A derived configuration points at its own derived model, and that model's revision has nothing
/// to do with the parent's: every data source that names a model enum then reads as changed purely
/// because "v259" became "v1". On the sample parent-to-child pair that is 50 of the 58 differences
/// reported, all of them noise.
/// </para>
/// <para>
/// Deliberately narrow. The configuration's own version is the point of comparing two versions of
/// one file and must keep counting, so only a referenced object's revision is touched, and only
/// where the format writes one.
/// </para>
/// </summary>
public static class VersionMask
{
    /// <summary>
    /// Properties whose whole value is a referenced object's revision, and so have nothing left to
    /// compare once it is ignored.
    /// </summary>
    public static bool IsVersionProperty(string name) =>
        name is "Model revision" or "Model version";

    /// <summary>
    /// Properties whose value merely <i>carries</i> a revision, as the "v259" that the tree builder
    /// appends to a source's name. Only these are masked, so a revision-looking fragment anywhere
    /// else is left to speak for itself.
    /// </summary>
    public static bool CarriesVersion(string name) => name is "Detail";

    /// <summary>
    /// Replaces each standalone <c>v123</c> with a placeholder, leaving the rest of the text alone:
    /// "PrePrintLevel v259" and "PrePrintLevel v1" become the same string, while
    /// "ListCode_1 v259" and "ListCode_2 v1" stay different.
    /// </summary>
    public static string Mask(string text)
    {
        var first = IndexOfVersion(text, 0);
        if (first < 0) return text;

        var builder = new StringBuilder(text.Length);
        var copied = 0;
        var at = first;

        while (at >= 0)
        {
            builder.Append(text, copied, at - copied).Append("v#");

            copied = at + LengthAt(text, at);
            at = IndexOfVersion(text, copied);
        }

        return builder.Append(text, copied, text.Length - copied).ToString();
    }

    /// <summary>
    /// The same idea for the raw XML: the digits inside <c>RevisionNumber="259"</c>, which is where
    /// the format records the revision of the model a data source reads.
    /// </summary>
    public static string MaskRevisionAttributes(string text)
    {
        const string attribute = "RevisionNumber=\"";

        var start = text.IndexOf(attribute, StringComparison.Ordinal);
        if (start < 0) return text;

        var builder = new StringBuilder(text.Length);
        var copied = 0;

        while (start >= 0)
        {
            var digits = start + attribute.Length;

            var end = digits;
            while (end < text.Length && char.IsAsciiDigit(text[end])) end++;

            // Only a plain number is masked; anything else is left exactly as written.
            if (end > digits && end < text.Length && text[end] == '"')
            {
                builder.Append(text, copied, digits - copied).Append('#');
                copied = end;
            }

            start = text.IndexOf(attribute, digits, StringComparison.Ordinal);
        }

        return copied == 0 ? text : builder.Append(text, copied, text.Length - copied).ToString();
    }

    /// <summary>The comparison key for a line of XML: masked when revisions are being ignored.</summary>
    public static string Key(string text, bool ignoreVersions) =>
        ignoreVersions ? MaskRevisionAttributes(text) : text;

    private static int IndexOfVersion(string text, int from)
    {
        for (var i = from; i < text.Length; i++)
            if (LengthAt(text, i) > 0)
                return i;

        return -1;
    }

    /// <summary>
    /// The length of the <c>v123</c> run starting here, or zero. The run has to stand on its own:
    /// a "v" glued to a word, or digits running into one, is part of a name rather than a version.
    /// </summary>
    private static int LengthAt(string text, int start)
    {
        if (text[start] is not ('v' or 'V')) return 0;
        if (start > 0 && IsWordChar(text[start - 1])) return 0;

        var at = start + 1;
        while (at < text.Length && char.IsAsciiDigit(text[at])) at++;

        if (at == start + 1) return 0;
        if (at < text.Length && IsWordChar(text[at])) return 0;

        return at - start;
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';
}
