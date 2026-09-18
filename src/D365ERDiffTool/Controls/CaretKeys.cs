using System.Windows.Input;
using D365ERDiffTool.Diff;

namespace D365ERDiffTool.Controls;

/// <summary>
/// Where a key press moves the caret.
/// <para>
/// Kept apart from the view because it is the part worth checking: a pure function of the key, the
/// modifiers, the rows and the current selection. Inside a key handler it would only be reachable
/// through <see cref="Keyboard.Modifiers"/>, which reports real hardware and cannot be simulated,
/// so every Shift and Ctrl combination would go untested.
/// </para>
/// </summary>
public static class CaretKeys
{
    /// <summary>
    /// The selection after the key press, or null when the key means nothing here.
    /// <paramref name="pageRows"/> is how far Page Up and Page Down travel.
    /// </summary>
    public static TextSelection? Move(
        Key key,
        ModifierKeys modifiers,
        IReadOnlyList<TextDiffRow> rows,
        TextSelection selection,
        int pageRows)
    {
        if (rows.Count == 0) return null;

        var row = selection.CaretRow;
        var column = selection.CaretColumn;
        var extend = modifiers.HasFlag(ModifierKeys.Shift);
        var control = modifiers.HasFlag(ModifierKeys.Control);

        switch (key)
        {
            case Key.Left when control:
                (row, column) = WordBoundary(selection, rows, row, column, forward: false);
                break;

            case Key.Left:
                (row, column) = StepLeft(selection, rows, row, column);
                break;

            case Key.Right when control:
                (row, column) = WordBoundary(selection, rows, row, column, forward: true);
                break;

            case Key.Right:
                (row, column) = StepRight(selection, rows, row, column);
                break;

            case Key.Up:
                row--;
                break;

            case Key.Down:
                row++;
                break;

            case Key.PageUp:
                row -= Math.Max(1, pageRows);
                break;

            case Key.PageDown:
                row += Math.Max(1, pageRows);
                break;

            case Key.Home when control:
                row = 0;
                column = 0;
                break;

            case Key.Home:
                column = 0;
                break;

            case Key.End when control:
                row = rows.Count - 1;
                column = int.MaxValue;
                break;

            case Key.End:
                column = int.MaxValue;
                break;

            // Ctrl+A takes the whole file on the caret's side.
            case Key.A when control:
                return new TextSelection
                {
                    Side = selection.Side,
                    AnchorRow = 0,
                    AnchorColumn = 0,
                    CaretRow = rows.Count - 1,
                    CaretColumn = LengthOf(rows[^1], selection.Side)
                };

            default:
                return null;
        }

        row = Math.Clamp(row, 0, rows.Count - 1);
        column = Math.Clamp(column, 0, LengthOf(rows[row], selection.Side));

        return extend
            ? selection.ExtendTo(row, column)
            : TextSelection.At(selection.Side, row, column);
    }

    /// <summary>
    /// Characters on one side of a row, or zero where that half is filler.
    /// <para>
    /// A filler half counts as empty rather than being skipped, so the caret can still travel down
    /// through the gap opposite an insertion instead of stopping dead at it.
    /// </para>
    /// </summary>
    private static int LengthOf(TextDiffRow row, DiffSide side)
    {
        var length = side == DiffSide.Left ? row.LeftLength : row.RightLength;
        return Math.Max(0, length);
    }

    private static (int Row, int Column) StepLeft(
        TextSelection selection, IReadOnlyList<TextDiffRow> rows, int row, int column) =>
        column > 0
            ? (row, column - 1)
            : row > 0
                ? (row - 1, LengthOf(rows[row - 1], selection.Side))   // wrap to the end of the line above
                : (row, column);

    private static (int Row, int Column) StepRight(
        TextSelection selection, IReadOnlyList<TextDiffRow> rows, int row, int column) =>
        column < LengthOf(rows[row], selection.Side)
            ? (row, column + 1)
            : row < rows.Count - 1
                ? (row + 1, 0)
                : (row, column);

    /// <summary>
    /// The next word boundary in the given direction.
    /// <para>
    /// Both directions land on the <i>start</i> of a word, which is the Windows convention and the
    /// only one under which Ctrl+Left undoes Ctrl+Right. Going forward that means finishing the
    /// current word and then crossing the gap, not stopping at the end of the word.
    /// </para>
    /// <para>
    /// A word here is what the inline diff also treats as one, so Ctrl+Arrow steps over a GUID or a
    /// dotted path in a single move rather than stopping at every hyphen inside it.
    /// </para>
    /// </summary>
    private static (int Row, int Column) WordBoundary(
        TextSelection selection, IReadOnlyList<TextDiffRow> rows, int row, int column, bool forward)
    {
        var text = (selection.Side == DiffSide.Left ? rows[row].LeftText : rows[row].RightText) ?? "";

        if (forward)
        {
            if (column >= text.Length) return StepRight(selection, rows, row, column);

            var at = column;
            while (at < text.Length && IsWordChar(text[at])) at++;
            while (at < text.Length && !IsWordChar(text[at])) at++;

            return (row, at);
        }

        if (column <= 0) return StepLeft(selection, rows, row, column);

        var back = Math.Min(column, text.Length);
        while (back > 0 && !IsWordChar(text[back - 1])) back--;
        while (back > 0 && IsWordChar(text[back - 1])) back--;

        return (row, back);
    }

    private static bool IsWordChar(char c) =>
        char.IsLetterOrDigit(c) || c is '_' or '-' or '.';
}
