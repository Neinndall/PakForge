using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Numerics;
using CUE4Parse.Encryption.Aes;
using CUE4Parse.FileProvider;
using CUE4Parse.FileProvider.Objects;
using CUE4Parse.FileProvider.Vfs;
using CUE4Parse.MappingsProvider;
using CUE4Parse.MappingsProvider.Usmap;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Engine;
using CUE4Parse.UE4.Assets.Exports.Internationalization;
using CUE4Parse.UE4.Assets.Exports.Material;
using CUE4Parse.UE4.Assets.Exports.SkeletalMesh;
using CUE4Parse.UE4.Assets.Exports.StaticMesh;
using CUE4Parse.UE4.Assets.Exports.Texture;
using CUE4Parse.UE4.Localization;
using CUE4Parse.UE4.Objects.Core.Misc;
using CUE4Parse.UE4.Readers;
using CUE4Parse.UE4.Versions;
using CUE4Parse.UE4.VirtualFileSystem;
using CUE4Parse_Conversion;
using CUE4Parse_Conversion.Dto;
using CUE4Parse_Conversion.Formats.Meshes;
using CUE4Parse_Conversion.Meshes;
using CUE4Parse_Conversion.Options;
using CUE4Parse_Conversion.Textures;
using Newtonsoft.Json;
using PakForge.Models;

namespace PakForge.Services;

public sealed class WorkspaceLoadSummary
{
    public int MountedArchiveCount { get; init; }
    public int UnloadedArchiveCount { get; init; }
    public int TotalFiles { get; init; }
    public List<string> Archives { get; init; } = [];
    public List<VirtualFileItem> Files { get; init; } = [];
    public FolderNode RootFolder { get; init; } = new() { Name = "Root", FullPath = string.Empty };
    public List<string> Logs { get; init; } = [];
}

public sealed class UnrealWorkspaceService : IDisposable
{
    private DefaultFileProvider? _provider;
    private readonly object _gate = new();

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
        var rootFolder = BuildFolderTree(files);

        lock (_gate)
        {
            _provider = provider;
        }

        logs.Add($"Indexed {files.Count:N0} virtual files across {archiveSet.Count} container(s).");

