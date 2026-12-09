using System;
using System.Collections.Generic;
using System.Text;
using DiffPlex;
using DiffPlex.DiffBuilder;
using DiffPlex.DiffBuilder.Model;
using PakForge.Views.Models;

namespace PakForge.Services;

public sealed class SimpleDiffService
{
    private readonly SideBySideDiffBuilder _sideBySideBuilder = new(new Differ());

    public (List<SideBySideDiffRow> Rows, int Added, int Removed) ComputeSideBySideDiff(string leftText, string rightText)
    {
        var result = ComputeDiff(leftText, rightText);
        return (result.FullSideBySideRows, result.Added + result.Modified, result.Removed + result.Modified);
    }

    public ComputedDiffResult ComputeDiff(string? leftText, string? rightText, int contextLines = 3)
    {
        var model = _sideBySideBuilder.BuildDiffModel(leftText ?? string.Empty, rightText ?? string.Empty, ignoreWhitespace: false);
        int count = model.OldText.Lines.Count;
        var fullSide = new List<SideBySideDiffRow>(count);
        var fullUnified = new List<DiffLineItem>(count);

        int pureAdded = 0;
        int pureRemoved = 0;
        int modified = 0;

        for (int i = 0; i < count; i++)
        {
            var oldLine = model.OldText.Lines[i];
            var newLine = i < model.NewText.Lines.Count ? model.NewText.Lines[i] : new DiffPiece();

            bool isModifiedPair = oldLine.Type == ChangeType.Modified && newLine.Type == ChangeType.Modified;
            bool rowIsAdded = !isModifiedPair && newLine.Type is ChangeType.Inserted or ChangeType.Modified;
            bool rowIsRemoved = !isModifiedPair && oldLine.Type is ChangeType.Deleted or ChangeType.Modified;

            if (isModifiedPair)
            {
                modified++;
            }
            else
            {
                if (rowIsRemoved) pureRemoved++;
                if (rowIsAdded) pureAdded++;
            }

            bool rowIsChange = oldLine.Type != ChangeType.Unchanged || newLine.Type != ChangeType.Unchanged;
            var leftSegments = isModifiedPair ? BuildInlineSegments(oldLine, isNewSide: false) : null;
            var rightSegments = isModifiedPair ? BuildInlineSegments(newLine, isNewSide: true) : null;

            fullSide.Add(new SideBySideDiffRow
            {
                IsChange = rowIsChange,
                IsAdded = rowIsAdded,
                IsRemoved = rowIsRemoved,
                IsModified = isModifiedPair,
                LeftNumber = oldLine.Position?.ToString() ?? string.Empty,
                LeftPrefix = oldLine.Type switch
                {
                    ChangeType.Deleted => "-",
                    ChangeType.Modified => "~",
                    _ => " "
                },
                LeftPrefixForeground = oldLine.Type switch
                {
                    ChangeType.Deleted => "#F87171",
                    ChangeType.Modified => "#FBBF24",
                    _ => "#475569"
                },
                LeftAccent = oldLine.Type switch
                {
                    ChangeType.Deleted => "#EF4444",
                    ChangeType.Modified => "#F59E0B",
                    _ => "Transparent"
                },
                LeftGutterBackground = oldLine.Type switch
                {
                    ChangeType.Deleted => "#2C1016",
                    ChangeType.Modified => "#241A09",
                    ChangeType.Imaginary => "#080C12",
                    _ => "#0B1018"
                },
                LeftText = oldLine.Text ?? string.Empty,
                LeftSegments = leftSegments,
                LeftBackground = oldLine.Type switch
                {
                    ChangeType.Deleted => "#3B151D",
                    ChangeType.Modified => "#35240E",
                    ChangeType.Imaginary => "#090D14",
                    _ => "Transparent"
                },
                LeftForeground = oldLine.Type switch
                {
                    ChangeType.Deleted => "#FECACA",
                    ChangeType.Modified => "#FDE68A",
                    ChangeType.Imaginary => "#334155",
                    _ => "#CBD5E1"
                },

                RightNumber = newLine.Position?.ToString() ?? string.Empty,
                RightPrefix = newLine.Type switch
                {
                    ChangeType.Inserted => "+",
                    ChangeType.Modified => "~",
                    _ => " "
                },
                RightPrefixForeground = newLine.Type switch
                {
                    ChangeType.Inserted => "#34D399",
                    ChangeType.Modified => "#FBBF24",
                    _ => "#475569"
                },
                RightAccent = newLine.Type switch
                {
                    ChangeType.Inserted => "#10B981",
                    ChangeType.Modified => "#F59E0B",
                    _ => "Transparent"
                },
                RightGutterBackground = newLine.Type switch
                {
                    ChangeType.Inserted => "#0A231A",
                    ChangeType.Modified => "#0E261F",
                    ChangeType.Imaginary => "#080C12",
                    _ => "#0B1018"
                },
                RightText = newLine.Text ?? string.Empty,
                RightSegments = rightSegments,
                RightBackground = newLine.Type switch
                {
                    ChangeType.Inserted => "#0F2F23",
                    ChangeType.Modified => "#12322A",
                    ChangeType.Imaginary => "#090D14",
                    _ => "Transparent"
                },
                RightForeground = newLine.Type switch
                {
                    ChangeType.Inserted => "#A7F3D0",
                    ChangeType.Modified => "#A7F3D0",
                    ChangeType.Imaginary => "#334155",
                    _ => "#CBD5E1"
                }
            });

            // Unified rows: emit unchanged once; emit removed/modified-old then added/modified-new
            if (oldLine.Type == ChangeType.Unchanged && newLine.Type == ChangeType.Unchanged)
            {
                fullUnified.Add(new DiffLineItem
                {
                    LeftLine = oldLine.Position,
                    RightLine = newLine.Position,
                    Kind = DiffLineKind.Equal,
                    Text = newLine.Text ?? oldLine.Text ?? string.Empty
                });
            }
            else
            {
                if (oldLine.Type is ChangeType.Deleted or ChangeType.Modified)
                {
                    fullUnified.Add(new DiffLineItem
                    {
                        LeftLine = oldLine.Position,
                        RightLine = null,
                        Kind = DiffLineKind.Removed,
                        IsModifiedOrigin = isModifiedPair,
                        InlineSegments = leftSegments,
                        Text = oldLine.Text ?? string.Empty
                    });
                }

                if (newLine.Type is ChangeType.Inserted or ChangeType.Modified)
                {
                    fullUnified.Add(new DiffLineItem
                    {
                        LeftLine = null,
                        RightLine = newLine.Position,
                        Kind = DiffLineKind.Added,
                        IsModifiedOrigin = isModifiedPair,
                        InlineSegments = rightSegments,
                        Text = newLine.Text ?? string.Empty
                    });
                }
            }
        }

        int ctx = Math.Max(0, contextLines);
        var (foldedSide, hunkCount) = BuildFoldedSideBySide(fullSide, ctx);
        var foldedUnified = BuildFoldedUnified(fullUnified, ctx);

        return new ComputedDiffResult
        {
            FullSideBySideRows = fullSide,
            FoldedSideBySideRows = foldedSide,
            FullUnifiedRows = fullUnified,
            FoldedUnifiedRows = foldedUnified,
            Added = pureAdded,
            Removed = pureRemoved,
            Modified = modified,
            TotalLines = fullSide.Count,
            ChangeHunkCount = hunkCount
        };
    }

