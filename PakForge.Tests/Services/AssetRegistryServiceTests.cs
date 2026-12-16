using PakForge.Services;
using PakForge.Views.Models;
using Xunit;

namespace PakForge.Tests.Services;

public class AssetRegistryServiceTests
{
    [Theory]
    [InlineData("AssetRegistry.bin", true)]
    [InlineData("GameFeature_AssetRegistry.bin", true)]
    [InlineData("assetregistry.BIN", true)]
    [InlineData("OtherData.bin", false)]
    [InlineData("AssetRegistry.uasset", false)]
    [InlineData("", false)]
    public void IsAssetRegistryFile_MatchesExpectedNames(string fileName, bool expected)
    {
        Assert.Equal(expected, AssetRegistryService.IsAssetRegistryFile(fileName));
    }

    [Theory]
    [InlineData("/Script/Engine.Texture2D", "Texture2D")]
    [InlineData("Texture2D", "Texture2D")]
    [InlineData("/Script/AkAudio.AkAudioEvent", "AkAudioEvent")]
    [InlineData("  StaticMesh  ", "StaticMesh")]
    [InlineData("", "")]
    public void NormalizeClassName_StripsScriptPrefix(string raw, string expected)
    {
        Assert.Equal(expected, AssetRegistryService.NormalizeClassName(raw));
    }

    [Theory]
    [InlineData("TFT/Content/UI/Icons/T_Icon.uasset", "/Game/UI/Icons/T_Icon")]
    [InlineData("Engine/Content/EngineMaterials/DefaultMaterial.uasset", "/Engine/EngineMaterials/DefaultMaterial")]
    [InlineData("TFT/Plugins/GameFeatures/Arena_Base/Content/Textures/T_Floor.uasset", "/Arena_Base/Textures/T_Floor")]
    [InlineData("DeadByDaylight/Plugins/Runtime/BHVR/Content/Maps/Map01.umap", "/BHVR/Maps/Map01")]
    [InlineData("Engine/Plugins/FX/Niagara/Content/DefaultRibbon.uasset", "/Niagara/DefaultRibbon")]
    public void ConvertVfsPathToPackagePath_HandlesGameEngineAndPlugins(string vfsPath, string expected)
    {
        Assert.Equal(expected, AssetRegistryService.ConvertVfsPathToPackagePath(vfsPath));
    }

    [Fact]
    public void VirtualFileItem_WithAssetClass_UpdatesBadgeColorAndCategory()
    {
        var texAsset = new VirtualFileItem
        {
            Path = "TFT/Content/UI/T_Portrait.uasset",
            Name = "T_Portrait.uasset",
            DirectoryPath = "TFT/Content/UI",
            Extension = ".uasset",
            Size = 4096,
            ArchiveName = "pakchunk0.pak",
            IsEncrypted = false,
            AssetClass = "Texture2D"
        };

        Assert.Equal("TEX2D", texAsset.KindBadge);
        Assert.Equal("#2DD4BF", texAsset.IconColor);
        Assert.Equal("Texture2D", texAsset.TypeToolTip);
        Assert.True(texAsset.MatchesCategory(AssetFilterCategory.Images));
        Assert.True(texAsset.MatchesCategory(AssetFilterCategory.All));
        Assert.False(texAsset.MatchesCategory(AssetFilterCategory.Audio));
        Assert.False(texAsset.MatchesCategory(AssetFilterCategory.Meshes));
    }

    [Fact]
    public void VirtualFileItem_CategoryMatching_CoversLooseAndCookedAssets()
    {
        var loosePng = new VirtualFileItem
        {
            Path = "Game/Content/Splash/Logo.png",
            Name = "Logo.png",
            DirectoryPath = "Game/Content/Splash",
            Extension = ".png",
            Size = 1024,
            ArchiveName = "pak0.pak",
            IsEncrypted = false
        };

        var cookedMesh = new VirtualFileItem
        {
            Path = "Game/Content/Chars/SM_Hero.uasset",
            Name = "SM_Hero.uasset",
            DirectoryPath = "Game/Content/Chars",
            Extension = ".uasset",
            Size = 8192,
            ArchiveName = "pak0.pak",
            IsEncrypted = false,
            AssetClass = "StaticMesh"
        };

        var cookedAudio = new VirtualFileItem
        {
            Path = "Game/Content/Audio/SFX_Hit.uasset",
            Name = "SFX_Hit.uasset",
            DirectoryPath = "Game/Content/Audio",
            Extension = ".uasset",
            Size = 2048,
            ArchiveName = "pak0.pak",
            IsEncrypted = false,
            AssetClass = "AkAudioEvent"
        };

        var cookedTable = new VirtualFileItem
        {
            Path = "Game/Content/Data/DT_Items.uasset",
            Name = "DT_Items.uasset",
            DirectoryPath = "Game/Content/Data",
            Extension = ".uasset",
            Size = 2048,
            ArchiveName = "pak0.pak",
            IsEncrypted = false,
            AssetClass = "DataTable"
        };

        Assert.True(loosePng.MatchesCategory(AssetFilterCategory.Images));
        Assert.True(cookedMesh.MatchesCategory(AssetFilterCategory.Meshes));
        Assert.Equal("MESH", cookedMesh.KindBadge);
        Assert.True(cookedAudio.MatchesCategory(AssetFilterCategory.Audio));
        Assert.Equal("AUDIO", cookedAudio.KindBadge);
        Assert.True(cookedTable.MatchesCategory(AssetFilterCategory.Data));
        Assert.Equal("TABLE", cookedTable.KindBadge);
    }
}
