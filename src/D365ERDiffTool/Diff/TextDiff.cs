using System.IO;

namespace D365ERDiffTool.Diff;

/// <summary>
/// One row of the side-by-side view. A row holds both sides so the two panes cannot drift out of
/// alignment: an inserted line occupies a row whose left half is empty, and the renderer draws
/// that empty half as filler rather than as a blank line of content.
/// </summary>
public sealed class TextDiffRow
{
    public required DiffStatus Status { get; init; }

    /// <summary>Position in the row list. Selection and navigation address rows by this.</summary>
    public required int Index { get; init; }

    /// <summary>1-based line number in the left file, null on a filler half.</summary>
    public int? LeftNumber { get; init; }

    public int? RightNumber { get; init; }

    public string? LeftText { get; init; }
    public string? RightText { get; init; }

    /// <summary>Whether the inline comparison should treat object ids as noise.</summary>
    public bool IgnoreGuids { get; init; }

    public bool HasLeft => LeftNumber is not null;
    public bool HasRight => RightNumber is not null;

    /// <summary>Character count of each half, or -1 where the half is filler.</summary>
    public int LeftLength => LeftText?.Length ?? -1;

    public int RightLength => RightText?.Length ?? -1;

    private IReadOnlyList<InlineSpan>? _leftSpans;
    private IReadOnlyList<InlineSpan>? _rightSpans;
    private bool _spansComputed;

    /// <summary>
    /// Word-level runs for a modified row, computed on first access.
    /// <para>
    /// Deferring this is what keeps opening a 48 000-line file instant: only the few hundred rows
    /// the user actually scrolls past are ever tokenised.
    /// </para>
    /// </summary>
    public IReadOnlyList<InlineSpan>? LeftSpans
    {
        get
        {
            EnsureSpans();
            return _leftSpans;
        }
    }

    public IReadOnlyList<InlineSpan>? RightSpans
    {
        get
        {
            EnsureSpans();
            return _rightSpans;
        }
    }

    private void EnsureSpans()
    {
        if (_spansComputed) return;
        _spansComputed = true;

        if (Status != DiffStatus.Modified || LeftText is null || RightText is null) return;

        (_leftSpans, _rightSpans) = InlineDiffer.Compare(LeftText, RightText, IgnoreGuids);
    }

    private IReadOnlyList<InlineSpan>? _leftDisplay;
    private IReadOnlyList<InlineSpan>? _rightDisplay;

    /// <summary>
    /// What the renderer draws for the left half: the word-level runs on a modified row, and a
    /// single unchanged run everywhere else. Uniform so the template needs one code path.
    /// </summary>
    public IReadOnlyList<InlineSpan> LeftDisplay =>
        _leftDisplay ??= LeftSpans ?? Single(LeftText);

    public IReadOnlyList<InlineSpan> RightDisplay =>
        _rightDisplay ??= RightSpans ?? Single(RightText);

    private static readonly InlineSpan[] Empty = Array.Empty<InlineSpan>();

    private static IReadOnlyList<InlineSpan> Single(string? text) =>
        text is null ? Empty : new[] { new InlineSpan(text, false) };
}

/// <summary>A run of consecutive changed rows — the unit the Previous/Next buttons step through.</summary>
public readonly record struct DiffHunk(int FirstRow, int LastRow);

public sealed class TextDiffResult
{
    public required IReadOnlyList<TextDiffRow> Rows { get; init; }
    public required IReadOnlyList<DiffHunk> Hunks { get; init; }

    public int AddedCount { get; init; }
    public int RemovedCount { get; init; }
    public int ModifiedCount { get; init; }

    public bool IsIdentical => Hunks.Count == 0;
}

/// <summary>Builds the side-by-side row list for two files.</summary>
public static class TextDiff
{
    /// <summary>
    /// Reads a file as lines. ER exports always start with a UTF-8 BOM; <see cref="StreamReader"/>
    /// with BOM detection strips it, which stops the first line reading as changed when only one
    /// of the two files is compared against a hand-edited copy.
    /// </summary>
    public static string[] ReadLines(string path)
    {
        using var reader = new StreamReader(path, detectEncodingFromByteOrderMarks: true);

        var lines = new List<string>();
        while (reader.ReadLine() is { } line) lines.Add(line);

        return lines.ToArray();
    }

