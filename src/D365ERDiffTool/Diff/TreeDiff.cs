namespace D365ERDiffTool.Diff;

/// <summary>One property compared across the two sides.</summary>
public sealed class PropertyDiff
{
    public required string Name { get; init; }
    public string? Left { get; init; }
    public string? Right { get; init; }

    /// <summary>Whether values that differ only in their object ids count as equal.</summary>
    public bool IgnoreGuids { get; init; }

    /// <summary>Whether values that differ only in a referenced object's revision count as equal.</summary>
    public bool IgnoreVersions { get; init; }

    public DiffStatus Status
    {
        get
        {
            // A version property is the number and nothing else, so once the number is ignored
            // there is nothing left of it to compare — including the case where one side has none.
            if (IgnoreVersions && VersionMask.IsVersionProperty(Name)) return DiffStatus.Same;

            if (Left is null) return Right is null ? DiffStatus.Same : DiffStatus.Added;
            if (Right is null) return DiffStatus.Removed;

            return string.Equals(Canonical(Left), Canonical(Right), StringComparison.Ordinal)
                ? DiffStatus.Same
                : DiffStatus.Modified;
        }
    }

    /// <summary>The value as it is compared: whatever is being ignored, masked out of it.</summary>
    private string Canonical(string value)
    {
        var text = IgnoreGuids ? GuidMask.Mask(value) : value;

        return IgnoreVersions && VersionMask.CarriesVersion(Name) ? VersionMask.Mask(text) : text;
    }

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
    public static TreeDiffResult Compare(
        ErNode left, ErNode right, bool ignoreGuids = false, bool ignoreVersions = false)
    {
        var counts = new Counts { IgnoreGuids = ignoreGuids, IgnoreVersions = ignoreVersions };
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

        public bool IgnoreVersions { get; init; }
    }

    private static DiffTreeNode Match(ErNode left, ErNode right, Counts counts)
    {
        var node = new DiffTreeNode { Left = left, Right = right };

        node.Properties.AddRange(CompareProperties(left, right, counts));
        node.Status = node.Properties.Any(p => p.IsChanged) ? DiffStatus.Modified : DiffStatus.Same;

        if (node.Status == DiffStatus.Modified) counts.Modified++;

        MatchChildren(node, left.Children, right.Children, counts);

        return node;
    }

    /// <summary>
    /// Matches two child lists as sets: every node is paired with its counterpart wherever it sits,
    /// by key first and then by alternate identity.
    /// <para>
    /// The result is laid out in the right-hand order, with each removed node flushed at the point
    /// its surviving left-hand neighbours reached, so a line that is gone still reads in the place
    /// it used to hold.
    /// </para>
    /// </summary>
    private static void MatchAsSet(
        DiffTreeNode parent,
        List<ErNode> left,
        List<ErNode> right,
        Counts counts)
    {
        var partnerOfRight = new int[right.Count];
        Array.Fill(partnerOfRight, -1);

        var takenLeft = new bool[left.Count];

        // Keys first. A repeated key is possible — a data source can be declared twice — so the
        // candidates for one key are consumed in order rather than looked up as a single entry.
        var leftByKey = new Dictionary<string, Queue<int>>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < left.Count; i++)
        {
            if (!leftByKey.TryGetValue(left[i].Key, out var queue))
                leftByKey[left[i].Key] = queue = new Queue<int>();

            queue.Enqueue(i);
        }

        for (var j = 0; j < right.Count; j++)
        {
            if (!leftByKey.TryGetValue(right[j].Key, out var queue) || queue.Count == 0) continue;

            var i = queue.Dequeue();
            partnerOfRight[j] = i;
            takenLeft[i] = true;
        }

        PairByIdentity(left, right, partnerOfRight, takenLeft);

        var emitted = new bool[left.Count];
        var pointer = 0;

        void FlushRemovalsBefore(int limit)
        {
            while (pointer < limit)
            {
                if (!takenLeft[pointer] && !emitted[pointer])
                {
                    AddChild(parent, Removed(left[pointer], counts));
                    emitted[pointer] = true;
                }

                pointer++;
            }
        }

        for (var j = 0; j < right.Count; j++)
        {
            var i = partnerOfRight[j];

            if (i < 0)
            {
                AddChild(parent, Added(right[j], counts));
                continue;
            }

            FlushRemovalsBefore(i);

            emitted[i] = true;
            pointer = Math.Max(pointer, i + 1);

            AddChild(parent, Match(left[i], right[j], counts));
        }

