using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using CUE4Parse.FileProvider;
using CUE4Parse.UE4.AssetRegistry;
using CUE4Parse.UE4.Readers;
using PakForge.Views.Models;

namespace PakForge.Services;

public sealed class AssetRegistryIndexResult
{
    public int RegistryFilesParsed { get; init; }
    public int TotalEntries { get; init; }
    public int MatchedFiles { get; init; }
    public Dictionary<string, string> ClassByPackagePath { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

public static class AssetRegistryService
{
    private const int MaxTableRows = 25000;
    private const int MaxJsonSampleEntries = 500;

    public static bool IsAssetRegistryFile(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return false;

        return fileName.EndsWith(".bin", StringComparison.OrdinalIgnoreCase) &&
               fileName.Contains("AssetRegistry", StringComparison.OrdinalIgnoreCase);
    }

    public static string NormalizeClassName(string rawClass)
    {
        if (string.IsNullOrWhiteSpace(rawClass))
            return string.Empty;

        var trimmed = rawClass.Trim();
        int dot = trimmed.LastIndexOf('.');
        if (dot >= 0 && dot < trimmed.Length - 1)
            return trimmed[(dot + 1)..];

        return trimmed;
    }

    /// <summary>
    /// Converts a mounted VFS path (e.g. "TFT/Content/UI/T_Icon.uasset" or
    /// "TFT/Plugins/GameFeatures/Arena_Base/Content/Textures/T_Floor.uasset")
    /// to its canonical Unreal package path ("/Game/UI/T_Icon" or "/Arena_Base/Textures/T_Floor").
    /// </summary>
    public static string ConvertVfsPathToPackagePath(string vfsPath)
    {
        if (string.IsNullOrWhiteSpace(vfsPath))
            return string.Empty;

        var norm = vfsPath.Replace('\\', '/').TrimStart('/');
        int extDot = norm.LastIndexOf('.');
        int lastSlash = norm.LastIndexOf('/');
        if (extDot > lastSlash)
            norm = norm[..extDot];

        const string contentMarker = "/Content/";
        int contentIdx = norm.IndexOf(contentMarker, StringComparison.OrdinalIgnoreCase);
        if (contentIdx > 0)
        {
            var beforeContent = norm[..contentIdx];
            var afterContent = norm[(contentIdx + contentMarker.Length)..];

            if (beforeContent.Equals("Engine", StringComparison.OrdinalIgnoreCase))
                return "/Engine/" + afterContent;

            if (beforeContent.Contains("/Plugins/", StringComparison.OrdinalIgnoreCase))
            {
                int pluginSlash = beforeContent.LastIndexOf('/');
                var pluginName = pluginSlash >= 0 ? beforeContent[(pluginSlash + 1)..] : beforeContent;
                return "/" + pluginName + "/" + afterContent;
            }

            // Standard "<GameName>/Content/..."
            if (!beforeContent.Contains('/'))
                return "/Game/" + afterContent;

            // Nested plugin or module root directly before /Content/
            int lastModuleSlash = beforeContent.LastIndexOf('/');
            var moduleName = lastModuleSlash >= 0 ? beforeContent[(lastModuleSlash + 1)..] : beforeContent;
            return "/" + moduleName + "/" + afterContent;
        }

        return "/" + norm;
    }

    public static AssetRegistryIndexResult IndexMountedRegistries(
        DefaultFileProvider provider,
        IReadOnlyList<VirtualFileItem> files,
        List<string> logs,
        CancellationToken ct = default)
    {
        var classMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int parsedFiles = 0;
        int totalEntries = 0;

        var registryCandidates = files
            .Where(f => IsAssetRegistryFile(f.Name))
            .ToList();

        if (registryCandidates.Count == 0)
        {
            return new AssetRegistryIndexResult
            {
                RegistryFilesParsed = 0,
                TotalEntries = 0,
                MatchedFiles = 0,
                ClassByPackagePath = classMap
            };
        }

        foreach (var regFile in registryCandidates)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (!provider.TrySaveAsset(regFile.Path, out var rawBytes) || rawBytes == null || rawBytes.Length == 0)
                    continue;

                using var archive = new FByteArchive(regFile.Path, rawBytes, provider.Versions);
                var state = new FAssetRegistryState(archive);
                if (state.PreallocatedAssetDataBuffers == null)
                    continue;

                parsedFiles++;
                foreach (var entry in state.PreallocatedAssetDataBuffers)
                {
                    if (entry == null) continue;
                    var pkgName = entry.PackageName.Text;
                    var clsName = NormalizeClassName(entry.AssetClass.Text);
                    if (string.IsNullOrEmpty(pkgName) || string.IsNullOrEmpty(clsName))
                        continue;

                    totalEntries++;
                    if (!classMap.TryGetValue(pkgName, out var existing))
                    {
                        classMap[pkgName] = clsName;
                    }
                    else
                    {
                        // Prefer the primary asset whose AssetName matches the package filename
                        int slash = pkgName.LastIndexOf('/');
                        var expectedAssetName = slash >= 0 ? pkgName[(slash + 1)..] : pkgName;
                        if (entry.AssetName.Text.Equals(expectedAssetName, StringComparison.OrdinalIgnoreCase) &&
                            !existing.Equals(clsName, StringComparison.OrdinalIgnoreCase))
                        {
                            classMap[pkgName] = clsName;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                logs?.Add($"[INFO] Skipped {regFile.Path}: {ex.Message}");
            }
        }

        int matched = 0;
        if (classMap.Count > 0)
        {
            foreach (var file in files)
            {
                if (!file.Extension.Equals(".uasset", StringComparison.OrdinalIgnoreCase) &&
                    !file.Extension.Equals(".umap", StringComparison.OrdinalIgnoreCase))
                    continue;

                var pkgKey = ConvertVfsPathToPackagePath(file.Path);
                if (classMap.TryGetValue(pkgKey, out var assetClass))
                {
                    file.AssetClass = assetClass;
                    matched++;
                }
            }

            logs?.Add($"AssetRegistry: parsed {parsedFiles} registry file(s) ({totalEntries:N0} entries), classified {matched:N0} UE assets.");
        }

        return new AssetRegistryIndexResult
        {
            RegistryFilesParsed = parsedFiles,
            TotalEntries = totalEntries,
            MatchedFiles = matched,
            ClassByPackagePath = classMap
        };
    }

    public static AssetInspectionResult InspectAssetRegistry(
        DefaultFileProvider provider,
        VirtualFileItem item,
        byte[] rawBytes,
        string hexPreview)
    {
        try
        {
            using var archive = new FByteArchive(item.Path, rawBytes, provider?.Versions);
            var state = new FAssetRegistryState(archive);
            var entries = state.PreallocatedAssetDataBuffers ?? [];

            var classCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var rows = new List<TableCellRow>(Math.Min(entries.Length, MaxTableRows));

            foreach (var entry in entries)
            {
                if (entry == null) continue;
                var cls = NormalizeClassName(entry.AssetClass.Text);
                if (string.IsNullOrEmpty(cls)) cls = "Unknown";

                classCounts[cls] = classCounts.TryGetValue(cls, out var count) ? count + 1 : 1;

                if (rows.Count < MaxTableRows)
                {
                    string tagsSummary = string.Empty;
                    if (entry.TagsAndValues != null && entry.TagsAndValues.Count > 0)
                    {
                        var sb = new StringBuilder();
                        int added = 0;
                        foreach (var kv in entry.TagsAndValues)
                        {
                            if (added > 0) sb.Append(", ");
                            sb.Append(kv.Key.Text).Append('=').Append(kv.Value);
                            added++;
                            if (added >= 4)
                            {
                                if (entry.TagsAndValues.Count > 4)
                                    sb.Append($" (+{entry.TagsAndValues.Count - 4} more)");
                                break;
                            }
                        }
                        tagsSummary = sb.ToString();
                    }

                    var pkgText = entry.PackageName.Text ?? string.Empty;
                    rows.Add(new TableCellRow
                    {
                        Key = pkgText,
                        Values = new Dictionary<string, string>
                        {
                            ["Asset"] = entry.AssetName.Text ?? string.Empty,
                            ["Class"] = cls,
                            ["Tags"] = tagsSummary
                        }
                    });
                }
            }

            var topClasses = classCounts
                .OrderByDescending(kv => kv.Value)
                .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(kv => kv.Key, kv => kv.Value);

            var sampleEntries = entries
                .Where(e => e != null)
                .Take(MaxJsonSampleEntries)
                .Select(e => new
                {
                    PackageName = e.PackageName.Text,
                    AssetName = e.AssetName.Text,
                    AssetClass = NormalizeClassName(e.AssetClass.Text),
                    Tags = e.TagsAndValues?.ToDictionary(k => k.Key.Text, v => v.Value)
                })
                .ToList();

            var summaryPayload = new
            {
                File = item.Path,
                TotalAssets = entries.Length,
                UniqueClasses = classCounts.Count,
                DependencyNodes = state.PreallocatedDependsNodeDataBuffers?.Length ?? 0,
                PackageDataEntries = state.PreallocatedPackageDataBuffers?.Length ?? 0,
                ClassBreakdown = topClasses,
                SampleAssets = sampleEntries,
                Note = entries.Length > MaxJsonSampleEntries
                    ? $"Showing first {MaxJsonSampleEntries:N0} of {entries.Length:N0} assets in JSON preview. Use the DataTable tab to search up to {MaxTableRows:N0} entries."
                    : null
            };

            var json = JsonSerializer.Serialize(summaryPayload, new JsonSerializerOptions
            {
                WriteIndented = true,
                DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
            });

            var tableNote = entries.Length > MaxTableRows
                ? $"{item.Name} (showing first {MaxTableRows:N0} of {entries.Length:N0} assets)"
                : $"{item.Name} ({entries.Length:N0} assets)";

            return new AssetInspectionResult
            {
                AssetPath = item.Path,
                JsonText = json,
                HexPreview = hexPreview,
                RawByteLength = rawBytes.Length,
                ExportTypes = ["AssetRegistry"],
                Table = new StructuredTableData
                {
                    TableName = tableNote,
                    TableKind = "AssetRegistry",
                    Columns = ["Asset", "Class", "Tags"],
                    Rows = rows
                }
            };
        }
        catch (Exception ex)
        {
            return new AssetInspectionResult
            {
                AssetPath = item.Path,
                JsonText = $"// Failed to parse AssetRegistry.bin: {ex.Message}\n// Switch to Hex / Raw to inspect raw bytes.",
                HexPreview = hexPreview,
                RawByteLength = rawBytes.Length,
                ExportTypes = ["AssetRegistry"]
            };
        }
    }
}
