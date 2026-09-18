namespace D365ERDiffTool.Diff;

/// <summary>One property compared across the two sides.</summary>
public sealed class PropertyDiff
{
    public required string Name { get; init; }
    public string? Left { get; init; }
    public string? Right { get; init; }

    /// <summary>Whether values that differ only in their object ids count as equal.</summary>
    public bool IgnoreGuids { get; init; }

    public DiffStatus Status =>
        Left is null ? DiffStatus.Added
      : Right is null ? DiffStatus.Removed
      : GuidMask.Equal(Left, Right, IgnoreGuids) ? DiffStatus.Same
      : DiffStatus.Modified;

    public bool IsChanged => Status != DiffStatus.Same;

    /// <summary>Shown when a property exists on one side only, so a blank cell is never ambiguous.</summary>
    private const string Absent = "(absent)";

    private IReadOnlyList<InlineSpan>? _leftSpans;
    private IReadOnlyList<InlineSpan>? _rightSpans;
    private bool _spansComputed;

    /// <summary>
    /// Word-level runs for the details pane, on the same terms as the text view.
    /// <para>
    /// These values are ER expressions, routinely several hundred characters of nested
    /// <c>IF</c> and path navigation. Knowing that one changed is not much use without being
    /// shown which call inside it moved.
    /// </para>
    /// </summary>
    public IReadOnlyList<InlineSpan> LeftSpans
    {
        get
        {
            EnsureSpans();
            return _leftSpans!;
        }
    }

    public IReadOnlyList<InlineSpan> RightSpans
    {
        get
        {
            EnsureSpans();
            return _rightSpans!;
        }
    }

    private void EnsureSpans()
    {
        if (_spansComputed) return;
        _spansComputed = true;

        if (Status == DiffStatus.Modified && Left is not null && Right is not null)
        {
            (_leftSpans, _rightSpans) = InlineDiffer.Compare(Left, Right, IgnoreGuids);
            return;
        }

        // An added or removed property is entirely the change, so the whole value is flagged; the
        // placeholder on the empty side is not, because it is a label rather than content.
        _leftSpans = new[] { new InlineSpan(Left ?? Absent, Left is not null && IsChanged) };
        _rightSpans = new[] { new InlineSpan(Right ?? Absent, Right is not null && IsChanged) };
    }
}

/// <summary>
/// A node of the merged tree: the two sides matched up, with the result of comparing them.
/// <para>
/// One tree rather than two. The question being asked is "what changed", and the answer reads
/// better as a single structure with the differences marked than as two structures to scan in
/// parallel — a node that exists on one side only still has a place in the merged tree, which is
/// where you would look for it.
/// </para>
/// </summary>
public sealed class DiffTreeNode
{
    public ErNode? Left { get; init; }
    public ErNode? Right { get; init; }

    /// <summary>Whether this node's own identity and properties changed.</summary>
    public DiffStatus Status { get; set; }

    /// <summary>Set when something below this node changed, even though the node itself did not.</summary>
    public bool HasChangedDescendant { get; set; }

    public bool IsChanged => Status != DiffStatus.Same || HasChangedDescendant;

    public List<PropertyDiff> Properties { get; } = new();
    public List<DiffTreeNode> Children { get; } = new();

    /// <summary>Number of changed nodes at or below this one, used for the branch summaries.</summary>
    public int ChangeCount { get; set; }

    private ErNode Present => Right ?? Left!;

    public string Caption => Present.Caption;
    public string Kind => Present.Kind;
    public string? Detail => Present.Detail;
}

public sealed class TreeDiffResult
{
    public required DiffTreeNode Root { get; init; }

    public int AddedCount { get; init; }
    public int RemovedCount { get; init; }
    public int ModifiedCount { get; init; }

    public bool IsIdentical => AddedCount == 0 && RemovedCount == 0 && ModifiedCount == 0;
}

/// <summary>Matches two semantic trees node by node and records what differs.</summary>
public static class TreeDiff
{
    public static TreeDiffResult Compare(ErNode left, ErNode right, bool ignoreGuids = false)
    {
        var counts = new Counts { IgnoreGuids = ignoreGuids };
        var root = Match(left, right, counts);

        return new TreeDiffResult
        {
            Root = root,
            AddedCount = counts.Added,
            RemovedCount = counts.Removed,
            ModifiedCount = counts.Modified
        };
    }

    private sealed class Counts
    {
        public int Added;
        public int Removed;
        public int Modified;

        /// <summary>Carried through the walk so every property comparison uses the same rule.</summary>
        public bool IgnoreGuids { get; init; }
    }

