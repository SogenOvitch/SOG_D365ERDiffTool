using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using D365ERDiffTool.Diff;

namespace D365ERDiffTool.Controls;

/// <summary>
/// A full-height overview strip: every change in the file drawn at its proportional position, with
/// the current viewport marked.
/// <para>
/// A 48 000-line comparison has no useful scrollbar — fifty-odd changes scattered through it are
/// invisible, and finding them by dragging is hopeless. The strip puts all of them on screen at
/// once and makes them clickable.
/// </para>
/// </summary>
public sealed class ChangeMap : FrameworkElement
{
    /// <summary>Raised with a row index when the user clicks or drags on the strip.</summary>
    public event EventHandler<int>? RowRequested;

    public static readonly DependencyProperty RowsProperty =
        DependencyProperty.Register(
            nameof(Rows),
            typeof(IReadOnlyList<TextDiffRow>),
            typeof(ChangeMap),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnRowsChanged));

    public IReadOnlyList<TextDiffRow>? Rows
    {
        get => (IReadOnlyList<TextDiffRow>?)GetValue(RowsProperty);
        set => SetValue(RowsProperty, value);
    }

    /// <summary>First visible row, as a fraction of the total.</summary>
    public static readonly DependencyProperty ViewportStartProperty =
        DependencyProperty.Register(
            nameof(ViewportStart),
            typeof(double),
            typeof(ChangeMap),
            new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public double ViewportStart
    {
        get => (double)GetValue(ViewportStartProperty);
        set => SetValue(ViewportStartProperty, value);
    }

    /// <summary>Visible fraction of the total, 0 to 1.</summary>
    public static readonly DependencyProperty ViewportSizeProperty =
        DependencyProperty.Register(
            nameof(ViewportSize),
            typeof(double),
            typeof(ChangeMap),
            new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public double ViewportSize
    {
        get => (double)GetValue(ViewportSizeProperty);
        set => SetValue(ViewportSizeProperty, value);
    }

    public Brush AddedBrush { get; set; } = Brushes.Green;
    public Brush RemovedBrush { get; set; } = Brushes.Red;
    public Brush ModifiedBrush { get; set; } = Brushes.Goldenrod;
    public Brush TrackBrush { get; set; } = Brushes.Transparent;
    public Brush ViewportBrush { get; set; } = Brushes.Gray;

    /// <summary>One entry per device pixel of height: the status to paint there, or null.</summary>
    private DiffStatus?[]? _buckets;
    private double _bucketHeight;

    public ChangeMap()
    {
        Cursor = Cursors.Hand;
    }

    private static void OnRowsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
        ((ChangeMap)d)._buckets = null;

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        _buckets = null;
    }

    /// <summary>
    /// Collapses the rows into one bucket per pixel of height. Drawing a rectangle per changed row
    /// would emit thousands of sub-pixel rectangles that overdraw each other; bucketing means the
    /// cost of a repaint is set by the height of the control, not the size of the file.
    /// </summary>
    private void BuildBuckets(double height)
    {
        var rows = Rows;
        var count = (int)Math.Max(1, Math.Floor(height));

        _buckets = new DiffStatus?[count];
        _bucketHeight = height / count;

        if (rows is null || rows.Count == 0) return;

        for (var i = 0; i < rows.Count; i++)
        {
            var status = rows[i].Status;
            if (status == DiffStatus.Same) continue;

            var bucket = (int)((long)i * count / rows.Count);
            if (bucket >= count) bucket = count - 1;

            // A bucket covering both an insertion and a deletion is shown as modified: at this
            // scale the honest summary of "something changed here" beats picking one of the two.
            _buckets[bucket] = _buckets[bucket] is { } existing && existing != status
                ? DiffStatus.Modified
                : status;
        }
    }

    protected override void OnRender(DrawingContext context)
    {
        var width = ActualWidth;
        var height = ActualHeight;

        if (width <= 0 || height <= 0) return;

        context.DrawRectangle(TrackBrush, null, new Rect(0, 0, width, height));

        if (_buckets is null) BuildBuckets(height);

        // A single-pixel mark is easy to miss, so each one is drawn two pixels tall.
        var markHeight = Math.Max(2d, _bucketHeight);

        for (var i = 0; i < _buckets!.Length; i++)
        {
            if (_buckets[i] is not { } status) continue;

            var brush = status switch
            {
                DiffStatus.Added => AddedBrush,
                DiffStatus.Removed => RemovedBrush,
                _ => ModifiedBrush
            };

            context.DrawRectangle(brush, null, new Rect(1, i * _bucketHeight, width - 2, markHeight));
        }

        if (ViewportSize is > 0 and < 1)
        {
            var top = ViewportStart * height;
            var size = Math.Max(4d, ViewportSize * height);

            context.DrawRectangle(
                ViewportBrush,
                null,
                new Rect(0, Math.Min(top, height - size), width, size));
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        CaptureMouse();
        RequestRowAt(e.GetPosition(this).Y);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (IsMouseCaptured) RequestRowAt(e.GetPosition(this).Y);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        ReleaseMouseCapture();
    }

    private void RequestRowAt(double y)
    {
        var rows = Rows;
        if (rows is null || rows.Count == 0 || ActualHeight <= 0) return;

        var fraction = Math.Clamp(y / ActualHeight, 0d, 1d);
        RowRequested?.Invoke(this, (int)(fraction * rows.Count));
    }
}