    public static TextDiffResult Compare(
        IReadOnlyList<string> left,
        IReadOnlyList<string> right,
        bool ignoreGuids = false,
        bool ignoreVersions = false)
    {
        // Lines are aligned on their masked form and displayed raw. A line whose only difference is
        // an object id therefore lands on one row as unchanged, with each side still showing what
        // it actually says.
        var (leftIds, rightIds) = SequenceIds.Assign(
            Keys(left, ignoreGuids, ignoreVersions), Keys(right, ignoreGuids, ignoreVersions));

        var (modifiedLeft, modifiedRight) = MyersDiff.Compare(leftIds, rightIds);

        var rows = new List<TextDiffRow>(Math.Max(left.Count, right.Count));
        var hunks = new List<DiffHunk>();
        int added = 0, removed = 0, modified = 0;

        var i = 0;
        var j = 0;

        while (i < left.Count || j < right.Count)
        {
            if (i < left.Count && j < right.Count && !modifiedLeft[i] && !modifiedRight[j])
            {
                rows.Add(new TextDiffRow
                {
                    Status = DiffStatus.Same,
                    Index = rows.Count,
                    IgnoreGuids = ignoreGuids,
                    LeftNumber = i + 1,
                    RightNumber = j + 1,
                    LeftText = left[i],
                    RightText = right[j]
                });

                i++;
                j++;
                continue;
            }

            // A block of deletions and a block of insertions that meet at the same point are the
            // same edit seen from both sides. Pairing them row for row is what turns "5 lines gone,
            // 5 lines arrived" into five modified rows with the changed words picked out — the
            // reading a reviewer wants. Whatever is left over once the shorter block runs out is a
            // genuine insertion or deletion.
            var leftRunStart = i;
            while (i < left.Count && modifiedLeft[i]) i++;

            var rightRunStart = j;
            while (j < right.Count && modifiedRight[j]) j++;

            var leftRun = i - leftRunStart;
            var rightRun = j - rightRunStart;
            var hunkStart = rows.Count;

            for (var k = 0; k < Math.Max(leftRun, rightRun); k++)
            {
                var hasLeft = k < leftRun;
                var hasRight = k < rightRun;

                var status = hasLeft && hasRight ? DiffStatus.Modified
                           : hasLeft ? DiffStatus.Removed
                           : DiffStatus.Added;

                switch (status)
                {
                    case DiffStatus.Modified: modified++; break;
                    case DiffStatus.Removed: removed++; break;
                    default: added++; break;
                }

                rows.Add(new TextDiffRow
                {
                    Status = status,
                    Index = rows.Count,
                    IgnoreGuids = ignoreGuids,
                    LeftNumber = hasLeft ? leftRunStart + k + 1 : null,
                    RightNumber = hasRight ? rightRunStart + k + 1 : null,
                    LeftText = hasLeft ? left[leftRunStart + k] : null,
                    RightText = hasRight ? right[rightRunStart + k] : null
                });
            }

            if (rows.Count > hunkStart)
                hunks.Add(new DiffHunk(hunkStart, rows.Count - 1));
        }

        return new TextDiffResult
        {
            Rows = rows,
            Hunks = hunks,
            AddedCount = added,
            RemovedCount = removed,
            ModifiedCount = modified
        };
    }

    private static IReadOnlyList<string> Keys(
        IReadOnlyList<string> lines, bool ignoreGuids, bool ignoreVersions)
    {
        if (!ignoreGuids && !ignoreVersions) return lines;

        var keys = new string[lines.Count];
        for (var i = 0; i < lines.Count; i++)
            keys[i] = VersionMask.Key(GuidMask.Key(lines[i], ignoreGuids), ignoreVersions);

        return keys;
    }
}
