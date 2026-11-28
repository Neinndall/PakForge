using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using PakForge.Models;

namespace PakForge.Services;

public sealed class SnapshotService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false
    };

    public string SnapshotsDirectory { get; }

    public SnapshotService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        SnapshotsDirectory = Path.Combine(appData, "PakForge", "Snapshots");
        Directory.CreateDirectory(SnapshotsDirectory);
    }

    public string SaveSnapshot(
        GameProfile profile,
        IReadOnlyList<VirtualFileItem> files,
        string? customFilePath = null,
        Dictionary<string, string>? cachedJsonByPath = null)
    {
        var now = DateTime.UtcNow;
        var label = cachedJsonByPath is { Count: > 0 }
            ? $"{profile.Name} [Smart: {cachedJsonByPath.Count:N0} JSONs] ({now.ToLocalTime():yyyy-MM-dd HH:mm})"
            : $"{profile.Name} ({now.ToLocalTime():yyyy-MM-dd HH:mm})";

        var snapshot = new WorkspaceSnapshot
        {
            Label = label,
            ProfileName = profile.Name,
            EngineVersion = profile.EngineVersion,
            CreatedUtc = now,
            FileCount = files.Count,
            Files = files.Select(f => new SnapshotFileEntry
            {
                Path = f.Path,
                Size = f.Size,
                ArchiveName = f.ArchiveName
            }).ToList(),
            CachedJsonByPath = cachedJsonByPath
        };

        var safeName = string.Concat(profile.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var path = string.IsNullOrWhiteSpace(customFilePath)
            ? Path.Combine(SnapshotsDirectory, $"{safeName}_{now:yyyyMMdd_HHmmss}.pfsnap")
            : customFilePath;

        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        using var fs = File.Create(path);
        using var gz = new GZipStream(fs, CompressionLevel.Fastest);
        JsonSerializer.Serialize(gz, snapshot, JsonOptions);

        return path;
    }

    public WorkspaceSnapshot LoadSnapshot(string filePath)
    {
        using var fs = File.OpenRead(filePath);
        using var gz = new GZipStream(fs, CompressionMode.Decompress);
        return JsonSerializer.Deserialize<WorkspaceSnapshot>(gz, JsonOptions)
               ?? throw new InvalidDataException("Snapshot file is empty or corrupted.");
    }

    public List<string> ListSavedSnapshotPaths()
    {
        if (!Directory.Exists(SnapshotsDirectory)) return [];
        return Directory.GetFiles(SnapshotsDirectory, "*.pfsnap")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .ToList();
    }

    public PatchDeltaSummary ApplyDelta(WorkspaceSnapshot snapshot, List<VirtualFileItem> currentFiles)
    {
        var oldMap = new Dictionary<string, SnapshotFileEntry>(snapshot.Files.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var entry in snapshot.Files)
            oldMap[entry.Path] = entry;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int newCount = 0, modCount = 0, unchangedCount = 0;

        foreach (var f in currentFiles)
        {
            seen.Add(f.Path);
            if (!oldMap.TryGetValue(f.Path, out var prev))
            {
                f.DeltaStatus = FileDeltaStatus.New;
                f.PreviousSize = null;
                newCount++;
            }
            else if (prev.Size != f.Size || !string.Equals(prev.ArchiveName, f.ArchiveName, StringComparison.OrdinalIgnoreCase))
            {
                f.DeltaStatus = FileDeltaStatus.Modified;
                f.PreviousSize = prev.Size;
                modCount++;
            }
            else
            {
                f.DeltaStatus = FileDeltaStatus.None;
                f.PreviousSize = prev.Size;
                unchangedCount++;
            }
        }

        var removed = new List<VirtualFileItem>();
        foreach (var entry in snapshot.Files)
        {
            if (seen.Contains(entry.Path)) continue;
            var normPath = entry.Path.Replace('\\', '/');
            var lastSlash = normPath.LastIndexOf('/');
            var dirPath = lastSlash >= 0 ? normPath[..lastSlash] : string.Empty;
            var fileName = lastSlash >= 0 ? normPath[(lastSlash + 1)..] : normPath;

            removed.Add(new VirtualFileItem
            {
                Path = normPath,
                Name = fileName,
                DirectoryPath = dirPath,
                Extension = Path.GetExtension(fileName),
                Size = entry.Size,
                ArchiveName = entry.ArchiveName,
                IsEncrypted = false,
                DeltaStatus = FileDeltaStatus.Removed,
                PreviousSize = entry.Size
            });
        }

        removed.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path));

        return new PatchDeltaSummary
        {
            SnapshotLabel = snapshot.Label,
            SnapshotCreatedUtc = snapshot.CreatedUtc,
            NewCount = newCount,
            ModifiedCount = modCount,
            RemovedCount = removed.Count,
            UnchangedCount = unchangedCount,
            RemovedFiles = removed
        };
    }

    public static void ClearDelta(List<VirtualFileItem> currentFiles)
    {
        foreach (var f in currentFiles)
        {
            f.DeltaStatus = FileDeltaStatus.None;
            f.PreviousSize = null;
        }
    }

    public static void ExportDeltaReport(string filePath, PatchDeltaSummary summary, IEnumerable<VirtualFileItem> currentFiles)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# PakForge Patch Delta Report");
        sb.AppendLine($"Baseline Snapshot: {summary.SnapshotLabel} ({summary.SnapshotCreatedUtc:u})");
        sb.AppendLine($"Summary: +{summary.NewCount:N0} New | ~{summary.ModifiedCount:N0} Modified | -{summary.RemovedCount:N0} Removed | {summary.UnchangedCount:N0} Unchanged");
        sb.AppendLine();

        sb.AppendLine("## NEW FILES");
        foreach (var f in currentFiles.Where(x => x.DeltaStatus == FileDeltaStatus.New))
            sb.AppendLine($"+ {f.Path} ({f.SizeFormatted}) [{f.ArchiveName}]");

        sb.AppendLine();
        sb.AppendLine("## MODIFIED FILES");
        foreach (var f in currentFiles.Where(x => x.DeltaStatus == FileDeltaStatus.Modified))
            sb.AppendLine($"~ {f.Path} ({VirtualFileItem.FormatBytes(f.PreviousSize ?? 0)} -> {f.SizeFormatted}) [{f.ArchiveName}]");

        sb.AppendLine();
        sb.AppendLine("## REMOVED FILES");
        foreach (var f in summary.RemovedFiles)
            sb.AppendLine($"- {f.Path} ({f.SizeFormatted}) [{f.ArchiveName}]");

        File.WriteAllText(filePath, sb.ToString(), Encoding.UTF8);
    }
}
