using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Numerics;
using System.Runtime.InteropServices;
using CUE4Parse.Encryption.Aes;
using CUE4Parse.FileProvider;
using CUE4Parse.FileProvider.Objects;
using CUE4Parse.FileProvider.Vfs;
using CUE4Parse.MappingsProvider;
using CUE4Parse.MappingsProvider.Usmap;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Animation;
using CUE4Parse.UE4.Assets.Exports.Component;
using CUE4Parse.UE4.Assets.Exports.Component.Lights;
using CUE4Parse.UE4.Assets.Exports.Component.SkeletalMesh;
using CUE4Parse.UE4.Assets.Exports.Component.StaticMesh;
using CUE4Parse.UE4.Assets.Exports.Engine;
using CUE4Parse.UE4.Assets.Exports.Internationalization;
using CUE4Parse.UE4.Assets.Exports.Material;
using CUE4Parse.UE4.Assets.Exports.SkeletalMesh;
using CUE4Parse.UE4.Assets.Exports.Sound;
using CUE4Parse.UE4.Assets.Exports.StaticMesh;
using CUE4Parse.UE4.Assets.Exports.Texture;
using CUE4Parse.UE4.Assets.Exports.Wwise;
using CUE4Parse.UE4.Localization;
using CUE4Parse.UE4.Objects.Core.Math;
using CUE4Parse.UE4.Objects.Core.Misc;
using CUE4Parse.UE4.Objects.UObject;
using CUE4Parse.UE4.Readers;
using CUE4Parse.UE4.Versions;
using CUE4Parse.UE4.VirtualFileSystem;
using CUE4Parse.Utils;
using CUE4Parse_Conversion;
using CUE4Parse_Conversion.Animations;
using CUE4Parse_Conversion.Dto;
using CUE4Parse_Conversion.Formats.Animations;
using CUE4Parse_Conversion.Formats.Meshes;
using CUE4Parse_Conversion.Meshes;
using CUE4Parse_Conversion.Options;
using CUE4Parse_Conversion.Sounds;
using CUE4Parse_Conversion.Textures;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using PakForge.Views.Models;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SkiaSharp;

namespace PakForge.Services;

public sealed class WorkspaceLoadSummary
{
    public int MountedArchiveCount { get; init; }
    public int UnloadedArchiveCount { get; init; }
    public int TotalFiles { get; init; }
    public int AssetRegistryClassifiedCount { get; init; }
    public List<string> Archives { get; init; } = [];
    public List<VirtualFileItem> Files { get; init; } = [];
    public FolderNode RootFolder { get; init; } = new() { Name = "Root", FullPath = string.Empty };
    public List<string> Logs { get; init; } = [];
}

public sealed class UnrealWorkspaceService : IDisposable
{
    private DefaultFileProvider _provider;
    private readonly object _gate = new();
    private List<VirtualFileItem> _loadedFiles = [];
    private Dictionary<uint, string> _wwiseEventHashLookup = [];
    private Dictionary<string, string> _wemPathsById = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _bnkPathsByName = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _bnkPathsBySuffix = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _akBankUassetByName = new(StringComparer.OrdinalIgnoreCase);
    private static bool _nativeResolverRegistered;

    static UnrealWorkspaceService()
    {
        EnsureNativeResolver();
    }

    private static void EnsureNativeResolver()
    {
        if (_nativeResolverRegistered) return;
        _nativeResolverRegistered = true;

        try
        {
            NativeLibrary.SetDllImportResolver(typeof(CUE4ParseNatives).Assembly, (libraryName, assembly, searchPath) =>
            {
                if (!libraryName.Contains("CUE4Parse-Natives", StringComparison.OrdinalIgnoreCase))
                    return IntPtr.Zero;

                string fileName = libraryName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                    ? libraryName
                    : libraryName + ".dll";

                string[] candidates =
                [
                    Path.Combine(AppContext.BaseDirectory, fileName),
                    Path.Combine(AppContext.BaseDirectory, "Resources", "Natives", fileName),
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PakForge", "Natives", fileName)
                ];

                foreach (var candidate in candidates)
                {
                    if (File.Exists(candidate) && NativeLibrary.TryLoad(candidate, out var handle))
                        return handle;
                }

                return IntPtr.Zero;
            });
        }
        catch
        {
            // Ignore if resolver was already registered by host
        }
    }

    public bool IsLoaded => _provider != null;

    public static IReadOnlyList<string> GetAvailableEngineVersions()
    {
        return Enum.GetNames<EGame>()
            .Where(n => n.StartsWith("GAME_UE5", StringComparison.Ordinal) || n.StartsWith("GAME_UE4", StringComparison.Ordinal))
            .Reverse()
            .Concat(Enum.GetNames<EGame>().Where(n => !n.StartsWith("GAME_UE5", StringComparison.Ordinal) && !n.StartsWith("GAME_UE4", StringComparison.Ordinal)))
            .Distinct()
            .ToList();
    }

    public Task<WorkspaceLoadSummary> LoadProfileAsync(GameProfile profile, CancellationToken ct = default)
    {
        return Task.Run(() => LoadProfileCore(profile, ct), ct);
    }

    private WorkspaceLoadSummary LoadProfileCore(GameProfile profile, CancellationToken ct)
    {
        var logs = new List<string>();
        if (string.IsNullOrWhiteSpace(profile.DirectoryPath) || !Directory.Exists(profile.DirectoryPath))
            throw new DirectoryNotFoundException($"Directory not found: {profile.DirectoryPath}");

        if (!Enum.TryParse<EGame>(profile.EngineVersion, out var eGame))
            eGame = EGame.GAME_UE5_4;

        DisposeProvider();

        logs.Add($"Initializing DefaultFileProvider for '{profile.Name}' ({eGame})...");
        var versions = new VersionContainer(eGame);
        var provider = new DefaultFileProvider(profile.DirectoryPath, SearchOption.AllDirectories, versions, StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(profile.UsmapPath) && File.Exists(profile.UsmapPath))
        {
            provider.MappingsContainer = new FileUsmapTypeMappingsProvider(profile.UsmapPath);
            logs.Add($"Loaded .usmap mappings: {Path.GetFileName(profile.UsmapPath)}");
        }

        provider.Initialize();
        ct.ThrowIfCancellationRequested();

        // Submit AES keys
        if (!string.IsNullOrWhiteSpace(profile.MainAesKey))
        {
            try
            {
                provider.SubmitKey(new FGuid(), new FAesKey(profile.MainAesKey.Trim()));
                logs.Add("Submitted Main AES key (0x0000...0000).");
            }
            catch (Exception ex)
            {
                logs.Add($"[WARN] Invalid Main AES key: {ex.Message}");
            }
        }

        foreach (var entry in profile.DynamicAesKeys)
        {
            if (string.IsNullOrWhiteSpace(entry.Key)) continue;
            try
            {
                var guid = string.IsNullOrWhiteSpace(entry.Guid) ? new FGuid() : new FGuid(entry.Guid.Trim());
                provider.SubmitKey(guid, new FAesKey(entry.Key.Trim()));
                logs.Add($"Submitted dynamic AES key for GUID {guid}.");
            }
            catch (Exception ex)
            {
                logs.Add($"[WARN] Invalid dynamic AES key ({entry.Guid}): {ex.Message}");
            }
        }

        try
        {
            provider.LoadVirtualPaths();
        }
        catch (Exception ex)
        {
            logs.Add($"[INFO] Virtual paths skipped: {ex.Message}");
        }

        provider.PostMount();

        try
        {
            provider.LoadLocalization();
        }
        catch
        {
            // Optional localization
        }

        var mountedCount = provider.MountedVfs.Count;
        var unloadedCount = provider.UnloadedVfs.Count;
        logs.Add($"Mounted {mountedCount} archive(s); {unloadedCount} unloaded (may require AES keys).");

        var files = new List<VirtualFileItem>(provider.Files.Count);
        var archiveSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var kvp in provider.Files)
        {
            ct.ThrowIfCancellationRequested();
            var gf = kvp.Value;
            var normPath = gf.Path.Replace('\\', '/');
            var lastSlash = normPath.LastIndexOf('/');
            var dirPath = lastSlash >= 0 ? normPath[..lastSlash] : string.Empty;
            var fileName = lastSlash >= 0 ? normPath[(lastSlash + 1)..] : normPath;
            var ext = Path.GetExtension(fileName);
            var archiveName = GetArchiveName(gf);
            archiveSet.Add(archiveName);

            files.Add(new VirtualFileItem
            {
                Path = normPath,
                Name = fileName,
                DirectoryPath = dirPath,
                Extension = ext,
                Size = gf.Size,
                ArchiveName = archiveName,
                IsEncrypted = gf.IsEncrypted
            });
        }

