using System.Linq;
using PakForge.Views.Models;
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
    public void GameProfile_Clone_DeepCopiesFavorites()
    {
        var original = new GameProfile
        {
            Name = "DBD",
            Favorites =
            [
                new FavoriteEntry { Path = "DeadByDaylight/Content/Audio", IsFolder = true, Alias = "Audio Root" },
                new FavoriteEntry { Path = "DeadByDaylight/Content/Audio/KLR_45.bnk", IsFolder = false }
            ]
        };

        var copy = original.Clone();
        copy.Favorites[0].Alias = "Changed";
        copy.Favorites.Add(new FavoriteEntry { Path = "Extra", IsFolder = true });

        Assert.Equal(2, original.Favorites.Count);
        Assert.Equal("Audio Root", original.Favorites[0].Alias);
        Assert.Equal(3, copy.Favorites.Count);
    }

    [Fact]
    public void FavoriteDisplayItem_ResolvesDisplayNameAliasAndAvailability()
    {
        var fileFav = new FavoriteDisplayItem
        {
            Path = "DeadByDaylight/Content/Audio/KLR_45.bnk",
            IsFolder = false
        };

        Assert.Equal("KLR_45.bnk", fileFav.BaseName);
        Assert.Equal("KLR_45.bnk", fileFav.DisplayName);
        Assert.Equal(".bnk", fileFav.Extension);
        Assert.Equal("#F472B6", fileFav.FileIconColor);
        Assert.Equal(1.0, fileFav.RowOpacity);

        fileFav.Alias = "Killer 45 Bank";
        Assert.Equal("Killer 45 Bank", fileFav.DisplayName);

        fileFav.IsAvailable = false;
        Assert.Equal(0.45, fileFav.RowOpacity);
        Assert.Contains("Not found", fileFav.ToolTipText);
    }

    [Fact]
    public void MainWindowViewModel_Favorites_ToggleRenameMoveRemove_WorksCleanly()
    {
        using var vm = new PakForge.Views.ViewModels.MainWindowViewModel();
        var temp = new GameProfile { Name = "FavTestProfile_" + System.Guid.NewGuid().ToString("N") };
        vm.AddProfile(temp);

        try
        {
            var folder = new FolderNode { Name = "Audio", FullPath = "Game/Content/Audio" };
            var file = new VirtualFileItem
            {
                Path = "Game/Content/Audio/KLR_45.bnk",
                Name = "KLR_45.bnk",
                DirectoryPath = "Game/Content/Audio",
                Extension = ".bnk",
                Size = 1024,
                ArchiveName = "pak0.pak",
                IsEncrypted = false
            };

            Assert.False(vm.HasFavorites);

            vm.ToggleFolderFavorite(folder);
            vm.ToggleFilesFavorite([file]);

            Assert.True(vm.HasFavorites);
            Assert.Equal(2, vm.Favorites.Count);
            Assert.True(vm.IsFolderFavorited(folder));
            Assert.True(vm.IsFileFavorited(file));

            // Rename alias
            vm.RenameFavorite(vm.Favorites[0], "My Audio");
            Assert.Equal("My Audio", vm.Favorites[0].DisplayName);
            Assert.Equal("My Audio", temp.Favorites[0].Alias);

            // Move second item up
            vm.MoveFavorite(vm.Favorites[1], -1);
            Assert.False(vm.Favorites[0].IsFolder);
            Assert.Equal("KLR_45.bnk", vm.Favorites[0].BaseName);

            // Toggle folder off
            vm.ToggleFolderFavorite(folder);
            Assert.Single(vm.Favorites);
            Assert.False(vm.IsFolderFavorited(folder));

            // Remove remaining file favorite
            vm.RemoveFavorite(vm.Favorites[0]);
            Assert.False(vm.HasFavorites);
            Assert.Empty(temp.Favorites);
        }
        finally
        {
            vm.SelectedProfile = temp;
            vm.DeleteSelectedProfileCommand.Execute(null);
        }
    }

    [Theory]
    [InlineData(0, 0, 0f)]
    [InlineData(4, 4, 0f)]
    [InlineData(unchecked((int)0xA0000004), 4, 90f)]
    [InlineData(unchecked((int)0xC0000002), 2, 180f)]
    [InlineData(unchecked((int)0x60000004), 4, 270f)]
    public void DbdProceduralMapService_UnpackPaperTileIndex_DecodesIndexAndRotation(int packed, int expectedIdx, float expectedYaw)
    {
        var (idx, yaw) = DbdProceduralMapService.UnpackPaperTileIndex(packed);
        Assert.Equal(expectedIdx, idx);
        Assert.Equal(expectedYaw, yaw);
    }

    [Fact]
    public void DbdProceduralMapService_MapsTileIndicesAndThemePaths()
    {
        Assert.Equal("Blocker", DbdProceduralMapService.MapBaseTileIndex(0));
        Assert.Equal("Forest", DbdProceduralMapService.MapBaseTileIndex(2));
        Assert.Equal("Building", DbdProceduralMapService.MapBaseTileIndex(3));
        Assert.Equal("Maze", DbdProceduralMapService.MapBaseTileIndex(4));
        Assert.Equal("Landmark", DbdProceduralMapService.MapBaseTileIndex(5));

        Assert.Equal("Straight", DbdProceduralMapService.MapPathTileIndex(0));
        Assert.Equal("Corner", DbdProceduralMapService.MapPathTileIndex(2));
        Assert.Equal("TJunction", DbdProceduralMapService.MapPathTileIndex(4));

        Assert.Equal("Light", DbdProceduralMapService.MapDensityTileIndex(0));
        Assert.Equal("Moderate", DbdProceduralMapService.MapDensityTileIndex(1));
        Assert.Equal("Heavy", DbdProceduralMapService.MapDensityTileIndex(2));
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

    [Fact]
    public void TryDecodeStandaloneImage_DecodesPngAndBmpWithRgbaAndDds()
    {
        using var img = new SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgba32>(4, 3);
        img[0, 0] = new SixLabors.ImageSharp.PixelFormats.Rgba32(255, 64, 32, 200);
        img[3, 2] = new SixLabors.ImageSharp.PixelFormats.Rgba32(10, 20, 30, 255);

        using var pngMs = new System.IO.MemoryStream();
        SixLabors.ImageSharp.ImageExtensions.SaveAsPng(img, pngMs);
        var pngRaw = pngMs.ToArray();

        var decodedPng = UnrealWorkspaceService.TryDecodeStandaloneImage("Splash", ".png", pngRaw, out var pngWarning);
        Assert.Null(pngWarning);
        Assert.NotNull(decodedPng);
        Assert.Equal(4, decodedPng!.Width);
        Assert.Equal(3, decodedPng.Height);
        Assert.Equal("PNG (RGBA8)", decodedPng.PixelFormat);
        Assert.Equal(4 * 3 * 4, decodedPng.RgbaPixels.Length);
        Assert.Equal(255, decodedPng.RgbaPixels[0]);
        Assert.Equal(64, decodedPng.RgbaPixels[1]);
        Assert.Equal(32, decodedPng.RgbaPixels[2]);
        Assert.Equal(200, decodedPng.RgbaPixels[3]);
        Assert.Same(pngRaw, decodedPng.PngBytes);
        Assert.NotNull(decodedPng.DdsBytes);

        using var bmpMs = new System.IO.MemoryStream();
        SixLabors.ImageSharp.ImageExtensions.SaveAsBmp(img, bmpMs);
        var decodedBmp = UnrealWorkspaceService.TryDecodeStandaloneImage("Banner", ".bmp", bmpMs.ToArray(), out var bmpWarning);
        Assert.Null(bmpWarning);
        Assert.NotNull(decodedBmp);
        Assert.Equal(4, decodedBmp!.Width);
        Assert.Equal(3, decodedBmp.Height);
        Assert.True(decodedBmp.PngBytes.Length > 8);

        var bad = UnrealWorkspaceService.TryDecodeStandaloneImage("Broken", ".png", [1, 2, 3, 4], out var badWarning);
        Assert.Null(bad);
        Assert.False(string.IsNullOrEmpty(badWarning));

        var svgBytes = System.Text.Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24'><circle cx='12' cy='12' r='10' fill='#38BDF8'/></svg>");
        var decodedSvg = UnrealWorkspaceService.TryDecodeStandaloneImage("Icon", ".svg", svgBytes, out var svgWarning);
        Assert.Null(svgWarning);
        Assert.NotNull(decodedSvg);
        Assert.Equal(512, decodedSvg!.Width);
        Assert.Equal(512, decodedSvg.Height);
        Assert.True(decodedSvg.PngBytes.Length > 32);
    }

    [Fact]
    public void ExportSettings_AndSettingsStore_RoundTripAndImageEncoders()
    {
        var tempPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"pakforge_settings_{System.Guid.NewGuid():N}.json");
        try
        {
            var store = new SettingsStore(tempPath);
            var settings = new ExportSettings
            {
                TextureFormat = "WebP",
                MeshFormat = "ActorX (.psk)",
                AnimationFormat = "ActorX (.psa)",
                PreserveDirectoryStructure = false,
                OpenFolderAfterExport = true
            };

            store.Save(settings);
            var loaded = store.Load();

            Assert.Equal("WebP", loaded.TextureFormat);
            Assert.Equal(".webp", loaded.GetTextureExtension());
            Assert.Equal("ActorX (.psk)", loaded.MeshFormat);
            Assert.Equal(".psk", loaded.GetMeshExtension());
            Assert.False(loaded.PreserveDirectoryStructure);
            Assert.Equal("Flat", loaded.DirectoryLayoutLabel);
            Assert.True(loaded.OpenFolderAfterExport);

            // Verify PNG, DDS, TGA, WebP encoders produce valid non-empty output
            var rgba = new byte[2 * 2 * 4];
            rgba[0] = 255; rgba[3] = 255;
            foreach (var fmt in ExportSettings.TextureFormats)
            {
                var bytes = UnrealWorkspaceService.EncodeRgbaImage(2, 2, rgba, fmt);
                Assert.True(bytes.Length > 16, $"Expected valid {fmt} output");
            }
        }
        finally
        {
            if (System.IO.File.Exists(tempPath))
                System.IO.File.Delete(tempPath);
        }
    }

    [Fact]
    public void MatchesContentBytes_HandlesUtf8Utf16AndRegex()
    {
        Assert.True(UnrealWorkspaceService.IsTextContentExtension(".ini"));
        Assert.True(UnrealWorkspaceService.IsTextContentExtension(".locres"));
        Assert.False(UnrealWorkspaceService.IsTextContentExtension(".uasset"));

        var iniBytes = System.Text.Encoding.UTF8.GetBytes("[/Script/Game]\nSurvivorSpeed=4.0\n");
        Assert.True(UnrealWorkspaceService.MatchesContentBytes(iniBytes, ".ini", "survivorspeed", null));
        Assert.False(UnrealWorkspaceService.MatchesContentBytes(iniBytes, ".ini", "KillerSpeed", null));

        var regex = new System.Text.RegularExpressions.Regex(@"SurvivorSpeed=\d+\.\d+", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        Assert.True(UnrealWorkspaceService.MatchesContentBytes(iniBytes, ".ini", "SurvivorSpeed", regex));

        // UTF-16LE string inside a binary .locres / .uasset
        var utf16Bytes = System.Text.Encoding.Unicode.GetBytes("Springtrap_Chapter_Title");
        Assert.True(UnrealWorkspaceService.MatchesContentBytes(utf16Bytes, ".locres", "springtrap", null));
        Assert.True(UnrealWorkspaceService.MatchesContentBytes(utf16Bytes, ".uasset", "Chapter_Title", null));
    }

    [Fact]
    public void AudioService_DecodesWavComputesWaveformAndExtractsWwiseBnk()
    {
        // Build a synthetic 0.1s 16-bit mono 44.1kHz sine WAV in memory
        using var wavMs = new System.IO.MemoryStream();
        using (var writer = new NAudio.Wave.WaveFileWriter(wavMs, new NAudio.Wave.WaveFormat(44100, 16, 1)))
        {
            var samples = new short[4410];
            for (int i = 0; i < samples.Length; i++)
                samples[i] = (short)(System.Math.Sin(2 * System.Math.PI * 440 * i / 44100.0) * 16000);
            writer.WriteSamples(samples, 0, samples.Length);
        }
        var wavBytes = wavMs.ToArray();

        var decoded = AudioService.DecodeToWav(wavBytes, "wav", out int sr, out int ch, out double dur, out var peaks, out var err);
        Assert.Null(err);
        Assert.NotNull(decoded);
        Assert.Equal(44100, sr);
        Assert.Equal(1, ch);
        Assert.InRange(dur, 0.08, 0.12);
        Assert.NotEmpty(peaks);

        // Build a synthetic Wwise .bnk containing DIDX + DATA with 2 embedded tracks
        var t1 = new byte[] { 0x52, 0x49, 0x46, 0x46, 0x01, 0x02, 0x03, 0x04 };
        var t2 = new byte[] { 0x52, 0x49, 0x46, 0x46, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0A };
        using var bnkMs = new System.IO.MemoryStream();
        using (var bw = new System.IO.BinaryWriter(bnkMs))
        {
            bw.Write(System.Text.Encoding.ASCII.GetBytes("DIDX"));
            bw.Write((uint)24);
            bw.Write((uint)1001); bw.Write((uint)0); bw.Write((uint)t1.Length);
            bw.Write((uint)2002); bw.Write((uint)t1.Length); bw.Write((uint)t2.Length);

            bw.Write(System.Text.Encoding.ASCII.GetBytes("DATA"));
            bw.Write((uint)(t1.Length + t2.Length));
            bw.Write(t1);
            bw.Write(t2);
        }

        var extracted = AudioService.ExtractWwiseBankTracks(bnkMs.ToArray(), ".bnk");
        Assert.Equal(2, extracted.Count);
        Assert.Equal("1001", extracted[0].Id);
        Assert.Equal(t1, extracted[0].RawBytes);
        Assert.Equal("2002", extracted[1].Id);
        Assert.Equal(t2, extracted[1].RawBytes);
    }

    [Fact]
    public void WwiseEventResolver_ResolvesFnv1HircAndCategories()
    {
        // Standard Wwise FNV-1 hash is case-insensitive
        uint h1 = WwiseEventResolver.ComputeFnv1Hash("AudioEvent_VO_Killer_Laugh");
        uint h2 = WwiseEventResolver.ComputeFnv1Hash("audioevent_vo_killer_laugh");
        Assert.Equal(h1, h2);
        Assert.NotEqual(0u, h1);

        Assert.Equal("VO", WwiseEventResolver.ClassifyCategory("AudioEvent_VO_Killer_Laugh"));
        Assert.Equal("AMB", WwiseEventResolver.ClassifyCategory("AMB_Forest_Wind_Loop"));
        Assert.Equal("MUS", WwiseEventResolver.ClassifyCategory("AudioEvent_Chase_Music_Layer1"));
        Assert.Equal("UI", WwiseEventResolver.ClassifyCategory("AudioEvent_UI_Button_Click"));
        Assert.Equal("SFX", WwiseEventResolver.ClassifyCategory("AudioEvent_Generator_Explode"));

        var lookup = WwiseEventResolver.BuildEventHashLookup(
        [
            "DeadByDaylight/Content/WwiseAudio/Events/AudioEvent_VO_Killer_Laugh.uasset"
        ]);
        Assert.True(lookup.TryGetValue(h1, out var resolvedName));
        Assert.Equal("AudioEvent_VO_Killer_Laugh", resolvedName);

        // Build a minimal HIRC chunk: Event(h1) -> Action(500) -> Sound(600, sourceId=21602706)
        using var ms = new System.IO.MemoryStream();
        using (var bw = new System.IO.BinaryWriter(ms))
        {
            bw.Write(System.Text.Encoding.ASCII.GetBytes("BKHD"));
            bw.Write((uint)8);
            bw.Write((uint)140); // version
            bw.Write((uint)1);   // bankId

            using var hircPayload = new System.IO.MemoryStream();
            using (var hbw = new System.IO.BinaryWriter(hircPayload))
            {
                hbw.Write((uint)3); // 3 HIRC objects

                // 1) Sound (type=2, id=600, pluginId=0, streamType=0, sourceId=21602706, size=100, bits=0)
                hbw.Write((byte)2);
                hbw.Write((uint)18); // 4(id)+4(plugin)+1(stream)+4(src)+4(size)+1(bits)
                hbw.Write((uint)600);
                hbw.Write((uint)0);
                hbw.Write((byte)0);
                hbw.Write((uint)21602706);
                hbw.Write((uint)100);
                hbw.Write((byte)0);

                // 2) Action (type=3, id=500, scope=3, actionType=4(Play), targetId=600)
                hbw.Write((byte)3);
                hbw.Write((uint)10); // 4(id)+1(scope)+1(type)+4(target)
                hbw.Write((uint)500);
                hbw.Write((byte)3);
                hbw.Write((byte)4);
                hbw.Write((uint)600);

                // 3) Event (type=4, id=h1, count=1 (varuint), actionId=500)
                hbw.Write((byte)4);
                hbw.Write((uint)9); // 4(id)+1(varuint count)+4(actionId)
                hbw.Write(h1);
                hbw.Write((byte)1);
                hbw.Write((uint)500);
            }

            var hircBytes = hircPayload.ToArray();
            bw.Write(System.Text.Encoding.ASCII.GetBytes("HIRC"));
            bw.Write((uint)hircBytes.Length);
            bw.Write(hircBytes);
        }

        var map = WwiseEventResolver.MapBankMediaToEvents(ms.ToArray(), lookup);
        Assert.True(map.TryGetValue(21602706u, out var ev));
        Assert.Equal("AudioEvent_VO_Killer_Laugh", ev);
    }

    [Fact]
    public void MainWindowViewModel_CloseInspectorAndLastTab_Clears3DSceneAndAppendMode()
    {
        using var vm = new PakForge.Views.ViewModels.MainWindowViewModel();
        var mesh = new MeshPreviewData
        {
            Name = "SKM_K32_Body015",
            AssetPath = "DeadByDaylight/Content/SKM_K32_Body015.uasset",
            MeshKind = "SkeletalMesh",
            Lods = [],
            Materials = [],
            BoundsMin = System.Numerics.Vector3.Zero,
            BoundsMax = System.Numerics.Vector3.One,
            BoundsCenter = new System.Numerics.Vector3(0.5f),
            BoundsRadius = 1f
        };

        void PopulateScene()
        {
            var entry = new SceneMeshEntry { Mesh = mesh, IsVisible = true };
            vm.SceneMeshes.Add(entry);
            vm.FilteredSceneMeshes.Add(entry);
            vm.SelectedSceneEntry = entry;
            vm.CurrentMeshData = mesh;
            vm.HasMesh = true;
            vm.HasSelectedAsset = true;
            vm.IsMeshAppendMode = true;
            vm.ShowScenePartsPanel = true;
        }

        // 1) Closing via the Inspector header X button
        PopulateScene();
        vm.CloseInspectorCommand.Execute(null);

        Assert.False(vm.HasSelectedAsset);
        Assert.False(vm.HasMesh);
        Assert.False(vm.IsMeshAppendMode);
        Assert.False(vm.ShowScenePartsPanel);
        Assert.Empty(vm.SceneMeshes);
        Assert.Empty(vm.FilteredSceneMeshes);
        Assert.Null(vm.SelectedSceneEntry);
        Assert.Null(vm.CurrentMeshData);
        Assert.False(vm.SuppressNextInspect);

        // 2) Closing the last open tab via its X button
        var file = new VirtualFileItem
        {
            Name = "MI_K32HairB015.uasset",
            Path = "DeadByDaylight/Content/MI_K32HairB015.uasset",
            DirectoryPath = "DeadByDaylight/Content",
            Extension = ".uasset",
            Size = 73800,
            ArchiveName = "pakchunk3532-Windows.utoc",
            IsEncrypted = false
        };
        vm.OpenFileInTab(file, asPreview: true);
        PopulateScene();
        var tab = Assert.Single(vm.InspectorTabs);

        vm.CloseInspectorTabCommand.Execute(tab);

        Assert.Empty(vm.InspectorTabs);
        Assert.False(vm.HasSelectedAsset);
        Assert.False(vm.HasMesh);
        Assert.False(vm.IsMeshAppendMode);
        Assert.False(vm.ShowScenePartsPanel);
        Assert.Empty(vm.SceneMeshes);
        Assert.Empty(vm.FilteredSceneMeshes);
        Assert.Null(vm.SelectedSceneEntry);
        Assert.Null(vm.CurrentMeshData);
    }
}
