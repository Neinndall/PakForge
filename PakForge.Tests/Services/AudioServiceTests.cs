using System;
using System.IO;
using PakForge.Services;

namespace PakForge.Tests.Services;

public sealed class AudioServiceTests
{
    [Fact]
    public void FindVgmstreamCliPath_ExtractsEmbeddedBundleToAppData()
    {
        var cliPath = AudioService.FindVgmstreamCliPath();

        Assert.NotNull(cliPath);
        Assert.True(File.Exists(cliPath), $"Expected vgmstream-cli.exe at {cliPath}");

        var expectedAppData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "PakForge", "Tools", "vgmstream", "vgmstream-cli.exe");
        Assert.Equal(expectedAppData, cliPath, ignoreCase: true);

        // Verify companion FFmpeg/codec DLLs and version stamp were also extracted
        var dir = Path.GetDirectoryName(cliPath)!;
        Assert.True(File.Exists(Path.Combine(dir, "avcodec-vgmstream-63.dll")));
        Assert.True(File.Exists(Path.Combine(dir, ".bundle-size")));
    }
}