        files.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Path, b.Path));
        var registryIndex = AssetRegistryService.IndexMountedRegistries(provider, files, logs, ct);
        var rootFolder = BuildFolderTree(files);

        var eventHashes = WwiseEventResolver.BuildEventHashLookup(files.Select(f => f.Path));
        var wemMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var bnkMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var bnkSuffixMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var akBankMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in files)
        {
            if (f.Extension.Equals(".wem", StringComparison.OrdinalIgnoreCase))
            {
                var id = Path.GetFileNameWithoutExtension(f.Name);
                wemMap.TryAdd(id, f.Path);
            }
            else if (f.Extension.Equals(".bnk", StringComparison.OrdinalIgnoreCase))
            {
                bnkMap.TryAdd(f.Name, f.Path);
                bnkMap.TryAdd(Path.GetFileNameWithoutExtension(f.Name), f.Path);
                // Store normalized path suffix (e.g. "WwiseAudio/Cooked/en/KLR_42_Dialog.bnk")
                var idx = f.Path.IndexOf("WwiseAudio/", StringComparison.OrdinalIgnoreCase);
                if (idx >= 0)
                    bnkSuffixMap.TryAdd(f.Path[idx..], f.Path);
            }
            else if (f.Extension.Equals(".uasset", StringComparison.OrdinalIgnoreCase) &&
                     (f.DirectoryPath.Contains("SoundBanks", StringComparison.OrdinalIgnoreCase) ||
                      f.DirectoryPath.Contains("WwiseAudio", StringComparison.OrdinalIgnoreCase)))
            {
                akBankMap.TryAdd(Path.GetFileNameWithoutExtension(f.Name), f.Path);
            }
        }

        lock (_gate)
        {
            _provider = provider;
            _loadedFiles = files;
            _wwiseEventHashLookup = eventHashes;
            _wemPathsById = wemMap;
            _bnkPathsByName = bnkMap;
            _bnkPathsBySuffix = bnkSuffixMap;
            _akBankUassetByName = akBankMap;
        }
        DbdProceduralMapService.ClearCache();

        logs.Add($"Indexed {files.Count:N0} virtual files across {archiveSet.Count} container(s).");

        return new WorkspaceLoadSummary
        {
            MountedArchiveCount = mountedCount,
            UnloadedArchiveCount = unloadedCount,
            TotalFiles = files.Count,
            AssetRegistryClassifiedCount = registryIndex.MatchedFiles,
            Archives = archiveSet.OrderBy(a => a, StringComparer.OrdinalIgnoreCase).ToList(),
            Files = files,
            RootFolder = rootFolder,
            Logs = logs
        };
    }

    private static string GetArchiveName(GameFile gf)
    {
        if (gf is VfsEntry vfs && vfs.Vfs != null)
            return Path.GetFileName(vfs.Vfs.Name);
        return "Loose / FileSystem";
    }

    public static FolderNode BuildFolderTree(IEnumerable<VirtualFileItem> files, string rootName = "All Files")
    {
        var root = new FolderNode { Name = rootName, FullPath = string.Empty };
        var map = new Dictionary<string, FolderNode>(StringComparer.OrdinalIgnoreCase)
        {
            [string.Empty] = root
        };

        int total = 0;
        foreach (var file in files)
        {
            total++;
            if (string.IsNullOrEmpty(file.DirectoryPath)) continue;
            var parts = file.DirectoryPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var currentPath = string.Empty;
            var parent = root;

            foreach (var part in parts)
            {
                currentPath = string.IsNullOrEmpty(currentPath) ? part : $"{currentPath}/{part}";
                if (!map.TryGetValue(currentPath, out var node))
                {
                    node = new FolderNode { Name = part, FullPath = currentPath };
                    map[currentPath] = node;
                    parent.Children.Add(node);
                }
                node.FileCount++;
                parent = node;
            }
        }

        root.FileCount = total;
        SortTree(root);
        return root;
    }

    private static void SortTree(FolderNode node)
    {
        if (node.Children.Count == 0) return;
        if (node.Children.Count == 1)
        {
            SortTree(node.Children[0]);
            return;
        }
        var sorted = node.Children.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
        node.Children.Clear();
        foreach (var child in sorted)
        {
            node.Children.Add(child);
            SortTree(child);
        }
    }

    public static void AutoExpandSearchTree(FolderNode root, int maxFullExpandFolders = 40)
    {
        root.IsExpanded = true;
        int totalFolders = CountFolders(root);
        if (totalFolders <= maxFullExpandFolders)
        {
            ExpandAllNonLeaves(root);
            return;
        }

        // For larger match trees, expand single-child chains and shallow low-branching levels
        ExpandSmartBranches(root, depth: 0);
    }

    private static int CountFolders(FolderNode node)
    {
        int count = 1;
        for (int i = 0; i < node.Children.Count; i++)
            count += CountFolders(node.Children[i]);
        return count;
    }

    private static void ExpandAllNonLeaves(FolderNode node)
    {
        if (node.Children.Count == 0) return;
        node.IsExpanded = true;
        for (int i = 0; i < node.Children.Count; i++)
            ExpandAllNonLeaves(node.Children[i]);
    }

    private static void ExpandSmartBranches(FolderNode node, int depth)
    {
        if (node.Children.Count == 0) return;

        if (node.Children.Count == 1)
        {
            node.IsExpanded = true;
            ExpandSmartBranches(node.Children[0], depth + 1);
            return;
        }

        if (depth <= 2 && node.Children.Count <= 4)
        {
            node.IsExpanded = true;
            for (int i = 0; i < node.Children.Count; i++)
                ExpandSmartBranches(node.Children[i], depth + 1);
        }
    }

    public Task<AssetInspectionResult> InspectAssetAsync(VirtualFileItem item, CancellationToken ct = default, Action<string> onProgress = null)
    {
        return Task.Run(() => InspectAssetCore(item, ct, onProgress), ct);
    }

    public bool TryExportJsonFast(VirtualFileItem item, out string jsonText)
    {
        jsonText = string.Empty;
        DefaultFileProvider provider;
        lock (_gate) provider = _provider;
        if (provider == null) return false;

        try
        {
            var ext = item.Extension.ToLowerInvariant();
            if (ext is ".uasset" or ".umap")
            {
                var pkg = provider.LoadPackage(item.Path);
                var exports = pkg.GetExports().ToList();
                if (exports.Count == 0) return false;
                jsonText = JsonConvert.SerializeObject(exports, Formatting.Indented);
                return !string.IsNullOrEmpty(jsonText);
            }

            if (!provider.TrySaveAsset(item.Path, out var rawBytes) || rawBytes == null || rawBytes.Length == 0)
                return false;

            if (ext == ".locres")
            {
                using var archive = new FByteArchive(item.Path, rawBytes);
                var locres = new FTextLocalizationResource(archive);
                jsonText = JsonConvert.SerializeObject(locres, Formatting.Indented);
                return !string.IsNullOrEmpty(jsonText);
            }

            if (ext is ".json" or ".ini" or ".txt" or ".cfg" or ".xml" or ".uproject" or ".uplugin" or ".csv" or ".log")
            {
                jsonText = Encoding.UTF8.GetString(rawBytes);
                return !string.IsNullOrEmpty(jsonText);
            }

            return false;
        }
        catch
        {
            return false;
        }
    }

    private AssetInspectionResult InspectAssetCore(VirtualFileItem item, CancellationToken ct, Action<string> onProgress = null)
    {
        DefaultFileProvider provider;
        lock (_gate) provider = _provider;
        if (provider == null)
            throw new InvalidOperationException("No game workspace is currently loaded.");

        byte[] rawBytes = [];
        try
        {
            if (provider.TrySaveAsset(item.Path, out var saved) && saved != null)
                rawBytes = saved;
        }
        catch
        {
            rawBytes = [];
        }

        var hexPreview = BuildHexDump(rawBytes, maxBytes: 32768);
        var ext = item.Extension.ToLowerInvariant();

        if (ext is ".uasset" or ".umap")
        {
            return InspectPackage(provider, item, rawBytes, hexPreview, ct, onProgress);
        }

        if (ext == ".locres")
        {
            return InspectLocres(item, rawBytes, hexPreview);
        }

        if (AssetRegistryService.IsAssetRegistryFile(item.Name))
        {
            return AssetRegistryService.InspectAssetRegistry(provider, item, rawBytes, hexPreview);
        }

        if (IsStandaloneImageExtension(ext))
        {
            return InspectStandaloneImage(item, rawBytes, hexPreview);
        }

        if (IsAudioBankExtension(ext))
        {
            return InspectAudioBank(provider, item, rawBytes, hexPreview);
        }

        if (IsStandaloneAudioExtension(ext))
        {
            return InspectStandaloneAudio(item, rawBytes, hexPreview);
        }

        if (ext is ".json" or ".ini" or ".txt" or ".cfg" or ".xml" or ".uproject" or ".uplugin" or ".csv" or ".log")
        {
            var text = Encoding.UTF8.GetString(rawBytes);
            return new AssetInspectionResult
            {
                AssetPath = item.Path,
                JsonText = text,
                HexPreview = hexPreview,
                RawByteLength = rawBytes.Length,
                ExportTypes = [ext.TrimStart('.').ToUpperInvariant()]
            };
        }

        return new AssetInspectionResult
        {
            AssetPath = item.Path,
            JsonText = $"// Binary asset: {item.Path}\n// Size: {VirtualFileItem.FormatBytes(rawBytes.Length)}\n// Container: {item.ArchiveName}\n// Switch to the Hex / Raw tab to inspect raw bytes or export this file.",
            HexPreview = hexPreview,
            RawByteLength = rawBytes.Length,
            ExportTypes = [item.KindBadge]
        };
    }

    private static AssetInspectionResult InspectLocres(VirtualFileItem item, byte[] rawBytes, string hexPreview)
    {
        try
        {
            using var archive = new FByteArchive(item.Path, rawBytes);
            var locres = new FTextLocalizationResource(archive);
            var json = JsonConvert.SerializeObject(locres, Formatting.Indented);

            var rows = new List<TableCellRow>();
            if (locres.Entries != null)
            {
                foreach (var nsKvp in locres.Entries)
                {
                    var nsName = nsKvp.Key.Str ?? string.Empty;
                    foreach (var entryKvp in nsKvp.Value)
                    {
                        var key = entryKvp.Key.Str ?? string.Empty;
                        var text = entryKvp.Value?.LocalizedString ?? string.Empty;
                        rows.Add(new TableCellRow
                        {
                            Key = $"{nsName}::{key}",
                            Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                            {
                                ["Namespace"] = nsName,
                                ["Key"] = key,
                                ["LocalizedText"] = text
                            }
                        });
                    }
                }
            }

            return new AssetInspectionResult
            {
                AssetPath = item.Path,
                JsonText = json,
                HexPreview = hexPreview,
                RawByteLength = rawBytes.Length,
                ExportTypes = ["LocRes", $"{rows.Count:N0} strings"],
                Table = new StructuredTableData
                {
                    TableName = item.Name,
                    TableKind = "Localization (.locres)",
                    Columns = ["Namespace", "Key", "LocalizedText"],
                    Rows = rows
                }
            };
        }
        catch (Exception ex)
        {
            return new AssetInspectionResult
            {
                AssetPath = item.Path,
                JsonText = $"// Failed to parse .locres '{item.Path}'\n// Error: {ex.Message}",
                HexPreview = hexPreview,
                RawByteLength = rawBytes.Length,
                ExportTypes = ["LOCRES"],
                WarningMessage = $"LocRes parse error: {ex.Message}"
            };
        }
    }

    public static bool IsStandaloneImageExtension(string extension)
    {
        return extension.ToLowerInvariant() is
            ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".gif" or ".tga" or ".tif" or ".tiff" or ".ico" or ".svg";
    }

    public static bool IsStandaloneAudioExtension(string extension)
    {
        return extension.ToLowerInvariant() is
            ".wem" or ".wav" or ".ogg" or ".mp3" or ".binka" or ".rada";
    }

    public static bool IsAudioBankExtension(string extension)
    {
        return extension.ToLowerInvariant() is ".bnk" or ".pck";
    }

    private static AssetInspectionResult InspectStandaloneAudio(VirtualFileItem item, byte[] rawBytes, string hexPreview)
    {
        var ext = item.Extension.ToLowerInvariant();
        var fmt = ext.TrimStart('.').ToUpperInvariant();
        var track = new AudioTrackEntry
        {
            Id = Path.GetFileNameWithoutExtension(item.Name),
            Name = item.Name,
            SourceFormat = fmt,
            RawBytes = rawBytes,
            IsActive = true
        };

        AudioService.EnsureDecoded(track);
        var audio = new AudioPreviewData
        {
            Title = item.Name,
            ContainerKind = ext == ".wem" ? "Wwise Media (.wem)" : $"Audio File ({ext})",
            Tracks = [track]
        };

        var metadata = new Dictionary<string, object>
        {
            ["Path"] = item.Path,
            ["Format"] = fmt,
            ["Container"] = item.ArchiveName,
            ["FileSize"] = VirtualFileItem.FormatBytes(rawBytes.Length),
            ["SampleRate"] = track.SampleRate > 0 ? $"{track.SampleRate} Hz" : null,
            ["Channels"] = track.Channels > 0 ? track.Channels : null,
            ["Duration"] = track.DurationSeconds > 0 ? track.DurationLabel : null,
            ["DecodeError"] = track.DecodeError
        };

        var badges = new List<string> { fmt };
        if (track.DurationSeconds > 0) badges.Add(track.DurationLabel);

        return new AssetInspectionResult
        {
            AssetPath = item.Path,
            JsonText = JsonConvert.SerializeObject(metadata, Formatting.Indented),
            HexPreview = hexPreview,
            RawByteLength = rawBytes.Length,
            ExportTypes = badges,
            Audio = audio,
            WarningMessage = track.DecodeError
        };
    }

    private AssetInspectionResult InspectAudioBank(DefaultFileProvider provider, VirtualFileItem item, byte[] rawBytes, string hexPreview)
    {
        var ext = item.Extension.ToLowerInvariant();
        var tracks = new List<AudioTrackEntry>();
        string warning = null;
        string jsonText;

        try
        {
            tracks = AudioService.ExtractWwiseBankTracks(rawBytes, ext);

            // Build combined FNV-1 event name lookup (workspace + matching AkAudioBank .uasset IncludedEventNames)
            var bankBaseName = Path.GetFileNameWithoutExtension(item.Name);
            var eventHashLookup = BuildCombinedBankEventLookup(provider, bankBaseName, extraEventNames: null);

            var mediaToEvent = ext == ".bnk"
                ? WwiseEventResolver.MapBankMediaToEvents(rawBytes, eventHashLookup)
                : new Dictionary<uint, string>();

            // If this is a localized media-only .bnk (e.g. Cooked/en/KLR_42_Dialog.bnk) with no HIRC,
            // also check the non-localized sibling .bnk one directory up (e.g. Cooked/KLR_42_Dialog.bnk)
            if (ext == ".bnk" && mediaToEvent.Count == 0 && tracks.Count > 0)
            {
                var parentBnk = FindNonLocalizedSiblingBank(item.Path);
                if (parentBnk != null && provider.TrySaveAsset(parentBnk, out var parentBytes) && parentBytes is { Length: > 16 })
                    mediaToEvent = WwiseEventResolver.MapBankMediaToEvents(parentBytes, eventHashLookup);
            }

            foreach (var t in tracks)
            {
                if (uint.TryParse(t.Id, out var mediaId) && mediaToEvent.TryGetValue(mediaId, out var evName))
                {
                    t.EventName = evName;
                    t.Category = WwiseEventResolver.ClassifyCategory(evName, item.Path);
                }
                else
                {
                    t.Category = WwiseEventResolver.ClassifyCategory(bankBaseName, item.Path);
                }
            }

            if (tracks.Count > 0)
            {
                tracks[0].IsActive = true;
                AudioService.EnsureDecoded(tracks[0]);
            }

            jsonText = JsonConvert.SerializeObject(new
            {
                Path = item.Path,
                BankType = ext.ToUpperInvariant(),
                Container = item.ArchiveName,
                FileSize = VirtualFileItem.FormatBytes(rawBytes.Length),
                EmbeddedTracks = tracks.Count,
                ResolvedEvents = tracks.Count(t => t.HasEventName && !t.EventName!.StartsWith("Event_", StringComparison.Ordinal)),
                Tracks = tracks.Select(t => new { t.Id, t.EventName, t.Category, Size = t.SizeFormatted }).ToList()
            }, Formatting.Indented);
        }
        catch (Exception ex)
        {
            warning = $"Wwise bank parse error: {ex.Message}";
            jsonText = $"// Failed to parse Wwise bank '{item.Path}'\n// Error: {ex.Message}";
        }

        AudioPreviewData audio = tracks.Count > 0
            ? new AudioPreviewData
            {
                Title = item.Name,
                ContainerKind = ext == ".pck" ? "Wwise Package (.pck)" : "Wwise SoundBank (.bnk)",
                Tracks = tracks
            }
            : null;

        if (tracks.Count == 0 && warning == null)
            warning = "This Wwise bank contains metadata/events only (no embedded .wem audio streams).";

        return new AssetInspectionResult
        {
            AssetPath = item.Path,
            JsonText = jsonText,
            HexPreview = hexPreview,
            RawByteLength = rawBytes.Length,
            ExportTypes = [ext.TrimStart('.').ToUpperInvariant(), $"{tracks.Count} track{(tracks.Count == 1 ? "" : "s")}"],
            Audio = audio,
            WarningMessage = warning
        };
    }

    private AudioPreviewData TryDecodePackageAudio(DefaultFileProvider provider, IReadOnlyList<UObject> exports, string assetPath, string serializedJson, out string warning)
    {
        warning = null;
        var assetName = Path.GetFileNameWithoutExtension(assetPath);

        // 1. Standard UE4/UE5 USoundWave
        var soundWave = exports.OfType<USoundWave>().FirstOrDefault();
        if (soundWave != null)
        {
            try
            {
                soundWave.Decode(true, out var audioFormat, out var data);
                if (data != null && data.Length > 0)
                {
                    var fmt = string.IsNullOrWhiteSpace(audioFormat) ? "OGG" : audioFormat.ToUpperInvariant();
                    var track = new AudioTrackEntry
                    {
                        Id = soundWave.Name,
                        Name = $"{soundWave.Name}.{fmt.ToLowerInvariant()}",
                        SourceFormat = fmt,
                        RawBytes = data,
                        Category = WwiseEventResolver.ClassifyCategory(soundWave.Name, assetPath),
                        IsActive = true
                    };
                    AudioService.EnsureDecoded(track);
                    warning = track.DecodeError;
                    return new AudioPreviewData
                    {
                        Title = soundWave.Name,
                        ContainerKind = $"USoundWave ({fmt})",
                        Tracks = [track]
                    };
                }
                warning = "SoundWave decoded to empty audio stream (missing .ubulk or unsupported platform audio).";
            }
            catch (Exception ex)
            {
                warning = $"SoundWave decode error: {ex.Message}";
            }
        }

        // 2. UE4/UE5 Wwise UAkMediaAssetData
        var akMedia = exports.OfType<UAkMediaAssetData>().FirstOrDefault();
        if (akMedia != null)
        {
            try
            {
                var wemBytes = ExtractAkMediaBytes(akMedia);
                if (wemBytes.Length > 0)
                {
                    var track = new AudioTrackEntry
                    {
                        Id = akMedia.Name,
                        Name = $"{akMedia.Name}.wem",
                        SourceFormat = "WEM",
                        RawBytes = wemBytes,
                        Category = WwiseEventResolver.ClassifyCategory(assetName, assetPath),
                        IsActive = true
                    };
                    AudioService.EnsureDecoded(track);
                    warning = track.DecodeError;
                    return new AudioPreviewData
                    {
                        Title = assetName,
                        ContainerKind = "Wwise UAkMediaAssetData (.wem)",
                        Tracks = [track]
                    };
                }
            }
            catch (Exception ex)
            {
                warning = $"AkMediaAssetData decode error: {ex.Message}";
            }
        }

        // 3. UE4/UE5 Wwise AkAudioBank (.uasset) -> read IncludedEventNames + PackagedFile .bnk
        bool isAkBank = exports.Any(e => e.ExportType.Contains("AkAudioBank", StringComparison.OrdinalIgnoreCase));
        if (isAkBank && !string.IsNullOrEmpty(serializedJson))
        {
            var resolvedBank = TryResolveAkAudioBankAsset(provider, assetName, assetPath, serializedJson);
            if (resolvedBank != null)
                return resolvedBank;
        }

        // 4. UE4/UE5 Wwise AkAudioEvent (.uasset) -> resolve linked .wem / .bnk media streams
        bool isAkEvent = exports.Any(e => e.ExportType.Contains("AkAudioEvent", StringComparison.OrdinalIgnoreCase));
        if (isAkEvent && !string.IsNullOrEmpty(serializedJson))
        {
            var resolved = TryResolveAkAudioEventStreams(provider, assetName, assetPath, serializedJson);
            if (resolved != null)
                return resolved;
        }

        return null;
    }

    private Dictionary<uint, string> BuildCombinedBankEventLookup(DefaultFileProvider provider, string bankBaseName, IEnumerable<string> extraEventNames)
    {
        Dictionary<uint, string> baseLookup;
        string companionUasset = null;
        lock (_gate)
        {
            baseLookup = _wwiseEventHashLookup;
            _akBankUassetByName.TryGetValue(bankBaseName, out companionUasset);
        }

        var combined = new Dictionary<uint, string>(baseLookup);

        if (extraEventNames != null)
        {
            foreach (var name in extraEventNames)
            {
                if (!string.IsNullOrWhiteSpace(name))
                    combined[WwiseEventResolver.ComputeFnv1Hash(name)] = name;
            }
        }
        else if (!string.IsNullOrEmpty(companionUasset))
        {
            try
            {
                var pkg = provider.LoadPackage(companionUasset);
                var json = JsonConvert.SerializeObject(pkg.GetExports());
                var root = JToken.Parse(json);
                var names = new List<string>();
                CollectIncludedEventNames(root, names);
                foreach (var name in names)
                    combined[WwiseEventResolver.ComputeFnv1Hash(name)] = name;
            }
            catch
            {
                // Non-fatal: fall back to workspace hash map
            }
        }

        return combined;
    }

    private string FindNonLocalizedSiblingBank(string localizedBnkPath)
    {
        var norm = localizedBnkPath.Replace('\\', '/');
        var fileName = Path.GetFileName(norm);
        var dir = Path.GetDirectoryName(norm)?.Replace('\\', '/') ?? string.Empty;
        var parentDir = Path.GetDirectoryName(dir)?.Replace('\\', '/') ?? string.Empty;
        if (string.IsNullOrEmpty(parentDir)) return null;

        var candidate = $"{parentDir}/{fileName}";
        lock (_gate)
        {
            if (_bnkPathsBySuffix.TryGetValue(candidate, out var full)) return full;
            var idx = candidate.IndexOf("WwiseAudio/", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0 && _bnkPathsBySuffix.TryGetValue(candidate[idx..], out full)) return full;
        }
        return null;
    }

    private AudioPreviewData TryResolveAkAudioBankAsset(DefaultFileProvider provider, string bankName, string assetPath, string serializedJson)
    {
        try
        {
            var root = JToken.Parse(serializedJson);
            var includedEvents = new List<string>();
            var bankPaths = new List<string>();
            CollectIncludedEventNames(root, includedEvents);
            CollectBankPackagedPaths(root, bankPaths);

            if (bankPaths.Count == 0)
                bankPaths.Add($"{bankName}.bnk");

            var eventHashLookup = BuildCombinedBankEventLookup(provider, bankName, includedEvents);

            // Prefer SFX / English / largest bank among language variants
            Dictionary<string, string> bnkSuffixMap;
            Dictionary<string, string> bnkNameMap;
            lock (_gate)
            {
                bnkSuffixMap = _bnkPathsBySuffix;
                bnkNameMap = _bnkPathsByName;
            }

            var resolvedBnkPaths = new List<string>();
            foreach (var rawPath in bankPaths)
            {
                var norm = rawPath.Replace('\\', '/');
                if (bnkSuffixMap.TryGetValue(norm, out var full) ||
                    bnkNameMap.TryGetValue(Path.GetFileName(norm), out full))
                {
                    if (!resolvedBnkPaths.Contains(full, StringComparer.OrdinalIgnoreCase))
                        resolvedBnkPaths.Add(full);
                }
            }

            if (resolvedBnkPaths.Count == 0)
                return null;

            // Prioritize "en/" or non-localized SFX bank first
            resolvedBnkPaths.Sort((a, b) =>
            {
                int Score(string p) =>
                    p.Contains("/en/", StringComparison.OrdinalIgnoreCase) ? 0 :
                    !p.Contains("/Cooked/", StringComparison.OrdinalIgnoreCase) || p.Count(c => c == '/') <= 3 ? 1 : 2;
                return Score(a).CompareTo(Score(b));
            });

            var tracks = new List<AudioTrackEntry>();
            var mediaToEvent = new Dictionary<uint, string>();

            // Collect HIRC event map from all linked .bnk variants (usually in the base or first bank)
            foreach (var bnkPath in resolvedBnkPaths)
            {
                if (!provider.TrySaveAsset(bnkPath, out var bytes) || bytes is not { Length: > 16 })
                    continue;

                var hircMap = WwiseEventResolver.MapBankMediaToEvents(bytes, eventHashLookup);
                foreach (var kvp in hircMap)
                    mediaToEvent.TryAdd(kvp.Key, kvp.Value);

                if (tracks.Count == 0)
                {
                    var extracted = AudioService.ExtractWwiseBankTracks(bytes, ".bnk");
                    if (extracted.Count > 0)
                        tracks = extracted;
                }
            }

            if (tracks.Count == 0)
                return null;

            foreach (var t in tracks)
            {
                if (uint.TryParse(t.Id, out var mediaId) && mediaToEvent.TryGetValue(mediaId, out var evName))
                {
                    t.EventName = evName;
                    t.Category = WwiseEventResolver.ClassifyCategory(evName, assetPath);
                }
                else
                {
                    t.Category = WwiseEventResolver.ClassifyCategory(bankName, assetPath);
                }
            }

            tracks[0].IsActive = true;
            AudioService.EnsureDecoded(tracks[0]);

            return new AudioPreviewData
            {
                Title = bankName,
                ContainerKind = $"Wwise AkAudioBank ({tracks.Count} tracks)",
                Tracks = tracks
            };
        }
        catch
        {
            return null;
        }
    }

    private static void CollectIncludedEventNames(JToken token, List<string> names)
    {
        switch (token)
        {
            case JObject obj:
                foreach (var prop in obj.Properties())
                {
                    if (prop.Name.Equals("IncludedEventNames", StringComparison.OrdinalIgnoreCase) && prop.Value is JArray arr)
                    {
                        foreach (var item in arr)
                        {
                            var s = item.Value<string>();
                            if (!string.IsNullOrWhiteSpace(s))
                                names.Add(s);
                        }
                    }
                    else
                    {
                        CollectIncludedEventNames(prop.Value, names);
                    }
                }
                break;
            case JArray arr:
                foreach (var child in arr)
                    CollectIncludedEventNames(child, names);
                break;
        }
    }

    private static void CollectBankPackagedPaths(JToken token, List<string> paths)
    {
        switch (token)
        {
            case JObject obj:
                foreach (var prop in obj.Properties())
                {
                    if (prop.Name.Equals("PathName", StringComparison.OrdinalIgnoreCase) && prop.Value.Type == JTokenType.String)
                    {
                        var s = prop.Value.Value<string>();
                        if (!string.IsNullOrWhiteSpace(s) && s.EndsWith(".bnk", StringComparison.OrdinalIgnoreCase))
                            paths.Add(s);
                    }
                    else
                    {
                        CollectBankPackagedPaths(prop.Value, paths);
                    }
                }
                break;
            case JArray arr:
                foreach (var child in arr)
                    CollectBankPackagedPaths(child, paths);
                break;
        }
    }

    private AudioPreviewData TryResolveAkAudioEventStreams(DefaultFileProvider provider, string eventName, string assetPath, string serializedJson)
    {
        try
        {
            var root = JToken.Parse(serializedJson);
            var mediaIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var bankHints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            CollectWwiseRefsFromJson(root, mediaIds, bankHints);
            if (mediaIds.Count == 0 && bankHints.Count == 0)
                return null;

            Dictionary<string, string> wemMap;
            Dictionary<string, string> bnkMap;
            lock (_gate)
            {
                wemMap = _wemPathsById;
                bnkMap = _bnkPathsByName;
            }

            var tracks = new List<AudioTrackEntry>();
            var addedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var category = WwiseEventResolver.ClassifyCategory(eventName, assetPath);

            // A) Resolve loose .wem files directly from mounted archives
            foreach (var id in mediaIds)
            {
                if (wemMap.TryGetValue(id, out var wemPath) &&
                    provider.TrySaveAsset(wemPath, out var wemBytes) &&
                    wemBytes != null && wemBytes.Length > 0 &&
                    addedIds.Add(id))
                {
                    tracks.Add(new AudioTrackEntry
                    {
                        Id = id,
                        Name = $"{id}.wem",
                        SourceFormat = "WEM",
                        RawBytes = wemBytes,
                        EventName = eventName,
                        Category = category
                    });
                }
            }

            // B) Resolve any remaining tracks from referenced .bnk SoundBanks
            foreach (var hint in bankHints)
            {
                var bankName = Path.GetFileName(hint.Replace('\\', '/'));
                if (!bnkMap.TryGetValue(bankName, out var bnkPath) &&
                    !bnkMap.TryGetValue(Path.GetFileNameWithoutExtension(bankName), out bnkPath))
                    continue;

                if (!provider.TrySaveAsset(bnkPath, out var bnkBytes) || bnkBytes == null || bnkBytes.Length == 0)
                    continue;

                var bankTracks = AudioService.ExtractWwiseBankTracks(bnkBytes, ".bnk");
                var singleEventHash = new Dictionary<uint, string>
                {
                    [WwiseEventResolver.ComputeFnv1Hash(eventName)] = eventName
                };
                var hircMap = WwiseEventResolver.MapBankMediaToEvents(bnkBytes, singleEventHash);
                var matchedByEvent = new HashSet<string>(
                    hircMap.Where(kv => string.Equals(kv.Value, eventName, StringComparison.OrdinalIgnoreCase))
                           .Select(kv => kv.Key.ToString()),
                    StringComparer.OrdinalIgnoreCase);

                foreach (var bt in bankTracks)
                {
                    bool include = mediaIds.Count > 0
                        ? mediaIds.Contains(bt.Id)
                        : (matchedByEvent.Count > 0 ? matchedByEvent.Contains(bt.Id) : true);

                    if (include && addedIds.Add(bt.Id))
                    {
                        bt.EventName = eventName;
                        bt.Category = category;
                        tracks.Add(bt);
                    }
                }
            }

            if (tracks.Count == 0)
                return null;

            tracks[0].IsActive = true;
            AudioService.EnsureDecoded(tracks[0]);

            return new AudioPreviewData
            {
                Title = eventName,
                ContainerKind = $"Wwise AkAudioEvent ({category})",
                Tracks = tracks
            };
        }
        catch
        {
            return null;
        }
    }

    private static void CollectWwiseRefsFromJson(JToken token, HashSet<string> mediaIds, HashSet<string> bankHints)
    {
        switch (token)
        {
            case JObject obj:
                foreach (var prop in obj.Properties())
                {
                    var name = prop.Name;
                    if ((name.Equals("MediaId", StringComparison.OrdinalIgnoreCase) ||
                         name.Equals("ShortId", StringComparison.OrdinalIgnoreCase) ||
                         name.Equals("Id", StringComparison.OrdinalIgnoreCase)) &&
                        prop.Value.Type == JTokenType.Integer)
                    {
                        var val = prop.Value.Value<long>();
                        if (val > 0) mediaIds.Add(val.ToString());
                    }
                    else if (prop.Value.Type == JTokenType.String)
                    {
                        var s = prop.Value.Value<string>() ?? string.Empty;
                        if (s.EndsWith(".wem", StringComparison.OrdinalIgnoreCase))
                        {
                            var id = Path.GetFileNameWithoutExtension(s.Replace('\\', '/'));
                            if (!string.IsNullOrEmpty(id)) mediaIds.Add(id);
                        }
                        else if (s.EndsWith(".bnk", StringComparison.OrdinalIgnoreCase))
                        {
                            bankHints.Add(s);
                        }
                        else if (name.Equals("SoundBankPathName", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(s))
                        {
                            bankHints.Add(s);
                        }
                    }
                    else
                    {
                        CollectWwiseRefsFromJson(prop.Value, mediaIds, bankHints);
                    }
                }
                break;

            case JArray arr:
                foreach (var child in arr)
                    CollectWwiseRefsFromJson(child, mediaIds, bankHints);
                break;
        }
    }

    private static byte[] ExtractAkMediaBytes(UAkMediaAssetData akMedia)
    {
        if (akMedia.DataChunks == null || akMedia.DataChunks.Length == 0)
            return [];

        using var ms = new MemoryStream();
        foreach (var chunk in akMedia.DataChunks)
        {
            var bytes = chunk?.Data?.Data;
            if (bytes != null && bytes.Length > 0)
                ms.Write(bytes, 0, bytes.Length);
        }
        return ms.ToArray();
    }

    private static AssetInspectionResult InspectStandaloneImage(VirtualFileItem item, byte[] rawBytes, string hexPreview)
    {
        var ext = item.Extension.ToLowerInvariant();
        var texture = TryDecodeStandaloneImage(Path.GetFileNameWithoutExtension(item.Name), ext, rawBytes, out var warning);

        var metadata = new Dictionary<string, object>
        {
            ["Path"] = item.Path,
            ["Format"] = ext.TrimStart('.').ToUpperInvariant(),
            ["Container"] = item.ArchiveName,
            ["FileSizeBytes"] = rawBytes.Length,
            ["FileSize"] = VirtualFileItem.FormatBytes(rawBytes.Length),
            ["Width"] = texture?.Width,
            ["Height"] = texture?.Height,
            ["PixelFormat"] = texture?.PixelFormat
        };

        var exportTypes = texture != null
            ? new List<string> { ext.TrimStart('.').ToUpperInvariant(), $"{texture.Width}×{texture.Height}" }
            : new List<string> { item.KindBadge };

        var jsonOrSvg = ext == ".svg"
            ? Encoding.UTF8.GetString(rawBytes)
            : JsonConvert.SerializeObject(metadata, Formatting.Indented);

        return new AssetInspectionResult
        {
            AssetPath = item.Path,
            JsonText = jsonOrSvg,
            HexPreview = hexPreview,
            RawByteLength = rawBytes.Length,
            ExportTypes = exportTypes,
            Texture = texture,
            WarningMessage = warning
        };
    }

    public static TexturePreviewData TryDecodeStandaloneImage(string name, string extension, byte[] rawBytes, out string warning)
    {
        warning = null;
        if (rawBytes.Length == 0)
        {
            warning = "Image file is empty or could not be extracted.";
            return null;
        }

        var ext = extension.ToLowerInvariant();
        var fmtLabel = $"{ext.TrimStart('.').ToUpperInvariant()} (RGBA8)";

        // Vector SVG path via Svg.Skia (renders crisp high-DPI RGBA8888 bitmap)
        if (ext == ".svg")
        {
            return TryDecodeSvgImage(name, rawBytes, out warning);
        }

        // Primary path: SixLabors.ImageSharp (PNG, JPEG, WebP, BMP, GIF, TGA, TIFF)
        if (ext != ".ico")
        {
            try
            {
                using var image = Image.Load<Rgba32>(rawBytes);
                int w = image.Width;
                int h = image.Height;
                var rgba = new byte[w * h * 4];
                image.CopyPixelDataTo(rgba);

                byte[] pngBytes;
                if (ext == ".png")
                {
                    pngBytes = rawBytes;
                }
                else
                {
                    using var pngMs = new MemoryStream();
                    image.SaveAsPng(pngMs);
                    pngBytes = pngMs.ToArray();
                }

                return new TexturePreviewData
                {
                    Name = name,
                    Width = w,
                    Height = h,
                    PixelFormat = fmtLabel,
                    MipCount = 1,
                    IsSRgb = true,
                    RgbaPixels = rgba,
                    PngBytes = pngBytes,
                    DdsBytes = BuildRgbaDds(w, h, rgba)
                };
            }
            catch
            {
                // Fall through to SkiaSharp fallback
            }
        }

        // Fallback path: SkiaSharp (handles .ico and edge-case encodings)
        try
        {
            using var decoded = SKBitmap.Decode(rawBytes);
            if (decoded == null || decoded.Width <= 0 || decoded.Height <= 0)
            {
                warning = $"Unsupported or corrupted {ext} image.";
                return null;
            }

            using var rgbaBitmap = new SKBitmap(new SKImageInfo(decoded.Width, decoded.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            if (!decoded.CopyTo(rgbaBitmap, SKColorType.Rgba8888))
            {
                using var canvas = new SKCanvas(rgbaBitmap);
                canvas.DrawBitmap(decoded, 0, 0);
            }

            int w = rgbaBitmap.Width;
            int h = rgbaBitmap.Height;
            var rgba = new byte[w * h * 4];
            Marshal.Copy(rgbaBitmap.GetPixels(), rgba, 0, rgba.Length);

            byte[] pngBytes;
            if (ext == ".png")
            {
                pngBytes = rawBytes;
            }
            else
            {
                using var skImg = SKImage.FromBitmap(rgbaBitmap);
                using var encoded = skImg.Encode(SKEncodedImageFormat.Png, 100);
                pngBytes = encoded.ToArray();
            }

            return new TexturePreviewData
            {
                Name = name,
                Width = w,
                Height = h,
                PixelFormat = fmtLabel,
                MipCount = 1,
                IsSRgb = true,
                RgbaPixels = rgba,
                PngBytes = pngBytes,
                DdsBytes = BuildRgbaDds(w, h, rgba)
            };
        }
        catch (Exception ex)
        {
            warning = $"Image decode failed: {ex.Message}";
            return null;
        }
    }

    private AssetInspectionResult InspectPackage(DefaultFileProvider provider, VirtualFileItem item, byte[] rawBytes, string hexPreview, CancellationToken ct, Action<string> onProgress = null)
    {
        string jsonText;
        var exportTypes = new List<string>();
        TexturePreviewData texturePreview = null;
        MeshPreviewData meshPreview = null;
        List<SceneMeshEntry> worldSceneMeshes = null;
        List<SceneLightData> worldSceneLights = null;
        ProceduralMapMetadata proceduralMapMeta = null;
        AnimationClipData animationClip = null;
        AudioPreviewData audioPreview = null;
        StructuredTableData tableData = null;
        string warning = null;

        try
        {
            var pkg = provider.LoadPackage(item.Path);
            ct.ThrowIfCancellationRequested();
            var exports = pkg.GetExports().ToList();

            foreach (var exp in exports)
            {
                exportTypes.Add(exp.ExportType);
            }

            jsonText = JsonConvert.SerializeObject(exports, Formatting.Indented);

            // Check for Texture2D
            var tex = exports.OfType<UTexture2D>().FirstOrDefault();
            if (tex != null)
            {
                texturePreview = TryDecodeTexture(tex, out var texWarning);
                if (!string.IsNullOrEmpty(texWarning))
                    warning = texWarning;
            }

            // Check for StaticMesh or SkeletalMesh
            var staticMesh = exports.OfType<UStaticMesh>().FirstOrDefault();
            if (staticMesh != null)
            {
                meshPreview = TryDecodeStaticMesh(staticMesh, item.Path, out var meshWarning);
                if (!string.IsNullOrEmpty(meshWarning))
                    warning = string.IsNullOrEmpty(warning) ? meshWarning : $"{warning} | {meshWarning}";
            }
            else
            {
                var skeletalMesh = exports.OfType<USkeletalMesh>().FirstOrDefault();
                if (skeletalMesh != null)
                {
                    meshPreview = TryDecodeSkeletalMesh(skeletalMesh, item.Path, out var meshWarning);
                    if (!string.IsNullOrEmpty(meshWarning))
                        warning = string.IsNullOrEmpty(warning) ? meshWarning : $"{warning} | {meshWarning}";
                }
            }

            // Check for World / Level (.umap) with StaticMesh / InstancedStaticMesh / SkeletalMesh components & lights
            if (meshPreview == null && item.Path.EndsWith(".umap", StringComparison.OrdinalIgnoreCase))
            {
                worldSceneMeshes = TryDecodeWorldMap(exports, item.Path, ct, out var worldWarning);
                worldSceneLights = ExtractWorldLights(exports);
                if (!string.IsNullOrEmpty(worldWarning))
                    warning = string.IsNullOrEmpty(warning) ? worldWarning : $"{warning} | {worldWarning}";
            }
            else if (meshPreview == null && DbdProceduralMapService.IsDbdProceduralTileMap(exports, item.Path))
            {
                List<VirtualFileItem> loadedFiles;
                lock (_gate) loadedFiles = _loadedFiles;

                var (procMeshes, procLights, procMeta, procWarn) = DbdProceduralMapService.BuildProceduralMap(
                    provider,
                    loadedFiles,
                    exports,
                    item.Path,
                    seed: 1,
                    (sm, key, texCache, overrides) => TryDecodeStaticMesh(sm, key, out _, texCache, lod0Only: true, overrideMaterials: overrides),
                    (sk, key, texCache, overrides) => TryDecodeSkeletalMesh(sk, key, out _, texCache, lod0Only: true, overrideMaterials: overrides),
                    ExtractOverrideMaterials,
                    BuildMeshCacheKey,
                    ct,
                    onProgress);

                if (procMeshes.Count > 0)
                    worldSceneMeshes = procMeshes;
                if (procLights.Count > 0)
                    worldSceneLights = procLights;
                proceduralMapMeta = procMeta;
                if (!string.IsNullOrEmpty(procWarn))
                    warning = string.IsNullOrEmpty(warning) ? procWarn : $"{warning} | {procWarn}";
            }

            // Check for AnimationAsset (AnimSequence / AnimMontage / AnimComposite)
            var animAsset = exports.OfType<UAnimationAsset>().FirstOrDefault();
            if (animAsset != null)
            {
                animationClip = TryDecodeAnimation(animAsset, item.Path, out var animWarning);
                if (!string.IsNullOrEmpty(animWarning))
                    warning = string.IsNullOrEmpty(warning) ? animWarning : $"{warning} | {animWarning}";
            }

            // Check for SoundWave, Wwise AkMediaAssetData, or AkAudioEvent (resolving linked .wem/.bnk streams)
            audioPreview = TryDecodePackageAudio(provider, exports, item.Path, jsonText, out var audioWarning);
            if (!string.IsNullOrEmpty(audioWarning))
                warning = string.IsNullOrEmpty(warning) ? audioWarning : $"{warning} | {audioWarning}";

            // Check for DataTable or StringTable
            var dataTable = exports.OfType<UDataTable>().FirstOrDefault();
            if (dataTable != null)
            {
                tableData = ExtractDataTable(dataTable);
            }
            else
            {
                var stringTable = exports.OfType<UStringTable>().FirstOrDefault();
                if (stringTable != null)
                {
                    tableData = ExtractStringTable(stringTable);
                }
            }
        }
        catch (Exception ex)
        {
            warning = $"Package parse error: {ex.Message}";
            jsonText = $"// Failed to parse package '{item.Path}'\n// Error: {ex.Message}\n// Tip: Ensure the Engine Version and .usmap mappings match this game.";
        }

        return new AssetInspectionResult
        {
            AssetPath = item.Path,
            JsonText = jsonText,
            HexPreview = hexPreview,
            RawByteLength = rawBytes.Length,
            ExportTypes = exportTypes.Distinct().ToList(),
            Texture = texturePreview,
            Mesh = meshPreview,
            WorldSceneMeshes = worldSceneMeshes,
            WorldSceneLights = worldSceneLights,
            ProceduralMap = proceduralMapMeta,
            Animation = animationClip,
            Audio = audioPreview,
            Table = tableData,
            WarningMessage = warning
        };
    }

    public Task<(List<SceneMeshEntry> Entries, List<SceneLightData> Lights, ProceduralMapMetadata Metadata, string Warning)> RegenerateProceduralMapAsync(
        string mapAssetPath,
        int seed,
        CancellationToken ct = default,
        Action<string> onProgress = null)
    {
        return Task.Run(() =>
        {
            DefaultFileProvider provider;
            List<VirtualFileItem> loadedFiles;
            lock (_gate)
            {
                provider = _provider;
                loadedFiles = _loadedFiles;
            }

            if (provider == null)
            {
                return (new List<SceneMeshEntry>(), new List<SceneLightData>(), new ProceduralMapMetadata
                {
                    MapName = Path.GetFileNameWithoutExtension(mapAssetPath),
                    MapAssetPath = mapAssetPath,
                    ThemeFolder = string.Empty,
                    Seed = seed
                }, "No workspace mounted.");
            }

            var pkg = provider.LoadPackage(mapAssetPath);
            ct.ThrowIfCancellationRequested();
            var exports = pkg.GetExports().ToList();

            return DbdProceduralMapService.BuildProceduralMap(
                provider,
                loadedFiles,
                exports,
                mapAssetPath,
                seed,
                (sm, key, texCache, overrides) => TryDecodeStaticMesh(sm, key, out _, texCache, lod0Only: true, overrideMaterials: overrides),
                (sk, key, texCache, overrides) => TryDecodeSkeletalMesh(sk, key, out _, texCache, lod0Only: true, overrideMaterials: overrides),
                ExtractOverrideMaterials,
                BuildMeshCacheKey,
                ct,
                onProgress);
        }, ct);
    }

    private static TexturePreviewData TryDecodeTexture(UTexture2D tex, out string warning)
    {
        warning = null;
        try
        {
            var cTex = tex.Decode(new ExportOptions());
            if (cTex == null)
            {
                warning = "Texture decoded to null (missing .ubulk or unsupported pixel format).";
                return null;
            }

            var pngData = cTex.Encode(new ExportOptions(textureFormat: ETextureFormat.Png), out _);
            var rgba = cTex.Data ?? [];
            byte[] ddsData = rgba.Length >= cTex.Width * cTex.Height * 4
                ? BuildRgbaDds(cTex.Width, cTex.Height, rgba)
                : null;

            return new TexturePreviewData
            {
                Name = tex.Name,
                Width = cTex.Width,
                Height = cTex.Height,
                PixelFormat = tex.Format.ToString(),
                MipCount = tex.PlatformData?.Mips?.Length ?? 1,
                IsSRgb = tex.SRGB,
                RgbaPixels = rgba,
                PngBytes = pngData,
                DdsBytes = ddsData
            };
        }
        catch (Exception ex)
        {
            warning = $"Texture decode failed: {ex.Message}";
            return null;
        }
    }

    private static List<SceneMeshEntry> TryDecodeWorldMap(
        IReadOnlyList<UObject> exports,
        string mapPath,
        CancellationToken ct,
        out string warning)
    {
        warning = null;
        var entries = new List<SceneMeshEntry>();
        var meshCache = new Dictionary<string, MeshPreviewData>(StringComparer.OrdinalIgnoreCase);
        var textureCache = new Dictionary<string, MeshTextureMap>(StringComparer.OrdinalIgnoreCase);
        int actorIdx = 0;

        try
        {
            foreach (var export in exports)
            {
                ct.ThrowIfCancellationRequested();

                if (export is UStaticMeshComponent smComp)
                {
                    if (!smComp.GetOrDefault("bVisible", true) || smComp.GetOrDefault("bHiddenInGame", false))
                        continue;

                    var smAsset = ResolveStaticMeshFromComponent(smComp);
                    if (smAsset == null)
                        continue;

                    var overrideMats = ExtractOverrideMaterials(smComp);
                    string meshKey = BuildMeshCacheKey(smAsset.GetPathName(), overrideMats);
                    if (!meshCache.TryGetValue(meshKey, out var meshData))
                    {
                        meshData = TryDecodeStaticMesh(smAsset, meshKey, out _, textureCache, lod0Only: true, overrideMaterials: overrideMats);
                        meshCache[meshKey] = meshData;
                    }

                    if (meshData == null || meshData.Lods.Count == 0)
                        continue;

                    var compWorldUe = ComputeComponentWorldMatrixUe(smComp);
                    var compWorldGl = MeshPreviewData.UnrealToOpenGlBasis * compWorldUe * MeshPreviewData.UnrealToOpenGlBasis;

                    string outerName = smComp.Outer?.Name.Text;
                    string actorName = !string.IsNullOrWhiteSpace(outerName) && !outerName.Equals("PersistentLevel", StringComparison.OrdinalIgnoreCase)
                        ? outerName
                        : smComp.Name;

                    List<Matrix4x4> instMatricesGl = null;
                    if (smComp is UInstancedStaticMeshComponent ism && ism.PerInstanceSMData is { Length: > 0 } instData)
                    {
                        instMatricesGl = new List<Matrix4x4>(instData.Length);
                        foreach (var inst in instData)
                        {
                            var t = inst.TransformData;
                            var pos = new Vector3(t.Translation.X, t.Translation.Y, t.Translation.Z);
                            var rot = new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W);
                            if (rot.LengthSquared() < 1e-8f) rot = Quaternion.Identity;
                            else rot = Quaternion.Normalize(rot);
                            var scl = new Vector3(t.Scale3D.X, t.Scale3D.Y, t.Scale3D.Z);
                            if (scl.LengthSquared() < 1e-8f) scl = Vector3.One;

                            var instLocalUe = Matrix4x4.CreateScale(scl) * Matrix4x4.CreateFromQuaternion(rot) * Matrix4x4.CreateTranslation(pos);
                            var instWorldUe = instLocalUe * compWorldUe;
                            instMatricesGl.Add(MeshPreviewData.UnrealToOpenGlBasis * instWorldUe * MeshPreviewData.UnrealToOpenGlBasis);
                        }
                    }

                    entries.Add(new SceneMeshEntry
                    {
                        Mesh = meshData,
                        CustomId = $"{mapPath}#{actorIdx++}",
                        CustomName = actorName,
                        WorldMatrixOpenGl = compWorldGl,
                        InstanceMatricesOpenGl = instMatricesGl
                    });
                }
                else if (export is USkeletalMeshComponent skComp)
                {
                    if (!skComp.GetOrDefault("bVisible", true) || skComp.GetOrDefault("bHiddenInGame", false))
                        continue;

                    var skAsset = ResolveSkeletalMeshFromComponent(skComp);
                    if (skAsset == null)
                        continue;

                    var overrideMats = ExtractOverrideMaterials(skComp);
                    string meshKey = BuildMeshCacheKey(skAsset.GetPathName(), overrideMats);
                    if (!meshCache.TryGetValue(meshKey, out var meshData))
                    {
                        meshData = TryDecodeSkeletalMesh(skAsset, meshKey, out _, textureCache, lod0Only: true, overrideMaterials: overrideMats);
                        meshCache[meshKey] = meshData;
                    }

                    if (meshData == null || meshData.Lods.Count == 0)
                        continue;

                    var compWorldUe = ComputeComponentWorldMatrixUe(skComp);
                    var compWorldGl = MeshPreviewData.UnrealToOpenGlBasis * compWorldUe * MeshPreviewData.UnrealToOpenGlBasis;

                    string outerName = skComp.Outer?.Name.Text;
                    string actorName = !string.IsNullOrWhiteSpace(outerName) && !outerName.Equals("PersistentLevel", StringComparison.OrdinalIgnoreCase)
                        ? outerName
                        : skComp.Name;

                    entries.Add(new SceneMeshEntry
                    {
                        Mesh = meshData,
                        CustomId = $"{mapPath}#{actorIdx++}",
                        CustomName = actorName,
                        WorldMatrixOpenGl = compWorldGl
                    });
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            warning = $"Map decode partial/failed: {ex.Message}";
        }

        return entries.Count > 0 ? entries : null;
    }

    private static UStaticMesh ResolveStaticMeshFromComponent(UStaticMeshComponent comp)
    {
        try
        {
            var idx = comp.GetStaticMesh();
            if (idx != null && idx.TryLoad<UStaticMesh>(out var sm) && sm != null)
                return sm;

            if (comp.Template != null && comp.Template.TryLoad<UStaticMeshComponent>(out var tmpl) && tmpl != null)
            {
                var tmplIdx = tmpl.GetStaticMesh();
                if (tmplIdx != null && tmplIdx.TryLoad<UStaticMesh>(out var tmplSm) && tmplSm != null)
                    return tmplSm;
            }
        }
        catch
        {
            // Skip unresolvable mesh reference
        }
        return null;
    }

    private static USkeletalMesh ResolveSkeletalMeshFromComponent(USkeletalMeshComponent comp)
    {
        try
        {
            if (comp.TryGetValue(out FPackageIndex idx, "SkeletalMesh") || comp.TryGetValue(out idx, "SkinnedAsset"))
            {
                if (idx != null && idx.TryLoad<USkeletalMesh>(out var sk) && sk != null)
                    return sk;
            }

            if (comp.Template != null && comp.Template.TryLoad<USkeletalMeshComponent>(out var tmpl) && tmpl != null)
            {
                if (tmpl.TryGetValue(out FPackageIndex tIdx, "SkeletalMesh") || tmpl.TryGetValue(out tIdx, "SkinnedAsset"))
                {
                    if (tIdx != null && tIdx.TryLoad<USkeletalMesh>(out var tmplSk) && tmplSk != null)
                        return tmplSk;
                }
            }
        }
        catch
        {
            // Skip unresolvable mesh reference
        }
        return null;
    }

    private static Matrix4x4 ComputeComponentWorldMatrixUe(USceneComponent comp)
    {
        var chain = new List<USceneComponent>();
        var visited = new HashSet<UObject>();
        USceneComponent cur = comp;

        while (cur != null && chain.Count < 16 && visited.Add(cur))
        {
            chain.Add(cur);
            if (cur.TryGetValue(out FPackageIndex parentIdx, "AttachParent") &&
                parentIdx != null &&
                parentIdx.TryLoad<USceneComponent>(out var parentComp) &&
                parentComp != null)
            {
                cur = parentComp;
            }
            else
            {
                break;
            }
        }

        Matrix4x4 world = Matrix4x4.Identity;
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            var c = chain[i];
            var loc = c.GetOrDefault("RelativeLocation", FVector.ZeroVector);
            var rot = c.GetOrDefault("RelativeRotation", FRotator.ZeroRotator);
            var scl = c.GetOrDefault("RelativeScale3D", FVector.OneVector);

            var fq = rot.Quaternion();
            var q = new Quaternion(fq.X, fq.Y, fq.Z, fq.W);
            if (q.LengthSquared() < 1e-8f) q = Quaternion.Identity;
            else q = Quaternion.Normalize(q);

            var s = new Vector3(scl.X, scl.Y, scl.Z);
            if (s.LengthSquared() < 1e-8f) s = Vector3.One;

            var local = Matrix4x4.CreateScale(s)
                      * Matrix4x4.CreateFromQuaternion(q)
                      * Matrix4x4.CreateTranslation(loc.X, loc.Y, loc.Z);

            world = local * world;
        }

        return world;
    }

    private static List<SceneLightData> ExtractWorldLights(List<UObject> exports)
    {
        var lights = new List<SceneLightData>();
        foreach (var exp in exports)
        {
            if (exp is not ULightComponentBase lightComp) continue;
            if (!lightComp.GetOrDefault("bVisible", true)) continue;
            if (!lightComp.GetOrDefault("bAffectsWorld", true)) continue;

            string typeName = exp.ExportType ?? string.Empty;
            SceneLightKind? kind = null;
            if (typeName.Contains("DirectionalLight", StringComparison.OrdinalIgnoreCase))
                kind = SceneLightKind.Directional;
            else if (typeName.Contains("SpotLight", StringComparison.OrdinalIgnoreCase))
                kind = SceneLightKind.Spot;
            else if (typeName.Contains("PointLight", StringComparison.OrdinalIgnoreCase))
                kind = SceneLightKind.Point;

            if (kind == null) continue;

            float rawIntensity = lightComp.GetOrDefault("Intensity", kind == SceneLightKind.Directional ? 3.0f : 5.0f);
            if (!float.IsFinite(rawIntensity) || rawIntensity <= 0.001f) continue;

            var fColor = lightComp.GetOrDefault("LightColor", new FColor(255, 255, 255, 255));
            if (fColor.R == 0 && fColor.G == 0 && fColor.B == 0) continue;

            var colorLin = new Vector3(
                MathF.Pow(fColor.R / 255f, 2.2f),
                MathF.Pow(fColor.G / 255f, 2.2f),
                MathF.Pow(fColor.B / 255f, 2.2f));

            var worldUe = lightComp is USceneComponent sc ? ComputeComponentWorldMatrixUe(sc) : Matrix4x4.Identity;
            var worldGl = MeshPreviewData.UnrealToOpenGlBasis * worldUe * MeshPreviewData.UnrealToOpenGlBasis;
            var posGl = worldGl.Translation;
            var dirGl = Vector3.TransformNormal(Vector3.UnitX, worldGl);
            dirGl = dirGl.LengthSquared() > 1e-6f ? Vector3.Normalize(dirGl) : new Vector3(0f, -1f, 0f);

            float radius = Math.Clamp(lightComp.GetOrDefault("AttenuationRadius", 1200f), 150f, 6000f);
            float outerCos = -2.0f;
            float innerCos = -2.0f;
            if (kind == SceneLightKind.Spot)
            {
                float outerDeg = Math.Clamp(lightComp.GetOrDefault("OuterConeAngle", 44f), 2f, 89f);
                float innerDeg = Math.Clamp(lightComp.GetOrDefault("InnerConeAngle", outerDeg * 0.5f), 0f, outerDeg - 0.5f);
                outerCos = MathF.Cos(outerDeg * (MathF.PI / 180f));
                innerCos = MathF.Cos(innerDeg * (MathF.PI / 180f));
            }

            // Compress Unreal's wide physical intensity range into balanced PBR radiance
            float pbrIntensity = Math.Clamp(MathF.Log2(1f + rawIntensity) * 0.65f, 0.25f, 3.0f);

            lights.Add(new SceneLightData
            {
                Name = lightComp.Outer?.Name.Text ?? lightComp.Name,
                Kind = kind.Value,
                PositionOpenGl = posGl,
                DirectionOpenGl = dirGl,
                Color = colorLin,
                Intensity = pbrIntensity,
                AttenuationRadius = radius,
                OuterConeCos = outerCos,
                InnerConeCos = innerCos
            });
        }

        if (lights.Count == 0) return null;

        // Keep directional lights first, followed by strongest local lights (up to 32)
        return lights
            .OrderBy(l => l.Kind == SceneLightKind.Directional ? 0 : 1)
            .ThenByDescending(l => l.Intensity)
            .Take(33)
            .ToList();
    }

    private static FPackageIndex[] ExtractOverrideMaterials(UObject comp)
    {
        try
        {
            if (comp.TryGetValue(out FPackageIndex[] overrides, "OverrideMaterials") && overrides is { Length: > 0 })
            {
                if (overrides.Any(o => o != null && !o.IsNull))
                    return overrides;
            }
        }
        catch
        {
            // Ignore malformed OverrideMaterials
        }
        return null;
    }

    private static string BuildMeshCacheKey(string baseMeshPath, FPackageIndex[] overrideMaterials)
    {
        if (overrideMaterials == null || overrideMaterials.Length == 0)
            return baseMeshPath;

        var sb = new StringBuilder(baseMeshPath);
        sb.Append("|ov:");
        for (int i = 0; i < overrideMaterials.Length; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(overrideMaterials[i]?.Name ?? string.Empty);
        }
        return sb.ToString();
    }

    private static MeshMaterialDto[] ApplyOverrideMaterials(MeshMaterialDto[] baseMaterials, FPackageIndex[] overrideMaterials)
    {
        if (baseMaterials == null || baseMaterials.Length == 0)
            return [];
        if (overrideMaterials == null || overrideMaterials.Length == 0)
            return baseMaterials;

        var merged = new MeshMaterialDto[baseMaterials.Length];
        for (int i = 0; i < baseMaterials.Length; i++)
        {
            var orig = baseMaterials[i];
            if (i < overrideMaterials.Length && overrideMaterials[i] is { IsNull: false } ov)
            {
                merged[i] = new MeshMaterialDto(orig.SlotName, ov);
            }
            else
            {
                merged[i] = orig;
            }
        }
        return merged;
    }

    private static MeshPreviewData TryDecodeStaticMesh(
        UStaticMesh staticMesh,
        string assetPath,
        out string warning,
        IDictionary<string, MeshTextureMap> sharedTextureCache = null,
        bool lod0Only = false,
        FPackageIndex[] overrideMaterials = null)
    {
        warning = null;
        try
        {
            var options = new ExportOptions(
                naniteMeshFormat: ENaniteMeshFormat.NaniteLast,
                meshQuality: EMeshQuality.All);

            using var dto = new StaticMeshDto(staticMesh, options);
            var effectiveMats = ApplyOverrideMaterials(dto.Materials, overrideMaterials);
            var materials = ResolveMeshMaterials(effectiveMats, sharedTextureCache);
            var lods = new List<MeshLodData>();

            int maxLod = lod0Only ? Math.Min(1, dto.LODs.Count) : dto.LODs.Count;
            for (int i = 0; i < maxLod; i++)
            {
                var lod = dto.LODs[i];
                if (lod.Vertices == null || lod.Vertices.Length == 0 || lod.Indices == null || lod.Indices.Length < 3)
                    continue;

                lods.Add(BuildStaticLod(i, lod, materials));
            }

            if (lods.Count == 0)
            {
                warning = "StaticMesh contains no renderable LODs.";
                return null;
            }

            var (min, max, center, radius) = MeshPreviewData.ComputeBounds(lods[0].InterleavedVertices);
            return new MeshPreviewData
            {
                Name = staticMesh.Name,
                AssetPath = assetPath,
                MeshKind = "StaticMesh",
                BoneCount = 0,
                Lods = lods,
                Materials = materials,
                BoundsMin = min,
                BoundsMax = max,
                BoundsCenter = center,
                BoundsRadius = radius
            };
        }
        catch (Exception ex)
        {
            warning = $"StaticMesh decode failed: {ex.Message}";
            return null;
        }
    }

    private static MeshPreviewData TryDecodeSkeletalMesh(
        USkeletalMesh skeletalMesh,
        string assetPath,
        out string warning,
        IDictionary<string, MeshTextureMap> sharedTextureCache = null,
        bool lod0Only = false,
        FPackageIndex[] overrideMaterials = null)
    {
        warning = null;
        try
        {
            var options = new ExportOptions(meshQuality: EMeshQuality.All);

            using var dto = new SkeletalMeshDto(skeletalMesh, options);
            var effectiveMats = ApplyOverrideMaterials(dto.Materials, overrideMaterials);
            var materials = ResolveMeshMaterials(effectiveMats, sharedTextureCache);
            var bones = BuildBoneHierarchy(dto.Bones);
            var lods = new List<MeshLodData>();

            int maxLod = lod0Only ? Math.Min(1, dto.LODs.Count) : dto.LODs.Count;
            for (int i = 0; i < maxLod; i++)
            {
                var lod = dto.LODs[i];
                if (lod.Vertices == null || lod.Vertices.Length == 0 || lod.Indices == null || lod.Indices.Length < 3)
                    continue;

                lods.Add(BuildSkinnedLod(i, lod, materials, bones.Count));
            }

            if (lods.Count == 0)
            {
                warning = "SkeletalMesh contains no renderable LODs.";
                return null;
            }

            var (min, max, center, radius) = MeshPreviewData.ComputeBounds(lods[0].InterleavedVertices);
            return new MeshPreviewData
            {
                Name = skeletalMesh.Name,
                AssetPath = assetPath,
                MeshKind = "SkeletalMesh",
                BoneCount = bones.Count,
                Bones = bones,
                Lods = lods,
                Materials = materials,
                BoundsMin = min,
                BoundsMax = max,
                BoundsCenter = center,
                BoundsRadius = radius
            };
        }
        catch (Exception ex)
        {
            warning = $"SkeletalMesh decode failed: {ex.Message}";
            return null;
        }
    }

    private static MeshLodData BuildStaticLod(int lodIndex, MeshLodDto<MeshVertex> lod, List<MeshMaterialData> materials)
    {
        var verts = lod.Vertices;
        const int stride = MeshLodData.VertexStrideFloats;
        var interleaved = new float[verts.Length * stride];
        for (int v = 0; v < verts.Length; v++)
        {
            var mv = verts[v];
            var p = MeshPreviewData.UnrealPositionToOpenGl(mv.Position.X, mv.Position.Y, mv.Position.Z);
            var n = MeshPreviewData.UnrealNormalToOpenGl(mv.Normal.X, mv.Normal.Y, mv.Normal.Z);
            // In Unreal Engine, bitangent handedness sign is stored in Normal.W (TangentZ.W), not Tangent.W
            var t = MeshPreviewData.UnrealTangentToOpenGl(mv.Tangent.X, mv.Tangent.Y, mv.Tangent.Z, mv.Normal.W);
            int o = v * stride;
            interleaved[o] = p.X;
            interleaved[o + 1] = p.Y;
            interleaved[o + 2] = p.Z;
            interleaved[o + 3] = n.X;
            interleaved[o + 4] = n.Y;
            interleaved[o + 5] = n.Z;
            interleaved[o + 6] = t.X;
            interleaved[o + 7] = t.Y;
            interleaved[o + 8] = t.Z;
            interleaved[o + 9] = t.W;
            interleaved[o + 10] = mv.Uv.U;
            interleaved[o + 11] = mv.Uv.V;
        }

        var indices = (uint[])lod.Indices.Clone();
        var sections = BuildMeshSections(lod.Sections, indices.Length, materials);
        return new MeshLodData
        {
            LodIndex = lodIndex,
            Label = $"LOD{lodIndex} ({indices.Length / 3:N0} tris)",
            InterleavedVertices = interleaved,
            Indices = indices,
            Sections = sections
        };
    }

    private static List<MeshBoneData> BuildBoneHierarchy(MeshBoneDto[] dtoBones)
    {
        var result = new List<MeshBoneData>();
        if (dtoBones == null || dtoBones.Length == 0)
            return result;

        var globalUe = new Matrix4x4[dtoBones.Length];
        for (int i = 0; i < dtoBones.Length; i++)
        {
            var b = dtoBones[i];
            var pos = new Vector3(b.Transform.Translation.X, b.Transform.Translation.Y, b.Transform.Translation.Z);
            var rot = new Quaternion(b.Transform.Rotation.X, b.Transform.Rotation.Y, b.Transform.Rotation.Z, b.Transform.Rotation.W);
            if (rot.LengthSquared() < 1e-8f) rot = Quaternion.Identity;
            else rot = Quaternion.Normalize(rot);

            var scale = new Vector3(b.Transform.Scale3D.X, b.Transform.Scale3D.Y, b.Transform.Scale3D.Z);
            if (scale.LengthSquared() < 1e-8f) scale = Vector3.One;

            var local = Matrix4x4.CreateScale(scale)
                      * Matrix4x4.CreateFromQuaternion(rot)
                      * Matrix4x4.CreateTranslation(pos);

            globalUe[i] = b.ParentIndex >= 0 && b.ParentIndex < i
                ? local * globalUe[b.ParentIndex]
                : local;

            var invBind = Matrix4x4.Invert(globalUe[i], out var inv) ? inv : Matrix4x4.Identity;

            result.Add(new MeshBoneData
            {
                Index = i,
                Name = string.IsNullOrWhiteSpace(b.Name) ? $"Bone_{i}" : b.Name,
                ParentIndex = b.ParentIndex,
                BindPositionUe = pos,
                BindRotationUe = rot,
                BindScaleUe = scale,
                InverseBindUe = invBind
            });
        }

        return result;
    }

    private static AnimationClipData TryDecodeAnimation(UAnimationAsset animAsset, string assetPath, out string warning)
    {
        warning = null;
        try
        {
            var animSet = animAsset.ConvertAnims();
            if (animSet == null || animSet.Sequences.Count == 0)
            {
                warning = "Animation asset contains no playable sequences.";
                return null;
            }

            var seq = animSet.Sequences[0];
            var refBones = animSet.Skeleton?.ReferenceSkeleton?.FinalRefBoneInfo;
            int numFrames = Math.Max(1, seq.NumFrames);
            float fps = seq.FramesPerSecond > 0.01f ? seq.FramesPerSecond : 30f;
            float duration = numFrames > 1 ? (numFrames - 1) / fps : 1f / fps;

            var tracks = new Dictionary<string, AnimationTrackData>(StringComparer.OrdinalIgnoreCase);
            int trackCount = seq.Tracks.Count;
            for (int i = 0; i < trackCount; i++)
            {
                var tr = seq.Tracks[i];
                if (tr == null || !tr.HasKeys())
                    continue;

                string boneName = refBones != null && i < refBones.Length
                    ? refBones[i].Name.Text
                    : $"Bone_{i}";

                var posKeys = new Vector3[tr.KeyPos.Length];
                for (int k = 0; k < tr.KeyPos.Length; k++)
                    posKeys[k] = new Vector3(tr.KeyPos[k].X, tr.KeyPos[k].Y, tr.KeyPos[k].Z);

                var rotKeys = new Quaternion[tr.KeyQuat.Length];
                for (int k = 0; k < tr.KeyQuat.Length; k++)
                {
                    var q = new Quaternion(tr.KeyQuat[k].X, tr.KeyQuat[k].Y, tr.KeyQuat[k].Z, tr.KeyQuat[k].W);
                    rotKeys[k] = q.LengthSquared() > 1e-8f ? Quaternion.Normalize(q) : Quaternion.Identity;
                }

                var scaleKeys = new Vector3[tr.KeyScale.Length];
                for (int k = 0; k < tr.KeyScale.Length; k++)
                    scaleKeys[k] = new Vector3(tr.KeyScale[k].X, tr.KeyScale[k].Y, tr.KeyScale[k].Z);

                tracks[boneName] = new AnimationTrackData
                {
                    BoneName = boneName,
                    PositionsUe = posKeys,
                    RotationsUe = rotKeys,
                    ScalesUe = scaleKeys
                };
            }

            return new AnimationClipData
            {
                Name = string.IsNullOrWhiteSpace(seq.Name) ? animAsset.Name : seq.Name,
                AssetPath = assetPath,
                SkeletonName = animSet.Skeleton?.Name ?? string.Empty,
                FrameCount = numFrames,
                FrameRate = fps,
                Duration = duration,
                IsAdditive = seq.IsAdditive,
                TracksByBone = tracks
            };
        }
        catch (DllNotFoundException ex) when (ex.Message.Contains("CUE4Parse-Natives", StringComparison.OrdinalIgnoreCase))
        {
            warning = "ACL animation decompression requires CUE4Parse-Natives.dll next to PakForge.exe or in %AppData%\\PakForge\\Natives\\.";
            return null;
        }
        catch (Exception ex)
        {
            warning = $"Animation decode failed: {ex.Message}";
            return null;
        }
    }

    private static MeshLodData BuildSkinnedLod(int lodIndex, MeshLodDto<SkinnedMeshVertex> lod, List<MeshMaterialData> materials, int boneCount)
    {
        var verts = lod.Vertices;
        const int stride = MeshLodData.VertexStrideFloats;
        var interleaved = new float[verts.Length * stride];
        float[] boneIndices = boneCount > 0 ? new float[verts.Length * 4] : null;
        float[] boneWeights = boneCount > 0 ? new float[verts.Length * 4] : null;

        for (int v = 0; v < verts.Length; v++)
        {
            var mv = verts[v];
            var p = MeshPreviewData.UnrealPositionToOpenGl(mv.Position.X, mv.Position.Y, mv.Position.Z);
            var n = MeshPreviewData.UnrealNormalToOpenGl(mv.Normal.X, mv.Normal.Y, mv.Normal.Z);
            // In Unreal Engine, bitangent handedness sign is stored in Normal.W (TangentZ.W), not Tangent.W
            var t = MeshPreviewData.UnrealTangentToOpenGl(mv.Tangent.X, mv.Tangent.Y, mv.Tangent.Z, mv.Normal.W);
            int o = v * stride;
            interleaved[o] = p.X;
            interleaved[o + 1] = p.Y;
            interleaved[o + 2] = p.Z;
            interleaved[o + 3] = n.X;
            interleaved[o + 4] = n.Y;
            interleaved[o + 5] = n.Z;
            interleaved[o + 6] = t.X;
            interleaved[o + 7] = t.Y;
            interleaved[o + 8] = t.Z;
            interleaved[o + 9] = t.W;
            interleaved[o + 10] = mv.Uv.U;
            interleaved[o + 11] = mv.Uv.V;

            if (boneIndices != null && boneWeights != null)
            {
                int bo = v * 4;
                var infs = mv.Influences;
                if (infs is { Length: > 0 })
                {
                    // Pick top 4 bone influences by weight and normalize
                    float wSum = 0f;
                    int count = Math.Min(4, infs.Length);
                    if (infs.Length <= 4)
                    {
                        for (int k = 0; k < count; k++)
                        {
                            int bIdx = Math.Clamp(infs[k].Bone, 0, boneCount - 1);
                            float w = Math.Max(0f, infs[k].Weight);
                            boneIndices[bo + k] = bIdx;
                            boneWeights[bo + k] = w;
                            wSum += w;
                        }
                    }
                    else
                    {
                        var top4 = infs.OrderByDescending(x => x.Weight).Take(4).ToArray();
                        for (int k = 0; k < top4.Length; k++)
                        {
                            int bIdx = Math.Clamp(top4[k].Bone, 0, boneCount - 1);
                            float w = Math.Max(0f, top4[k].Weight);
                            boneIndices[bo + k] = bIdx;
                            boneWeights[bo + k] = w;
                            wSum += w;
                        }
                    }

                    if (wSum > 1e-6f)
                    {
                        float invW = 1f / wSum;
                        boneWeights[bo + 0] *= invW;
                        boneWeights[bo + 1] *= invW;
                        boneWeights[bo + 2] *= invW;
                        boneWeights[bo + 3] *= invW;
                    }
                    else
                    {
                        boneWeights[bo] = 1f;
                    }
                }
                else
                {
                    boneWeights[bo] = 1f;
                }
            }
        }

        var indices = (uint[])lod.Indices.Clone();
        var sections = BuildMeshSections(lod.Sections, indices.Length, materials);
        return new MeshLodData
        {
            LodIndex = lodIndex,
            Label = $"LOD{lodIndex} ({indices.Length / 3:N0} tris)",
            InterleavedVertices = interleaved,
            Indices = indices,
            Sections = sections,
            BoneIndices = boneIndices,
            BoneWeights = boneWeights
        };
    }

    private static List<MeshSectionData> BuildMeshSections(MeshSectionDto[] dtoSections, int totalIndexCount, List<MeshMaterialData> materials)
    {
        var result = new List<MeshSectionData>();
        if (dtoSections != null)
        {
            foreach (var sec in dtoSections)
            {
                if (sec.NumFaces <= 0) continue;
                int first = Math.Max(0, sec.FirstIndex);
                int count = Math.Min(sec.NumFaces * 3, totalIndexCount - first);
                if (count < 3) continue;

                int matIdx = sec.MaterialIndex;
                string matName = matIdx >= 0 && matIdx < materials.Count
                    ? materials[matIdx].Name
                    : $"Material_{matIdx}";

                result.Add(new MeshSectionData
                {
                    MaterialIndex = matIdx,
                    FirstIndex = first,
                    IndexCount = count,
                    MaterialName = matName
                });
            }
        }

        if (result.Count == 0 && totalIndexCount >= 3)
        {
            result.Add(new MeshSectionData
            {
                MaterialIndex = 0,
                FirstIndex = 0,
                IndexCount = totalIndexCount,
                MaterialName = materials.Count > 0 ? materials[0].Name : "Default"
            });
        }

        return result;
    }

    private static List<MeshMaterialData> ResolveMeshMaterials(
        MeshMaterialDto[] dtoMaterials,
        IDictionary<string, MeshTextureMap> sharedTextureCache = null)
    {
        var list = new List<MeshMaterialData>();
        if (dtoMaterials == null || dtoMaterials.Length == 0)
            return list;

        IDictionary<string, MeshTextureMap> decodedCache = sharedTextureCache ?? new Dictionary<string, MeshTextureMap>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < dtoMaterials.Length; i++)
        {
            var matDto = dtoMaterials[i];
            string slotName = string.IsNullOrWhiteSpace(matDto.SlotName) ? $"Material_{i}" : matDto.SlotName;
            Vector4 baseColor = new(0.76f, 0.80f, 0.85f, 1.0f);
            float roughness = 0.62f;
            float metallic = 0.0f;
            Vector3 emissiveColor = Vector3.Zero;
            float alphaCutoff = 0.35f;
            bool useAlphaCutout = false;
            bool isTranslucent = false;
            bool isVisibleByDefault = true;
            Vector3 ormChannelMap = new(0, 1, 2);
            var shadingProfile = MaterialShadingProfile.DefaultLit;

            UTexture2D diffuseTex = null;
            UTexture2D normalTex = null;
            UTexture2D ormTex = null;
            string ormParamHint = null;
            UTexture2D occlusionTex = null;
            UTexture2D emissiveTex = null;
            UTexture2D opacityTex = null;

            try
            {
                if (matDto.Material != null && matDto.Material.TryLoad<UMaterialInterface>(out var matObj) && matObj != null)
                {
                    if (!string.IsNullOrWhiteSpace(matObj.Name))
                        slotName = matObj.Name;

                    // Tier 1: Direct MaterialInstanceConstant overrides (highest signal: author-assigned textures)
                    var micTexDict = new Dictionary<string, UTexture>(StringComparer.OrdinalIgnoreCase);
                    if (matObj is UMaterialInstanceConstant mic && mic.TextureParameterValues is { Length: > 0 })
                    {
                        foreach (var tp in mic.TextureParameterValues)
                        {
                            if (tp.ParameterValue != null && tp.ParameterValue.TryLoad<UTexture2D>(out var t2d) && t2d != null)
                                micTexDict[tp.Name] = t2d;
                        }
                    }

                    bool explicitOpaque = false;
                    // Tier 2: CMaterialParams2 inspection (ShadingModel + BlendMode + canonical PM_* & custom params)
                    var loadedTexDict = new Dictionary<string, UTexture>(StringComparer.OrdinalIgnoreCase);
                    try
                    {
                        var matParams = new CMaterialParams2();
                        matObj.GetParams(matParams, EMaterialDepth.AllLayers);

                        shadingProfile = MapShadingModel(matParams.ShadingModel);

                        explicitOpaque = matParams.BlendMode == EBlendMode.BLEND_Opaque;
                        if (matParams.BlendMode is EBlendMode.BLEND_Masked or EBlendMode.BLEND_Translucent)
                            useAlphaCutout = true;
                        if (matParams.BlendMode is EBlendMode.BLEND_Translucent or EBlendMode.BLEND_AlphaComposite or EBlendMode.BLEND_Additive)
                        {
                            isTranslucent = true;
                            if (matParams.Scalars.TryGetValue("OverallOpacity", out float overallOpacity) && overallOpacity <= 0.001f)
                                isVisibleByDefault = false;
                        }

                        foreach (var kvp in matParams.Textures)
                        {
                            if (kvp.Value != null && kvp.Value.TryLoad<UTexture2D>(out var t2d) && t2d != null)
                                loadedTexDict[kvp.Key] = t2d;
                        }

                        // Author-assigned primary Diffuse / Normal / ORM parameters on the MIC (or inherited parent MIC)
                        // take precedence over CUE4Parse's heuristic PM_* slots (which often grab secondary vertex-blend
                        // layers like Green_Normal / Cyan_ORM / Moss / Snow in multi-layer shaders).
                        if (micTexDict.Count > 0)
                        {
                            diffuseTex = PickExplicitPrimaryDiffuse(micTexDict);
                            normalTex = PickExplicitPrimaryNormal(micTexDict);
                            ormTex = PickExplicitPrimaryOrm(micTexDict);
                            if (ormTex != null) ormParamHint = ormTex.Name;
                        }
                        if (loadedTexDict.Count > 0)
                        {
                            diffuseTex ??= PickExplicitPrimaryDiffuse(loadedTexDict);
                            normalTex ??= PickExplicitPrimaryNormal(loadedTexDict);
                            if (ormTex == null)
                            {
                                ormTex = PickExplicitPrimaryOrm(loadedTexDict);
                                if (ormTex != null) ormParamHint = ormTex.Name;
                            }
                        }

                        // Prefer canonical CUE4Parse PM_* and standard primary Diffuse/Normal/ORM slots next
                        if (diffuseTex == null && loadedTexDict.TryGetValue("PM_Diffuse", out var pmDiff) && pmDiff is UTexture2D pmDiff2d && !IsPlaceholderTexture(pmDiff2d) && !IsNonColorDiffuseName(pmDiff2d.Name))
                            diffuseTex = pmDiff2d;
                        if (diffuseTex == null && matParams.TryGetTexture2d(out var standardDiff, CMaterialParams2.Diffuse[0]) && standardDiff is UTexture2D stdTex && !IsPlaceholderTexture(stdTex) && !IsNonColorDiffuseName(stdTex.Name))
                            diffuseTex = stdTex;
                        if (normalTex == null && loadedTexDict.TryGetValue("PM_Normals", out var pmNorm) && pmNorm is UTexture2D pmNorm2d && !IsPlaceholderTexture(pmNorm2d))
                            normalTex = pmNorm2d;
                        if (ormTex == null && loadedTexDict.TryGetValue("PM_SpecularMasks", out var pmOrm) && pmOrm is UTexture2D pmOrm2d && !IsPlaceholderTexture(pmOrm2d))
                        {
                            ormTex = pmOrm2d;
                            ormParamHint = pmOrm2d.Name;
                        }

                        // Check explicit MIC overrides before generic parent defaults
                        if (micTexDict.Count > 0)
                        {
                            diffuseTex ??= PickBestDiffuseTexture(micTexDict);
                            normalTex ??= PickBestNormalTexture(micTexDict);
                            if (ormTex == null)
                            {
                                ormTex = PickBestOrmTexture(micTexDict);
                                ormParamHint = ormTex?.Name;
                            }
                            opacityTex ??= PickBestOpacityTexture(micTexDict);
                            emissiveTex ??= PickBestEmissiveTexture(micTexDict);
                        }

                        // Standard CMaterialParams2 fallbacks (ignoring dummy placeholders & debug/flowmap textures)
                        if (normalTex == null && matParams.TryGetTexture2d(out var standardNorm, CMaterialParams2.Normals[0]) && standardNorm is UTexture2D stdNorm && !IsPlaceholderTexture(stdNorm))
                            normalTex = stdNorm;
                        if (ormTex == null && matParams.TryGetTexture2d(out var standardOrm, CMaterialParams2.SpecularMasks[0]) && standardOrm is UTexture2D stdOrm && !IsPlaceholderTexture(stdOrm))
                        {
                            ormTex = stdOrm;
                            ormParamHint = stdOrm.Name;
                        }
                        if (emissiveTex == null && matParams.TryGetTexture2d(out var standardEmi, CMaterialParams2.Emissive[0]) &&
                            standardEmi is UTexture2D stdEmi && !IsPlaceholderTexture(stdEmi) && !IsNonEmissiveFallbackName(stdEmi.Name))
                            emissiveTex = stdEmi;

                        if (loadedTexDict.Count > 0)
                        {
                            diffuseTex ??= PickBestDiffuseTexture(loadedTexDict);
                            normalTex ??= PickBestNormalTexture(loadedTexDict);
                            if (ormTex == null)
                            {
                                ormTex = PickBestOrmTexture(loadedTexDict);
                                ormParamHint = ormTex?.Name;
                            }
                            opacityTex ??= PickBestOpacityTexture(loadedTexDict);
                        }
                    }
                    catch
                    {
                        // Continue to Tier 3
                    }

                    // Tier 3: Referenced textures fallback if key maps are still missing
                    if (diffuseTex == null || normalTex == null || ormTex == null)
                    {
                        try
                        {
                            var referenced = new List<CUE4Parse.UE4.Objects.UObject.FPackageIndex>();
                            matObj.AppendReferencedTextures(referenced, false);
                            var refDict = new Dictionary<string, UTexture>(StringComparer.OrdinalIgnoreCase);
                            foreach (var pkgIdx in referenced)
                            {
                                if (pkgIdx != null && pkgIdx.TryLoad<UTexture2D>(out var t2d) && t2d != null && !string.IsNullOrEmpty(t2d.Name))
                                    refDict.TryAdd(t2d.Name, t2d);
                            }

                            if (refDict.Count > 0)
                            {
                                diffuseTex ??= PickBestDiffuseTexture(refDict);
                                normalTex ??= PickBestNormalTexture(refDict);
                                if (ormTex == null)
                                {
                                    ormTex = PickBestOrmTexture(refDict);
                                    ormParamHint = ormTex?.Name;
                                }
                                opacityTex ??= PickBestOpacityTexture(refDict);
                            }
                        }
                        catch
                        {
                            // No referenced textures available
                        }
                    }

                    // Infer Hair / Skin / Eye / Foliage shading profile from material name if not set on MIC
                    var lowerSlot = slotName.ToLowerInvariant();
                    bool isLashOrBrow = lowerSlot.Contains("eyelash") || lowerSlot.Contains("lash") || lowerSlot.Contains("brow");
                    if (shadingProfile == MaterialShadingProfile.DefaultLit)
                    {
                        if (lowerSlot.Contains("hair") || isLashOrBrow || lowerSlot.Contains("fur") || lowerSlot.Contains("beard"))
                        {
                            shadingProfile = MaterialShadingProfile.Hair;
                            useAlphaCutout = true;
                        }
                        else if (lowerSlot.Contains("skin") || lowerSlot.Contains("head") || lowerSlot.Contains("face"))
                        {
                            shadingProfile = MaterialShadingProfile.SubsurfaceSkin;
                        }
                        else if (lowerSlot.Contains("eye") && !isLashOrBrow)
                        {
                            shadingProfile = MaterialShadingProfile.ClearCoat;
                        }
                        else if (lowerSlot.Contains("foliage") || lowerSlot.Contains("leaf") || lowerSlot.Contains("leaves") || lowerSlot.Contains("grass"))
                        {
                            shadingProfile = MaterialShadingProfile.Foliage;
                            useAlphaCutout = true;
                        }
                    }

                    // Eyelashes/brows need a crisp alpha cutoff (~0.48) so fine cards don't blob like paper;
                    // hair cards use a gentler cutoff (~0.24) to preserve strand volume.
                    if (isLashOrBrow)
                    {
                        alphaCutoff = 0.48f;
                        useAlphaCutout = true;
                    }
                    else if (shadingProfile == MaterialShadingProfile.Hair)
                    {
                        alphaCutoff = 0.24f;
                        useAlphaCutout = true;
                    }

                    // Never apply opacity cutout to explicitly BLEND_Opaque materials (prevents unused debug/mask textures punching holes in floors/rocks)
                    if (explicitOpaque && shadingProfile != MaterialShadingProfile.Hair && shadingProfile != MaterialShadingProfile.Foliage)
                    {
                        opacityTex = null;
                        useAlphaCutout = false;
                    }
                    else if (opacityTex != null)
                    {
                        useAlphaCutout = true;
                    }
                }
            }
            catch
            {
                // Fallback to neutral material if loading fails
            }

            var albedoMap = DecodeTextureCached(diffuseTex, decodedCache);
            var normalMap = DecodeTextureCached(normalTex, decodedCache);
            var ormMap = DecodeTextureCached(ormTex, decodedCache);
            var occlusionMap = DecodeTextureCached(occlusionTex, decodedCache);
            var emissiveMap = DecodeTextureCached(emissiveTex, decodedCache);
            var opacityMap = DecodeTextureCached(opacityTex, decodedCache);

            if (ormMap != null)
            {
                ormChannelMap = InferOrmChannelsFromName(ormParamHint ?? ormTex?.Name);
                if (ormChannelMap.Z >= 0 && IsChannelMostlyWhite(ormMap, (int)ormChannelMap.Z))
                {
                    // Guard against RMA/MRO textures mislabeled as ORM where Blue is AO (~1.0 white), preventing fake chrome cloth/skin
                    ormChannelMap = new Vector3(ormChannelMap.Z, ormChannelMap.Y, -1);
                }
            }

            if (albedoMap != null && baseColor == new Vector4(0.76f, 0.80f, 0.85f, 1.0f))
                baseColor = Vector4.One;

            list.Add(new MeshMaterialData
            {
                Index = i,
                Name = slotName,
                BaseColor = baseColor,
                Roughness = roughness,
                Metallic = metallic,
                EmissiveColor = emissiveColor,
                AlphaCutoff = alphaCutoff,
                UseAlphaCutout = useAlphaCutout,
                IsTranslucent = isTranslucent,
                IsVisible = isVisibleByDefault,
                ShadingProfile = shadingProfile,
                OrmChannelMap = ormChannelMap,
                AlbedoMap = albedoMap,
                NormalMap = normalMap,
                OrmMap = ormMap,
                OcclusionMap = occlusionMap,
                EmissiveMap = emissiveMap,
                OpacityMap = opacityMap
            });
        }

        return list;
    }

    private static MeshTextureMap DecodeTextureCached(UTexture2D tex, IDictionary<string, MeshTextureMap> cache)
    {
        if (tex == null) return null;
        string key = tex.GetPathName();
        if (cache.TryGetValue(key, out var cached))
            return cached;

        MeshTextureMap map = null;
        try
        {
            var decoded = tex.Decode(new ExportOptions());
            if (decoded?.Data is { Length: > 0 } && decoded.Width > 0 && decoded.Height > 0 &&
                decoded.Data.Length >= decoded.Width * decoded.Height * 4)
            {
                byte[] pixels = decoded.Data;
                if (decoded.PixelFormat == EPixelFormat.PF_B8G8R8A8)
                {
                    // CUE4Parse decodes BC5 normal maps and uncompressed B8G8R8A8 textures as BGRA;
                    // OpenGL expects RGBA so we swizzle B <-> R here.
                    pixels = new byte[decoded.Data.Length];
                    for (int p = 0; p + 3 < decoded.Data.Length; p += 4)
                    {
                        pixels[p + 0] = decoded.Data[p + 2];
                        pixels[p + 1] = decoded.Data[p + 1];
                        pixels[p + 2] = decoded.Data[p + 0];
                        pixels[p + 3] = decoded.Data[p + 3];
                    }
                }

                map = new MeshTextureMap(decoded.Width, decoded.Height, pixels);
            }
        }
        catch
        {
            map = null;
        }

        cache[key] = map;
        return map;
    }

    private static bool IsPlaceholderTexture(UTexture2D tex)
    {
        if (tex == null) return true;
        string name = (tex.Name ?? string.Empty).ToLowerInvariant();
        if (name.EndsWith("_default") || name.Contains("colorbars") || name.Contains("rgbmask") ||
            name.Contains("checker") || name.Contains("uvgrid") || name.Contains("uv_grid") || name.Contains("worldgrid") ||
            name.Contains("muzzleglow") || name.Contains("emissivecurveatlas") || name.Contains("crackedscreen") || name.Contains("glitchscreen") ||
            name.StartsWith("aicon-") || name.StartsWith("aicon_"))
            return true;

        return name is "flatnormal" or "defaulttexture" or "defaultdiffuse" or "black" or "black_linear"
            or "white" or "white_linear" or "green_linear" or "yellow_linear" or "blue" or "none" or "t_deafult_black_mask"
            or "t_ev_blankwhite_01" or "t_base_n"
            or "t_black" or "t_white" or "t_black_01" or "t_white_01";
    }

    private static UTexture2D PickExplicitPrimaryDiffuse(IReadOnlyDictionary<string, UTexture> micTextures)
    {
        foreach (var kvp in micTextures)
        {
            if (kvp.Value is not UTexture2D tex || IsPlaceholderTexture(tex) || IsNonColorDiffuseName(tex.Name))
                continue;

            string key = kvp.Key.Trim().ToLowerInvariant();
            if (key is "diffuse_texture" or "diffuse" or "diffusetexture" or "diffuse map"
                or "basecolor" or "base_color" or "basecolor map" or "base color" or "base color map"
                or "basecolortexture" or "base_color_texture" or "base color texture" or "00_basecolortexture"
                or "main_basecolor" or "main_diffuse" or "main_albedo"
                or "albedo" or "albedo_texture" or "albedo map" or "maintex" or "main_tex")
            {
                return tex;
            }
        }
        return null;
    }

    private static UTexture2D PickExplicitPrimaryNormal(IReadOnlyDictionary<string, UTexture> textures)
    {
        foreach (var kvp in textures)
        {
            if (kvp.Value is not UTexture2D tex || IsPlaceholderTexture(tex))
                continue;

            string key = kvp.Key.Trim().ToLowerInvariant();
            if (key is "main_normal" or "normal map" or "normal" or "normal_texture" or "normalmap"
                or "normalmap_texture" or "normalmap texture" or "00_normaltexture" or "normaltexture" or "normals")
            {
                return tex;
            }
        }
        return null;
    }

    private static UTexture2D PickExplicitPrimaryOrm(IReadOnlyDictionary<string, UTexture> textures)
    {
        foreach (var kvp in textures)
        {
            if (kvp.Value is not UTexture2D tex || IsPlaceholderTexture(tex))
                continue;

            string key = kvp.Key.Trim().ToLowerInvariant();
            if (key is "main_orm" or "hrm\\orm map" or "orm map" or "orm" or "orm_texture" or "06_ormtexture"
                or "aoroughnessmetallic" or "rma" or "mro" or "mra" or "specularmasks" or "specular_masks")
            {
                return tex;
            }
        }
        return null;
    }

    private static bool IsNonColorDiffuseName(string texName)
    {
        if (string.IsNullOrEmpty(texName)) return false;
        string name = texName.ToLowerInvariant();
        return name.Contains("height") || name.Contains("heigth") || name.Contains("normal") ||
               name.Contains("emissive") || name.Contains("flow") || name.Contains("debug") || name.Contains("flipbook") ||
               name.Contains("numberstrip") || name.Contains("numberperiod") || name.Contains("halftone") ||
               name.Contains("decalproj") || name.Contains("ramp") || name.Contains("gradient") ||
               name.Contains("heatmap") || name.Contains("idgad") || name.EndsWith("_fe") ||
               name.EndsWith("_n") || name.EndsWith("_orm") || name.EndsWith("_m") || name.EndsWith("_a");
    }

    private static bool IsNonEmissiveFallbackName(string texName)
    {
        if (string.IsNullOrEmpty(texName)) return true;
        string name = texName.ToLowerInvariant();
        return name.Contains("mask") || name.Contains("muzzle") || name.Contains("vein") ||
               name.Contains("smoke") || name.Contains("cloud") || name.Contains("noise") ||
               name.Contains("blood") || name.Contains("dirt") || name.Contains("vomit") ||
               name.Contains("dissolve") || name.Contains("default");
    }

    private static Vector3 InferOrmChannelsFromName(string texName)
    {
        if (string.IsNullOrWhiteSpace(texName))
            return new Vector3(-1, 1, -1);

        string n = texName.ToLowerInvariant();
        if (n.EndsWith("_orm") || n.Contains("_orm_") || n.Contains("aoroughnessmetallic"))
            return new Vector3(0, 1, 2);
        if (n.EndsWith("_rma") || n.Contains("_rma_"))
            return new Vector3(2, 0, 1);
        if (n.EndsWith("_mro") || n.Contains("_mro_") || n.EndsWith("_mra") || n.Contains("_mra_"))
            return new Vector3(2, 1, 0);

        // Unknown packing: safely use Green as Roughness only, never guess Metallic
        return new Vector3(-1, 1, -1);
    }

    private static bool IsChannelMostlyWhite(MeshTextureMap map, int channelIndex)
    {
        if (channelIndex is < 0 or > 2) return false;
        int totalPixels = map.Width * map.Height;
        if (totalPixels <= 0 || map.RgbaPixels.Length < totalPixels * 4) return false;

        int step = Math.Max(1, totalPixels / 256);
        int sampled = 0;
        int bright = 0;
        for (int p = 0; p < totalPixels; p += step)
        {
            sampled++;
            if (map.RgbaPixels[p * 4 + channelIndex] >= 200)
                bright++;
        }

        return sampled > 0 && (double)bright / sampled > 0.70;
    }

    public static Vector3 MapOrmLayout(EMaterialTextureLayout layout) => layout switch
    {
        EMaterialTextureLayout.ORM => new Vector3(0, 1, 2),
        EMaterialTextureLayout.RMA => new Vector3(2, 0, 1),
        EMaterialTextureLayout.ROM => new Vector3(1, 0, 2),
        EMaterialTextureLayout.RSM => new Vector3(-1, 0, 2),
        EMaterialTextureLayout.MRA => new Vector3(2, 1, 0),
        EMaterialTextureLayout.MRO => new Vector3(2, 1, 0),
        EMaterialTextureLayout.SRM => new Vector3(-1, 1, 2),
        EMaterialTextureLayout.HRM => new Vector3(-1, 1, 2),
        _ => new Vector3(0, 1, 2)
    };

    private static MaterialShadingProfile MapShadingModel(EMaterialShadingModel model) => model switch
    {
        EMaterialShadingModel.MSM_Hair => MaterialShadingProfile.Hair,
        EMaterialShadingModel.MSM_Subsurface or EMaterialShadingModel.MSM_SubsurfaceProfile or EMaterialShadingModel.MSM_PreintegratedSkin => MaterialShadingProfile.SubsurfaceSkin,
        EMaterialShadingModel.MSM_TwoSidedFoliage => MaterialShadingProfile.Foliage,
        EMaterialShadingModel.MSM_ClearCoat or EMaterialShadingModel.MSM_Eye => MaterialShadingProfile.ClearCoat,
        // Note: MSM_Unlit is enum value 0 (default when a MaterialInstance doesn't override ShadingModel), so default to DefaultLit
        _ => MaterialShadingProfile.DefaultLit
    };

    private static UTexture2D PickBestNormalTexture(IReadOnlyDictionary<string, UTexture> textures)
    {
        UTexture2D best = null;
        int bestScore = 0;

        foreach (var kvp in textures)
        {
            if (kvp.Value is not UTexture2D tex || IsPlaceholderTexture(tex)) continue;
            string key = kvp.Key.ToLowerInvariant();
            string name = (tex.Name ?? string.Empty).ToLowerInvariant();
            int score = 0;

            if (key.Contains("normal") || key == "n" || key.EndsWith("_n")) score += 100;
            if (name.EndsWith("_n") || name.Contains("_n_") || name.Contains("normal") || name.EndsWith("_nm")) score += 90;
            if (key.Contains("detail") || name.Contains("detail") || key.Contains("micro") || name.Contains("micro")) score -= 60;

            if (score > bestScore)
            {
                bestScore = score;
                best = tex;
            }
        }
        return best;
    }

    private static UTexture2D PickBestOrmTexture(IReadOnlyDictionary<string, UTexture> textures)
    {
        UTexture2D best = null;
        int bestScore = 0;

        foreach (var kvp in textures)
        {
            if (kvp.Value is not UTexture2D tex || IsPlaceholderTexture(tex)) continue;
            string key = kvp.Key.ToLowerInvariant();
            string name = (tex.Name ?? string.Empty).ToLowerInvariant();
            int score = 0;

            if (key.Contains("orm") || key.Contains("mro") || key.Contains("rma") || key.Contains("roughness") || key.Contains("metallic")) score += 90;
            if (name.EndsWith("_orm") || name.Contains("_orm_") || name.EndsWith("_mro") || name.EndsWith("_rma")) score += 100;
            if (key.Contains("normal") || name.Contains("normal") || name.EndsWith("_n") || name.EndsWith("_bc") ||
                key.Contains("blood") || name.Contains("blood") || key.Contains("mask") || name.Contains("mask")) score -= 120;

            if (score > bestScore)
            {
                bestScore = score;
                best = tex;
            }
        }
        return best;
    }

    private static UTexture2D PickBestOpacityTexture(IReadOnlyDictionary<string, UTexture> textures)
    {
        UTexture2D best = null;
        int bestScore = 0;

        foreach (var kvp in textures)
        {
            if (kvp.Value is not UTexture2D tex || IsPlaceholderTexture(tex)) continue;
            string key = kvp.Key.ToLowerInvariant();
            string name = (tex.Name ?? string.Empty).ToLowerInvariant();
            if (key.Contains("red_customopacity") || key.Contains("green_customopacity") ||
                key.Contains("cyan_customopacity") || key.Contains("alpha_customopacity") ||
                key.Contains("tint opacity") || key.Contains("snow opacity"))
                continue;

            int score = 0;

            if (key.Contains("opacity") || key.Contains("alpha") || key == "a" || key.EndsWith("_a")) score += 100;
            if (name.EndsWith("_o") || name.EndsWith("_a") || name.Contains("opacity") || name.Contains("alpha")) score += 90;
            if (key.Contains("normal") || key.Contains("blood") || name.Contains("blood") || name.Contains("noise") ||
                name.Contains("debug") || name.Contains("numberstrip") || name.Contains("flow")) score -= 120;

            if (score > bestScore)
            {
                bestScore = score;
                best = tex;
            }
        }
        return best;
    }

    private static UTexture2D PickBestEmissiveTexture(IReadOnlyDictionary<string, UTexture> textures)
    {
        UTexture2D best = null;
        int bestScore = 0;

        foreach (var kvp in textures)
        {
            if (kvp.Value is not UTexture2D tex || IsPlaceholderTexture(tex)) continue;
            string key = kvp.Key.ToLowerInvariant();
            string name = (tex.Name ?? string.Empty).ToLowerInvariant();

            // Must be an explicit primary emissive/glow slot — never hijack BaseColor/Diffuse or secondary blend layers ("..")
            if (!key.Contains("emissive") && !key.Contains("glow")) continue;
            if (key.Contains("..") || key.Contains("basecolor") || key.Contains("diffuse") || key.Contains("albedo")) continue;
            if ((name.EndsWith("_bc") || name.EndsWith("_d") || name.EndsWith("_albedo")) &&
                !name.Contains("emissive") && !name.Contains("glow"))
                continue;

            int score = 100;
            if (name.EndsWith("_e") || name.EndsWith("_em") || name.Contains("_emissive") || name.Contains("glow")) score += 90;
            if (key.Contains("flow") || key.Contains("blood") || key.Contains("dirt") ||
                name.EndsWith("_fe") || name.Contains("vomit") || name.Contains("blood") || name.Contains("dirt") ||
                name.Contains("tile") || name.Contains("noise") || name.Contains("vein") || name.Contains("muzzle")) score -= 150;

            if (score > bestScore)
            {
                bestScore = score;
                best = tex;
            }
        }
        return best;
    }

    private static UTexture2D PickBestDiffuseTexture(IReadOnlyDictionary<string, UTexture> textures)
    {
        UTexture2D best = null;
        int bestScore = int.MinValue;

        foreach (var kvp in textures)
        {
            if (kvp.Value is not UTexture2D tex || IsPlaceholderTexture(tex)) continue;
            string key = kvp.Key.ToLowerInvariant();
            string name = (tex.Name ?? string.Empty).ToLowerInvariant();
            int score = 0;

            // Positive indicators (BaseColor / Diffuse / Albedo / BC)
            if (key.Contains("basecolor") || key.Contains("base_color") || key.Contains("albedo") || key.Contains("diffuse") || key == "bc" || key.EndsWith("_bc") || key.EndsWith("_d"))
                score += 100;
            else if (key.Contains("color") || key.Contains("maintex") || key.Contains("diff") ||
                     key is "_layertex01" or "layertex01" or "layertex1" or "_layertex1")
                score += 60;

            if (name.EndsWith("_bc") || name.Contains("_bc_") || name.EndsWith("_d") || name.Contains("_diffuse") || name.Contains("_basecolor") || name.Contains("_albedo"))
                score += 90;
            else if (name.Contains("color") || name.Contains("diff"))
                score += 40;

            // Negative indicators (Normal / ORM / Roughness / Metallic / Mask / AO / Emissive / Opacity / Specular / Height / Flow / Debug)
            if (key.Contains("normal") || key.Contains("bump") || key.Contains("rough") || key.Contains("metal") ||
                key.Contains("orm") || key.Contains("mask") || key.Contains("ao") || key.Contains("ambient") ||
                key.Contains("emissive") || key.Contains("opacity") || key.Contains("spec") || key.Contains("height") || key.Contains("heigth") ||
                key.Contains("blood") || key.Contains("detail") || key.Contains("noise") || key.Contains("grunge") ||
                key.Contains("flow") || key.Contains("debug") || key.Contains("flipbook") || key.Contains("ramp") ||
                key.Contains("gradient") || key.Contains("halftone") || key.Contains("decalproj") || key.Contains("distortion"))
                score -= 120;

            if (name.EndsWith("_n") || name.Contains("_n_") || name.EndsWith("_nm") || name.Contains("normal") ||
                name.EndsWith("_orm") || name.EndsWith("_m") || name.EndsWith("_r") || name.EndsWith("_s") ||
                name.EndsWith("_e") || name.EndsWith("_a") || name.EndsWith("_ao") || name.EndsWith("_fe") ||
                name.Contains("mask") || name.Contains("rough") || name.Contains("metal") || name.Contains("emissive") ||
                name.Contains("noise") || name.Contains("lut") || name.Contains("height") || name.Contains("heigth") ||
                name.Contains("flow") || name.Contains("debug") || name.Contains("flipbook") || name.Contains("ramp") ||
                name.Contains("gradient") || name.Contains("heatmap") || name.Contains("halftone") || name.Contains("decalproj") || name.Contains("idgad"))
                score -= 120;

            if (score > bestScore)
            {
                bestScore = score;
                best = tex;
            }
        }

        // Only return a texture with an explicit positive diffuse/color signal (never blindly pick utility maps)
        return bestScore > 0 ? best : null;
    }

    public Task<List<string>> ExportMeshAsync(string assetPath, string outputFilePath, EMeshFormat format, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            DefaultFileProvider provider;
            lock (_gate) provider = _provider;
            if (provider == null)
                throw new InvalidOperationException("No game workspace is currently loaded.");

            var pkg = provider.LoadPackage(assetPath);
            ct.ThrowIfCancellationRequested();
            var exports = pkg.GetExports().ToList();

            var options = new ExportOptions(
                meshFormat: format,
                naniteMeshFormat: ENaniteMeshFormat.NaniteLast,
                meshQuality: EMeshQuality.Highest,
                texturePlatform: ETexturePlatform.DesktopMobile,
                textureFormat: ETextureFormat.Png,
                exportMaterials: true);

            var session = new ExportSession();
            IMeshExportFormat exporter = format == EMeshFormat.ActorX
                ? new ActorXMeshFormat()
                : new GltfMeshFormat(session);

            IReadOnlyDictionary<string, string> materialPaths = null;
            IReadOnlyList<ExportFile> files = null;

            var staticMesh = exports.OfType<UStaticMesh>().FirstOrDefault();
            if (staticMesh != null)
            {
                using var dto = new StaticMeshDto(staticMesh, options);
                files = exporter.BuildStaticMesh(staticMesh.Name, assetPath, options, dto, materialPaths);
            }
            else
            {
                var skeletalMesh = exports.OfType<USkeletalMesh>().FirstOrDefault();
                if (skeletalMesh == null)
                    throw new InvalidOperationException("No StaticMesh or SkeletalMesh export found in this package.");

                using var dto = new SkeletalMeshDto(skeletalMesh, options);
                files = exporter.BuildSkeletalMesh(skeletalMesh.Name, assetPath, options, dto, materialPaths);
            }

            if (files == null || files.Count == 0)
                throw new InvalidOperationException("Mesh exporter produced no output files.");

            var written = new List<string>();
            var outDir = Path.GetDirectoryName(outputFilePath) ?? Environment.CurrentDirectory;
            var baseName = Path.GetFileNameWithoutExtension(outputFilePath);
            Directory.CreateDirectory(outDir);

            for (int i = 0; i < files.Count; i++)
            {
                var ef = files[i];
                string targetPath;
                if (i == 0 && string.IsNullOrEmpty(ef.NameSuffix))
                {
                    targetPath = outputFilePath;
                }
                else
                {
                    var ext = ef.Extension.StartsWith('.') ? ef.Extension : "." + ef.Extension;
                    var suffix = string.IsNullOrEmpty(ef.NameSuffix) ? (i == 0 ? string.Empty : $"_{i}") : ef.NameSuffix;
                    targetPath = Path.Combine(outDir, $"{baseName}{suffix}{ext}");
                }

                File.WriteAllBytes(targetPath, ef.Data);
                written.Add(targetPath);
            }

            return written;
        }, ct);
    }

    public Task<List<string>> ExportAnimationAsync(string assetPath, string outputFilePath, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            DefaultFileProvider provider;
            lock (_gate) provider = _provider;
            if (provider == null)
                throw new InvalidOperationException("No game workspace is currently loaded.");

            var pkg = provider.LoadPackage(assetPath);
            ct.ThrowIfCancellationRequested();

            var animAsset = pkg.GetExports().OfType<UAnimationAsset>().FirstOrDefault()
                ?? throw new InvalidOperationException("No AnimationAsset export found in this package.");

            var animSet = animAsset.ConvertAnims();
            var options = new ExportOptions();
            var format = new ActorXAnimFormat();
            var files = format.Build(animAsset.Name, assetPath, options, animSet);

            var outDir = Path.GetDirectoryName(outputFilePath);
            if (!string.IsNullOrEmpty(outDir))
                Directory.CreateDirectory(outDir);

            var baseName = Path.GetFileNameWithoutExtension(outputFilePath);
            var written = new List<string>();
            for (int i = 0; i < files.Count; i++)
            {
                var ef = files[i];
                if (ef.Data == null || ef.Data.Length == 0) continue;

                string targetPath;
                if (files.Count == 1)
                {
                    targetPath = outputFilePath;
                }
                else
                {
                    var ext = ef.Extension.StartsWith('.') ? ef.Extension : "." + ef.Extension;
                    var suffix = string.IsNullOrEmpty(ef.NameSuffix) ? (i == 0 ? string.Empty : $"_{i}") : ef.NameSuffix;
                    targetPath = Path.Combine(outDir ?? string.Empty, $"{baseName}{suffix}{ext}");
                }

                File.WriteAllBytes(targetPath, ef.Data);
                written.Add(targetPath);
            }

            return written;
        }, ct);
    }

    private static byte[] BuildRgbaDds(int width, int height, byte[] rgba)
    {
        using var ms = new MemoryStream(128 + width * height * 4);
        using var bw = new BinaryWriter(ms);
        bw.Write(0x20534444u); // "DDS "
        bw.Write(124u);        // dwSize
        bw.Write(0x0002100Fu); // DDSD_CAPS | HEIGHT | WIDTH | PIXELFORMAT | PITCH
        bw.Write((uint)height);
        bw.Write((uint)width);
        bw.Write((uint)(width * 4)); // pitch
        bw.Write(0u); // depth
        bw.Write(1u); // mipMapCount
        for (int i = 0; i < 11; i++) bw.Write(0u); // reserved1
        // DDS_PIXELFORMAT (32 bytes)
        bw.Write(32u);
        bw.Write(0x00000041u); // DDPF_RGB | DDPF_ALPHAPIXELS
        bw.Write(0u);          // fourCC
        bw.Write(32u);         // RGBBitCount
        bw.Write(0x000000FFu); // RBitMask
        bw.Write(0x0000FF00u); // GBitMask
        bw.Write(0x00FF0000u); // BBitMask
        bw.Write(0xFF000000u); // ABitMask
        // Caps
        bw.Write(0x00001000u); // DDSCAPS_TEXTURE
        bw.Write(0u);
        bw.Write(0u);
        bw.Write(0u);
        bw.Write(0u);
        bw.Write(rgba, 0, width * height * 4);
        return ms.ToArray();
    }

    private static StructuredTableData ExtractDataTable(UDataTable dataTable)
    {
        var columns = new List<string> { "RowName" };
        var colSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "RowName" };
        var rows = new List<TableCellRow>();

        foreach (var kvp in dataTable.RowMap)
        {
            var rowKey = kvp.Key.Text;
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["RowName"] = rowKey
            };

            if (kvp.Value?.Properties != null)
            {
                foreach (var prop in kvp.Value.Properties)
                {
                    var colName = prop.Name.Text;
                    if (colSet.Add(colName))
                        columns.Add(colName);

                    var val = prop.Tag?.GenericValue;
                    dict[colName] = FormatPropertyValue(val);
                }
            }

            rows.Add(new TableCellRow { Key = rowKey, Values = dict });
        }

        return new StructuredTableData
        {
            TableName = dataTable.Name,
            TableKind = "DataTable",
            Columns = columns,
            Rows = rows
        };
    }

    private static StructuredTableData ExtractStringTable(UStringTable stringTable)
    {
        var columns = new List<string> { "Key", "SourceString" };
        var rows = new List<TableCellRow>();

        if (stringTable.StringTable?.KeysToEntries != null)
        {
            foreach (var kvp in stringTable.StringTable.KeysToEntries)
            {
                var key = kvp.Key;
                rows.Add(new TableCellRow
                {
                    Key = key,
                    Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["Key"] = key,
                        ["SourceString"] = kvp.Value ?? string.Empty
                    }
                });
            }
        }

        return new StructuredTableData
        {
            TableName = stringTable.Name,
            TableKind = "StringTable",
            Columns = columns,
            Rows = rows
        };
    }

    private static string FormatPropertyValue(object val)
    {
        if (val == null) return string.Empty;
        if (val is string s) return s;
        if (val.GetType().IsPrimitive || val is decimal) return val.ToString() ?? string.Empty;
        try
        {
            return JsonConvert.SerializeObject(val, Formatting.None);
        }
        catch
        {
            return val.ToString() ?? string.Empty;
        }
    }

    public static byte[] EncodeRgbaImage(int width, int height, byte[] rgba, string format)
    {
        var fmt = format.ToUpperInvariant();
        if (fmt == "DDS")
            return BuildRgbaDds(width, height, rgba);

        using var image = Image.LoadPixelData<Rgba32>(rgba, width, height);
        using var ms = new MemoryStream();
        switch (fmt)
        {
            case "TGA":
                image.SaveAsTga(ms);
                break;
            case "WEBP":
                image.SaveAsWebp(ms);
                break;
            default:
                image.SaveAsPng(ms);
                break;
        }
        return ms.ToArray();
    }

    public Task<(int Succeeded, int Failed)> BatchExportAsync(
        IEnumerable<VirtualFileItem> items,
        string outputRoot,
        string mode,
        ExportSettings settings = null,
        IProgress<(int Done, int Total, string Current)> progress = null,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            DefaultFileProvider provider;
            lock (_gate) provider = _provider;
            if (provider == null)
                throw new InvalidOperationException("No game workspace is currently loaded.");

            var effective = settings ?? new ExportSettings();
            Directory.CreateDirectory(outputRoot);
            var list = items.ToList();
            int done = 0, succeeded = 0, failed = 0;

            foreach (var item in list)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var targetBase = effective.PreserveDirectoryStructure
                        ? Path.Combine(outputRoot, item.Path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar))
                        : Path.Combine(outputRoot, item.Name);

                    var targetDir = Path.GetDirectoryName(targetBase);
                    if (!string.IsNullOrEmpty(targetDir))
                        Directory.CreateDirectory(targetDir);

                    var ext = item.Extension.ToLowerInvariant();
                    bool ok = mode switch
                    {
                        "Smart" => ExportItemSmart(provider, item, ext, targetBase, effective, ct),
                        "JSON" => ExportItemJson(provider, item, ext, targetBase),
                        "Raw" => ExportItemRaw(provider, item, targetBase),
                        "Texture" or "PNG" => ExportItemTexture(provider, item, ext, targetBase, effective),
                        "Mesh" => ExportItemMesh(provider, item, ext, targetBase, effective, ct),
                        "Animation" => ExportItemAnimation(provider, item, ext, targetBase, ct),
                        "Audio" => ExportItemAudio(provider, item, ext, targetBase, effective),
                        _ => ExportItemRaw(provider, item, targetBase)
                    };

                    if (ok) succeeded++;
                    else failed++;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    failed++;
                }

                done++;
                if (done % 5 == 0 || done == list.Count)
                    progress?.Report((done, list.Count, item.Name));
            }

            return (succeeded, failed);
        }, ct);
    }

    private static bool ExportItemRaw(DefaultFileProvider provider, VirtualFileItem item, string targetBase)
    {
        if (provider.TrySaveAsset(item.Path, out var data) && data != null)
        {
            File.WriteAllBytes(targetBase, data);
            return true;
        }
        return false;
    }

    private static bool ExportItemJson(DefaultFileProvider provider, VirtualFileItem item, string ext, string targetBase)
    {
        if (ext == ".locres")
        {
            if (provider.TrySaveAsset(item.Path, out var locBytes) && locBytes != null)
            {
                using var archive = new FByteArchive(item.Path, locBytes);
                var locres = new FTextLocalizationResource(archive);
                var json = JsonConvert.SerializeObject(locres, Formatting.Indented);
                File.WriteAllText(Path.ChangeExtension(targetBase, ".json"), json, Encoding.UTF8);
                return true;
            }
            return false;
        }

        if (ext is ".uasset" or ".umap")
        {
            var pkg = provider.LoadPackage(item.Path);
            var json = JsonConvert.SerializeObject(pkg.GetExports(), Formatting.Indented);
            File.WriteAllText(Path.ChangeExtension(targetBase, ".json"), json, Encoding.UTF8);
            return true;
        }

        return ExportItemRaw(provider, item, targetBase);
    }

    private static bool ExportItemTexture(DefaultFileProvider provider, VirtualFileItem item, string ext, string targetBase, ExportSettings settings)
    {
        var texExt = settings.GetTextureExtension();

        if (ext == ".uasset")
        {
            var pkg = provider.LoadPackage(item.Path);
            var tex = pkg.GetExports().OfType<UTexture2D>().FirstOrDefault();
            if (tex == null) return false;
            return WriteTextureExport(tex, Path.ChangeExtension(targetBase, texExt), settings.TextureFormat);
        }

        if (IsStandaloneImageExtension(ext))
        {
            if (!provider.TrySaveAsset(item.Path, out var rawBytes) || rawBytes == null || rawBytes.Length == 0)
                return false;

            if (ext.Equals(texExt, StringComparison.OrdinalIgnoreCase))
            {
                File.WriteAllBytes(targetBase, rawBytes);
                return true;
            }

            var decoded = TryDecodeStandaloneImage(Path.GetFileNameWithoutExtension(item.Name), ext, rawBytes, out _);
            if (decoded == null || decoded.RgbaPixels.Length < decoded.Width * decoded.Height * 4)
                return false;

            var encoded = EncodeRgbaImage(decoded.Width, decoded.Height, decoded.RgbaPixels, settings.TextureFormat);
            File.WriteAllBytes(Path.ChangeExtension(targetBase, texExt), encoded);
            return true;
        }

        return false;
    }

    private static bool WriteTextureExport(UTexture2D tex, string targetPath, string format)
    {
        var decoded = tex.Decode(new ExportOptions());
        if (decoded == null) return false;

        if (format.Equals("PNG", StringComparison.OrdinalIgnoreCase))
        {
            var png = decoded.Encode(new ExportOptions(textureFormat: ETextureFormat.Png), out _);
            File.WriteAllBytes(targetPath, png);
            return true;
        }

        var rgba = decoded.Data;
        if (rgba == null || rgba.Length < decoded.Width * decoded.Height * 4)
            return false;

        var bytes = EncodeRgbaImage(decoded.Width, decoded.Height, rgba, format);
        File.WriteAllBytes(targetPath, bytes);
        return true;
    }

    private bool ExportItemMesh(DefaultFileProvider provider, VirtualFileItem item, string ext, string targetBase, ExportSettings settings, CancellationToken ct)
    {
        if (ext != ".uasset") return false;
        var meshFormat = settings.MeshFormat.Contains("psk", StringComparison.OrdinalIgnoreCase)
            ? EMeshFormat.ActorX
            : EMeshFormat.Gltf2;
        var outPath = Path.ChangeExtension(targetBase, settings.GetMeshExtension());
        var written = ExportMeshAsync(item.Path, outPath, meshFormat, ct).GetAwaiter().GetResult();
        return written.Count > 0;
    }

    private bool ExportItemAnimation(DefaultFileProvider provider, VirtualFileItem item, string ext, string targetBase, CancellationToken ct)
    {
        if (ext != ".uasset") return false;
        var outPath = Path.ChangeExtension(targetBase, ".psa");
        var written = ExportAnimationAsync(item.Path, outPath, ct).GetAwaiter().GetResult();
        return written.Count > 0;
    }

    private bool ExportItemAudio(DefaultFileProvider provider, VirtualFileItem item, string ext, string targetBase, ExportSettings settings)
    {
        bool asWav = settings.AudioFormat.Equals("WAV", StringComparison.OrdinalIgnoreCase);

        if (ext == ".uasset")
        {
            var pkg = provider.LoadPackage(item.Path);
            var exports = pkg.GetExports().ToList();
            var json = exports.Any(e => e.ExportType.Contains("AkAudioEvent", StringComparison.OrdinalIgnoreCase))
                ? JsonConvert.SerializeObject(exports)
                : null;
            var audio = TryDecodePackageAudio(provider, exports, item.Path, json, out _);
            var track = audio?.Tracks.FirstOrDefault();
            if (track == null) return false;
            return WriteAudioTrack(track, targetBase, asWav);
        }

        if (IsAudioBankExtension(ext))
        {
            if (!provider.TrySaveAsset(item.Path, out var bankBytes) || bankBytes == null || bankBytes.Length == 0)
                return false;

            var bankTracks = AudioService.ExtractWwiseBankTracks(bankBytes, ext);
            if (bankTracks.Count == 0)
                return false;

            var bankFolder = Path.Combine(Path.GetDirectoryName(targetBase) ?? string.Empty, Path.GetFileNameWithoutExtension(targetBase));
            Directory.CreateDirectory(bankFolder);
            int exported = 0;
            foreach (var track in bankTracks)
            {
                if (WriteAudioTrack(track, Path.Combine(bankFolder, track.Id), asWav))
                    exported++;
            }
            return exported > 0;
        }

        if (IsStandaloneAudioExtension(ext))
        {
            if (!provider.TrySaveAsset(item.Path, out var rawBytes) || rawBytes == null || rawBytes.Length == 0)
                return false;
            var track = new AudioTrackEntry { Id = Path.GetFileNameWithoutExtension(item.Name), Name = item.Name, SourceFormat = ext.TrimStart('.').ToUpperInvariant(), RawBytes = rawBytes };
            return WriteAudioTrack(track, targetBase, asWav);
        }

        return false;
    }

    private static bool WriteAudioTrack(AudioTrackEntry track, string targetBase, bool asWav)
    {
        if (asWav && AudioService.EnsureDecoded(track) && track.WavBytes != null)
        {
            File.WriteAllBytes(Path.ChangeExtension(targetBase, ".wav"), track.WavBytes);
            return true;
        }

        var rawExt = "." + track.SourceFormat.TrimStart('.').ToLowerInvariant();
        File.WriteAllBytes(Path.ChangeExtension(targetBase, rawExt), track.RawBytes);
        return true;
    }

    private bool ExportItemSmart(DefaultFileProvider provider, VirtualFileItem item, string ext, string targetBase, ExportSettings settings, CancellationToken ct)
    {
        if (ext == ".uasset")
        {
            var pkg = provider.LoadPackage(item.Path);
            var exports = pkg.GetExports().ToList();

            var tex = exports.OfType<UTexture2D>().FirstOrDefault();
            if (tex != null)
                return WriteTextureExport(tex, Path.ChangeExtension(targetBase, settings.GetTextureExtension()), settings.TextureFormat);

            if (exports.OfType<UStaticMesh>().Any() || exports.OfType<USkeletalMesh>().Any())
                return ExportItemMesh(provider, item, ext, targetBase, settings, ct);

            if (exports.OfType<UAnimationAsset>().Any())
                return ExportItemAnimation(provider, item, ext, targetBase, ct);

            if (exports.OfType<USoundWave>().Any() || exports.OfType<UAkMediaAssetData>().Any())
                return ExportItemAudio(provider, item, ext, targetBase, settings);

            var json = JsonConvert.SerializeObject(exports, Formatting.Indented);
            File.WriteAllText(Path.ChangeExtension(targetBase, ".json"), json, Encoding.UTF8);
            return true;
        }

        if (IsStandaloneAudioExtension(ext) || IsAudioBankExtension(ext))
            return ExportItemAudio(provider, item, ext, targetBase, settings);

        if (ext is ".umap" or ".locres")
            return ExportItemJson(provider, item, ext, targetBase);

        // Loose files (.ini, .json, .cfg, .png, .txt, binary, etc.) export directly in their original format
        return ExportItemRaw(provider, item, targetBase);
    }

    public bool TryReadRawBytes(string path, out byte[] bytes)
    {
        bytes = [];
        DefaultFileProvider provider;
        lock (_gate) provider = _provider;
        if (provider == null) return false;
        if (provider.TrySaveAsset(path, out var saved) && saved != null)
        {
            bytes = saved;
            return true;
        }
        return false;
    }

    private static TexturePreviewData TryDecodeSvgImage(string name, byte[] rawBytes, out string warning)
    {
        warning = null;
        try
        {
            using var svg = new Svg.Skia.SKSvg();
            using var ms = new MemoryStream(rawBytes, writable: false);
            var picture = svg.Load(ms);
            if (picture == null)
            {
                warning = "Failed to parse SVG vector markup.";
                return null;
            }

            var bounds = picture.CullRect;
            float srcW = bounds.Width > 0 ? bounds.Width : 512f;
            float srcH = bounds.Height > 0 ? bounds.Height : 512f;

            // Upscale tiny vector icons (e.g. 24x24) to crisp 512px while capping huge canvases at 2048px
            float maxSide = MathF.Max(srcW, srcH);
            float scale = maxSide < 512f ? (512f / maxSide) : (maxSide > 2048f ? (2048f / maxSide) : 1f);
            int w = Math.Clamp((int)MathF.Round(srcW * scale), 1, 2048);
            int h = Math.Clamp((int)MathF.Round(srcH * scale), 1, 2048);

            using var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(SKColors.Transparent);
                canvas.Scale(scale, scale);
                if (bounds.Left != 0 || bounds.Top != 0)
                    canvas.Translate(-bounds.Left, -bounds.Top);
                canvas.DrawPicture(picture);
            }

            var rgba = new byte[w * h * 4];
            Marshal.Copy(bitmap.GetPixels(), rgba, 0, rgba.Length);

            using var skImg = SKImage.FromBitmap(bitmap);
            using var encoded = skImg.Encode(SKEncodedImageFormat.Png, 100);
            var pngBytes = encoded.ToArray();

            return new TexturePreviewData
            {
                Name = name,
                Width = w,
                Height = h,
                PixelFormat = "SVG (Vector → RGBA8)",
                MipCount = 1,
                IsSRgb = true,
                RgbaPixels = rgba,
                PngBytes = pngBytes,
                DdsBytes = BuildRgbaDds(w, h, rgba)
            };
        }
        catch (Exception ex)
        {
            warning = $"SVG render error: {ex.Message}";
            return null;
        }
    }

    public static bool IsTextContentExtension(string extension)
    {
        return extension.ToLowerInvariant() is
            ".ini" or ".json" or ".txt" or ".cfg" or ".xml" or ".csv" or ".log" or
            ".uproject" or ".uplugin" or ".locres" or ".md" or ".yaml" or ".yml" or ".svg";
    }

    public static bool MatchesContentBytes(byte[] rawBytes, string extension, string query, Regex regex)
    {
        if (rawBytes.Length == 0 || string.IsNullOrEmpty(query))
            return false;

        // Check UTF-16LE BOM first
        if (rawBytes.Length >= 2 && rawBytes[0] == 0xFF && rawBytes[1] == 0xFE)
        {
            var utf16Bom = Encoding.Unicode.GetString(rawBytes, 2, rawBytes.Length - 2);
            return regex != null ? regex.IsMatch(utf16Bom) : utf16Bom.Contains(query, StringComparison.OrdinalIgnoreCase);
        }

        // UTF-8 / ASCII scan (covers .ini, .json, .txt, .cfg, .xml, .csv, UTF-8 .locres & .uasset FNames)
        var utf8 = Encoding.UTF8.GetString(rawBytes);
        if (regex != null ? regex.IsMatch(utf8) : utf8.Contains(query, StringComparison.OrdinalIgnoreCase))
            return true;

        // For binary UE containers (.locres, .uasset, .umap, .uexp), also check UTF-16LE FStrings
        var ext = extension.ToLowerInvariant();
        if (ext is ".locres" or ".uasset" or ".umap" or ".uexp")
        {
            var utf16 = Encoding.Unicode.GetString(rawBytes);
            if (regex != null ? regex.IsMatch(utf16) : utf16.Contains(query, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public Task<List<VirtualFileItem>> SearchInFilesAsync(
        IReadOnlyList<VirtualFileItem> candidates,
        string query,
        bool useRegex,
        IProgress<(int Scanned, int Total, int Matches)> progress = null,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            DefaultFileProvider provider;
            lock (_gate) provider = _provider;
            if (provider == null || candidates.Count == 0 || string.IsNullOrWhiteSpace(query))
                return new List<VirtualFileItem>();

            Regex regex = null;
            if (useRegex)
                regex = new Regex(query, RegexOptions.IgnoreCase | RegexOptions.Compiled);

            var matches = new ConcurrentBag<VirtualFileItem>();
            int total = candidates.Count;
            int scanned = 0;
            int matchCount = 0;
            int step = Math.Max(1, Math.Min(25, total / 40));

            Parallel.ForEach(
                candidates,
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount - 1),
                    CancellationToken = ct
                },
                item =>
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        if (provider.TrySaveAsset(item.Path, out var rawBytes) && rawBytes != null && rawBytes.Length > 0)
                        {
                            if (MatchesContentBytes(rawBytes, item.Extension, query, regex))
                            {
                                matches.Add(item);
                                Interlocked.Increment(ref matchCount);
                            }
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch
                    {
                        // Skip unreadable/encrypted entries
                    }

                    int done = Interlocked.Increment(ref scanned);
                    if (done % step == 0 || done == total)
                        progress?.Report((done, total, Volatile.Read(ref matchCount)));
                });

            return matches.OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
        }, ct);
    }

    private static string BuildHexDump(byte[] data, int maxBytes)
    {
        if (data.Length == 0)
            return "// No raw bytes available for this entry.";

        int limit = Math.Min(data.Length, maxBytes);
        var sb = new StringBuilder(limit * 4);
        sb.AppendLine($"// Showing {limit:N0} of {data.Length:N0} bytes");
        sb.AppendLine("Offset    00 01 02 03 04 05 06 07  08 09 0A 0B 0C 0D 0E 0F  ASCII");
        sb.AppendLine("--------  -----------------------------------------------  ----------------");

        for (int i = 0; i < limit; i += 16)
        {
            sb.Append(i.ToString("X8")).Append("  ");
            for (int j = 0; j < 16; j++)
            {
                if (j == 8) sb.Append(' ');
                if (i + j < limit)
                    sb.Append(data[i + j].ToString("X2")).Append(' ');
                else
                    sb.Append("   ");
            }

            sb.Append(' ');
            for (int j = 0; j < 16 && i + j < limit; j++)
            {
                byte b = data[i + j];
                sb.Append(b is >= 32 and <= 126 ? (char)b : '.');
            }
            sb.AppendLine();
        }

        if (data.Length > maxBytes)
            sb.AppendLine($"// ... truncated ({data.Length - maxBytes:N0} more bytes). Use 'Export Raw' for full file.");

        return sb.ToString();
    }

    private void DisposeProvider()
    {
        lock (_gate)
        {
            _provider?.Dispose();
            _provider = null;
        }
    }

    public void Dispose() => DisposeProvider();
}
