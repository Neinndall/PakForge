using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using PakForge.Views.Models;

namespace PakForge.Controls;

/// <summary>
/// Renders optional intra-line word-diff highlight runs inside a SelectableTextBlock / TextBlock
/// while falling back cleanly to plain text when no inline segments are present.
/// </summary>
public static class DiffInlinesHelper
{
    public static readonly AttachedProperty<IReadOnlyList<DiffInlineSegment>?> SegmentsProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, IReadOnlyList<DiffInlineSegment>?>(
            "Segments",
            typeof(DiffInlinesHelper));

    public static readonly AttachedProperty<string?> FallbackTextProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, string?>(
            "FallbackText",
            typeof(DiffInlinesHelper));

    static DiffInlinesHelper()
    {
        SegmentsProperty.Changed.AddClassHandler<TextBlock>((tb, _) => RefreshInlines(tb));
        FallbackTextProperty.Changed.AddClassHandler<TextBlock>((tb, _) => RefreshInlines(tb));
    }

    public static IReadOnlyList<DiffInlineSegment>? GetSegments(TextBlock element) =>
        element.GetValue(SegmentsProperty);

    public static void SetSegments(TextBlock element, IReadOnlyList<DiffInlineSegment>? value) =>
        element.SetValue(SegmentsProperty, value);

    public static string? GetFallbackText(TextBlock element) =>
        element.GetValue(FallbackTextProperty);

    public static void SetFallbackText(TextBlock element, string? value) =>
        element.SetValue(FallbackTextProperty, value);

    private static void RefreshInlines(TextBlock tb)
    {
        var segments = GetSegments(tb);
        if (segments is not { Count: > 0 })
        {
            tb.Inlines?.Clear();
            tb.Text = GetFallbackText(tb) ?? string.Empty;
            return;
        }

        tb.Text = null;
        tb.Inlines ??= new InlineCollection();
        tb.Inlines.Clear();

        foreach (var seg in segments)
        {
            var run = new Run(seg.Text);
            if (seg.IsHighlighted)
            {
                if (!string.IsNullOrEmpty(seg.HighlightBackground))
                    run.Background = Brush.Parse(seg.HighlightBackground);
                if (!string.IsNullOrEmpty(seg.HighlightForeground))
                    run.Foreground = Brush.Parse(seg.HighlightForeground);
                run.FontWeight = FontWeight.SemiBold;
            }
            tb.Inlines.Add(run);
        }
    }
}
