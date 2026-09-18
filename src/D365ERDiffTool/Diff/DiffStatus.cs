namespace D365ERDiffTool.Diff;

/// <summary>How one aligned row or one tree node differs between the two configurations.</summary>
public enum DiffStatus
{
    /// <summary>Present on both sides and identical.</summary>
    Same,

    /// <summary>Present on the right only.</summary>
    Added,

    /// <summary>Present on the left only.</summary>
    Removed,

    /// <summary>Present on both sides with different content.</summary>
    Modified
}
