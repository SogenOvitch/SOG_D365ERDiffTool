using System.Windows;
using System.Windows.Media;

namespace D365ERDiffTool.Controls;

/// <summary>
/// Draws one row's share of the selection, and the caret when nothing is selected.
/// <para>
/// One of these sits behind the text of every realised row. Because the font is monospaced the
/// band needs no text measurement — a column maps to an x by multiplication — so it costs a
/// rectangle per visible row and nothing at all for the fifty thousand that are not.
/// </para>
/// </summary>
public sealed class SelectionBand : FrameworkElement
{
    public static readonly DependencyProperty SelectionProperty =
        DependencyProperty.Register(
            nameof(Selection), typeof(TextSelection), typeof(SelectionBand),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public TextSelection? Selection
    {
        get => (TextSelection?)GetValue(SelectionProperty);
        set => SetValue(SelectionProperty, value);
    }

    public static readonly DependencyProperty RowIndexProperty =
        DependencyProperty.Register(
            nameof(RowIndex), typeof(int), typeof(SelectionBand),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public int RowIndex
    {
        get => (int)GetValue(RowIndexProperty);
        set => SetValue(RowIndexProperty, value);
    }

    /// <summary>Characters on this side of the row, or -1 when this half is filler.</summary>
    public static readonly DependencyProperty TextLengthProperty =
        DependencyProperty.Register(
            nameof(TextLength), typeof(int), typeof(SelectionBand),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public int TextLength
    {
        get => (int)GetValue(TextLengthProperty);
        set => SetValue(TextLengthProperty, value);
    }

    public static readonly DependencyProperty SideProperty =
        DependencyProperty.Register(
            nameof(Side), typeof(DiffSide), typeof(SelectionBand),
            new FrameworkPropertyMetadata(DiffSide.Left, FrameworkPropertyMetadataOptions.AffectsRender));

    public DiffSide Side
    {
        get => (DiffSide)GetValue(SideProperty);
        set => SetValue(SideProperty, value);
    }

    public static readonly DependencyProperty CharacterWidthProperty =
        DependencyProperty.Register(
            nameof(CharacterWidth), typeof(double), typeof(SelectionBand),
            new FrameworkPropertyMetadata(7d, FrameworkPropertyMetadataOptions.AffectsRender));

    public double CharacterWidth
    {
        get => (double)GetValue(CharacterWidthProperty);
        set => SetValue(CharacterWidthProperty, value);
    }

    /// <summary>
    /// Whether the caret is in its visible phase. Driven by the view's blink timer, and ignored
    /// once there is a selection to draw — a caret only blinks when it is on its own.
    /// </summary>
    public static readonly DependencyProperty CaretVisibleProperty =
        DependencyProperty.Register(
            nameof(CaretVisible), typeof(bool), typeof(SelectionBand),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public bool CaretVisible
    {
        get => (bool)GetValue(CaretVisibleProperty);
        set => SetValue(CaretVisibleProperty, value);
    }

    private static readonly Brush Fill = Freeze("#7F3A6EA5");
    private static readonly Brush Caret = Freeze("#FFE8E8E8");

    private static Brush Freeze(string colour)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colour));
        brush.Freeze();
        return brush;
    }

    protected override void OnRender(DrawingContext context)
    {
        var selection = Selection;

        // A filler half has no text of its own, so a selection passing over it highlights nothing.
        if (selection is null || selection.Side != Side || TextLength < 0) return;

        var width = CharacterWidth;

        if (selection.IsEmpty)
        {
            if (selection.CaretRow != RowIndex || !CaretVisible) return;

            // Two pixels wide: a one-pixel bar disappears against the text at some DPI scalings.
            context.DrawRectangle(
                Caret, null, new Rect(selection.CaretColumn * width, 0, 2, ActualHeight));

            return;
        }

        if (selection.RangeOn(RowIndex, TextLength) is not { } range) return;

        context.DrawRectangle(
            Fill, null, new Rect(range.From * width, 0, (range.To - range.From) * width, ActualHeight));
    }
}
