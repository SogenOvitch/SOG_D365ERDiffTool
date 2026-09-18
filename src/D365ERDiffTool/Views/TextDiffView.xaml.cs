using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using D365ERDiffTool.Controls;
using D365ERDiffTool.Diff;
using D365ERDiffTool.ViewModels;

namespace D365ERDiffTool.Views;

public partial class TextDiffView : UserControl
{
    /// <summary>
    /// Layout constants the hit-testing depends on. Rows are a fixed height and the gutter a fixed
    /// width, which is what turns a mouse position into a row and a column by arithmetic instead of
    /// a visual-tree hit test. The templates read them from here so the two cannot drift apart.
    /// </summary>
    public const double RowHeight = 16d;

    public const double GutterWidth = 62d;

    /// <summary>
    /// The same width as a <see cref="GridLength"/>, for the column definition.
    /// <para>
    /// <c>x:Static</c> assigns the value straight to the property without running a type
    /// converter, so a column cannot be given the plain <see cref="double"/> above — it needs the
    /// exact type, or the template throws while a row is being measured.
    /// </para>
    /// </summary>
    public static readonly GridLength GutterLength = new(GutterWidth);

    /// <summary>Left margin between the gutter and the first character. Matches the templates.</summary>
    private const double TextMargin = 6d;

    private const double TextLeft = GutterWidth + TextMargin;

    private ScrollViewer? _leftScroll;
    private ScrollViewer? _rightScroll;

    /// <summary>
    /// The panes' scroll viewers, found on first use rather than once at load.
    /// <para>
    /// This view starts collapsed — the tree opens first — and a collapsed control has not
    /// necessarily built its template yet, so a lookup done at load time can come back empty and
    /// stay empty. Every handler that needs a scroll viewer then returns without doing anything,
    /// which is a silent failure: clicks land on the panes and nothing happens.
    /// </para>
    /// </summary>
    private ScrollViewer? LeftScroll => _leftScroll ??= FindScrollViewer(LeftPane);

    private ScrollViewer? RightScroll => _rightScroll ??= FindScrollViewer(RightPane);

    /// <summary>Guards the two panes from driving each other in a loop.</summary>
    private bool _syncing;

    /// <summary>Set while the view is the one moving the caret, so it does not answer its own echo.</summary>
    private bool _movingCaret;

    private readonly TextCaret _caret;

    private MainViewModel? _viewModel;

