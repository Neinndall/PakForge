using System.Linq;
using PakForge.Models;
using PakForge.Services;
using Xunit;

namespace PakForge.Tests.Models;

public sealed class ModelsTests
{
    [Theory]
    [InlineData(512, "512 B")]
    [InlineData(1024, "1 KB")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(1048576, "1 MB")]
    public void FormatBytes_ReturnsHumanReadableUnits(long bytes, string expected)
    {
        Assert.Equal(expected, VirtualFileItem.FormatBytes(bytes));
    }

    [Theory]
    [InlineData(".uasset", "UASSET", "#38BDF8")]
    [InlineData(".umap", "UMAP", "#34D399")]
    [InlineData(".locres", "LOCRES", "#C084FC")]
    [InlineData(".ini", "INI", "#FBBF24")]
    [InlineData(".wem", "AUDIO", "#F472B6")]
    public void VirtualFileItem_AssignsExpectedBadgesAndColors(string ext, string badge, string color)
    {
        var item = new VirtualFileItem
        {
            Path = $"Game/Test{ext}",
            Name = $"Test{ext}",
            DirectoryPath = "Game",
            Extension = ext,
            Size = 100,
            ArchiveName = "pak0.pak",
            IsEncrypted = false
        };

        Assert.Equal(badge, item.KindBadge);
        Assert.Equal(color, item.IconColor);
    }

    [Fact]
    public void GameProfile_Clone_DeepCopiesDynamicAesKeys()
    {
        var original = new GameProfile
        {
            Name = "UE5 Game",
            EngineVersion = "GAME_UE5_4",
            DynamicAesKeys = [new AesKeyEntry { Guid = "ABC", Key = "0x123" }]
        };

        var copy = original.Clone();
        copy.DynamicAesKeys[0].Key = "0x999";

        Assert.Equal("0x123", original.DynamicAesKeys[0].Key);
        Assert.Equal("0x999", copy.DynamicAesKeys[0].Key);
    }

    [Fact]
    public void UnrealWorkspaceService_ReturnsEngineVersionsWithUE5First()
    {
        var versions = UnrealWorkspaceService.GetAvailableEngineVersions();
        Assert.NotEmpty(versions);
        Assert.Contains("GAME_UE5_4", versions);
        Assert.StartsWith("GAME_UE5", versions.First());
    }

    [Fact]
    public void MainWindowViewModel_ProfileAddAndDelete_UpdatesSelection()
    {
        using var vm = new PakForge.Views.ViewModels.MainWindowViewModel();
        var initialCount = vm.Profiles.Count;
        var temp = new GameProfile { Name = "TempTestProfile_" + System.Guid.NewGuid().ToString("N") };

        vm.AddProfile(temp);
        Assert.Equal(initialCount + 1, vm.Profiles.Count);
        Assert.True(vm.HasSelectedProfile);
        Assert.Equal(temp.Id, vm.SelectedProfile?.Id);

        vm.DeleteSelectedProfileCommand.Execute(null);
        Assert.Equal(initialCount, vm.Profiles.Count);
        Assert.DoesNotContain(vm.Profiles, p => p.Id == temp.Id);
    }

    [Theory]
    [InlineData("Config", false, "Config")]
    [InlineData("Audio", false, "Audio")]
    [InlineData("Blueprints", false, "Blueprints")]
    [InlineData("Localization", false, "Localization")]
    [InlineData("Materials", false, "Materials")]
    [InlineData("Movies", false, "Movies")]
    [InlineData("Meshes", false, "Meshes")]
    [InlineData("Textures", false, "Textures")]
    [InlineData("Characters", false, "Characters")]
    [InlineData("RandomFolder", false, "Folder")]
    [InlineData("All Files", true, "Root")]
    public void IconCatalog_ClassifiesSemanticFolderKinds(string name, bool isRoot, string expectedKind)
    {
        Assert.Equal(expectedKind, IconCatalog.ClassifyFolderKind(name, isRoot));
    }
}
