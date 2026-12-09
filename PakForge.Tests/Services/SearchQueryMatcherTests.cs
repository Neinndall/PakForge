using PakForge.Views.Models;
using PakForge.Services;

namespace PakForge.Tests.Services;

public sealed class SearchQueryMatcherTests
{
    [Fact]
    public void TryParse_MultiTermAndExclusion_MatchesInAnyOrderAndExcludesNegated()
    {
        var matcher = SearchQueryMatcher.TryParse("tunable k36 -test", useRegex: false, out var error);

        Assert.Null(error);
        Assert.NotNull(matcher);
        Assert.True(matcher!.IsMatch("DeadByDaylight/Content/Data/K36/K36_TunableDB.uasset"));
        Assert.True(matcher.IsMatch("Plugins/DBDCharacters/K36/Data/Tunable.uasset"));
        Assert.False(matcher.IsMatch("DeadByDaylight/Content/Data/K36/K36_Test_TunableDB.uasset"));
        Assert.False(matcher.IsMatch("DeadByDaylight/Content/Data/K35/K35_TunableDB.uasset"));
    }

    [Fact]
    public void TryParse_QuotedPhrase_PreservesSpaces()
    {
        var matcher = SearchQueryMatcher.TryParse("\"coal tower\" -lighting", useRegex: false, out var error);

        Assert.Null(error);
        Assert.NotNull(matcher);
        Assert.True(matcher!.IsMatch("DeadByDaylight/Maps/Coal Tower/Main.umap"));
        Assert.False(matcher.IsMatch("DeadByDaylight/Maps/Coal Tower/Lighting.umap"));
        Assert.False(matcher.IsMatch("DeadByDaylight/Maps/Coal/Tower.umap"));
    }

    [Fact]
    public void TryParse_RegexMode_ValidAndInvalidPatterns()
    {
        var valid = SearchQueryMatcher.TryParse(@"K3\d_.*Tunable\.uasset$", useRegex: true, out var okError);
        Assert.Null(okError);
        Assert.NotNull(valid);
        Assert.True(valid!.IsMatch("DeadByDaylight/Data/K36_PowerTunable.uasset"));
        Assert.False(valid.IsMatch("DeadByDaylight/Data/K20_PowerTunable.uasset"));

        var invalid = SearchQueryMatcher.TryParse("[unclosed", useRegex: true, out var badError);
        Assert.Null(invalid);
        Assert.NotNull(badError);
    }

    [Fact]
    public void TryParse_BlankOrLoneDash_ReturnsNullWithoutError()
    {
        Assert.Null(SearchQueryMatcher.TryParse("   ", false, out var err1));
        Assert.Null(err1);
        Assert.Null(SearchQueryMatcher.TryParse("-", false, out var err2));
        Assert.Null(err2);
    }

    [Fact]
    public void BuildFolderTree_AndAutoExpandSearchTree_SortsUnderSingleChildAndExpandsSmallTree()
    {
        var files = new[]
        {
            MakeFile("DeadByDaylight/Content/Data/Z_Tunable.uasset", "DeadByDaylight/Content/Data"),
            MakeFile("DeadByDaylight/Content/Audio/A_Tunable.uasset", "DeadByDaylight/Content/Audio"),
            MakeFile("DeadByDaylight/Content/Data/Tunables/B_Tunable.uasset", "DeadByDaylight/Content/Data/Tunables")
        };

        var root = UnrealWorkspaceService.BuildFolderTree(files, "Search Results");
        UnrealWorkspaceService.AutoExpandSearchTree(root);

        Assert.Equal("Search Results", root.Name);
        Assert.Equal(3, root.FileCount);
        Assert.True(root.IsExpanded);

        var game = Assert.Single(root.Children);
        Assert.Equal("DeadByDaylight", game.Name);
        Assert.True(game.IsExpanded);

        var content = Assert.Single(game.Children);
        Assert.Equal("Content", content.Name);
        Assert.True(content.IsExpanded);

        // Verify alphabetical sorting even beneath single-child ancestors
        Assert.Equal(2, content.Children.Count);
        Assert.Equal("Audio", content.Children[0].Name);
        Assert.Equal("Data", content.Children[1].Name);
        Assert.Equal(2, content.Children[1].FileCount);
        Assert.True(content.Children[1].IsExpanded);
    }

    private static VirtualFileItem MakeFile(string path, string dir) => new()
    {
        Path = path,
        Name = System.IO.Path.GetFileName(path),
        DirectoryPath = dir,
        Extension = System.IO.Path.GetExtension(path),
        Size = 1024,
        ArchiveName = "pakchunk0-Windows.pak",
        IsEncrypted = false
    };
}
