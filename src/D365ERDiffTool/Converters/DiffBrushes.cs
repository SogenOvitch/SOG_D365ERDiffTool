using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using D365ERDiffTool.Diff;

namespace D365ERDiffTool.Converters;

/// <summary>
/// The colours both views share.
/// <para>
/// Tuned for the dark theme: saturated red and green on a near-black background glare and make the
/// code on top of them hard to read, so the row washes are dark tints and the saturation is spent
/// on the inline runs, which is where the eye needs to land.
/// </para>
/// </summary>
public static class DiffBrushes
{
    public static readonly SolidColorBrush RemovedRow = Freeze("#FF3A1E1E");
    public static readonly SolidColorBrush AddedRow = Freeze("#FF16351F");

    /// <summary>The changed words inside a modified line.</summary>
    public static readonly SolidColorBrush RemovedInline = Freeze("#FF6E2B2B");

    public static readonly SolidColorBrush AddedInline = Freeze("#FF2A6B3C");

    /// <summary>The half of a row that has no counterpart — drawn as absence, not as an empty line.</summary>
    public static readonly SolidColorBrush Filler = Freeze("#FF1A1A1B");

    public static readonly SolidColorBrush RemovedGutter = Freeze("#FF4A2424");
    public static readonly SolidColorBrush AddedGutter = Freeze("#FF1C4527");
    public static readonly SolidColorBrush Gutter = Freeze("#FF2A2A2C");

    public static readonly SolidColorBrush RemovedText = Freeze("#FFF09C9C");
    public static readonly SolidColorBrush AddedText = Freeze("#FF8FDBA0");
    public static readonly SolidColorBrush ModifiedText = Freeze("#FFE6C07B");

    private static SolidColorBrush Freeze(string colour)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colour));
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// Row background for one side of the side-by-side view. The parameter selects the side: the left
/// pane shows deletions, the right shows insertions, and a modified row is washed on both.
/// </summary>
public sealed class RowBackgroundConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not TextDiffRow row) return Brushes.Transparent;

        var isLeft = "Left".Equals(parameter as string, StringComparison.Ordinal);

        if (isLeft && !row.HasLeft) return DiffBrushes.Filler;
        if (!isLeft && !row.HasRight) return DiffBrushes.Filler;

        return row.Status switch
        {
            DiffStatus.Same => Brushes.Transparent,
            DiffStatus.Modified => isLeft ? DiffBrushes.RemovedRow : DiffBrushes.AddedRow,
            DiffStatus.Removed => DiffBrushes.RemovedRow,
            DiffStatus.Added => DiffBrushes.AddedRow,
            _ => Brushes.Transparent
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Line-number gutter background, following the row but a shade stronger.</summary>
public sealed class GutterBackgroundConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not TextDiffRow row) return DiffBrushes.Gutter;

        var isLeft = "Left".Equals(parameter as string, StringComparison.Ordinal);

        if (isLeft && !row.HasLeft) return DiffBrushes.Filler;
        if (!isLeft && !row.HasRight) return DiffBrushes.Filler;

        return row.Status switch
        {
            DiffStatus.Same => DiffBrushes.Gutter,
            DiffStatus.Modified => isLeft ? DiffBrushes.RemovedGutter : DiffBrushes.AddedGutter,
            DiffStatus.Removed => DiffBrushes.RemovedGutter,
            DiffStatus.Added => DiffBrushes.AddedGutter,
            _ => DiffBrushes.Gutter
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>The leading +, - or ~ marker, so the diff survives being printed or read colour-blind.</summary>
public sealed class ChangeMarkerConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not TextDiffRow row) return "";

        var isLeft = "Left".Equals(parameter as string, StringComparison.Ordinal);

        if (isLeft && !row.HasLeft) return "";
        if (!isLeft && !row.HasRight) return "";

        return row.Status switch
        {
            DiffStatus.Modified => "~",
            DiffStatus.Removed => "−",
            DiffStatus.Added => "+",
            _ => ""
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Foreground for a tree node or a property row, by status.</summary>
public sealed class StatusForegroundConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DiffStatus status
            ? status switch
            {
                DiffStatus.Added => DiffBrushes.AddedText,
                DiffStatus.Removed => DiffBrushes.RemovedText,
                DiffStatus.Modified => DiffBrushes.ModifiedText,
                _ => (object)Brushes.Transparent
            }
            : Brushes.Transparent;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Tree-node badge: +, - or ~ for a changed node, empty otherwise.</summary>
public sealed class StatusMarkerConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DiffStatus status
            ? status switch
            {
                DiffStatus.Added => "+",
                DiffStatus.Removed => "−",
                DiffStatus.Modified => "~",
                _ => ""
            }
            : "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
