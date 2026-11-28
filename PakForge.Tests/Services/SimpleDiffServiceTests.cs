using System.Linq;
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
}
