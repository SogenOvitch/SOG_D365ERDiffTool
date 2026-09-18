using D365ERDiffTool.Diff;

namespace D365ERDiffTool.ViewModels;

/// <summary>One row of the merged tree.</summary>
public sealed class TreeNodeViewModel : ObservableObject
{
    private TreeNodeViewModel(DiffTreeNode node, TreeNodeViewModel? parent)
    {
        Node = node;
        Parent = parent;
    }

    public DiffTreeNode Node { get; }
    public TreeNodeViewModel? Parent { get; }

    /// <summary>
    /// Position in display order. Previous and Next step relative to whatever is selected, so they
    /// need to know where an arbitrary node sits among the changed ones — including a node the user
    /// picked that is not itself a change.
    /// </summary>
    public int Order { get; private set; }

    public List<TreeNodeViewModel> Children { get; } = new();

    public string Caption => Node.Caption;
    public string Kind => Node.Kind;
    public string? Detail => Node.Detail;
    public DiffStatus Status => Node.Status;
    public bool IsChanged => Node.IsChanged;
    public bool IsSelfChanged => Node.Status != DiffStatus.Same;

    /// <summary>
    /// Change tally shown on a branch that is itself unchanged, so a collapsed node still says
    /// whether there is anything worth opening it for.
    /// </summary>
    public string? ChangeBadge =>
        Node.Status == DiffStatus.Same && Node.ChangeCount > 0
            ? Node.ChangeCount.ToString()
            : null;

    public IReadOnlyList<PropertyDiff> Properties => Node.Properties;

    public IReadOnlyList<PropertyDiff> ChangedProperties =>
        _changedProperties ??= Node.Properties.Where(p => p.IsChanged).ToList();

    private IReadOnlyList<PropertyDiff>? _changedProperties;

    private bool _isExpanded;
    public bool IsExpanded
    {
        get => _isExpanded;
        set => Set(ref _isExpanded, value);
    }

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    /// <summary>Expands every ancestor so this node is reachable in the view.</summary>
    public void RevealFromRoot()
    {
        for (var ancestor = Parent; ancestor is not null; ancestor = ancestor.Parent)
            ancestor.IsExpanded = true;
    }

    /// <summary>
    /// Opens or closes this node and everything beneath it, and answers how many nodes that was.
    /// <para>
    /// Only view-model flags are set, so the cost is a handful of property notifications per
    /// realised row rather than a container per node: the tree virtualises, and a branch that is
    /// expanded but off screen still builds nothing.
    /// </para>
    /// </summary>
    public int SetExpandedRecursively(bool expanded)
    {
        IsExpanded = expanded;

        var count = 1;
        foreach (var child in Children) count += child.SetExpandedRecursively(expanded);

        return count;
    }

    /// <summary>
    /// Builds the view tree, optionally keeping only branches that lead to a change.
    /// <para>
    /// The filter is what makes a child-versus-parent comparison usable: 966 of the parent
    /// format's 969 components are inherited untouched, and the thirty-odd that the customization
    /// added or altered are the whole point of opening the tool.
    /// </para>
    /// </summary>
    public static TreeNodeViewModel? Create(DiffTreeNode node, bool changesOnly)
    {
        var order = 0;
        return Create(node, changesOnly, null, ref order);
    }

    private static TreeNodeViewModel? Create(
        DiffTreeNode node,
        bool changesOnly,
        TreeNodeViewModel? parent,
        ref int order)
    {
        if (changesOnly && !node.IsChanged) return null;

        var viewModel = new TreeNodeViewModel(node, parent) { Order = order++ };

        foreach (var child in node.Children)
        {
            var childViewModel = Create(child, changesOnly, viewModel, ref order);
            if (childViewModel is not null) viewModel.Children.Add(childViewModel);
        }

        // Filtered down to the changes, the tree is small enough to show open. Unfiltered it is not,
        // so only the root and its immediate children start expanded and the rest is left closed:
        // a model mapping has 2 705 bindings under one branch, and opening that uninvited would
        // cost a second of layout for something nobody asked to see.
        viewModel.IsExpanded = changesOnly || parent is null || parent.Parent is null;

        return viewModel;
    }

    /// <summary>Every changed node in display order — the sequence Previous/Next steps through.</summary>
    public IEnumerable<TreeNodeViewModel> ChangedInOrder()
    {
        if (IsSelfChanged) yield return this;

        foreach (var child in Children)
        foreach (var changed in child.ChangedInOrder())
            yield return changed;
    }
}