    private static List<DiffInlineSegment>? BuildInlineSegments(DiffPiece line, bool isNewSide)
    {
        if (line.SubPieces is not { Count: > 0 })
            return null;

        var segments = new List<DiffInlineSegment>(line.SubPieces.Count);
        bool anyHighlighted = false;

        foreach (var sub in line.SubPieces)
        {
            if (sub.Type == ChangeType.Imaginary || string.IsNullOrEmpty(sub.Text))
                continue;

            bool highlight = sub.Type is ChangeType.Deleted or ChangeType.Inserted or ChangeType.Modified;
            if (highlight) anyHighlighted = true;

            if (segments.Count > 0 && segments[^1].IsHighlighted == highlight)
            {
                var prev = segments[^1];
                segments[^1] = new DiffInlineSegment
                {
                    Text = prev.Text + sub.Text,
                    IsHighlighted = prev.IsHighlighted,
                    HighlightBackground = prev.HighlightBackground,
                    HighlightForeground = prev.HighlightForeground
                };
            }
            else
            {
                segments.Add(new DiffInlineSegment
                {
                    Text = sub.Text,
                    IsHighlighted = highlight,
                    HighlightBackground = highlight ? (isNewSide ? "#166534" : "#7F1D1D") : null,
                    HighlightForeground = highlight ? (isNewSide ? "#ECFDF5" : "#FEF2F2") : null
                });
            }
        }

        return anyHighlighted && segments.Count > 0 ? segments : null;
    }