    private static DiffTreeNode Match(ErNode left, ErNode right, Counts counts)
    {
        var node = new DiffTreeNode { Left = left, Right = right };

        node.Properties.AddRange(CompareProperties(left, right, counts.IgnoreGuids));
        node.Status = node.Properties.Any(p => p.IsChanged) ? DiffStatus.Modified : DiffStatus.Same;

        if (node.Status == DiffStatus.Modified) counts.Modified++;

        MatchChildren(node, left.Children, right.Children, counts);

        return node;
    }

    /// <summary>
    /// Aligns two child lists by key.
    /// <para>
    /// The same Myers pass the text view uses, run over the key sequences instead of over lines.
    /// A dictionary lookup would match the same pairs, but it would lose the ordering: the merged
    /// tree is meant to read like the file, with a removed element sitting where it used to be
    /// rather than collected at the end.
    /// </para>
    /// </summary>
    private static void MatchChildren(
        DiffTreeNode parent,
        List<ErNode> left,
        List<ErNode> right,
        Counts counts)
    {
        if (left.Count == 0 && right.Count == 0) return;

        var leftKeys = left.Select(n => n.Key).ToList();
        var rightKeys = right.Select(n => n.Key).ToList();

        // GUID casing is not stable across exports (schema doc §10.3), and neither is the casing of
        // a path, so keys match case-insensitively.
        var (leftIds, rightIds) = SequenceIds.Assign(
            leftKeys, rightKeys, StringComparer.OrdinalIgnoreCase);

        var (modifiedLeft, modifiedRight) = MyersDiff.Compare(leftIds, rightIds);

        var i = 0;
        var j = 0;

        while (i < left.Count || j < right.Count)
        {
            if (i < left.Count && j < right.Count && !modifiedLeft[i] && !modifiedRight[j])
            {
                AddChild(parent, Match(left[i], right[j], counts));
                i++;
                j++;
                continue;
            }

            var leftRunStart = i;
            while (i < left.Count && modifiedLeft[i]) i++;

            var rightRunStart = j;
            while (j < right.Count && modifiedRight[j]) j++;

            // Removals first, then additions, so a replaced element reads top to bottom as "this
            // went, that arrived" the way a merge tool shows it.
            for (var k = leftRunStart; k < i; k++)
                AddChild(parent, Removed(left[k], counts));

            for (var k = rightRunStart; k < j; k++)
                AddChild(parent, Added(right[k], counts));
        }
    }

    private static void AddChild(DiffTreeNode parent, DiffTreeNode child)
    {
        parent.Children.Add(child);

        if (child.IsChanged) parent.HasChangedDescendant = true;

        parent.ChangeCount += child.ChangeCount + (child.Status != DiffStatus.Same ? 1 : 0);
    }

    private static DiffTreeNode Added(ErNode node, Counts counts)
    {
        counts.Added++;

        var result = new DiffTreeNode { Right = node, Status = DiffStatus.Added };

        foreach (var property in node.Properties)
            result.Properties.Add(new PropertyDiff
            {
                Name = property.Name,
                Right = property.Value,
                IgnoreGuids = counts.IgnoreGuids
            });

        // A whole new subtree is reported as one addition with its contents attached, not as one
        // addition per descendant: adding an element with forty children is one change to review.
        foreach (var child in node.Children)
            AddChild(result, Added(child, counts));

        return result;
    }

    private static DiffTreeNode Removed(ErNode node, Counts counts)
    {
        counts.Removed++;

        var result = new DiffTreeNode { Left = node, Status = DiffStatus.Removed };

        foreach (var property in node.Properties)
            result.Properties.Add(new PropertyDiff
            {
                Name = property.Name,
                Left = property.Value,
                IgnoreGuids = counts.IgnoreGuids
            });

        foreach (var child in node.Children)
            AddChild(result, Removed(child, counts));

        return result;
    }

    /// <summary>
    /// Compares property lists by name, keeping the left order and appending whatever only the
    /// right side declares. Properties are omitted entirely when absent, so a property present on
    /// one side only is a real difference rather than a null to skip.
    /// </summary>
    private static List<PropertyDiff> CompareProperties(ErNode left, ErNode right, bool ignoreGuids)
    {
        var rightByName = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var property in right.Properties) rightByName[property.Name] = property.Value;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<PropertyDiff>();

        foreach (var property in left.Properties)
        {
            seen.Add(property.Name);

            result.Add(new PropertyDiff
            {
                Name = property.Name,
                Left = property.Value,
                Right = rightByName.TryGetValue(property.Name, out var value) ? value : null,
                IgnoreGuids = ignoreGuids
            });
        }

        foreach (var property in right.Properties)
            if (seen.Add(property.Name))
                result.Add(new PropertyDiff
                {
                    Name = property.Name,
                    Right = property.Value,
                    IgnoreGuids = ignoreGuids
                });

        return result;
    }
}
