using System.Text;

namespace D365ERDiffTool.Diff;

/// <summary>
/// Replaces every GUID in a string with a fixed placeholder, so two values that differ only in
/// their object ids compare equal.
/// <para>
/// Comparing a derived configuration against its base is where this earns its keep. The derivation
/// keeps the structure and the names but reissues ids on the objects it touches, so a large share
/// of what a raw comparison reports is a GUID that moved and nothing else. Masking them leaves the
/// changes that describe behaviour.
/// </para>
/// <para>
/// This is a comparison aid only. Node identity is still matched on the real GUIDs — masking those
/// would make every component under a parent look alike and reduce the tree match to guessing by
/// position.
/// </para>
/// </summary>
public static class GuidMask
{
    private const string Placeholder = "00000000-0000-0000-0000-000000000000";

    /// <summary>Segment lengths of a GUID: 8-4-4-4-12, separated by hyphens.</summary>
    private static readonly int[] Segments = { 8, 4, 4, 4, 12 };

    private const int GuidLength = 36;

    /// <summary>
    /// The masked form, or the original instance when there is nothing to mask. Returning the same
    /// reference matters: most lines hold no GUID, and this runs over both files line by line.
    /// </summary>
    public static string Mask(string text)
    {
        var first = IndexOfGuid(text, 0);
        if (first < 0) return text;

        var builder = new StringBuilder(text.Length);
        var copied = 0;
        var at = first;

        while (at >= 0)
        {
            builder.Append(text, copied, at - copied).Append(Placeholder);
            copied = at + GuidLength;
            at = IndexOfGuid(text, copied);
        }

        return builder.Append(text, copied, text.Length - copied).ToString();
    }

    /// <summary>The comparison key for a value: masked when ids are being ignored, raw otherwise.</summary>
    public static string Key(string text, bool ignoreGuids) => ignoreGuids ? Mask(text) : text;

    public static bool Equal(string? left, string? right, bool ignoreGuids)
    {
        if (left is null || right is null) return ReferenceEquals(left, right);
        if (string.Equals(left, right, StringComparison.Ordinal)) return true;

        return ignoreGuids &&
               string.Equals(Mask(left), Mask(right), StringComparison.Ordinal);
    }

    private static int IndexOfGuid(string text, int from)
    {
        for (var i = from; i + GuidLength <= text.Length; i++)
        {
            // Cheap gate before the full check: a GUID always has a hyphen at its ninth character,
            // which rules out almost every position in one comparison.
            if (text[i + 8] == '-' && IsGuidAt(text, i)) return i;
        }

        return -1;
    }

    private static bool IsGuidAt(string text, int start)
    {
        var at = start;

        for (var segment = 0; segment < Segments.Length; segment++)
        {
            if (segment > 0 && text[at++] != '-') return false;

            for (var i = 0; i < Segments[segment]; i++)
                if (!IsHex(text[at++]))
                    return false;
        }

        return true;
    }

    private static bool IsHex(char c) =>
        c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F';
}