    public static (List<SideBySideDiffRow> Rows, int HunkCount) BuildFoldedSideBySide(List<SideBySideDiffRow> full, int contextLines)
    {
        var ranges = ComputeHunkRanges(full.Count, i => full[i].IsChange, contextLines);
        if (ranges.Count == 0)
            return ([], 0);

        var folded = new List<SideBySideDiffRow>();
        int prevEnd = -1;

        for (int h = 0; h < ranges.Count; h++)
        {
            var (start, end) = ranges[h];
            int skipped = start - (prevEnd + 1);

            string leftStart = FindFirstLineNumber(full, start, end, isLeft: true);
            string rightStart = FindFirstLineNumber(full, start, end, isLeft: false);
            string collapsedSuffix = skipped > 0 ? $"  •  {skipped:N0} unchanged line{(skipped == 1 ? string.Empty : "s")} collapsed" : string.Empty;

            folded.Add(new SideBySideDiffRow
            {
                IsHunkHeader = true,
                HunkHeaderText = $"@@ Hunk {h + 1}/{ranges.Count}  •  OLD L{leftStart}  →  NEW L{rightStart}{collapsedSuffix} @@"
            });

            for (int i = start; i <= end; i++)
                folded.Add(full[i]);

            prevEnd = end;
        }

        int trailingSkipped = full.Count - 1 - prevEnd;
        if (trailingSkipped > 0)
        {
            folded.Add(new SideBySideDiffRow
            {
                IsHunkHeader = true,
                HunkHeaderText = $"··· {trailingSkipped:N0} trailing unchanged line{(trailingSkipped == 1 ? string.Empty : "s")} collapsed ···"
            });
        }

        return (folded, ranges.Count);
    }

    public static List<DiffLineItem> BuildFoldedUnified(List<DiffLineItem> full, int contextLines)
    {
        var ranges = ComputeHunkRanges(full.Count, i => full[i].IsChange, contextLines);
        if (ranges.Count == 0)
            return [];

        var folded = new List<DiffLineItem>();
        int prevEnd = -1;

        for (int h = 0; h < ranges.Count; h++)
        {
            var (start, end) = ranges[h];
            int skipped = start - (prevEnd + 1);

            int? firstLeft = null;
            int? firstRight = null;
            for (int i = start; i <= end; i++)
            {
                firstLeft ??= full[i].LeftLine;
                firstRight ??= full[i].RightLine;
                if (firstLeft.HasValue && firstRight.HasValue) break;
            }

            string collapsedSuffix = skipped > 0 ? $"  •  {skipped:N0} unchanged line{(skipped == 1 ? string.Empty : "s")} collapsed" : string.Empty;
            folded.Add(new DiffLineItem
            {
                Kind = DiffLineKind.HunkHeader,
                Text = $"@@ Hunk {h + 1}/{ranges.Count}  •  OLD L{firstLeft?.ToString() ?? "1"}  →  NEW L{firstRight?.ToString() ?? "1"}{collapsedSuffix} @@"
            });

            for (int i = start; i <= end; i++)
                folded.Add(full[i]);

            prevEnd = end;
        }

        int trailingSkipped = full.Count - 1 - prevEnd;
        if (trailingSkipped > 0)
        {
            folded.Add(new DiffLineItem
            {
                Kind = DiffLineKind.HunkHeader,
                Text = $"··· {trailingSkipped:N0} trailing unchanged line{(trailingSkipped == 1 ? string.Empty : "s")} collapsed ···"
            });
        }

        return folded;
    }

    private static List<(int Start, int End)> ComputeHunkRanges(int count, Func<int, bool> isChange, int contextLines)
    {
        var ranges = new List<(int Start, int End)>();
        for (int i = 0; i < count; i++)
        {
            if (!isChange(i)) continue;
            int start = Math.Max(0, i - contextLines);
            int end = Math.Min(count - 1, i + contextLines);

            if (ranges.Count > 0 && start <= ranges[^1].End + 1)
            {
                ranges[^1] = (ranges[^1].Start, Math.Max(ranges[^1].End, end));
            }
            else
            {
                ranges.Add((start, end));
            }
        }
        return ranges;
    }

    private static string FindFirstLineNumber(List<SideBySideDiffRow> rows, int start, int end, bool isLeft)
    {
        for (int i = start; i <= end; i++)
        {
            var num = isLeft ? rows[i].LeftNumber : rows[i].RightNumber;
            if (!string.IsNullOrEmpty(num))
                return num;
        }
        return "1";
    }

    public static string BuildUnifiedPatchText(string oldLabel, string newLabel, ComputedDiffResult diff)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"--- {oldLabel}");
        sb.AppendLine($"+++ {newLabel}");
        foreach (var line in diff.FoldedUnifiedRows)
        {
            if (line.IsHunkHeader)
            {
                sb.AppendLine(line.Text);
            }
            else
            {
                sb.Append(line.Prefix);
                sb.AppendLine(line.Text);
            }
        }
        return sb.ToString();
    }
}
