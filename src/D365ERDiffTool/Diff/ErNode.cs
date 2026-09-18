namespace D365ERDiffTool.Diff;

/// <summary>One named property of a node — the unit the tree diff compares.</summary>
public readonly record struct ErProperty(string Name, string Value);

/// <summary>
/// A node of the semantic tree built from a parsed configuration: a format component, a data
/// source, a mapping line, a model descriptor.
/// <para>
/// <see cref="Key"/> is the node's identity within its parent, and choosing it well is what makes
/// this a structural diff rather than a second text diff. Format components carry a GUID that
/// survives both versioning and derivation — 966 of the parent format's 969 component ids reappear
/// in the child — so a component that moved in the file still matches its counterpart. Data
/// sources and bindings carry no GUID and are keyed by their path instead.
/// </para>
/// </summary>
public sealed class ErNode
{
    /// <summary>Identity within the parent. Matched case-insensitively: GUID casing is not stable.</summary>
    public required string Key { get; init; }

    /// <summary>What kind of thing this is, e.g. "XMLElement", "Data source", "Mapping line".</summary>
    public required string Kind { get; init; }

    public required string Caption { get; init; }

    /// <summary>Short qualifier shown after the caption, e.g. "Table · CustInvoiceJour".</summary>
    public string? Detail { get; init; }

    public List<ErProperty> Properties { get; } = new();

    public List<ErNode> Children { get; } = new();

    public void Add(string name, string? value)
    {
        if (!string.IsNullOrEmpty(value)) Properties.Add(new ErProperty(name, value));
    }
}
