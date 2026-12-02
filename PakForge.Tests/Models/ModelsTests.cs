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
}
