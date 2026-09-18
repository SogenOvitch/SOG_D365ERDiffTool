namespace D365ERDiffTool.Diff;

/// <summary>
/// Maps strings to sequential ids so the diff compares integers instead of strings.
/// <para>
/// A hash code would be cheaper still, but two different lines sharing a hash would be reported as
/// equal and silently dropped from the diff. Interning through a dictionary costs one lookup per
/// line and is exact, which matters when the answer is what someone is about to ship.
/// </para>
/// </summary>
public static class SequenceIds
{
    /// <summary>Ids for both sequences, assigned from a single shared table.</summary>
    public static (int[] Left, int[] Right) Assign(
        IReadOnlyList<string> left,
        IReadOnlyList<string> right,
        StringComparer? comparer = null)
    {
        var table = new Dictionary<string, int>(
            left.Count + right.Count, comparer ?? StringComparer.Ordinal);

        return (Assign(left, table), Assign(right, table));
    }

    private static int[] Assign(IReadOnlyList<string> values, Dictionary<string, int> table)
    {
        var ids = new int[values.Count];

        for (var i = 0; i < values.Count; i++)
        {
            if (!table.TryGetValue(values[i], out var id))
                table[values[i]] = id = table.Count;

            ids[i] = id;
        }

        return ids;
    }
}