        FlushRemovalsBefore(left.Count);
    }

    /// <summary>
    /// Pairs whatever the keys could not, on the alternate identities the nodes declare.
    /// <para>
    /// Pairing has to be unambiguous: an identity claimed by two candidates is left alone rather
    /// than guessed at. Declaring a wrong pair would be worse than declaring none, because the
    /// bindings underneath would then be compared against the wrong line.
    /// </para>
    /// </summary>
    private static void PairByIdentity(
        List<ErNode> left,
        List<ErNode> right,
        int[] partnerOfRight,
        bool[] takenLeft)
    {
        var byIdentity = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < left.Count; i++)
        {
            if (takenLeft[i]) continue;

            foreach (var identity in left[i].Identities)
            {
                if (!byIdentity.TryGetValue(identity, out var sharing))
                    byIdentity[identity] = sharing = new List<int>();

                sharing.Add(i);
            }
        }

        if (byIdentity.Count == 0) return;

        for (var j = 0; j < right.Count; j++)
        {
            if (partnerOfRight[j] >= 0) continue;

            // Identities are tried in the order the node declared them, so the derivation link is
            // consulted before weaker evidence such as the model root a line maps.
            foreach (var identity in right[j].Identities)
            {
                if (!byIdentity.TryGetValue(identity, out var sharing)) continue;

                var free = sharing.FindAll(i => !takenLeft[i]);
                if (free.Count != 1) continue;

                partnerOfRight[j] = free[0];
                takenLeft[free[0]] = true;
                break;
            }
        }
    }

    /// <summary>
    /// The left keys, with any that found no partner swapped for a counterpart's key where the two
    /// nodes agree on an alternate identity.
    /// <para>
    /// This only ever rescues nodes that would otherwise have been reported as one side removed and
    /// the other added. A node whose key already matches is never looked at, so comparing two
    /// versions of one configuration — where every key matches — is unaffected.
    /// </para>
    /// <para>
    /// Pairing has to be unambiguous: an identity claimed by two candidates is left alone rather
    /// than guessed at. Declaring a wrong pair would be worse than declaring none, because the
    /// bindings underneath would then be diffed against the wrong line.
    /// </para>
    /// </summary>
    private static List<string> Reconcile(List<ErNode> left, List<ErNode> right)
    {
        var keys = left.Select(n => n.Key).ToList();

        var rightKeys = new HashSet<string>(right.Select(n => n.Key), StringComparer.OrdinalIgnoreCase);
        var leftKeys = new HashSet<string>(keys, StringComparer.OrdinalIgnoreCase);

        var orphanedRight = right.Where(n => !leftKeys.Contains(n.Key) && n.Identities.Count > 0).ToList();
        if (orphanedRight.Count == 0) return keys;

        var byIdentity = new Dictionary<string, List<ErNode>>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in orphanedRight)
        foreach (var identity in node.Identities)
        {
            if (!byIdentity.TryGetValue(identity, out var sharing))
                byIdentity[identity] = sharing = new List<ErNode>();

            sharing.Add(node);
        }

        var claimed = new HashSet<ErNode>();

        for (var i = 0; i < left.Count; i++)
        {
            if (rightKeys.Contains(keys[i])) continue;

            // Identities are tried in the order the node declared them, so the derivation link is
            // consulted before weaker evidence such as the model root a line maps.
            foreach (var identity in left[i].Identities)
            {
                if (!byIdentity.TryGetValue(identity, out var sharing)) continue;

                var free = sharing.Where(candidate => !claimed.Contains(candidate)).ToList();
                if (free.Count != 1) continue;

                claimed.Add(free[0]);
                keys[i] = free[0].Key;
                break;
            }
        }

        return keys;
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

        // Children that carry a durable identity are a set, not a sequence: a file lists its
        // mapping lines in GUID order, which means nothing and differs between two configurations.
        // Matching those in order would cap the result at the longest common subsequence — seven
        // lines that all have a counterpart would pair only three.
        //
        // Everything else keeps the ordered match, because for it the order is the structure: the
        // sequence of components in a format is the sequence the output is written in.
        if (left.Exists(n => n.Identities.Count > 0) || right.Exists(n => n.Identities.Count > 0))
        {
            MatchAsSet(parent, left, right, counts);
            return;
        }

        var leftKeys = Reconcile(left, right);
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
                IgnoreGuids = counts.IgnoreGuids,
                IgnoreVersions = counts.IgnoreVersions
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
                IgnoreGuids = counts.IgnoreGuids,
                IgnoreVersions = counts.IgnoreVersions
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
    private static List<PropertyDiff> CompareProperties(ErNode left, ErNode right, Counts counts)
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
                IgnoreGuids = counts.IgnoreGuids,
                IgnoreVersions = counts.IgnoreVersions
            });
        }

        foreach (var property in right.Properties)
            if (seen.Add(property.Name))
                result.Add(new PropertyDiff
                {
                    Name = property.Name,
                    Right = property.Value,
                    IgnoreGuids = counts.IgnoreGuids,
                    IgnoreVersions = counts.IgnoreVersions
                });

        return result;
    }
}
