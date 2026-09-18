using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using D365ERDiffTool.ViewModels;

namespace D365ERDiffTool.Views;

public partial class TreeDiffView : UserControl
{
    private MainViewModel? _viewModel;
    private bool _syncingSelection;

    private ScrollViewer? _scroll;

    private ScrollViewer? Scroll => _scroll ??= FindDescendant<ScrollViewer>(Tree);

    public TreeDiffView()
    {
        InitializeComponent();

        DataContextChanged += OnDataContextChanged;
        Tree.SelectedItemChanged += OnSelectedItemChanged;
        Tree.AddHandler(
            RequestBringIntoViewEvent, new RequestBringIntoViewEventHandler(OnRequestBringIntoView));
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null) _viewModel.PropertyChanged -= OnViewModelPropertyChanged;

        _viewModel = DataContext as MainViewModel;

        if (_viewModel is not null) _viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    /// <summary>
    /// <c>TreeView.SelectedItem</c> is read-only, so the two directions are wired by hand: the
    /// view reports what the user clicked, and the view model pushes what Previous/Next landed on.
    /// </summary>
    private void OnSelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
    {
        if (_syncingSelection || _viewModel is null) return;

        _viewModel.SelectedNode = e.NewValue as TreeNodeViewModel;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.SelectedNode)) return;
        if (_viewModel?.SelectedNode is not { } node) return;

        _syncingSelection = true;
        try
        {
            Reveal(node);
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    // ------------------------------------------------------------------ scrolling

    /// <summary>
    /// Refuses every automatic request to scroll a row into view.
    /// <para>
    /// Selecting a row gives it keyboard focus, and WPF answers focus by asking the viewer to show
    /// the element. For a <see cref="TreeViewItem"/> that element is the row <i>and its whole
    /// expanded subtree</i>, so showing it can mean scrolling hundreds of rows. Scrolling is done
    /// here instead, by <see cref="Reveal"/>, where it can be limited to the row itself.
    /// </para>
    /// </summary>
    private void OnRequestBringIntoView(object sender, RequestBringIntoViewEventArgs e)
    {
        if (e.TargetObject is TreeViewItem) e.Handled = true;
    }

    /// <summary>
    /// Puts the selection on screen, and otherwise leaves the view exactly where it is.
    /// <para>
    /// A row that is already visible — which is every row that was just clicked — moves nothing.
    /// Only a row that falls outside the viewport scrolls, and then by the least it takes to show
    /// that row: Previous and Next reach their target without the view jumping anywhere else.
    /// </para>
    /// <para>
    /// The ancestors are deliberately left alone. Showing each of them on the way down was what
    /// made a click at the bottom of a long tree scroll to the top and then back, landing the
    /// selected row against the bottom edge.
    /// </para>
    /// </summary>
    private void Reveal(TreeNodeViewModel node)
    {
        if (ContainerFor(node) is not { } item) return;
        if (HeaderOf(item) is not { } header) return;

        // BringIntoView on the header alone asks for one row, so the viewer moves the minimum
        // needed — and nothing at all when the row is already inside the viewport.
        if (!IsFullyVisible(header)) header.BringIntoView();
    }

    /// <summary>
    /// The container for a node, realising the branch it sits in if it is still virtualised.
    /// <para>
    /// A node the user has never scrolled to has no container at all, and nothing can be done with
    /// it until one exists. Realising costs a scroll, which is why it is only done when the
    /// container is genuinely missing rather than on the way past every ancestor.
    /// </para>
    /// </summary>
    private TreeViewItem? ContainerFor(TreeNodeViewModel node)
    {
        var chain = new List<TreeNodeViewModel>();
        for (TreeNodeViewModel? step = node; step is not null; step = step.Parent)
            chain.Insert(0, step);

        ItemsControl container = Tree;
        TreeViewItem? item = null;

        foreach (var step in chain)
        {
            container.UpdateLayout();

            if (container.ItemContainerGenerator.ContainerFromItem(step) is not TreeViewItem found)
            {
                if (item is null || HeaderOf(item) is not { } parentHeader) return null;

                parentHeader.BringIntoView();
                container.UpdateLayout();

                if (container.ItemContainerGenerator.ContainerFromItem(step) is not TreeViewItem retry)
                    return null;

                found = retry;
            }

            item = found;
            container = found;
        }

        return item;
    }

    /// <summary>The row itself, without the subtree hanging below it.</summary>
    private static FrameworkElement? HeaderOf(TreeViewItem item) =>
        item.Template?.FindName("PART_Header", item) as FrameworkElement;

    private bool IsFullyVisible(FrameworkElement element)
    {
        if (Scroll is not { } scroll || !element.IsVisible) return false;
        if (!element.IsDescendantOf(scroll)) return false;

        var bounds = element
            .TransformToAncestor(scroll)
            .TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));

        return bounds.Top >= 0 && bounds.Bottom <= scroll.ViewportHeight;
    }

    private static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);

            if (child is T match) return match;
            if (FindDescendant<T>(child) is { } nested) return nested;
        }

        return null;
    }
}