    public TextDiffView()
    {
        InitializeComponent();

        _caret = new TextCaret(visible => CaretVisible = visible);

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        DataContextChanged += OnDataContextChanged;
        GotKeyboardFocus += OnGotFocus;
        LostKeyboardFocus += OnLostFocus;

        Map.AddedBrush = Converters.DiffBrushes.AddedInline;
        Map.RemovedBrush = Converters.DiffBrushes.RemovedInline;
        Map.ModifiedBrush = Converters.DiffBrushes.ModifiedText;
        Map.TrackBrush = (Brush)FindResource("InputBrush");
        Map.ViewportBrush = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255));
        Map.RowRequested += (_, row) => ScrollToRow(row, centre: true);

        CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, OnCopy, OnCanCopy));
    }

    /// <summary>
    /// Width every row is laid out at, so the horizontal scroll extent is the width of the widest
    /// line in either file rather than the width of whatever happens to be realised. Without a
    /// fixed width the virtualising panel recomputes its extent as rows scroll in and out, and the
    /// horizontal scrollbar jumps under the cursor.
    /// </summary>
    public static readonly DependencyProperty ContentWidthProperty =
        DependencyProperty.Register(
            nameof(ContentWidth), typeof(double), typeof(TextDiffView),
            new PropertyMetadata(1200d));

    public double ContentWidth
    {
        get => (double)GetValue(ContentWidthProperty);
        set => SetValue(ContentWidthProperty, value);
    }

    /// <summary>
    /// How far the panes are scrolled right. The line-number gutters translate by this much, which
    /// pins them in place while the code slides underneath.
    /// </summary>
    public static readonly DependencyProperty GutterOffsetProperty =
        DependencyProperty.Register(
            nameof(GutterOffset), typeof(double), typeof(TextDiffView),
            new PropertyMetadata(0d));

    public double GutterOffset
    {
        get => (double)GetValue(GutterOffsetProperty);
        set => SetValue(GutterOffsetProperty, value);
    }

    /// <summary>Width of one character in the panes' monospaced font.</summary>
    public static readonly DependencyProperty CharacterWidthProperty =
        DependencyProperty.Register(
            nameof(CharacterWidth), typeof(double), typeof(TextDiffView),
            new PropertyMetadata(7d));

    public double CharacterWidth
    {
        get => (double)GetValue(CharacterWidthProperty);
        set => SetValue(CharacterWidthProperty, value);
    }

    /// <summary>The current selection, or a bare caret. Every realised row's band reads this.</summary>
    public static readonly DependencyProperty SelectionProperty =
        DependencyProperty.Register(
            nameof(Selection), typeof(TextSelection), typeof(TextDiffView),
            new PropertyMetadata(null));

    public TextSelection? Selection
    {
        get => (TextSelection?)GetValue(SelectionProperty);
        set => SetValue(SelectionProperty, value);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        LeftPane.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnLeftScroll));
        RightPane.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnRightScroll));
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        LeftPane.RemoveHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnLeftScroll));
        RightPane.RemoveHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnRightScroll));
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.ScrollToRowRequested -= OnScrollToRowRequested;
        }

        _viewModel = DataContext as MainViewModel;

        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            _viewModel.ScrollToRowRequested += OnScrollToRowRequested;
            MeasureContentWidth(_viewModel.Rows);
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.Rows):
                Selection = null;
                MeasureContentWidth(_viewModel?.Rows);

                // A fresh comparison starts at the top of both files.
                LeftScroll?.ScrollToVerticalOffset(0);
                LeftScroll?.ScrollToHorizontalOffset(0);
                RightScroll?.ScrollToVerticalOffset(0);
                RightScroll?.ScrollToHorizontalOffset(0);
                break;

            case nameof(MainViewModel.CaretRow) when !_movingCaret:
                // Previous/Next moved the caret; bring the marker with it so the next step from
                // here goes where the reader expects.
                var side = Selection?.Side ?? DiffSide.Right;
                Selection = TextSelection.At(side, _viewModel!.CaretRow, 0);
                break;
        }
    }

    private void OnScrollToRowRequested(object? sender, int row) => ScrollToRow(row, centre: false);

    /// <summary>
    /// Sets the row width from the longest line on either side. Consolas is monospaced, so one
    /// character measurement scales exactly and there is no need to measure fifty thousand strings.
    /// </summary>
    private void MeasureContentWidth(IReadOnlyList<TextDiffRow>? rows)
    {
        CharacterWidth = MeasureCharacterWidth();

        if (rows is null || rows.Count == 0)
        {
            ContentWidth = 1200d;
            return;
        }

        var longest = 0;
        foreach (var row in rows)
        {
            if (row.LeftText is { Length: var left } && left > longest) longest = left;
            if (row.RightText is { Length: var right } && right > longest) longest = right;
        }

        const double padding = 24d;

        ContentWidth = TextLeft + padding + longest * CharacterWidth;
    }

    private double _characterWidth;

    private double MeasureCharacterWidth()
    {
        if (_characterWidth > 0) return _characterWidth;

        var typeface = new Typeface(
            new FontFamily("Consolas"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        var sample = new FormattedText(
            new string('0', 100),
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            typeface,
            12d,
            Brushes.Black,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);

        return _characterWidth = sample.WidthIncludingTrailingWhitespace / 100d;
    }

    // ------------------------------------------------------------ scroll syncing

    private void OnLeftScroll(object sender, ScrollChangedEventArgs e) => Sync(e, RightScroll);

    private void OnRightScroll(object sender, ScrollChangedEventArgs e) => Sync(e, LeftScroll);

    private void Sync(ScrollChangedEventArgs e, ScrollViewer? other)
    {
        if (e.OriginalSource is not ScrollViewer source) return;

        if (_syncing)
        {
            // Still update the chrome: the pane being driven reports the offsets that are now real.
            UpdateChrome(source);
            return;
        }

        _syncing = true;
        try
        {
            if (other is not null)
            {
                if (Math.Abs(other.VerticalOffset - source.VerticalOffset) > 0.01)
                    other.ScrollToVerticalOffset(source.VerticalOffset);

                if (Math.Abs(other.HorizontalOffset - source.HorizontalOffset) > 0.01)
                    other.ScrollToHorizontalOffset(source.HorizontalOffset);
            }

            UpdateChrome(source);
        }
        finally
        {
            _syncing = false;
        }
    }

    private void UpdateChrome(ScrollViewer source)
    {
        GutterOffset = source.HorizontalOffset;

        // CanContentScroll makes the vertical extent a row count, which is exactly the scale the
        // change map draws on.
        if (source.ExtentHeight > 0)
        {
            Map.ViewportStart = source.VerticalOffset / source.ExtentHeight;
            Map.ViewportSize = Math.Min(1d, source.ViewportHeight / source.ExtentHeight);
        }
        else
        {
            Map.ViewportStart = 0;
            Map.ViewportSize = 0;
        }
    }

    private void ScrollToRow(int row, bool centre)
    {
        var scroll = RightScroll ?? LeftScroll;
        if (scroll is null) return;

        // A few rows of lead-in, so the change lands below the top edge rather than against it.
        var lead = centre ? scroll.ViewportHeight / 2 : 3;
        scroll.ScrollToVerticalOffset(Math.Max(0, row - lead));
    }

    // ---------------------------------------------------------------- selection

    /// <summary>
    /// Starts a selection.
    /// <para>
    /// Hooked to the tunnelling event rather than the bubbling one. The panes' inner chrome
    /// consumes <c>MouseLeftButtonDown</c> before it reaches the control, so a bubbling handler is
    /// simply never called; tunnelling arrives first and reliably. The cost is that the scrollbars
    /// would be caught too, which is what <see cref="IsOnScrollBar"/> excludes.
    /// </para>
    /// </summary>
    private void OnPaneMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not ItemsControl pane) return;
        if (IsOnScrollBar(e.OriginalSource)) return;

        var side = ReferenceEquals(pane, LeftPane) ? DiffSide.Left : DiffSide.Right;
        var scroll = side == DiffSide.Left ? LeftScroll : RightScroll;
        if (scroll is null) return;

        var (row, column) = HitTest(scroll, e.GetPosition(pane));

        // Shift extends the run already started rather than beginning a new one, which is how a
        // long selection is made without dragging past the edge of the window.
        Selection = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && Selection?.Side == side
            ? Selection.ExtendTo(row, column)
            : TextSelection.At(side, row, column);

        PublishCaret(row);
        _caret.Restart();

        Focus();
        pane.CaptureMouse();
    }

    private void OnPaneMouseMove(object sender, MouseEventArgs e)
    {
        if (sender is not ItemsControl pane || !pane.IsMouseCaptured) return;
        if (e.LeftButton != MouseButtonState.Pressed) return;
        if (Selection is not { } selection) return;

        var scroll = selection.Side == DiffSide.Left ? LeftScroll : RightScroll;
        if (scroll is null) return;

        var point = e.GetPosition(pane);

        // Dragging past an edge walks the view in that direction, so a selection can run beyond
        // what is on screen.
        if (point.Y < 0) scroll.ScrollToVerticalOffset(scroll.VerticalOffset - 1);
        else if (point.Y > pane.ActualHeight) scroll.ScrollToVerticalOffset(scroll.VerticalOffset + 1);

        var (row, column) = HitTest(scroll, point);

        Selection = selection.ExtendTo(row, column);
        PublishCaret(row);
        _caret.Restart();
    }

    private void OnPaneMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is ItemsControl pane) pane.ReleaseMouseCapture();
    }

    // ----------------------------------------------------------- caret behaviour

    /// <summary>
    /// Moves the caret with the keyboard the way a text editor does.
    /// <para>
    /// Arrow keys move it, Shift extends the selection from the anchor instead of dropping it,
    /// Ctrl jumps by word, Home and End go to the ends of the line and with Ctrl to the ends of the
    /// file. The caret is clamped to the text on its own side of the row, so it never sits in
    /// empty space past the end of a line.
    /// </para>
    /// </summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;

        if (_viewModel?.Rows is not { Count: > 0 } rows) return;

        var selection = Selection ?? TextSelection.At(DiffSide.Right, 0, 0);

        if (CaretKeys.Move(e.Key, Keyboard.Modifiers, rows, selection, VisibleRows(selection))
            is not { } moved)
        {
            return;
        }

        Selection = moved;
        PublishCaret(moved.CaretRow);
        BringCaretIntoView(moved.Side, moved.CaretRow);

        _caret.Restart();
        e.Handled = true;
    }

    private int VisibleRows(TextSelection selection)
    {
        var scroll = selection.Side == DiffSide.Left ? LeftScroll : RightScroll;
        return Math.Max(1, (int)(scroll?.ViewportHeight ?? 20));
    }

    /// <summary>Scrolls just enough to keep the caret's row on screen, without recentring the view.</summary>
    private void BringCaretIntoView(DiffSide side, int row)
    {
        var scroll = side == DiffSide.Left ? LeftScroll : RightScroll;
        if (scroll is null) return;

        var first = scroll.VerticalOffset;
        var last = first + scroll.ViewportHeight - 1;

        if (row < first) scroll.ScrollToVerticalOffset(row);
        else if (row > last) scroll.ScrollToVerticalOffset(row - scroll.ViewportHeight + 1);
    }

    private void OnGotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Give the caret somewhere to be, so tabbing in shows one.
        Selection ??= TextSelection.At(DiffSide.Right, _viewModel?.CaretRow ?? 0, 0);
        _caret.Restart();
    }

    private void OnLostFocus(object sender, KeyboardFocusChangedEventArgs e) => _caret.Stop();

    /// <summary>
    /// Blink phase, read by every realised row's band.
    /// <para>
    /// Held here and bound into the rows, the same way the selection itself is, so a row scrolled
    /// into view mid-blink picks up the current phase rather than starting its own.
    /// </para>
    /// </summary>
    public static readonly DependencyProperty CaretVisibleProperty =
        DependencyProperty.Register(
            nameof(CaretVisible), typeof(bool), typeof(TextDiffView),
            new PropertyMetadata(true));

    public bool CaretVisible
    {
        get => (bool)GetValue(CaretVisibleProperty);
        set => SetValue(CaretVisibleProperty, value);
    }

    /// <summary>Whether a click landed on one of a pane's scrollbars rather than on its text.</summary>
    private static bool IsOnScrollBar(object? source)
    {
        for (var node = source as DependencyObject; node is not null; node = ParentOf(node))
            if (node is System.Windows.Controls.Primitives.ScrollBar)
                return true;

        return false;
    }

    private static DependencyObject? ParentOf(DependencyObject node) =>
        node is Visual or System.Windows.Media.Media3D.Visual3D
            ? VisualTreeHelper.GetParent(node)
            : null;

    /// <summary>
    /// Turns a point in a pane into a row and a column.
    /// <para>
    /// <c>CanContentScroll</c> makes the vertical offset a row index, and the font is monospaced,
    /// so both coordinates are arithmetic. The column rounds rather than truncates, putting the
    /// caret on whichever character boundary the click was nearer to.
    /// </para>
    /// </summary>
    private (int Row, int Column) HitTest(ScrollViewer scroll, Point point)
    {
        var count = _viewModel?.Rows?.Count ?? 0;

        var row = (int)(scroll.VerticalOffset + point.Y / RowHeight);
        row = Math.Clamp(row, 0, Math.Max(0, count - 1));

        var x = point.X + scroll.HorizontalOffset - TextLeft;
        var column = (int)Math.Round(x / CharacterWidth, MidpointRounding.AwayFromZero);

        return (row, Math.Max(0, column));
    }

    private void PublishCaret(int row)
    {
        if (_viewModel is null) return;

        _movingCaret = true;
        try
        {
            _viewModel.CaretRow = row;
        }
        finally
        {
            _movingCaret = false;
        }
    }

    // --------------------------------------------------------------------- copy

    private void OnCanCopy(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = Selection is { IsEmpty: false };

    private void OnCopy(object sender, ExecutedRoutedEventArgs e)
    {
        if (SelectedText() is not { Length: > 0 } text) return;

        try
        {
            Clipboard.SetText(text);
        }
        catch (Exception)
        {
            // Another process can hold the clipboard open; losing a copy is not worth a dialog.
        }
    }

    /// <summary>
    /// The selected text, one line per row.
    /// <para>
    /// A filler half contributes nothing at all rather than a blank line: selecting down the left
    /// pane should yield what the left file says, and the gaps opposite an insertion were never
    /// part of it.
    /// </para>
    /// </summary>
    private string? SelectedText()
    {
        if (Selection is not { IsEmpty: false } selection) return null;
        if (_viewModel?.Rows is not { } rows) return null;

        var (startRow, _) = selection.Start;
        var (endRow, _) = selection.End;

        var builder = new StringBuilder();
        var first = true;

        for (var index = startRow; index <= Math.Min(endRow, rows.Count - 1); index++)
        {
            var row = rows[index];
            var text = selection.Side == DiffSide.Left ? row.LeftText : row.RightText;
            if (text is null) continue;

            if (selection.RangeOn(index, text.Length) is not { } range) continue;

            var from = Math.Min(range.From, text.Length);
            var to = Math.Min(range.To, text.Length);

            if (!first) builder.AppendLine();
            first = false;

            if (to > from) builder.Append(text, from, to - from);
        }

        return builder.ToString();
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        if (root is ItemsControl items)
        {
            items.ApplyTemplate();

            if (items.Template?.FindName("PART_Scroll", items) is ScrollViewer fromTemplate)
                return fromTemplate;
        }

        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);

            if (child is ScrollViewer viewer) return viewer;
            if (FindScrollViewer(child) is { } nested) return nested;
        }

        return null;
    }
}
