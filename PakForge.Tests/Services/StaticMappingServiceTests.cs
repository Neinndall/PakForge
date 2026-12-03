using System;
using System.IO;
using CUE4Parse.MappingsProvider.Usmap;
using PakForge.Services;
using Xunit;

namespace PakForge.Tests.Services;

public class StaticMappingServiceTests
{
    [Fact]
    public void BuildOutputFileName_FormatsVersionGameDateAndCompression()
    {
        var name = StaticMappingService.BuildOutputFileName(
            major: 5,
            minor: 4,
            gameDisplayName: "Dead By Daylight",
            executablePath: @"C:\Games\DBD\DeadByDaylight-Win64-Shipping.exe",
            compression: EUsmapCompressionMethod.ZStandard,
            date: new DateTime(2026, 12, 3));

        Assert.Equal("504_Dead_By_Daylight_03-12-2026_ZStandard.usmap", name);
    }

    [Fact]
    public void BuildOutputFileName_OmitsSuffixWhenCompressionIsNone_AndFallsBackToExeName()
    {
        var name = StaticMappingService.BuildOutputFileName(
            major: 4,
            minor: 27,
            gameDisplayName: "Unknown",
            executablePath: @"C:\Games\MyGame\MyGame-Win64-Shipping.exe",
            compression: EUsmapCompressionMethod.None,
            date: new DateTime(2026, 12, 3));

        Assert.Equal("427_MyGame-Win64-Shipping_03-12-2026.usmap", name);
    }

    [Fact]
    public void TryFindShippingExe_FindsExecutableWalkingUpFromPaksFolder()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"PakForge_UsmapTest_{Guid.NewGuid():N}");
        try
        {
            string paksDir = Path.Combine(tempRoot, "MyGame", "Content", "Paks");
            string binDir = Path.Combine(tempRoot, "MyGame", "Binaries", "Win64");
            Directory.CreateDirectory(paksDir);
            Directory.CreateDirectory(binDir);

            string expectedExe = Path.Combine(binDir, "MyGame-Win64-Shipping.exe");
            File.WriteAllBytes(expectedExe, [0x4D, 0x5A]);

            string? found = StaticMappingService.TryFindShippingExe(paksDir);
            Assert.Equal(expectedExe, found);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void TryFindShippingExe_ReturnsNullForMissingDirectory()
    {
        Assert.Null(StaticMappingService.TryFindShippingExe(Path.Combine(Path.GetTempPath(), $"NonExistent_{Guid.NewGuid():N}")));
    }

    [Fact]
    public void IsAvailable_ReturnsTrueOnWindowsWithBundledNatives()
    {
        if (OperatingSystem.IsWindows())
            Assert.True(StaticMappingService.IsAvailable());
    }
}
