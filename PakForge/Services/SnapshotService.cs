using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PakForge.Views.Models;

namespace PakForge.Services;

public sealed class SnapshotService
{
    private const string ManifestEntryName = "manifest.json";
    private const string JsonEntryPrefix = "json/";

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

    public (string FilePath, int CachedCount) SaveStreamingSmartSnapshot(
        GameProfile profile,
        IReadOnlyList<VirtualFileItem> allFiles,
        IReadOnlyList<VirtualFileItem> targets,
        Func<VirtualFileItem, string?> jsonExtractor,
        string? customFilePath = null,
        Action<int, int, int, string>? onProgress = null,
        CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var safeName = string.Concat(profile.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var path = string.IsNullOrWhiteSpace(customFilePath)
            ? Path.Combine(SnapshotsDirectory, $"{safeName}_{now:yyyyMMdd_HHmmss}.pfsnap")
            : customFilePath;

        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tempPath = path + ".tmp";
        int cachedCount = 0;
        int processed = 0;
        var zipLock = new object();
        var writtenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using (var fs = File.Create(tempPath))
            using (var archive = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false))
            {
                var options = new ParallelOptions
                {
                    MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount - 1, 2, 8),
                    CancellationToken = ct
                };

                Parallel.ForEach(targets, options, item =>
                {
                    string? json = null;
                    try
                    {
                        json = jsonExtractor(item);
                    }
                    catch
                    {
                        // Skip unparseable entries
                    }

                    if (!string.IsNullOrEmpty(json))
                    {
                        var entryName = BuildJsonEntryName(item.Path);
                        lock (zipLock)
                        {
                            if (writtenKeys.Add(entryName))
                            {
                                var entry = archive.CreateEntry(entryName, CompressionLevel.Fastest);
                                using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
                                writer.Write(json);
                                cachedCount++;
                            }
                        }
                    }

                    int done = Interlocked.Increment(ref processed);
                    if (done % 100 == 0 || done == targets.Count)
                    {
                        onProgress?.Invoke(done, targets.Count, Volatile.Read(ref cachedCount), item.Name);
                    }
                });

                var snapshot = new WorkspaceSnapshot
                {
                    Label = $"{profile.Name} ({now.ToLocalTime():yyyy-MM-dd HH:mm})",
                    ProfileName = profile.Name,
                    EngineVersion = profile.EngineVersion,
                    CreatedUtc = now,
                    FileCount = allFiles.Count,
                    CachedJsonCount = cachedCount,
                    Files = allFiles.Select(f => new SnapshotFileEntry
                    {
                        Path = f.Path,
                        Size = f.Size,
                        ArchiveName = f.ArchiveName
                    }).ToList()
                };

                var manifestEntry = archive.CreateEntry(ManifestEntryName, CompressionLevel.Fastest);
                using var manifestStream = manifestEntry.Open();
                JsonSerializer.Serialize(manifestStream, snapshot, JsonOptions);
            }

            File.Move(tempPath, path, overwrite: true);
            return (path, cachedCount);
        }
        catch
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
            throw;
        }
    }

    public static bool IsArchiveSnapshot(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return false;
        using var fs = File.OpenRead(filePath);
        int b0 = fs.ReadByte();
        int b1 = fs.ReadByte();
        return b0 == 'P' && b1 == 'K';
    }

    public WorkspaceSnapshot LoadSnapshot(string filePath)
    {
        if (IsArchiveSnapshot(filePath))
        {
            using var archive = ZipFile.OpenRead(filePath);
            var manifest = archive.GetEntry(ManifestEntryName)
                           ?? throw new InvalidDataException("Smart Snapshot archive is missing manifest.json.");
            using var stream = manifest.Open();
            var snap = JsonSerializer.Deserialize<WorkspaceSnapshot>(stream, JsonOptions)
                       ?? throw new InvalidDataException("Snapshot manifest is empty or corrupted.");
            if (snap.CachedJsonCount == 0 && snap.CachedJsonByPath is { Count: > 0 })
                snap.CachedJsonCount = snap.CachedJsonByPath.Count;
            return snap;
        }

        using var fs = File.OpenRead(filePath);
        using var gz = new GZipStream(fs, CompressionMode.Decompress);
        var legacy = JsonSerializer.Deserialize<WorkspaceSnapshot>(gz, JsonOptions)
                     ?? throw new InvalidDataException("Snapshot file is empty or corrupted.");
        if (legacy.CachedJsonCount == 0 && legacy.CachedJsonByPath is { Count: > 0 })
            legacy.CachedJsonCount = legacy.CachedJsonByPath.Count;
        return legacy;
    }

    public static bool TryReadCachedJsonFromArchive(string snapshotFilePath, string virtualAssetPath, out string jsonText)
    {
        jsonText = string.Empty;
        if (string.IsNullOrWhiteSpace(snapshotFilePath) || !File.Exists(snapshotFilePath))
            return false;

        try
        {
            using var archive = ZipFile.OpenRead(snapshotFilePath);
            var targetName = BuildJsonEntryName(virtualAssetPath);
            var entry = archive.GetEntry(targetName)
                        ?? archive.Entries.FirstOrDefault(e => e.FullName.Equals(targetName, StringComparison.OrdinalIgnoreCase));
            if (entry == null)
                return false;

            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            jsonText = reader.ReadToEnd();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string BuildJsonEntryName(string virtualAssetPath)
    {
        var norm = virtualAssetPath.Replace('\\', '/').TrimStart('/');
        return $"{JsonEntryPrefix}{norm}.json";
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
