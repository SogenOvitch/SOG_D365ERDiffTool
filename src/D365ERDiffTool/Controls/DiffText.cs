using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using D365ERDiffTool.Diff;

namespace D365ERDiffTool.Controls;

/// <summary>
/// Fills a <see cref="TextBlock"/> from a list of <see cref="InlineSpan"/>, giving the changed
/// runs their own background.
/// <para>
/// A binding cannot target <c>TextBlock.Inlines</c>, and a nested <c>ItemsControl</c> per line
/// would put thousands of extra elements in the visual tree of a view that already carries fifty
/// thousand rows. An attached property rebuilds the inline collection directly, which is what the
/// recycling container needs anyway: it fires again each time a container is reused for a new row.
/// </para>
/// </summary>
public static class DiffText
{
    public static readonly DependencyProperty SpansProperty =
        DependencyProperty.RegisterAttached(
            "Spans",
            typeof(IReadOnlyList<InlineSpan>),
            typeof(DiffText),
            new PropertyMetadata(null, OnSpansChanged));

    public static void SetSpans(DependencyObject element, IReadOnlyList<InlineSpan>? value) =>
        element.SetValue(SpansProperty, value);

    public static IReadOnlyList<InlineSpan>? GetSpans(DependencyObject element) =>
        (IReadOnlyList<InlineSpan>?)element.GetValue(SpansProperty);

    /// <summary>Background painted behind the changed runs. Set per pane, so - and + differ.</summary>
    public static readonly DependencyProperty HighlightProperty =
        DependencyProperty.RegisterAttached(
            "Highlight",
            typeof(Brush),
            typeof(DiffText),
            new FrameworkPropertyMetadata(
                null,
                FrameworkPropertyMetadataOptions.Inherits,
                OnSpansChanged));

    public static void SetHighlight(DependencyObject element, Brush? value) =>
        element.SetValue(HighlightProperty, value);

    public static Brush? GetHighlight(DependencyObject element) =>
        (Brush?)element.GetValue(HighlightProperty);

    private static void OnSpansChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        switch (d)
        {
            case TextBlock block:
                FillTextBlock(block);
                break;

            // A RichTextBox is the only thing in WPF that is both selectable and able to colour
            // part of its own text, which is what the details pane needs: the values there are ER
            // expressions worth copying out, and worth seeing the changed call inside.
            case RichTextBox rich:
                FillRichTextBox(rich);
                break;
        }
    }

    private static void FillRichTextBox(RichTextBox rich)
    {
        var paragraph = new Paragraph { Margin = new Thickness(0) };

        var spans = GetSpans(rich);
        var highlight = GetHighlight(rich);

        if (spans is not null)
        {
            foreach (var span in spans)
            {
                var run = new Run(span.Text);

                if (span.Changed && highlight is not null)
                    run.Background = highlight;

                paragraph.Inlines.Add(run);
            }
        }

        // A FlowDocument does not inherit the host's typography, so the monospaced font has to be
        // carried over explicitly or the values come out in the UI font.
        rich.Document = new FlowDocument(paragraph)
        {
            PagePadding = new Thickness(0),
            FontFamily = rich.FontFamily,
            FontSize = rich.FontSize,
            Foreground = rich.Foreground
        };
    }

    private static void FillTextBlock(TextBlock block)
    {
        block.Inlines.Clear();

        var spans = GetSpans(block);
        if (spans is null || spans.Count == 0) return;

        // The common case by far: an unchanged line, or one side of an added or removed row, where
        // the whole line carries the row colour and there is nothing to pick out inside it.
        if (spans.Count == 1 && !spans[0].Changed)
        {
            block.Text = spans[0].Text;
            return;
        }

        var highlight = GetHighlight(block);

        foreach (var span in spans)
        {
            var run = new Run(span.Text);

            if (span.Changed && highlight is not null)
                run.Background = highlight;

            block.Inlines.Add(run);
        }
    }
}