        return new WorkspaceLoadSummary
        {
            MountedArchiveCount = mountedCount,
            UnloadedArchiveCount = unloadedCount,
            TotalFiles = files.Count,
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

    private static FolderNode BuildFolderTree(List<VirtualFileItem> files)
    {
        var root = new FolderNode { Name = "All Files", FullPath = string.Empty, FileCount = files.Count };
        var map = new Dictionary<string, FolderNode>(StringComparer.OrdinalIgnoreCase)
        {
            [string.Empty] = root
        };

        foreach (var file in files)
        {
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

        SortTree(root);
        return root;
    }

    private static void SortTree(FolderNode node)
    {
        if (node.Children.Count <= 1) return;
        var sorted = node.Children.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
        node.Children.Clear();
        foreach (var child in sorted)
        {
            node.Children.Add(child);
            SortTree(child);
        }
    }

    public Task<AssetInspectionResult> InspectAssetAsync(VirtualFileItem item, CancellationToken ct = default)
    {
        return Task.Run(() => InspectAssetCore(item, ct), ct);
    }

    private AssetInspectionResult InspectAssetCore(VirtualFileItem item, CancellationToken ct)
    {
        DefaultFileProvider? provider;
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
            return InspectPackage(provider, item, rawBytes, hexPreview, ct);
        }

        if (ext == ".locres")
        {
            return InspectLocres(item, rawBytes, hexPreview);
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

    private AssetInspectionResult InspectPackage(DefaultFileProvider provider, VirtualFileItem item, byte[] rawBytes, string hexPreview, CancellationToken ct)
    {
        string jsonText;
        var exportTypes = new List<string>();
        TexturePreviewData? texturePreview = null;
        MeshPreviewData? meshPreview = null;
        StructuredTableData? tableData = null;
        string? warning = null;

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
            Table = tableData,
            WarningMessage = warning
        };
    }

    private static TexturePreviewData? TryDecodeTexture(UTexture2D tex, out string? warning)
    {
        warning = null;
        try
        {
            var cTex = tex.Decode(ETexturePlatform.DesktopMobile);
            if (cTex == null)
            {
                warning = "Texture decoded to null (missing .ubulk or unsupported pixel format).";
                return null;
            }

            var pngData = cTex.Encode(ETextureFormat.Png, false, out _);
            var rgba = cTex.Data ?? [];
            byte[]? ddsData = rgba.Length >= cTex.Width * cTex.Height * 4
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

    private static MeshPreviewData? TryDecodeStaticMesh(UStaticMesh staticMesh, string assetPath, out string? warning)
    {
        warning = null;
        try
        {
            var options = new ExportOptions(
                naniteMeshFormat: ENaniteMeshFormat.NaniteLast,
                meshQuality: EMeshQuality.All);

            using var dto = new StaticMeshDto(staticMesh, options);
            var materials = ResolveMeshMaterials(dto.Materials);
            var lods = new List<MeshLodData>();

            for (int i = 0; i < dto.LODs.Count; i++)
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

    private static MeshPreviewData? TryDecodeSkeletalMesh(USkeletalMesh skeletalMesh, string assetPath, out string? warning)
    {
        warning = null;
        try
        {
            var options = new ExportOptions(meshQuality: EMeshQuality.All);

            using var dto = new SkeletalMeshDto(skeletalMesh, options);
            var materials = ResolveMeshMaterials(dto.Materials);
            var lods = new List<MeshLodData>();

            for (int i = 0; i < dto.LODs.Count; i++)
            {
                var lod = dto.LODs[i];
                if (lod.Vertices == null || lod.Vertices.Length == 0 || lod.Indices == null || lod.Indices.Length < 3)
                    continue;

                lods.Add(BuildSkinnedLod(i, lod, materials));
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
                BoneCount = dto.Bones?.Length ?? 0,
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
        var interleaved = new float[verts.Length * 8];
        for (int v = 0; v < verts.Length; v++)
        {
            var mv = verts[v];
            var p = MeshPreviewData.UnrealPositionToOpenGl(mv.Position.X, mv.Position.Y, mv.Position.Z);
            var n = MeshPreviewData.UnrealNormalToOpenGl(mv.Normal.X, mv.Normal.Y, mv.Normal.Z);
            int o = v * 8;
            interleaved[o] = p.X;
            interleaved[o + 1] = p.Y;
            interleaved[o + 2] = p.Z;
            interleaved[o + 3] = n.X;
            interleaved[o + 4] = n.Y;
            interleaved[o + 5] = n.Z;
            interleaved[o + 6] = mv.Uv.U;
            interleaved[o + 7] = mv.Uv.V;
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

    private static MeshLodData BuildSkinnedLod(int lodIndex, MeshLodDto<SkinnedMeshVertex> lod, List<MeshMaterialData> materials)
    {
        var verts = lod.Vertices;
        var interleaved = new float[verts.Length * 8];
        for (int v = 0; v < verts.Length; v++)
        {
            var mv = verts[v];
            var p = MeshPreviewData.UnrealPositionToOpenGl(mv.Position.X, mv.Position.Y, mv.Position.Z);
            var n = MeshPreviewData.UnrealNormalToOpenGl(mv.Normal.X, mv.Normal.Y, mv.Normal.Z);
            int o = v * 8;
            interleaved[o] = p.X;
            interleaved[o + 1] = p.Y;
            interleaved[o + 2] = p.Z;
            interleaved[o + 3] = n.X;
            interleaved[o + 4] = n.Y;
            interleaved[o + 5] = n.Z;
            interleaved[o + 6] = mv.Uv.U;
            interleaved[o + 7] = mv.Uv.V;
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

    private static List<MeshSectionData> BuildMeshSections(MeshSectionDto[]? dtoSections, int totalIndexCount, List<MeshMaterialData> materials)
    {
        var result = new List<MeshSectionData>();
        if (dtoSections != null)
        {
            foreach (var sec in dtoSections)
            {
                if (sec.bDisabled || sec.NumFaces <= 0) continue;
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

    private static List<MeshMaterialData> ResolveMeshMaterials(MeshMaterialDto[]? dtoMaterials)
    {
        var list = new List<MeshMaterialData>();
        if (dtoMaterials == null || dtoMaterials.Length == 0)
            return list;

        var session = new ExportSession();
        for (int i = 0; i < dtoMaterials.Length; i++)
        {
            var matDto = dtoMaterials[i];
            string slotName = string.IsNullOrWhiteSpace(matDto.SlotName) ? $"Material_{i}" : matDto.SlotName;
            Vector4 baseColor = new(0.76f, 0.80f, 0.85f, 1.0f);
            int texW = 0, texH = 0;
            byte[]? rgba = null;
            bool useAlphaCutout = false;

            try
            {
                if (matDto.Material != null && matDto.Material.TryLoad<UMaterialInterface>(out var matObj) && matObj != null)
                {
                    if (!string.IsNullOrWhiteSpace(matObj.Name))
                        slotName = matObj.Name;

                    UTexture2D? diffuseTex = null;

                    // Tier 1: CUE4Parse-Conversion PBR material resolver (full layer depth)
                    try
                    {
                        var pbr = session.ResolveMaterial(matObj, EMaterialDepth.AllLayers);
                        if (pbr != null)
                        {
                            if (pbr.BaseColor.W > 0.01f && (pbr.BaseColor.X > 0.01f || pbr.BaseColor.Y > 0.01f || pbr.BaseColor.Z > 0.01f))
                                baseColor = pbr.BaseColor;

                            useAlphaCutout = pbr.BlendMode is EBlendMode.BLEND_Masked or EBlendMode.BLEND_Translucent;
                            diffuseTex = pbr.BaseColorTexture as UTexture2D;
                        }
                    }
                    catch
                    {
                        // Continue to Tier 2
                    }

                    // Tier 2: CMaterialParams2 parameter inspection (handles custom UE4/UE5 param names like DBD's BC/Diffuse)
                    if (diffuseTex == null)
                    {
                        try
                        {
                            var matParams = new CMaterialParams2();
                            matObj.GetParams(matParams, EMaterialDepth.AllLayers);
                            if (matParams.BlendMode is EBlendMode.BLEND_Masked or EBlendMode.BLEND_Translucent)
                                useAlphaCutout = true;

                            if (matParams.TryGetTexture2d(out var standardDiff, CMaterialParams2.Diffuse[0]) && standardDiff is UTexture2D stdTex)
                            {
                                diffuseTex = stdTex;
                            }
                            else if (matParams.Textures.Count > 0)
                            {
                                var loadedTexDict = new Dictionary<string, UTexture>(StringComparer.OrdinalIgnoreCase);
                                foreach (var kvp in matParams.Textures)
                                {
                                    if (kvp.Value != null && kvp.Value.TryLoad<UTexture2D>(out var t2d) && t2d != null)
                                        loadedTexDict[kvp.Key] = t2d;
                                }
                                if (loadedTexDict.Count > 0)
                                    diffuseTex = PickBestDiffuseTexture(loadedTexDict);
                            }
                        }
                        catch
                        {
                            // Continue to Tier 3
                        }
                    }

                    // Tier 3: Referenced textures on the material asset
                    if (diffuseTex == null)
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
                                diffuseTex = PickBestDiffuseTexture(refDict);
                        }
                        catch
                        {
                            // No referenced textures available
                        }
                    }

                    if (diffuseTex != null)
                    {
                        var decoded = diffuseTex.Decode(ETexturePlatform.DesktopMobile);
                        if (decoded?.Data is { Length: > 0 } && decoded.Width > 0 && decoded.Height > 0 &&
                            decoded.Data.Length >= decoded.Width * decoded.Height * 4)
                        {
                            texW = decoded.Width;
                            texH = decoded.Height;
                            rgba = decoded.Data;
                            // If a diffuse texture is attached, keep baseColor neutral white unless strongly tinted
                            if (baseColor == new Vector4(0.76f, 0.80f, 0.85f, 1.0f))
                                baseColor = Vector4.One;
                        }
                    }
                }
            }
            catch
            {
                // Fallback to neutral base color if material/texture fails to load
            }

            list.Add(new MeshMaterialData
            {
                Index = i,
                Name = slotName,
                BaseColor = baseColor,
                TextureWidth = texW,
                TextureHeight = texH,
                RgbaPixels = rgba,
                UseAlphaCutout = useAlphaCutout
            });
        }

        return list;
    }

    private static UTexture2D? PickBestDiffuseTexture(IReadOnlyDictionary<string, UTexture> textures)
    {
        UTexture2D? best = null;
        int bestScore = int.MinValue;

        foreach (var kvp in textures)
        {
            if (kvp.Value is not UTexture2D tex) continue;
            string key = kvp.Key.ToLowerInvariant();
            string name = (tex.Name ?? string.Empty).ToLowerInvariant();
            int score = 0;

            // Positive indicators (BaseColor / Diffuse / Albedo / BC)
            if (key.Contains("basecolor") || key.Contains("base_color") || key.Contains("albedo") || key.Contains("diffuse") || key == "bc" || key.EndsWith("_bc") || key.EndsWith("_d"))
                score += 100;
            else if (key.Contains("color") || key.Contains("maintex") || key.Contains("diff"))
                score += 60;

            if (name.EndsWith("_bc") || name.Contains("_bc_") || name.EndsWith("_d") || name.Contains("_diffuse") || name.Contains("_basecolor") || name.Contains("_albedo"))
                score += 90;
            else if (name.Contains("color") || name.Contains("diff"))
                score += 40;

            // Negative indicators (Normal / ORM / Roughness / Metallic / Mask / AO / Emissive / Opacity / Specular)
            if (key.Contains("normal") || key.Contains("bump") || key.Contains("rough") || key.Contains("metal") ||
                key.Contains("orm") || key.Contains("mask") || key.Contains("ao") || key.Contains("ambient") ||
                key.Contains("emissive") || key.Contains("opacity") || key.Contains("spec") || key.Contains("height") ||
                key.Contains("blood") || key.Contains("detail") || key.Contains("noise") || key.Contains("grunge"))
                score -= 120;

            if (name.EndsWith("_n") || name.Contains("_n_") || name.Contains("normal") ||
                name.EndsWith("_orm") || name.EndsWith("_m") || name.EndsWith("_r") || name.EndsWith("_s") ||
                name.EndsWith("_e") || name.EndsWith("_ao") || name.Contains("mask") || name.Contains("rough") ||
                name.Contains("metal") || name.Contains("emissive") || name.Contains("noise") || name.Contains("lut"))
                score -= 120;

            if (score > bestScore)
            {
                bestScore = score;
                best = tex;
            }
        }

        // Only return if it's not clearly a normal/mask/utility map
        return bestScore >= 0 ? best : null;
    }

    public Task<List<string>> ExportMeshAsync(string assetPath, string outputFilePath, EMeshFormat format, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            DefaultFileProvider? provider;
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

            IReadOnlyDictionary<string, string>? materialPaths = null;
            IReadOnlyList<ExportFile>? files = null;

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

    private static string FormatPropertyValue(object? val)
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

    public Task<(int Succeeded, int Failed)> BatchExportAsync(
        IEnumerable<VirtualFileItem> items,
        string outputRoot,
        string mode,
        IProgress<(int Done, int Total, string Current)>? progress = null,
        CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            DefaultFileProvider? provider;
            lock (_gate) provider = _provider;
            if (provider == null)
                throw new InvalidOperationException("No game workspace is currently loaded.");

            Directory.CreateDirectory(outputRoot);
            var list = items.ToList();
            int done = 0, succeeded = 0, failed = 0;

            foreach (var item in list)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var relPath = item.Path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
                    var targetBase = Path.Combine(outputRoot, relPath);
                    var targetDir = Path.GetDirectoryName(targetBase);
                    if (!string.IsNullOrEmpty(targetDir))
                        Directory.CreateDirectory(targetDir);

                    if (mode == "JSON" && item.Extension.Equals(".locres", StringComparison.OrdinalIgnoreCase))
                    {
                        if (provider.TrySaveAsset(item.Path, out var locBytes) && locBytes != null)
                        {
                            using var archive = new FByteArchive(item.Path, locBytes);
                            var locres = new FTextLocalizationResource(archive);
                            var json = JsonConvert.SerializeObject(locres, Formatting.Indented);
                            File.WriteAllText(Path.ChangeExtension(targetBase, ".json"), json, Encoding.UTF8);
                            succeeded++;
                        }
                        else failed++;
                    }
                    else if (mode == "JSON" && item.Extension.Equals(".uasset", StringComparison.OrdinalIgnoreCase) ||
                        mode == "JSON" && item.Extension.Equals(".umap", StringComparison.OrdinalIgnoreCase))
                    {
                        var pkg = provider.LoadPackage(item.Path);
                        var json = JsonConvert.SerializeObject(pkg.GetExports(), Formatting.Indented);
                        File.WriteAllText(Path.ChangeExtension(targetBase, ".json"), json, Encoding.UTF8);
                        succeeded++;
                    }
                    else if (mode == "PNG" && item.Extension.Equals(".uasset", StringComparison.OrdinalIgnoreCase))
                    {
                        var pkg = provider.LoadPackage(item.Path);
                        var tex = pkg.GetExports().OfType<UTexture2D>().FirstOrDefault();
                        if (tex != null)
                        {
                            var decoded = tex.Decode(ETexturePlatform.DesktopMobile);
                            if (decoded != null)
                            {
                                var png = decoded.Encode(ETextureFormat.Png, false, out _);
                                File.WriteAllBytes(Path.ChangeExtension(targetBase, ".png"), png);
                                succeeded++;
                            }
                            else failed++;
                        }
                        else failed++;
                    }
                    else
                    {
                        if (provider.TrySaveAsset(item.Path, out var data) && data != null)
                        {
                            File.WriteAllBytes(targetBase, data);
                            succeeded++;
                        }
                        else failed++;
                    }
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

    public bool TryReadRawBytes(string path, out byte[] bytes)
    {
        bytes = [];
        DefaultFileProvider? provider;
        lock (_gate) provider = _provider;
        if (provider == null) return false;
        if (provider.TrySaveAsset(path, out var saved) && saved != null)
        {
            bytes = saved;
            return true;
        }
        return false;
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
