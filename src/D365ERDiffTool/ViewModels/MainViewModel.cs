using System.Globalization;
using System.IO;
using System.Windows.Input;
using D365ERDiffTool.Diff;
using D365ERDiffTool.Services;
using D365KnowledgeBase.ERParser;
using Microsoft.Win32;
using WpfKit.Settings;

namespace D365ERDiffTool.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private const string Filter =
        "ER configuration (*.xml)|*.xml|All files (*.*)|*.*";

    private readonly JsonSettingsStore<AppSettings> _settings;

    /// <param name="settings">The settings file, shared with the window that keeps its placement there.</param>
    public MainViewModel(JsonSettingsStore<AppSettings> settings)
    {
        _settings = settings;

        BrowseLeftCommand = new RelayCommand(() => Browse(isLeft: true));
        BrowseRightCommand = new RelayCommand(() => Browse(isLeft: false));
        SwapCommand = new RelayCommand(Swap, () => LeftPath is not null || RightPath is not null);
        CompareCommand = new RelayCommand(async () => await CompareAsync(), CanCompare);
        NextChangeCommand = new RelayCommand(() => StepChange(forward: true), HasChanges);
        PreviousChangeCommand = new RelayCommand(() => StepChange(forward: false), HasChanges);
        ExpandSelectedCommand = new RelayCommand(() => SetSelectedExpanded(true), HasSelectedNode);
        CollapseSelectedCommand = new RelayCommand(() => SetSelectedExpanded(false), HasSelectedNode);

        // Restored before any binding fires, so the initial assignment does not trigger a save.
        _fontScale = settings.Settings.FontScale;
        _settingsLoaded = true;
    }

    // --------------------------------------------------------------- UI scaling

    private readonly bool _settingsLoaded;

    private double _fontScale = AppSettings.DefaultFontScale;

    /// <summary>
    /// Whole-UI size multiplier, bound to a scale transform on the window's root.
    /// <para>
    /// The whole layout is scaled rather than only the inherited font size, because the templates
    /// here set explicit sizes — the diff panes are Consolas 12 whatever the window says — and
    /// those would ignore a font change.
    /// </para>
    /// </summary>
    public double FontScale
    {
        get => _fontScale;
        private set
        {
            if (!Set(ref _fontScale, value)) return;

            OnPropertyChanged(nameof(FontScaleText));

            if (!_settingsLoaded) return;
            _settings.Settings.FontScale = _fontScale;
            _settings.Save();
        }
    }

    /// <summary>
    /// Text-box view of <see cref="FontScale"/>. Parses decimals with either separator, clamps to
    /// the allowed range, and snaps back to the accepted value on anything it cannot read.
    /// </summary>
    public string FontScaleText
    {
        get => _fontScale.ToString("0.##", CultureInfo.InvariantCulture);
        set
        {
            var text = (value ?? "").Trim().Replace(',', '.');

            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
                FontScale = AppSettings.ClampFontScale(parsed);

            // Raised unconditionally so a rejected entry is replaced by what is actually in force.
            OnPropertyChanged(nameof(FontScaleText));
        }
    }

    // ------------------------------------------------------------------- inputs

    private string? _leftPath;
    public string? LeftPath
    {
        get => _leftPath;
        set { if (Set(ref _leftPath, value)) OnPropertyChanged(nameof(LeftFileName)); }
    }

    private string? _rightPath;
    public string? RightPath
    {
        get => _rightPath;
        set { if (Set(ref _rightPath, value)) OnPropertyChanged(nameof(RightFileName)); }
    }

    public string LeftFileName => LeftPath is null ? "" : Path.GetFileName(LeftPath);
    public string RightFileName => RightPath is null ? "" : Path.GetFileName(RightPath);

    public ICommand BrowseLeftCommand { get; }
    public ICommand BrowseRightCommand { get; }
    public ICommand SwapCommand { get; }
    public ICommand CompareCommand { get; }
    public ICommand NextChangeCommand { get; }
    public ICommand PreviousChangeCommand { get; }
    public ICommand ExpandSelectedCommand { get; }
    public ICommand CollapseSelectedCommand { get; }

    // -------------------------------------------------------------------- state

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!Set(ref _isBusy, value)) return;

            OnPropertyChanged(nameof(IsIdle));

            // The comparison finishes on a continuation, not on an input event, and WPF only
            // re-asks commands whether they can run when something happens in the UI. Without this
            // the buttons stay greyed out until the user happens to move the mouse over them.
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public bool IsIdle => !IsBusy;

    /// <summary>
    /// The tree opens first: it answers "what changed" in terms of the configuration, which is the
    /// question being asked. The XML view is there for when the answer needs checking against what
    /// is actually in the file.
    /// </summary>
    private bool _isTreeView = true;

    public bool IsTreeView
    {
        get => _isTreeView;
        set
        {
            if (!Set(ref _isTreeView, value)) return;

            OnPropertyChanged(nameof(IsTextView));
            UpdateSummary();
        }
    }

    public bool IsTextView => !IsTreeView;

    private bool _ignoreGuids;

    /// <summary>
    /// Treats values that differ only in their object ids as unchanged.
    /// <para>
    /// Changing this changes the comparison itself, not the presentation, so it re-runs the whole
    /// thing rather than filtering a result that was computed under the other rule.
    /// </para>
    /// </summary>
    public bool IgnoreGuids
    {
        get => _ignoreGuids;
        set
        {
            if (!Set(ref _ignoreGuids, value)) return;

            if (HasResult && IsIdle) _ = CompareAsync();
        }
    }

    private bool _ignoreVersions;

    /// <summary>
    /// Treats the revision of a referenced object as noise: the "v259" a data source carries
    /// because of the model it reads, not because of anything the configuration does.
    /// <para>
    /// Like <see cref="IgnoreGuids"/> this changes the comparison rather than the presentation, so
    /// it re-runs rather than filtering a result computed under the other rule.
    /// </para>
    /// </summary>
    public bool IgnoreVersions
    {
        get => _ignoreVersions;
        set
        {
            if (!Set(ref _ignoreVersions, value)) return;

            if (HasResult && IsIdle) _ = CompareAsync();
        }
    }

    private bool _changesOnly = true;
    public bool ChangesOnly
    {
        get => _changesOnly;
        set
        {
            if (!Set(ref _changesOnly, value)) return;

            RebuildTree();
        }
    }

    private string _status = "Choose two exported ER configuration files and press Compare.";
    public string Status
    {
        get => _status;
        private set => Set(ref _status, value);
    }

    private string? _error;

    /// <summary>
    /// Set when the two files cannot meaningfully be compared — different configuration types, or
    /// something that is not an ER export at all. No result is produced in that case: showing a
    /// diff of a format against a model mapping would be lines of noise presented as findings.
    /// </summary>
    public string? Error
    {
        get => _error;
        private set { if (Set(ref _error, value)) OnPropertyChanged(nameof(HasError)); }
    }

    public bool HasError => Error is not null;

    private string _summary = "";
    public string Summary
    {
        get => _summary;
        private set => Set(ref _summary, value);
    }

    private string? _leftCaption;
    public string? LeftCaption
    {
        get => _leftCaption;
        private set => Set(ref _leftCaption, value);
    }

    private string? _rightCaption;
    public string? RightCaption
    {
        get => _rightCaption;
        private set => Set(ref _rightCaption, value);
    }

    // ------------------------------------------------------------------ results

    private TextDiffResult? _textDiff;
    public TextDiffResult? TextDiff
    {
        get => _textDiff;
        private set
        {
            if (!Set(ref _textDiff, value)) return;

            OnPropertyChanged(nameof(Rows));
            OnPropertyChanged(nameof(HasResult));
        }
    }

    public IReadOnlyList<TextDiffRow>? Rows => TextDiff?.Rows;

    /// <summary>True once a comparison has produced something, so an empty view can be explained.</summary>
    public bool HasResult => _textDiff is not null;

    private TreeDiffResult? _treeDiff;

    private List<TreeNodeViewModel> _treeRoots = new();
    public List<TreeNodeViewModel> TreeRoots
    {
        get => _treeRoots;
        private set => Set(ref _treeRoots, value);
    }

    private TreeNodeViewModel? _selectedNode;
    public TreeNodeViewModel? SelectedNode
    {
        get => _selectedNode;
        set
        {
            if (!Set(ref _selectedNode, value)) return;

            // Expand and collapse act on the selection, so they become available the moment there
            // is one — without waiting for whatever input event would next prompt a requery.
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>
    /// The row Previous and Next step from in the XML view. Clicking in a pane moves it, so
    /// navigation continues from wherever the reader is rather than from wherever it left off.
    /// </summary>
    private int _caretRow;

    public int CaretRow
    {
        get => _caretRow;
        set => Set(ref _caretRow, value);
    }

    /// <summary>Raised with a row index the text view should bring into view.</summary>
    public event EventHandler<int>? ScrollToRowRequested;

    // ----------------------------------------------------------------- commands

    private void Browse(bool isLeft)
    {
        var dialog = new OpenFileDialog
        {
            Filter = Filter,
            Title = isLeft ? "Open the left configuration" : "Open the right configuration",
            InitialDirectory = InitialDirectory()
        };

        if (dialog.ShowDialog() != true) return;

        if (isLeft) LeftPath = dialog.FileName;
        else RightPath = dialog.FileName;
    }

    /// <summary>Opens the second picker where the first file came from — they usually sit together.</summary>
    private string? InitialDirectory()
    {
        foreach (var path in new[] { RightPath, LeftPath })
            if (path is not null && Path.GetDirectoryName(path) is { Length: > 0 } directory)
                return directory;

        return null;
    }

    private void Swap()
    {
        (LeftPath, RightPath) = (RightPath, LeftPath);
    }

    private bool CanCompare() =>
        IsIdle && LeftPath is not null && RightPath is not null;

    public async Task CompareAsync()
    {
        if (LeftPath is null || RightPath is null) return;

        var left = LeftPath;
        var right = RightPath;
        var ignoreGuids = IgnoreGuids;
        var ignoreVersions = IgnoreVersions;

        IsBusy = true;
        Status = "Reading and comparing…";
        Error = null;

        try
        {
            // The model mapping sample is 3.3 MB and parses in about 180 ms per side. That is
            // short, but not short enough to freeze the window while it happens.
            var result = await Task.Run(() => Build(left, right, ignoreGuids, ignoreVersions));

            LeftCaption = Describe(result.LeftEnvelope);
            RightCaption = Describe(result.RightEnvelope);

            if (result.Error is { } message)
            {
                Clear();
                Error = message;
                Status = "Comparison not possible.";
                return;
            }

            TextDiff = result.Text;
            _treeDiff = result.Tree;
            CaretRow = 0;
            SelectedNode = null;

            RebuildTree();
            UpdateSummary();
            Status = result.Text!.IsIdentical
                ? IgnoreGuids
                    ? "The two files are identical once object ids are ignored."
                    : "The two files are identical."
                : "Comparison complete.";
        }
        catch (Exception exception)
        {
            Clear();
            Error = "Could not read these files: " + exception.Message;
            Status = "Comparison failed.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Clear()
    {
        TextDiff = null;
        _treeDiff = null;
        TreeRoots = new List<TreeNodeViewModel>();
        SelectedNode = null;
        _changedNodes = null;
        CaretRow = 0;
        Summary = "";
    }

    private sealed record CompareResult(
        TextDiffResult? Text,
        TreeDiffResult? Tree,
        ErEnvelope LeftEnvelope,
        ErEnvelope RightEnvelope,
        string? Error);

    private static CompareResult Build(
        string leftPath, string rightPath, bool ignoreGuids, bool ignoreVersions)
    {
        // The envelope read is a streaming pass and costs a fraction of the full parse, so the
        // types are settled before any of the expensive work is done.
        var leftEnvelope = ErEnvelopeReader.Read(leftPath);
        var rightEnvelope = ErEnvelopeReader.Read(rightPath);

        if (Mismatch(leftEnvelope, rightEnvelope) is { } error)
            return new CompareResult(null, null, leftEnvelope, rightEnvelope, error);

        var leftLines = Diff.TextDiff.ReadLines(leftPath);
        var rightLines = Diff.TextDiff.ReadLines(rightPath);
        var text = Diff.TextDiff.Compare(leftLines, rightLines, ignoreGuids, ignoreVersions);

        var leftConfig = ErConfigurationReader.Read(leftPath);
        var rightConfig = ErConfigurationReader.Read(rightPath);

        var tree = TreeDiff.Compare(
            ErTreeBuilder.Build(leftConfig),
            ErTreeBuilder.Build(rightConfig),
            ignoreGuids,
            ignoreVersions);

        return new CompareResult(text, tree, leftEnvelope, rightEnvelope, null);
    }

    /// <summary>
    /// Why these two files cannot be compared, or null when they can.
    /// <para>
    /// A format and a model mapping have nothing in common to align — not a component, not a
    /// binding, not a data source — so a comparison of the two produces a wall of differences that
    /// says only that they are different documents.
    /// </para>
    /// </summary>
    private static string? Mismatch(ErEnvelope left, ErEnvelope right)
    {
        foreach (var (envelope, side) in new[] { (left, "left"), (right, "right") })
            if (envelope.Kind == ErConfigKind.Unknown)
                return $"The {side} file is not a recognised ER configuration export — " +
                       $"no data model, format or model mapping was found in it. " +
                       $"({Path.GetFileName(envelope.FilePath)})";

        if (left.Kind == right.Kind) return null;

        return $"These are different types of configuration, so they cannot be compared: " +
               $"{Path.GetFileName(left.FilePath)} is a " +
               $"{left.Kind.ToDisplayName().ToLowerInvariant()}, while " +
               $"{Path.GetFileName(right.FilePath)} is a " +
               $"{right.Kind.ToDisplayName().ToLowerInvariant()}. " +
               $"Compare two versions of one configuration, or a configuration against the base " +
               $"it derives from.";
    }

    private static string Describe(ErEnvelope envelope)
    {
        var parts = new List<string> { Path.GetFileName(envelope.FilePath) };

        if (envelope.PublicVersionNumber is { Length: > 0 } version) parts.Add("v" + version);

        parts.Add(envelope.Kind.ToDisplayName().ToLowerInvariant());

        if (envelope.Description is { Length: > 0 } description) parts.Add(description);

        return string.Join("  ·  ", parts);
    }

    private void RebuildTree()
    {
        if (_treeDiff is null)
        {
            TreeRoots = new List<TreeNodeViewModel>();
            return;
        }

        var root = TreeNodeViewModel.Create(_treeDiff.Root, ChangesOnly);

        TreeRoots = root is null
            ? new List<TreeNodeViewModel>()
            : new List<TreeNodeViewModel> { root };

        _changedNodes = null;
        SelectedNode = null;
    }

    private void UpdateSummary()
    {
        if (TextDiff is null || _treeDiff is null)
        {
            Summary = "";
            return;
        }

        Summary = IsTreeView
            ? $"{_treeDiff.AddedCount} added   {_treeDiff.RemovedCount} removed   " +
              $"{_treeDiff.ModifiedCount} modified"
            : $"{TextDiff.AddedCount} added   {TextDiff.RemovedCount} removed   " +
              $"{TextDiff.ModifiedCount} modified   in {TextDiff.Hunks.Count} blocks";
    }

    // ------------------------------------------------------- expand and collapse

    private bool HasSelectedNode() => IsTreeView && SelectedNode is not null;

    /// <summary>
    /// Opens or closes the selected branch and everything below it.
    /// <para>
    /// The tree's own expander opens one level at a time, which is slow going on a format where a
    /// bound value sits four levels under the element that carries it. This takes the whole branch
    /// in one go, and closes it again just as quickly.
    /// </para>
    /// </summary>
    private void SetSelectedExpanded(bool expanded)
    {
        if (SelectedNode is not { } node) return;

        var count = node.SetExpandedRecursively(expanded) - 1;

        Status = count == 0
            ? $"{node.Caption} has nothing under it."
            : expanded
                ? $"Expanded {node.Caption} and the {count} nodes under it."
                : $"Collapsed {node.Caption} and the {count} nodes under it.";
    }

    // --------------------------------------------------------------- navigation

    private List<TreeNodeViewModel>? _changedNodes;

    private List<TreeNodeViewModel> ChangedNodes =>
        _changedNodes ??= TreeRoots.SelectMany(r => r.ChangedInOrder()).ToList();

    private bool HasChanges() =>
        IsTreeView ? ChangedNodes.Count > 0 : TextDiff is { Hunks.Count: > 0 };

    private void StepChange(bool forward)
    {
        if (IsTreeView) StepTreeChange(forward);
        else StepTextChange(forward);
    }

    /// <summary>
    /// Moves to the change before or after the caret. Both views work the same way: the step is
    /// measured from where the reader last put the cursor, not from an internal counter that would
    /// carry on from somewhere else on screen.
    /// </summary>
    private void StepTextChange(bool forward)
    {
        var hunks = TextDiff?.Hunks;
        if (hunks is null || hunks.Count == 0) return;

        var index = Next(hunks.Count, forward, i => hunks[i].FirstRow.CompareTo(CaretRow));

        CaretRow = hunks[index].FirstRow;
        ScrollToRowRequested?.Invoke(this, CaretRow);

        Status = $"Change {index + 1} of {hunks.Count}  ·  row {CaretRow + 1}";
    }

    private void StepTreeChange(bool forward)
    {
        var nodes = ChangedNodes;
        if (nodes.Count == 0) return;

        var from = SelectedNode?.Order ?? -1;
        var index = Next(nodes.Count, forward, i => nodes[i].Order.CompareTo(from));

        var node = nodes[index];
        node.RevealFromRoot();
        node.IsSelected = true;
        SelectedNode = node;

        Status = $"Change {index + 1} of {nodes.Count}  ·  {node.Caption}";
    }

    /// <summary>
    /// Index of the first entry after the caret going forward, or the last one before it going
    /// back, wrapping at either end so the buttons never dead-end.
    /// <paramref name="compare"/> answers how the entry at an index sits relative to the caret.
    /// </summary>
    private static int Next(int count, bool forward, Func<int, int> compare)
    {
        if (forward)
        {
            for (var i = 0; i < count; i++)
                if (compare(i) > 0)
                    return i;

            return 0;
        }

        for (var i = count - 1; i >= 0; i--)
            if (compare(i) < 0)
                return i;

        return count - 1;
    }
}
