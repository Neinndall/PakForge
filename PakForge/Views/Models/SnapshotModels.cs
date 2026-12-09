using System;
using System.Collections.Generic;

namespace PakForge.Views.Models;

public enum FileDeltaStatus
{
    None,
    New,
    Modified,
    Removed
}

public sealed class SnapshotFileEntry
{
    public required string Path { get; init; }
    public required long Size { get; init; }
    public required string ArchiveName { get; init; }
}

public sealed class WorkspaceSnapshot
{
    public string SnapshotId { get; set; } = Guid.NewGuid().ToString("N");
    public string Label { get; set; } = string.Empty;
    public string ProfileName { get; set; } = string.Empty;
    public string EngineVersion { get; set; } = string.Empty;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public int FileCount { get; set; }
    public int CachedJsonCount { get; set; }
    public List<SnapshotFileEntry> Files { get; set; } = [];
    public Dictionary<string, string>? CachedJsonByPath { get; set; }
}

public sealed class PatchDeltaSummary
{
    public required string SnapshotLabel { get; init; }
    public required DateTime SnapshotCreatedUtc { get; init; }
    public int NewCount { get; init; }
    public int ModifiedCount { get; init; }
    public int RemovedCount { get; init; }
    public int UnchangedCount { get; init; }
    public List<VirtualFileItem> RemovedFiles { get; init; } = [];
}
