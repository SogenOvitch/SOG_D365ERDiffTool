using System.Text;

namespace D365ERDiffTool.Diff;

/// <summary>One run of text inside a modified line, flagged according to whether it changed.</summary>
public readonly record struct InlineSpan(string Text, bool Changed);

/// <summary>
/// Word-level diff of two lines, so a modified row highlights the part that actually moved rather
/// than painting the whole line. On these files a change is usually a single attribute value
/// inside a 200-character element, and colouring the line end to end hides it.
/// </summary>
public static class InlineDiffer
{
    /// <summary>
    /// Splits both lines into tokens, diffs the token streams and returns the runs for each side.
    /// Adjacent tokens of the same flag are merged so the renderer emits as few inline elements
    /// as possible.
    /// </summary>
    public static (IReadOnlyList<InlineSpan> Left, IReadOnlyList<InlineSpan> Right) Compare(
        string left, string right, bool ignoreGuids = false)
    {
        var leftTokens = Tokenize(left);
        var rightTokens = Tokenize(right);

        // Tokens are matched on their masked form but rendered raw, so an ignored GUID neither
        // breaks the alignment around it nor lights up as a change.
        var (leftIds, rightIds) = SequenceIds.Assign(
            Keys(leftTokens, ignoreGuids), Keys(rightTokens, ignoreGuids));

        var (modifiedLeft, modifiedRight) = MyersDiff.Compare(leftIds, rightIds);

        return (Merge(leftTokens, modifiedLeft), Merge(rightTokens, modifiedRight));
    }

    private static IReadOnlyList<string> Keys(List<string> tokens, bool ignoreGuids)
    {
        if (!ignoreGuids) return tokens;

        var keys = new string[tokens.Count];
        for (var i = 0; i < tokens.Count; i++) keys[i] = GuidMask.Mask(tokens[i]);

        return keys;
    }

    /// <summary>
    /// Word runs, whitespace runs and single punctuation characters.
    /// <para>
    /// <c>-</c> and <c>.</c> count as word characters so a GUID or a dotted expression segment
    /// stays one token; splitting them would flag every hyphen of an unchanged GUID as common
    /// text surrounding changed fragments.
    /// </para>
    /// </summary>
    private static List<string> Tokenize(string line)
    {
        var tokens = new List<string>();
        var i = 0;

        while (i < line.Length)
        {
            var start = i;
            var c = line[i];

            if (char.IsWhiteSpace(c))
            {
                while (i < line.Length && char.IsWhiteSpace(line[i])) i++;
            }
            else if (IsWordChar(c))
            {
                while (i < line.Length && IsWordChar(line[i])) i++;
            }
            else
            {
                i++;
            }

            tokens.Add(line[start..i]);
        }

        return tokens;
    }

    private static bool IsWordChar(char c) =>
        char.IsLetterOrDigit(c) || c is '_' or '-' or '.';

    private static List<InlineSpan> Merge(List<string> tokens, bool[] modified)
    {
        var spans = new List<InlineSpan>();
        var builder = new StringBuilder();
        var changed = false;

        for (var i = 0; i < tokens.Count; i++)
        {
            if (builder.Length > 0 && modified[i] != changed)
            {
                spans.Add(new InlineSpan(builder.ToString(), changed));
                builder.Clear();
            }

            changed = modified[i];
            builder.Append(tokens[i]);
        }

        if (builder.Length > 0)
            spans.Add(new InlineSpan(builder.ToString(), changed));

        return spans;
    }
}
