using System.Collections.Generic;
using DiffPlex;
using DiffPlex.DiffBuilder;
using DiffPlex.DiffBuilder.Model;
using PakForge.Models;

namespace PakForge.Services;

public sealed class SimpleDiffService
{
    private readonly SideBySideDiffBuilder _sideBySideBuilder = new(new Differ());

    public (List<SideBySideDiffRow> Rows, int Added, int Removed) ComputeSideBySideDiff(string leftText, string rightText)
    {
        var model = _sideBySideBuilder.BuildDiffModel(leftText ?? string.Empty, rightText ?? string.Empty, ignoreWhitespace: false);
        int count = model.OldText.Lines.Count;
        var rows = new List<SideBySideDiffRow>(count);
        int added = 0, removed = 0;

        for (int i = 0; i < count; i++)
        {
            var oldLine = model.OldText.Lines[i];
            var newLine = i < model.NewText.Lines.Count ? model.NewText.Lines[i] : new DiffPiece();

            if (oldLine.Type is ChangeType.Deleted or ChangeType.Modified) removed++;
            if (newLine.Type is ChangeType.Inserted or ChangeType.Modified) added++;

            rows.Add(new SideBySideDiffRow
            {
                LeftNumber = oldLine.Position?.ToString() ?? string.Empty,
                LeftText = oldLine.Text ?? string.Empty,
                LeftBackground = oldLine.Type switch
                {
                    ChangeType.Deleted => "#3B151D",
                    ChangeType.Modified => "#3B2810",
                    ChangeType.Imaginary => "#0B0F17",
                    _ => "Transparent"
                },
                LeftForeground = oldLine.Type switch
                {
                    ChangeType.Deleted => "#FCA5A5",
                    ChangeType.Modified => "#FDE68A",
                    ChangeType.Imaginary => "#334155",
                    _ => "#CBD5E1"
                },

                RightNumber = newLine.Position?.ToString() ?? string.Empty,
                RightText = newLine.Text ?? string.Empty,
                RightBackground = newLine.Type switch
                {
                    ChangeType.Inserted => "#0F2F23",
                    ChangeType.Modified => "#12322A",
                    ChangeType.Imaginary => "#0B0F17",
                    _ => "Transparent"
                },
                RightForeground = newLine.Type switch
                {
                    ChangeType.Inserted => "#6EE7B7",
                    ChangeType.Modified => "#A7F3D0",
                    ChangeType.Imaginary => "#334155",
                    _ => "#CBD5E1"
                }
            });
        }

        return (rows, added, removed);
    }
}
