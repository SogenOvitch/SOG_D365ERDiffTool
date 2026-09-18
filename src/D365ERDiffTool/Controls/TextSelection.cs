namespace D365ERDiffTool.Controls;

/// <summary>Which pane a selection belongs to. A selection never spans both.</summary>
public enum DiffSide
{
    Left,
    Right
}

/// <summary>
/// A caret and an anchor in one pane, in row and column coordinates.
/// <para>
/// Columns rather than pixels, which the monospaced font makes exact: a column is a character, and
/// the x of a column is the column times the character width. That is what lets the highlight be
/// drawn per row without measuring any text, and it survives horizontal scrolling for free.
/// </para>
/// <para>
/// Immutable — each mouse move produces a new one, so a row's highlight can be recomputed by
/// comparing against a single value rather than tracking edits to a shared object.
/// </para>
/// </summary>
public sealed class TextSelection
{
    public required DiffSide Side { get; init; }

    public required int AnchorRow { get; init; }
    public required int AnchorColumn { get; init; }

    public required int CaretRow { get; init; }
    public required int CaretColumn { get; init; }

    /// <summary>A caret with nothing selected — a click rather than a drag.</summary>
    public bool IsEmpty => AnchorRow == CaretRow && AnchorColumn == CaretColumn;

    public (int Row, int Column) Start =>
        AnchorIsFirst ? (AnchorRow, AnchorColumn) : (CaretRow, CaretColumn);

    public (int Row, int Column) End =>
        AnchorIsFirst ? (CaretRow, CaretColumn) : (AnchorRow, AnchorColumn);

    private bool AnchorIsFirst =>
        AnchorRow < CaretRow || AnchorRow == CaretRow && AnchorColumn <= CaretColumn;

    public static TextSelection At(DiffSide side, int row, int column) => new()
    {
        Side = side,
        AnchorRow = row,
        AnchorColumn = column,
        CaretRow = row,
        CaretColumn = column
    };

    /// <summary>The same anchor with the caret moved — a drag, or a shift-click.</summary>
    public TextSelection ExtendTo(int row, int column) => new()
    {
        Side = Side,
        AnchorRow = AnchorRow,
        AnchorColumn = AnchorColumn,
        CaretRow = row,
        CaretColumn = column
    };

    /// <summary>
    /// The columns of this row that are selected, or null when the row is outside the selection.
    /// <paramref name="length"/> is the row's character count on this side.
    /// </summary>
    public (int From, int To)? RangeOn(int row, int length)
    {
        var (startRow, startColumn) = Start;
        var (endRow, endColumn) = End;

        if (row < startRow || row > endRow) return null;

        var from = row == startRow ? startColumn : 0;

        // A row in the middle of a multi-row selection is highlighted one column past its text, so
        // the block reads as including the line break rather than stopping ragged at each line end.
        var to = row == endRow ? endColumn : length + 1;

        from = Math.Clamp(from, 0, length + 1);
        to = Math.Clamp(to, 0, length + 1);

        return to > from ? (from, to) : null;
    }
}
