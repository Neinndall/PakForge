using System.Collections.Generic;
using System.Linq;
using PakForge.Views.Models;
using PakForge.Services;
using Xunit;

namespace PakForge.Tests.Services;

public sealed class SimpleDiffServiceTests
{
    private readonly SimpleDiffService _diff = new();

    [Fact]
    public void ComputeSideBySideDiff_IdenticalText_HasZeroChanges()
    {
        const string json = "{\n  \"Damage\": 40,\n  \"Cooldown\": 12\n}";
        var (rows, added, removed) = _diff.ComputeSideBySideDiff(json, json);

        Assert.Equal(0, added);
        Assert.Equal(0, removed);
        Assert.Equal(4, rows.Count);
        Assert.All(rows, r => Assert.Equal(r.LeftText, r.RightText));
    }

    [Fact]
    public void ComputeSideBySideDiff_ModifiedAndAddedLines_ReportsAccurateCounts()
    {
        const string oldJson = "{\n  \"Speed\": 4.4,\n  \"LegacyFlag\": true\n}";
        const string newJson = "{\n  \"Speed\": 4.6,\n  \"NewPerkTier\": 3\n}";

        var (rows, added, removed) = _diff.ComputeSideBySideDiff(oldJson, newJson);

        Assert.True(added >= 2);
        Assert.True(removed >= 2);
        Assert.Contains(rows, r => r.LeftText.Contains("4.4") && r.RightText.Contains("4.6"));
        Assert.Contains(rows, r => r.RightText.Contains("NewPerkTier"));
    }

    [Fact]
    public void ComputeSideBySideDiff_BrandNewAsset_MarksAllRightLinesInserted()
    {
        const string newJson = "{\n  \"Item\": \"Medkit\"\n}";
        var (rows, added, removed) = _diff.ComputeSideBySideDiff(string.Empty, newJson);

        Assert.Equal(3, added);
        Assert.Equal(0, removed);
        Assert.Equal(3, rows.Count);
        Assert.All(rows, r => Assert.Equal("#0F2F23", r.RightBackground));
    }

    [Fact]
    public void ComputeDiff_LargeFileWithSingleChange_FoldsUnchangedContextIntoHunks()
    {
        var oldLines = Enumerable.Range(1, 50).Select(i => $"Line_{i}=Value_{i}").ToList();
        var newLines = new List<string>(oldLines)
        {
            [24] = "Line_25=Updated_Value"
        };

        var result = _diff.ComputeDiff(string.Join("\n", oldLines), string.Join("\n", newLines), contextLines: 3);

        Assert.Equal(50, result.TotalLines);
        Assert.Equal(1, result.Modified);
        Assert.Equal(0, result.Added);
        Assert.Equal(0, result.Removed);
        Assert.Equal(1, result.ChangeHunkCount);

        // Folded view should be much smaller than 50 lines: 1 hunk header + 7 lines (3 before, 1 changed, 3 after) + 1 trailing collapsed marker = 9
        Assert.Equal(9, result.FoldedSideBySideRows.Count);
        Assert.True(result.FoldedSideBySideRows[0].IsHunkHeader);
        Assert.Contains("collapsed", result.FoldedSideBySideRows[0].HunkHeaderText);
        Assert.Contains(result.FoldedUnifiedRows, r => r.Kind == DiffLineKind.Removed && r.Prefix == "-");
        Assert.Contains(result.FoldedUnifiedRows, r => r.Kind == DiffLineKind.Added && r.Prefix == "+");

        var patch = SimpleDiffService.BuildUnifiedPatchText("OLD.ini", "NEW.ini", result);
        Assert.Contains("--- OLD.ini", patch);
        Assert.Contains("+++ NEW.ini", patch);
        Assert.Contains("-Line_25=Value_25", patch);
        Assert.Contains("+Line_25=Updated_Value", patch);
    }

    [Fact]
    public void BuildFolderTree_FilteredSubset_PrunesUnmatchedFoldersAndComputesExactCounts()
    {
        var subset = new List<VirtualFileItem>
        {
            new() { Path = "DeadByDaylight/Config/DefaultGameplayTags.ini", Name = "DefaultGameplayTags.ini", DirectoryPath = "DeadByDaylight/Config", Extension = ".ini", Size = 1024, ArchiveName = "pakchunk0.pak", IsEncrypted = false, DeltaStatus = FileDeltaStatus.Modified },
            new() { Path = "DeadByDaylight/Content/UI/Icons/Perk.uasset", Name = "Perk.uasset", DirectoryPath = "DeadByDaylight/Content/UI/Icons", Extension = ".uasset", Size = 2048, ArchiveName = "pakchunk0.pak", IsEncrypted = false, DeltaStatus = FileDeltaStatus.New }
        };

        var root = UnrealWorkspaceService.BuildFolderTree(subset, "New + Modified");

        Assert.Equal("New + Modified", root.Name);
        Assert.Equal(2, root.FileCount);
        Assert.Single(root.Children);
        Assert.Equal("DeadByDaylight", root.Children[0].Name);
        Assert.Equal(2, root.Children[0].FileCount);
        Assert.Equal(2, root.Children[0].Children.Count); // Config and Content only
    }

    [Fact]
    public void ComputeDiff_ModifiedLine_ProducesInlineWordDiffSegmentsAndDynamicContextFolding()
    {
        const string oldText = "Header=1\n+ExcludeTest=(Map=\"\",Test=\"Perks.K00_OldPerk\")\nFooter=1";
        const string newText = "Header=1\n+ExcludeTest=(Map=\"\",Test=\"Perks.K00_Insidious\")\nFooter=1";

        var result = _diff.ComputeDiff(oldText, newText, contextLines: 3);
        var modRow = Assert.Single(result.FullSideBySideRows, r => r.IsModified);

        Assert.NotNull(modRow.LeftSegments);
        Assert.NotNull(modRow.RightSegments);
        Assert.Contains(modRow.LeftSegments!, s => s.IsHighlighted && s.Text.Contains("K00_OldPerk"));
        Assert.Contains(modRow.RightSegments!, s => s.IsHighlighted && s.Text.Contains("K00_Insidious"));

        var (zeroCtxRows, hunks) = SimpleDiffService.BuildFoldedSideBySide(result.FullSideBySideRows, contextLines: 0);
        Assert.Equal(1, hunks);
        Assert.Single(zeroCtxRows, r => !r.IsHunkHeader);
    }
}
