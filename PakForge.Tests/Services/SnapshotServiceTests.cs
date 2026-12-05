using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PakForge.Views.Models;
using PakForge.Services;
using Xunit;

namespace PakForge.Tests.Services;

public sealed class SnapshotServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly SnapshotService _service = new();

    public SnapshotServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "PakForgeTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void SaveAndLoadQuickSnapshot_RoundTripsAllEntries()
    {
        var profile = new GameProfile { Name = "DeadByDaylight", EngineVersion = "GAME_UE5_4" };
        var files = new List<VirtualFileItem>
        {
            MakeFile("DeadByDaylight/Content/Perks/SprintBurst.uasset", 4096, "pakchunk0.pak"),
            MakeFile("DeadByDaylight/Content/Localization/Game/en/Game.locres", 250000, "pakchunk1.utoc")
        };

        var snapPath = Path.Combine(_tempDir, "quick.pfsnap");
        _service.SaveSnapshot(profile, files, snapPath);

        Assert.True(File.Exists(snapPath));
        var loaded = _service.LoadSnapshot(snapPath);

        Assert.Equal("DeadByDaylight", loaded.ProfileName);
        Assert.Equal("GAME_UE5_4", loaded.EngineVersion);
        Assert.Equal(2, loaded.FileCount);
        Assert.Equal(2, loaded.Files.Count);
        Assert.Null(loaded.CachedJsonByPath);
    }

    [Fact]
    public void SaveAndLoadSmartSnapshot_PreservesCachedJson()
    {
        var profile = new GameProfile { Name = "DBD", EngineVersion = "GAME_UE5_4" };
        var files = new List<VirtualFileItem>
        {
            MakeFile("DBD/Content/Data/Perks.uasset", 1024, "pakchunk0.pak")
        };
        var cached = new Dictionary<string, string>
        {
            ["DBD/Content/Data/Perks.uasset"] = "{\"Speed\": 1.5}"
        };

        var snapPath = Path.Combine(_tempDir, "smart.pfsnap");
        _service.SaveSnapshot(profile, files, snapPath, cached);

        var loaded = _service.LoadSnapshot(snapPath);
        Assert.NotNull(loaded.CachedJsonByPath);
        Assert.Equal("{\"Speed\": 1.5}", loaded.CachedJsonByPath!["DBD/Content/Data/Perks.uasset"]);
        Assert.Contains("Smart: 1 JSONs", loaded.Label);
    }

    [Fact]
    public void ApplyDelta_ClassifiesNewModifiedRemovedAndUnchangedAccurately()
    {
        var baseline = new WorkspaceSnapshot
        {
            Label = "v1.0",
            Files =
            [
                new SnapshotFileEntry { Path = "Game/Unchanged.uasset", Size = 100, ArchiveName = "pak0.pak" },
                new SnapshotFileEntry { Path = "Game/ModSize.uasset", Size = 200, ArchiveName = "pak0.pak" },
                new SnapshotFileEntry { Path = "Game/ModArchive.uasset", Size = 300, ArchiveName = "pak0.pak" },
                new SnapshotFileEntry { Path = "Game/Removed.uasset", Size = 400, ArchiveName = "pak0.pak" }
            ]
        };

        var current = new List<VirtualFileItem>
        {
            MakeFile("Game/Unchanged.uasset", 100, "pak0.pak"),
            MakeFile("Game/ModSize.uasset", 250, "pak0.pak"),
            MakeFile("Game/ModArchive.uasset", 300, "pak1_p.pak"),
            MakeFile("Game/BrandNew.uasset", 500, "pak1_p.pak")
        };

        var summary = _service.ApplyDelta(baseline, current);

        Assert.Equal(1, summary.NewCount);
        Assert.Equal(2, summary.ModifiedCount);
        Assert.Equal(1, summary.RemovedCount);
        Assert.Equal(1, summary.UnchangedCount);

        Assert.Equal(FileDeltaStatus.None, current[0].DeltaStatus);
        Assert.Equal(FileDeltaStatus.Modified, current[1].DeltaStatus);
        Assert.Equal(200, current[1].PreviousSize);
        Assert.Equal(FileDeltaStatus.Modified, current[2].DeltaStatus);
        Assert.Equal(FileDeltaStatus.New, current[3].DeltaStatus);

        Assert.Single(summary.RemovedFiles);
        Assert.Equal("Game/Removed.uasset", summary.RemovedFiles[0].Path);
        Assert.Equal(FileDeltaStatus.Removed, summary.RemovedFiles[0].DeltaStatus);

        // Verify ExportDeltaReport & ClearDelta
        var reportPath = Path.Combine(_tempDir, "delta.txt");
        SnapshotService.ExportDeltaReport(reportPath, summary, current);
        var reportText = File.ReadAllText(reportPath);
        Assert.Contains("+ Game/BrandNew.uasset", reportText);
        Assert.Contains("~ Game/ModSize.uasset", reportText);
        Assert.Contains("- Game/Removed.uasset", reportText);

        SnapshotService.ClearDelta(current);
        Assert.All(current, f => Assert.Equal(FileDeltaStatus.None, f.DeltaStatus));
    }

    [Fact]
    public void SaveStreamingSmartSnapshot_RoundTrip_LoadsManifestAndReadsAnyJsonOnDemand()
    {
        var profile = new GameProfile { Name = "DeadByDaylight", EngineVersion = "GAME_DeadByDaylight" };
        var files = new List<VirtualFileItem>
        {
            MakeFile("DeadByDaylight/Content/Blueprints/Snowman/SnowmanTunableDB.uasset", 4200, "pakchunk15-Windows.utoc"),
            MakeFile("DeadByDaylight/Content/Localization/DeadByDaylight/es/DeadByDaylight.locres", 10760000, "pakchunk4-Windows.pak"),
            MakeFile("DeadByDaylight/Config/DefaultGameplayTags.ini", 464000, "pakchunk4-Windows.pak")
        };

        var snapPath = Path.Combine(_tempDir, "full_smart.pfsnap");
        var (savedPath, cachedCount) = _service.SaveStreamingSmartSnapshot(
            profile,
            files,
            files,
            f => $"{{\"Asset\":\"{f.Name}\",\"Size\":{f.Size}}}",
            snapPath);

        Assert.Equal(snapPath, savedPath);
        Assert.Equal(3, cachedCount);
        Assert.True(SnapshotService.IsArchiveSnapshot(savedPath));

        var loaded = _service.LoadSnapshot(savedPath);
        Assert.Equal(3, loaded.FileCount);
        Assert.Equal(3, loaded.CachedJsonCount);
        Assert.Null(loaded.CachedJsonByPath); // On-demand ZIP: zero RAM dictionary bloat

        Assert.True(SnapshotService.TryReadCachedJsonFromArchive(savedPath, "DeadByDaylight/Content/Blueprints/Snowman/SnowmanTunableDB.uasset", out var snowmanJson));
        Assert.Contains("SnowmanTunableDB.uasset", snowmanJson);

        Assert.True(SnapshotService.TryReadCachedJsonFromArchive(savedPath, "deadbydaylight/content/localization/deadbydaylight/es/deadbydaylight.locres", out var locresJson));
        Assert.Contains("DeadByDaylight.locres", locresJson);

        Assert.False(SnapshotService.TryReadCachedJsonFromArchive(savedPath, "NonExistent/File.uasset", out _));
    }

    private static VirtualFileItem MakeFile(string path, long size, string archive)
    {
        var slash = path.LastIndexOf('/');
        var name = slash >= 0 ? path[(slash + 1)..] : path;
        var dir = slash >= 0 ? path[..slash] : string.Empty;
        return new VirtualFileItem
        {
            Path = path,
            Name = name,
            DirectoryPath = dir,
            Extension = Path.GetExtension(name),
            Size = size,
            ArchiveName = archive,
            IsEncrypted = false
        };
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }
}
