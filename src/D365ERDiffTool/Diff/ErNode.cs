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

    /// <summary>
    /// Other identities this node answers to, most trustworthy first, used only when
    /// <see cref="Key"/> finds no partner at all.
    /// <para>
    /// A derived mapping line is the case this exists for. Its own id is freshly issued, and D365
    /// renames it on the way — "Project Invoice" becomes "Project InvoiceCopier" — so neither the
    /// id nor the name can find the line it came from. The derivation link can: a derived line
    /// records its origin in <c>@Base</c>, and that is the parent line's own id.
    /// </para>
    /// </summary>
    public List<string> Identities { get; } = new();

    public List<ErProperty> Properties { get; } = new();

    public List<ErNode> Children { get; } = new();

    public void Add(string name, string? value)
    {
        if (!string.IsNullOrEmpty(value)) Properties.Add(new ErProperty(name, value));
    }

    /// <summary>
    /// Declares an alternate identity. The scheme keeps two kinds of token apart, so a descriptor
    /// name can never be mistaken for a GUID.
    /// </summary>
    public void Identify(string scheme, string? value)
    {
        if (string.IsNullOrEmpty(value)) return;

        var identity = scheme + ":" + value;

        if (!Identities.Contains(identity, StringComparer.OrdinalIgnoreCase))
            Identities.Add(identity);
    }
}
