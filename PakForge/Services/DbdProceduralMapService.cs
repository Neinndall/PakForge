using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using CUE4Parse.FileProvider;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Component;
using CUE4Parse.UE4.Assets.Exports.Component.StaticMesh;
using CUE4Parse.UE4.Assets.Exports.Component.SkeletalMesh;
using CUE4Parse.UE4.Assets.Exports.SkeletalMesh;
using CUE4Parse.UE4.Assets.Exports.StaticMesh;
using CUE4Parse.UE4.Assets.Objects;
using CUE4Parse.UE4.Objects.Core.i18N;
using CUE4Parse.UE4.Objects.Core.Math;
using CUE4Parse.UE4.Objects.Engine;
using CUE4Parse.UE4.Objects.UObject;
using PakForge.Models;

namespace PakForge.Services;

/// <summary>
/// Generic Dead by Daylight procedural PaperTileMap assembler.
/// Parses UPaperTileMap layers (Base, Paths, Types, Numbers), discovers theme BP_TL_* Blueprints,
/// places single- and multi-cell tiles deterministically from a seed, and extracts Blueprint SCS
/// StaticMesh / InstancedStaticMesh / SkeletalMesh / ChildActorComponent geometry into 3D SceneMeshEntries.
/// </summary>
public static class DbdProceduralMapService
{
    public const float TileSizeUu = 1600f; // 16m x 16m per 1x1 DBD tile

    internal sealed class TileDescriptor
    {
        public required string PackagePath { get; init; }
        public required string Name { get; init; }
        public string TileType { get; init; } = "None";
        public string PathType { get; init; } = "None";
        public string Density { get; init; } = "Unspecified";
        public int Number { get; init; }
        public int DimX { get; init; } = 1;
        public int DimY { get; init; } = 1;
        public int MaximumCount { get; init; } = 999;
        public bool IsCalm { get; init; }
        public bool IsCommon { get; init; }
    }

    private sealed class GridCell
    {
        public int X { get; init; }
        public int Y { get; init; }
        public string TileType { get; set; } = "None";
        public string PathType { get; set; } = "None";
        public float? PathYawDeg { get; set; }
        public string Density { get; set; } = "Unspecified";
        public int Number { get; set; }
        public bool Occupied { get; set; }
    }

    internal sealed class PlacedTile
    {
        public required int GridX { get; init; }
        public required int GridY { get; init; }
        public required int SpanX { get; init; }
        public required int SpanY { get; init; }
        public required float YawDeg { get; init; }
        public required TileDescriptor Descriptor { get; init; }
    }

    private sealed class BlueprintMeshPiece
    {
        public required string ComponentName { get; init; }
        public UStaticMesh? StaticMesh { get; init; }
        public USkeletalMesh? SkeletalMesh { get; init; }
        public FPackageIndex?[]? OverrideMaterials { get; init; }
        public required Matrix4x4 LocalMatrixUe { get; init; }
        public List<Matrix4x4>? InstanceLocalMatricesUe { get; init; }
    }

    // Cache indexed theme tile pools, parsed BP pieces, and decoded meshes/textures per provider so Regenerate/Randomize is near-instant
    private static readonly ConcurrentDictionary<string, List<TileDescriptor>> TilePoolCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, List<BlueprintMeshPiece>> BlueprintPieceCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, MeshPreviewData?> DecodedMeshCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, MeshTextureMap?> SharedTextureCache = new(StringComparer.OrdinalIgnoreCase);

    public static void ClearCache()
    {
        TilePoolCache.Clear();
        BlueprintPieceCache.Clear();
        DecodedMeshCache.Clear();
        SharedTextureCache.Clear();
    }

    /// <summary>
    /// Detects whether a loaded package's exports represent a DBD procedural UPaperTileMap.
    /// </summary>
    public static bool IsDbdProceduralTileMap(IReadOnlyList<UObject> exports, string assetPath)
    {
        bool hasPaperTileMap = false;
        bool hasDbdLayer = false;

        foreach (var exp in exports)
        {
            var typeName = exp.ExportType;
            if (typeName.Equals("PaperTileMap", StringComparison.OrdinalIgnoreCase))
            {
                hasPaperTileMap = true;
            }
            else if (typeName.Equals("PaperTileLayer", StringComparison.OrdinalIgnoreCase))
            {
                if (exp.TryGetValue(out FText? layerName, "LayerName"))
                {
                    var ln = layerName?.Text ?? string.Empty;
                    if (ln.Equals("Base", StringComparison.OrdinalIgnoreCase) ||
                        ln.Equals("Paths", StringComparison.OrdinalIgnoreCase) ||
                        ln.Equals("Types", StringComparison.OrdinalIgnoreCase) ||
                        ln.Equals("Numbers", StringComparison.OrdinalIgnoreCase))
                    {
                        hasDbdLayer = true;
                    }
                }
            }
        }

        return hasPaperTileMap && hasDbdLayer;
    }

    public static (List<SceneMeshEntry> Entries, ProceduralMapMetadata Metadata, string? Warning) BuildProceduralMap(
        IFileProvider provider,
        IReadOnlyList<VirtualFileItem> allFiles,
        IReadOnlyList<UObject> mapExports,
        string mapAssetPath,
        int seed,
        Func<UStaticMesh, string, IDictionary<string, MeshTextureMap?>, FPackageIndex?[]?, MeshPreviewData?> decodeStaticMesh,
        Func<USkeletalMesh, string, IDictionary<string, MeshTextureMap?>, FPackageIndex?[]?, MeshPreviewData?> decodeSkeletalMesh,
        Func<UStaticMeshComponent, FPackageIndex?[]?> extractOverrideMaterials,
        Func<string, FPackageIndex?[]?, string> buildMeshCacheKey,
        CancellationToken ct,
        Action<string>? onProgress = null)
    {
        var mapName = System.IO.Path.GetFileNameWithoutExtension(mapAssetPath);
        var (themeFolder, isCalamari, pluginPrefix) = ParseThemeFromMapPath(mapAssetPath);

        var (grid, width, height) = ParsePaperTileMapGrid(mapExports);
        if (width <= 0 || height <= 0 || grid == null)
        {
            var emptyMeta = new ProceduralMapMetadata
            {
                MapName = mapName,
                MapAssetPath = mapAssetPath,
                ThemeFolder = themeFolder,
                Seed = seed
            };
            return ([], emptyMeta, "PaperTileMap has no valid Base tile grid.");
        }

        onProgress?.Invoke($"Indexing '{themeFolder}' tile blueprints for {mapName}...");
        var pool = GetOrBuildThemeTilePool(provider, allFiles, themeFolder, isCalamari, pluginPrefix, ct);
        if (pool.Count == 0)
        {
            var emptyMeta = new ProceduralMapMetadata
            {
                MapName = mapName,
                MapAssetPath = mapAssetPath,
                ThemeFolder = themeFolder,
                Seed = seed,
                GridWidth = width,
                GridHeight = height
            };
            return ([], emptyMeta, $"No BP_TL_* tile blueprints found for theme '{themeFolder}'.");
        }

        var placements = GeneratePlacementPlan(grid, width, height, pool, isCalamari, seed);

        string providerPrefix = $"{provider.GetHashCode()}|";
        var parallelOpts = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 12),
            CancellationToken = ct
        };

        // Phase 1: Extract SCS Blueprint pieces for all distinct placed tiles in parallel
        var distinctBpPaths = placements
            .Select(p => p.Descriptor.PackagePath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(bp => !BlueprintPieceCache.ContainsKey(providerPrefix + bp))
            .ToList();

        if (distinctBpPaths.Count > 0)
        {
            int parsedBps = 0;
            onProgress?.Invoke($"Parsing {distinctBpPaths.Count} tile blueprints for {mapName} (Seed {seed})...");
            Parallel.ForEach(distinctBpPaths, parallelOpts, bpPath =>
            {
                var pieces = ExtractBlueprintMeshPieces(provider, bpPath, extractOverrideMaterials, depth: 0, ct);
                BlueprintPieceCache[providerPrefix + bpPath] = pieces;
                int done = Interlocked.Increment(ref parsedBps);
                if (done % 4 == 0 || done == distinctBpPaths.Count)
                    onProgress?.Invoke($"Parsing tile blueprints ({done}/{distinctBpPaths.Count}) for {mapName}...");
            });
        }

        // Phase 2: Collect all unique StaticMesh/SkeletalMesh jobs and decode them in parallel across all CPU cores
        var pendingStatic = new Dictionary<string, (string RawKey, UStaticMesh Mesh, FPackageIndex?[]? Overrides)>(StringComparer.OrdinalIgnoreCase);
        var pendingSkeletal = new Dictionary<string, (string RawKey, USkeletalMesh Mesh, FPackageIndex?[]? Overrides)>(StringComparer.OrdinalIgnoreCase);

        foreach (var placed in placements)
        {
            if (!BlueprintPieceCache.TryGetValue(providerPrefix + placed.Descriptor.PackagePath, out var pieces))
                continue;
            foreach (var piece in pieces)
            {
                if (piece.StaticMesh != null)
                {
                    string rawKey = buildMeshCacheKey(piece.StaticMesh.GetPathName(), piece.OverrideMaterials);
                    string meshKey = providerPrefix + rawKey;
                    if (!DecodedMeshCache.ContainsKey(meshKey))
                        pendingStatic.TryAdd(meshKey, (rawKey, piece.StaticMesh, piece.OverrideMaterials));
                }
                else if (piece.SkeletalMesh != null)
                {
                    string rawKey = buildMeshCacheKey(piece.SkeletalMesh.GetPathName(), piece.OverrideMaterials);
                    string meshKey = providerPrefix + rawKey;
                    if (!DecodedMeshCache.ContainsKey(meshKey))
                        pendingSkeletal.TryAdd(meshKey, (rawKey, piece.SkeletalMesh, piece.OverrideMaterials));
                }
            }
        }

        int totalToDecode = pendingStatic.Count + pendingSkeletal.Count;
        if (totalToDecode > 0)
        {
            int decodedCount = 0;
            onProgress?.Invoke($"Decoding {totalToDecode:N0} unique meshes & textures for {mapName} (Seed {seed})...");

            Parallel.ForEach(pendingStatic, parallelOpts, kv =>
            {
                var data = decodeStaticMesh(kv.Value.Mesh, kv.Value.RawKey, SharedTextureCache, kv.Value.Overrides);
                DecodedMeshCache[kv.Key] = data;
                int done = Interlocked.Increment(ref decodedCount);
                if (done % 8 == 0 || done == totalToDecode)
                    onProgress?.Invoke($"Decoding meshes & textures ({done}/{totalToDecode}) for {mapName} (Seed {seed})...");
            });

            Parallel.ForEach(pendingSkeletal, parallelOpts, kv =>
            {
                var data = decodeSkeletalMesh(kv.Value.Mesh, kv.Value.RawKey, SharedTextureCache, kv.Value.Overrides);
                DecodedMeshCache[kv.Key] = data;
                int done = Interlocked.Increment(ref decodedCount);
                if (done % 8 == 0 || done == totalToDecode)
                    onProgress?.Invoke($"Decoding meshes & textures ({done}/{totalToDecode}) for {mapName} (Seed {seed})...");
            });
        }

        // Phase 3: Assemble SceneMeshEntry list from cached meshes (instant)
        var entries = new List<SceneMeshEntry>(placements.Count * 16);
        int actorIdx = 0;

        foreach (var placed in placements)
        {
            ct.ThrowIfCancellationRequested();

            if (!BlueprintPieceCache.TryGetValue(providerPrefix + placed.Descriptor.PackagePath, out var pieces) || pieces.Count == 0)
                continue;

            // Place tile centered over its grid cell(s): 1600 UU per cell
            float worldX = (placed.GridX + (placed.SpanX - 1) * 0.5f) * TileSizeUu;
            float worldY = (placed.GridY + (placed.SpanY - 1) * 0.5f) * TileSizeUu;
            float yawRad = placed.YawDeg * (MathF.PI / 180f);
            var tileWorldUe = Matrix4x4.CreateRotationZ(yawRad) * Matrix4x4.CreateTranslation(worldX, worldY, 0f);
            string tileLabel = $"Tile_{placed.GridX}_{placed.GridY}_{placed.Descriptor.Name}";

            foreach (var piece in pieces)
            {
                MeshPreviewData? meshData = null;
                if (piece.StaticMesh != null)
                {
                    string meshKey = providerPrefix + buildMeshCacheKey(piece.StaticMesh.GetPathName(), piece.OverrideMaterials);
                    DecodedMeshCache.TryGetValue(meshKey, out meshData);
                }
                else if (piece.SkeletalMesh != null)
                {
                    string meshKey = providerPrefix + buildMeshCacheKey(piece.SkeletalMesh.GetPathName(), piece.OverrideMaterials);
                    DecodedMeshCache.TryGetValue(meshKey, out meshData);
                }

                if (meshData == null || meshData.Lods.Count == 0)
                    continue;

                var compWorldUe = piece.LocalMatrixUe * tileWorldUe;
                var compWorldGl = MeshPreviewData.UnrealToOpenGlBasis * compWorldUe * MeshPreviewData.UnrealToOpenGlBasis;

                List<Matrix4x4>? instGl = null;
                if (piece.InstanceLocalMatricesUe is { Count: > 0 } instUeList)
                {
                    instGl = new List<Matrix4x4>(instUeList.Count);
                    foreach (var instLocal in instUeList)
                    {
                        var instWorldUe = instLocal * compWorldUe;
                        instGl.Add(MeshPreviewData.UnrealToOpenGlBasis * instWorldUe * MeshPreviewData.UnrealToOpenGlBasis);
                    }
                }

                entries.Add(new SceneMeshEntry
                {
                    Mesh = meshData,
                    CustomId = $"{mapAssetPath}#seed{seed}#{actorIdx++}",
                    CustomName = $"{tileLabel} / {piece.ComponentName}",
                    WorldMatrixOpenGl = compWorldGl,
                    InstanceMatricesOpenGl = instGl
                });
            }
        }

        var meta = new ProceduralMapMetadata
        {
            MapName = mapName,
            MapAssetPath = mapAssetPath,
            ThemeFolder = themeFolder,
            Seed = seed,
            GridWidth = width,
            GridHeight = height,
            PlacedTileCount = placements.Count,
            MeshEntryCount = entries.Count
        };

        string? warning = entries.Count == 0
            ? $"Placed {placements.Count} tiles for '{mapName}' (theme '{themeFolder}') but no renderable meshes were decoded."
            : null;

        return (entries, meta, warning);
    }

    internal static (string ThemeFolder, bool IsCalamari, string? PluginPrefix) ParseThemeFromMapPath(string mapAssetPath)
    {
        var norm = mapAssetPath.Replace('\\', '/');
        bool isCalamari = norm.Contains("/Calamari/", StringComparison.OrdinalIgnoreCase);

        string? pluginPrefix = null;
        int pluginsIdx = norm.IndexOf("/Plugins/", StringComparison.OrdinalIgnoreCase);
        int contentIdx = norm.IndexOf("/Content/", StringComparison.OrdinalIgnoreCase);
        if (pluginsIdx >= 0 && contentIdx > pluginsIdx)
        {
            pluginPrefix = norm[..(contentIdx + "/Content/".Length)];
        }

        var segments = norm.Split('/', StringSplitOptions.RemoveEmptyEntries);
        // Folder immediately preceding the .uasset filename (e.g. "01-Industrial")
        string folder = segments.Length >= 2 ? segments[^2] : string.Empty;
        if (folder.Equals("TiledMaps", StringComparison.OrdinalIgnoreCase) && pluginPrefix != null)
        {
            // Plugin realm map directly under TiledMaps/ (e.g. Realm_26Liminal)
            var realmSeg = segments.FirstOrDefault(s => s.StartsWith("Realm_", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(realmSeg))
                folder = realmSeg;
        }

        return (folder, isCalamari, pluginPrefix);
    }

    private static (GridCell[,]? Grid, int Width, int Height) ParsePaperTileMapGrid(IReadOnlyList<UObject> exports)
    {
        var mapObj = exports.FirstOrDefault(e => e.ExportType.Equals("PaperTileMap", StringComparison.OrdinalIgnoreCase));
        if (mapObj == null) return (null, 0, 0);

        int width = mapObj.GetOrDefault("MapWidth", 0);
        int height = mapObj.GetOrDefault("MapHeight", 0);

        var layers = exports.Where(e => e.ExportType.Equals("PaperTileLayer", StringComparison.OrdinalIgnoreCase)).ToList();
        if (width <= 0 || height <= 0)
        {
            foreach (var layer in layers)
            {
                width = Math.Max(width, layer.GetOrDefault("LayerWidth", 0));
                height = Math.Max(height, layer.GetOrDefault("LayerHeight", 0));
            }
        }
        if (width <= 0 || height <= 0) return (null, 0, 0);

        var grid = new GridCell[width, height];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                grid[x, y] = new GridCell { X = x, Y = y };

        foreach (var layer in layers)
        {
            string layerName = layer.TryGetValue(out FText? ln, "LayerName") ? (ln?.Text ?? string.Empty) : string.Empty;
            int lw = layer.GetOrDefault("LayerWidth", width);
            int lh = layer.GetOrDefault("LayerHeight", height);

            if (!layer.TryGetValue(out FStructFallback[]? cells, "AllocatedCells") || cells == null)
                continue;

            int count = Math.Min(cells.Length, lw * lh);
            for (int i = 0; i < count; i++)
            {
                int x = i % lw;
                int y = i / lw;
                if (x >= width || y >= height) continue;

                var cellStruct = cells[i];
                int rawPacked = cellStruct.GetOrDefault("PackedTileIndex", -1);
                bool hasTileSet = cellStruct.TryGetValue(out FPackageIndex? ts, "TileSet") && ts is { IsNull: false };
                if (!hasTileSet || rawPacked < 0) continue;

                var (tileIdx, yawDeg) = UnpackPaperTileIndex(rawPacked);
                var cell = grid[x, y];

                if (layerName.Equals("Base", StringComparison.OrdinalIgnoreCase))
                {
                    cell.TileType = MapBaseTileIndex(tileIdx);
                }
                else if (layerName.Equals("Paths", StringComparison.OrdinalIgnoreCase))
                {
                    cell.PathType = MapPathTileIndex(tileIdx);
                    cell.PathYawDeg = yawDeg;
                }
                else if (layerName.Equals("Types", StringComparison.OrdinalIgnoreCase))
                {
                    cell.Density = MapDensityTileIndex(tileIdx);
                }
                else if (layerName.Equals("Numbers", StringComparison.OrdinalIgnoreCase))
                {
                    cell.Number = tileIdx + 1;
                }
            }
        }

        return (grid, width, height);
    }

    /// <summary>
    /// Decodes Unreal FPaperTileInfo.PackedTileIndex (29-bit index + FlipH/FlipV/FlipD rotation flags).
    /// </summary>
    public static (int TileIndex, float YawDeg) UnpackPaperTileIndex(int packedTileIndex)
    {
        uint u = unchecked((uint)packedTileIndex);
        int idx = (int)(u & 0x1FFFFFFFu);
        bool flipH = (u & 0x80000000u) != 0;
        bool flipV = (u & 0x40000000u) != 0;
        bool flipD = (u & 0x20000000u) != 0;

        float yaw = (flipH, flipV, flipD) switch
        {
            (false, false, false) => 0f,
            (true, false, true) => 90f,
            (true, true, false) => 180f,
            (false, true, true) => 270f,
            (false, false, true) => 90f,
            (true, true, true) => 270f,
            (true, false, false) => 180f,
            (false, true, false) => 180f
        };

        return (idx, yaw);
    }

    public static string MapBaseTileIndex(int idx) => idx switch
    {
        0 => "Blocker",
        1 => "Empty",
        2 => "Forest",
        3 => "Building",
        4 => "Maze",
        5 => "Landmark",
        6 => "Signature",
        _ => "None"
    };

    public static string MapPathTileIndex(int idx) => idx switch
    {
        0 => "Straight",
        1 => "DeadEnd",
        2 => "Corner",
        3 => "Crossroads",
        4 => "TJunction",
        5 => "Straight",
        6 => "None",
        7 => "Crossroads",
        _ => "None"
    };

    public static string MapDensityTileIndex(int idx) => idx switch
    {
        0 => "Light",
        1 => "Moderate",
        2 => "Heavy",
        _ => "Unspecified"
    };

    private static List<TileDescriptor> GetOrBuildThemeTilePool(
        IFileProvider provider,
        IReadOnlyList<VirtualFileItem> allFiles,
        string themeFolder,
        bool isCalamari,
        string? pluginPrefix,
        CancellationToken ct)
    {
        string cacheKey = $"{provider.GetHashCode()}|{themeFolder}|{pluginPrefix}|{isCalamari}";
        if (TilePoolCache.TryGetValue(cacheKey, out var cached))
            return cached;

        var candidateFiles = new List<(VirtualFileItem File, bool IsCommon)>();

        // 1. Primary theme folder under Content/Blueprints/Tiles/<themeFolder>/
        string themeNeedle = $"/Blueprints/Tiles/{themeFolder}/";
        foreach (var f in allFiles)
        {
            if (!f.Extension.Equals(".uasset", StringComparison.OrdinalIgnoreCase)) continue;
            if (!f.Name.StartsWith("BP_TL_", StringComparison.OrdinalIgnoreCase)) continue;

            if (f.Path.Contains(themeNeedle, StringComparison.OrdinalIgnoreCase))
            {
                candidateFiles.Add((f, false));
            }
            else if (pluginPrefix != null &&
                     f.Path.StartsWith(pluginPrefix, StringComparison.OrdinalIgnoreCase) &&
                     f.Path.Contains("/Blueprints/Tiles/", StringComparison.OrdinalIgnoreCase))
            {
                candidateFiles.Add((f, false));
            }
            else if (f.Path.Contains("/Blueprints/Tiles/00-Common/", StringComparison.OrdinalIgnoreCase))
            {
                candidateFiles.Add((f, true));
            }
        }

        // If theme folder didn't match directly (e.g. a sub-theme or different casing), try prefix match on theme number (e.g. "01-")
        if (!candidateFiles.Any(c => !c.IsCommon) && themeFolder.Length >= 3 && char.IsDigit(themeFolder[0]))
        {
            var dashIdx = themeFolder.IndexOf('-');
            if (dashIdx > 0)
            {
                string numPrefix = $"/Blueprints/Tiles/{themeFolder[..(dashIdx + 1)]}";
                foreach (var f in allFiles)
                {
                    if (!f.Extension.Equals(".uasset", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!f.Name.StartsWith("BP_TL_", StringComparison.OrdinalIgnoreCase)) continue;
                    if (f.Path.Contains(numPrefix, StringComparison.OrdinalIgnoreCase))
                        candidateFiles.Add((f, false));
                }
            }
        }

        var descriptorsBag = new ConcurrentBag<TileDescriptor>();
        var parallelOpts = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 12),
            CancellationToken = ct
        };

        Parallel.ForEach(candidateFiles, parallelOpts, item =>
        {
            var (file, isCommon) = item;
            try
            {
                var pkg = provider.LoadPackage(file.Path);
                var exports = pkg.GetExports();
                var baseName = System.IO.Path.GetFileNameWithoutExtension(file.Name);
                var cdoName = baseName + "_C";
                var cdo = exports.FirstOrDefault(e => e.ExportType.Equals(cdoName, StringComparison.OrdinalIgnoreCase))
                          ?? exports.FirstOrDefault(e => e.Name.StartsWith("Default__", StringComparison.OrdinalIgnoreCase));

                if (cdo == null) return;

                string tileType = NormalizeEnumShort(cdo.GetOrDefault<object?>("Type", null)?.ToString(), "None");
                string pathType = NormalizeEnumShort(cdo.GetOrDefault<object?>("Path", null)?.ToString(), "None");
                string density = NormalizeEnumShort(cdo.GetOrDefault<object?>("Density", null)?.ToString(), "Unspecified");
                int number = cdo.GetOrDefault("Number", 0);
                int maxCount = cdo.GetOrDefault("MaximumCount", 999);
                if (maxCount <= 0) maxCount = 999;

                int dimX = 1, dimY = 1;
                if (cdo.TryGetValue(out FVector2D dim, "Dimension"))
                {
                    dimX = Math.Max(1, (int)MathF.Round(dim.X));
                    dimY = Math.Max(1, (int)MathF.Round(dim.Y));
                }

                // Fallback inference from filename if CDO didn't override Dimension (e.g. 32x32)
                if (dimX == 1 && dimY == 1)
                {
                    if (baseName.Contains("32x32", StringComparison.OrdinalIgnoreCase)) { dimX = 2; dimY = 2; }
                    else if (baseName.Contains("32x16", StringComparison.OrdinalIgnoreCase)) { dimX = 2; dimY = 1; }
                    else if (baseName.Contains("16x32", StringComparison.OrdinalIgnoreCase)) { dimX = 1; dimY = 2; }
                }

                descriptorsBag.Add(new TileDescriptor
                {
                    PackagePath = file.Path,
                    Name = baseName,
                    TileType = tileType,
                    PathType = pathType,
                    Density = density,
                    Number = number,
                    DimX = dimX,
                    DimY = dimY,
                    MaximumCount = maxCount,
                    IsCalm = baseName.EndsWith("_Calm", StringComparison.OrdinalIgnoreCase),
                    IsCommon = isCommon
                });
            }
            catch
            {
                // Skip unreadable/corrupt tile blueprints gracefully
            }
        });

        // Sort deterministically by PackagePath so Random(seed) produces identical layouts regardless of thread order
        var descriptors = descriptorsBag.OrderBy(d => d.PackagePath, StringComparer.OrdinalIgnoreCase).ToList();
        TilePoolCache[cacheKey] = descriptors;
        return descriptors;
    }

    private static string NormalizeEnumShort(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        int sep = raw.LastIndexOf("::", StringComparison.Ordinal);
        return sep >= 0 ? raw[(sep + 2)..] : raw;
    }

    private static List<PlacedTile> GeneratePlacementPlan(
        GridCell[,] grid,
        int width,
        int height,
        List<TileDescriptor> allPool,
        bool isCalamari,
        int seed)
    {
        var rng = new Random(seed);
        var placed = new List<PlacedTile>();
        var usageCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        // Prefer theme-native & mode-appropriate (_Calm for Calamari, non-_Calm for standard maps)
        var themePool = allPool.Where(t => !t.IsCommon && t.IsCalm == isCalamari).ToList();
        if (themePool.Count == 0)
            themePool = allPool.Where(t => !t.IsCommon).ToList();
        var fallbackPool = allPool.Where(t => t.IsCommon && t.IsCalm == isCalamari).ToList();

        // Pass 1: Place multi-cell tiles (e.g. 2x2 Main Buildings like CoalTower / Foundry / Mine)
        var multiCellDescriptors = themePool.Where(t => t.DimX > 1 || t.DimY > 1)
            .OrderByDescending(t => t.DimX * t.DimY)
            .ToList();

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                var cell = grid[x, y];
                if (cell.Occupied || cell.TileType is "None" or "Empty") continue;
                if (cell.TileType is not ("Building" or "Landmark" or "Maze" or "Signature")) continue;

                // Measure contiguous block of identical (TileType, Number)
                int maxW = 1;
                while (x + maxW < width &&
                       !grid[x + maxW, y].Occupied &&
                       grid[x + maxW, y].TileType == cell.TileType &&
                       grid[x + maxW, y].Number == cell.Number)
                {
                    maxW++;
                }

                int maxH = 1;
                while (y + maxH < height)
                {
                    bool rowOk = true;
                    for (int dx = 0; dx < maxW; dx++)
                    {
                        var c2 = grid[x + dx, y + maxH];
                        if (c2.Occupied || c2.TileType != cell.TileType || c2.Number != cell.Number)
                        {
                            rowOk = false;
                            break;
                        }
                    }
                    if (!rowOk) break;
                    maxH++;
                }

                if (maxW <= 1 && maxH <= 1) continue;

                var match = multiCellDescriptors.Where(t =>
                    t.TileType.Equals(cell.TileType, StringComparison.OrdinalIgnoreCase) &&
                    ((t.DimX == maxW && t.DimY == maxH) || (t.DimX == maxH && t.DimY == maxW)) &&
                    (cell.Number == 0 || t.Number == cell.Number) &&
                    usageCounts.GetValueOrDefault(t.PackagePath) < t.MaximumCount).ToList();

                if (match.Count == 0)
                {
                    match = multiCellDescriptors.Where(t =>
                        t.TileType.Equals(cell.TileType, StringComparison.OrdinalIgnoreCase) &&
                        ((t.DimX == maxW && t.DimY == maxH) || (t.DimX == maxH && t.DimY == maxW)) &&
                        usageCounts.GetValueOrDefault(t.PackagePath) < t.MaximumCount).ToList();
                }

                if (match.Count == 0) continue;

                var chosen = match[rng.Next(match.Count)];
                bool rotated90 = chosen.DimX != maxW && chosen.DimY == maxW;
                float yaw = cell.PathYawDeg ?? (rotated90 ? 90f : 0f);

                for (int dy = 0; dy < maxH; dy++)
                    for (int dx = 0; dx < maxW; dx++)
                        grid[x + dx, y + dy].Occupied = true;

                usageCounts[chosen.PackagePath] = usageCounts.GetValueOrDefault(chosen.PackagePath) + 1;
                placed.Add(new PlacedTile
                {
                    GridX = x,
                    GridY = y,
                    SpanX = maxW,
                    SpanY = maxH,
                    YawDeg = yaw,
                    Descriptor = chosen
                });
            }
        }

        // Pass 2: Place all remaining 1x1 tiles
        var singleThemePool = themePool.Where(t => t.DimX == 1 && t.DimY == 1).ToList();
        var singleFallbackPool = fallbackPool.Where(t => t.DimX == 1 && t.DimY == 1).ToList();

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                var cell = grid[x, y];
                if (cell.Occupied || cell.TileType is "None" or "Empty") continue;

                string effectivePath = cell.PathType;
                float yaw = cell.PathYawDeg ?? 0f;

                // Auto-orient outer Blocker borders when Paths layer left the cell blank
                if (cell.TileType.Equals("Blocker", StringComparison.OrdinalIgnoreCase) &&
                    effectivePath.Equals("None", StringComparison.OrdinalIgnoreCase))
                {
                    var (inferredPath, inferredYaw) = InferBorderOrientation(grid, width, height, x, y);
                    effectivePath = inferredPath;
                    yaw = inferredYaw;
                }
                else if (cell.PathYawDeg == null && cell.TileType is "Forest" or "Maze" or "Signature")
                {
                    yaw = rng.Next(4) * 90f;
                }

                var chosen = PickTileForCell(singleThemePool, cell.TileType, effectivePath, cell.Density, cell.Number, usageCounts, rng)
                          ?? PickTileForCell(singleFallbackPool, cell.TileType, effectivePath, cell.Density, cell.Number, usageCounts, rng);

                if (chosen == null) continue;

                cell.Occupied = true;
                usageCounts[chosen.PackagePath] = usageCounts.GetValueOrDefault(chosen.PackagePath) + 1;
                placed.Add(new PlacedTile
                {
                    GridX = x,
                    GridY = y,
                    SpanX = 1,
                    SpanY = 1,
                    YawDeg = yaw,
                    Descriptor = chosen
                });
            }
        }

        return placed;
    }

    private static (string PathType, float YawDeg) InferBorderOrientation(GridCell[,] grid, int width, int height, int x, int y)
    {
        bool IsPlayable(int cx, int cy)
        {
            if (cx < 0 || cy < 0 || cx >= width || cy >= height) return false;
            var tt = grid[cx, cy].TileType;
            return tt is not ("None" or "Empty" or "Blocker");
        }

        bool up = IsPlayable(x, y - 1);
        bool down = IsPlayable(x, y + 1);
        bool left = IsPlayable(x - 1, y);
        bool right = IsPlayable(x + 1, y);

        if (down && !up && !left && !right) return ("TJunction", 0f);
        if (up && !down && !left && !right) return ("TJunction", 180f);
        if (right && !left && !up && !down) return ("TJunction", 270f);
        if (left && !right && !up && !down) return ("TJunction", 90f);

        // Corner border tile
        if (right && down) return ("Corner", 0f);
        if (left && down) return ("Corner", 90f);
        if (left && up) return ("Corner", 180f);
        if (right && up) return ("Corner", 270f);

        // Outer corner touching diagonally
        if (IsPlayable(x + 1, y + 1)) return ("Corner", 0f);
        if (IsPlayable(x - 1, y + 1)) return ("Corner", 90f);
        if (IsPlayable(x - 1, y - 1)) return ("Corner", 180f);
        if (IsPlayable(x + 1, y - 1)) return ("Corner", 270f);

        return ("TJunction", 0f);
    }

    private static TileDescriptor? PickTileForCell(
        List<TileDescriptor> pool,
        string tileType,
        string pathType,
        string density,
        int number,
        Dictionary<string, int> usageCounts,
        Random rng)
    {
        if (pool.Count == 0) return null;

        bool UnderLimit(TileDescriptor t) => usageCounts.GetValueOrDefault(t.PackagePath) < t.MaximumCount;
        bool MatchType(TileDescriptor t) => t.TileType.Equals(tileType, StringComparison.OrdinalIgnoreCase);
        bool MatchPath(TileDescriptor t) => t.PathType.Equals(pathType, StringComparison.OrdinalIgnoreCase);
        bool MatchDensity(TileDescriptor t) =>
            density.Equals("Unspecified", StringComparison.OrdinalIgnoreCase) ||
            t.Density.Equals(density, StringComparison.OrdinalIgnoreCase);
        bool MatchNumber(TileDescriptor t) => number == 0 || t.Number == number || t.Number == 0;

        List<TileDescriptor> candidates;

        // Tier 1: Exact (Type, Path, Density, Number) under limit
        candidates = pool.Where(t => UnderLimit(t) && MatchType(t) && MatchPath(t) && MatchDensity(t) && MatchNumber(t)).ToList();
        if (candidates.Count > 0) return candidates[rng.Next(candidates.Count)];

        // Tier 2: Exact (Type, Path, Number) ignoring Density
        candidates = pool.Where(t => UnderLimit(t) && MatchType(t) && MatchPath(t) && MatchNumber(t)).ToList();
        if (candidates.Count > 0) return candidates[rng.Next(candidates.Count)];

        // Tier 3: Exact (Type, Path) ignoring Number & Density
        candidates = pool.Where(t => UnderLimit(t) && MatchType(t) && MatchPath(t)).ToList();
        if (candidates.Count > 0) return candidates[rng.Next(candidates.Count)];

        // Tier 4: Exact (Type, Number) ignoring Path
        candidates = pool.Where(t => UnderLimit(t) && MatchType(t) && MatchNumber(t)).ToList();
        if (candidates.Count > 0) return candidates[rng.Next(candidates.Count)];

        // Tier 5: Exact (Type) ignoring limit if necessary
        candidates = pool.Where(t => UnderLimit(t) && MatchType(t)).ToList();
        if (candidates.Count > 0) return candidates[rng.Next(candidates.Count)];

        candidates = pool.Where(MatchType).ToList();
        return candidates.Count > 0 ? candidates[rng.Next(candidates.Count)] : null;
    }

    private static List<BlueprintMeshPiece> ExtractBlueprintMeshPieces(
        IFileProvider provider,
        string packagePath,
        Func<UStaticMeshComponent, FPackageIndex?[]?> extractOverrideMaterials,
        int depth,
        CancellationToken ct)
    {
        var result = new List<BlueprintMeshPiece>();
        if (depth > 4) return result;

        try
        {
            var pkg = provider.LoadPackage(packagePath);
            var exports = pkg.GetExports().ToList();
            CollectScsPiecesFromExports(provider, exports, Matrix4x4.Identity, extractOverrideMaterials, depth, result, ct);
        }
        catch
        {
            // Skip unreadable blueprint gracefully
        }

        return result;
    }

    private static void CollectScsPiecesFromExports(
        IFileProvider provider,
        IReadOnlyList<UObject> exports,
        Matrix4x4 parentWorldUe,
        Func<UStaticMeshComponent, FPackageIndex?[]?> extractOverrideMaterials,
        int depth,
        List<BlueprintMeshPiece> output,
        CancellationToken ct)
    {
        // Build SCS_Node hierarchy from SimpleConstructionScript
        var scs = exports.FirstOrDefault(e => e.ExportType.Equals("SimpleConstructionScript", StringComparison.OrdinalIgnoreCase));
        var visitedComponents = new HashSet<UObject>();

        if (scs != null && scs.TryGetValue(out FPackageIndex[]? rootNodes, "RootNodes") && rootNodes != null)
        {
            foreach (var rootRef in rootNodes)
            {
                ct.ThrowIfCancellationRequested();
                if (rootRef.TryLoad(out var nodeObj) && nodeObj != null)
                {
                    WalkScsNode(provider, nodeObj, parentWorldUe, visitedComponents, extractOverrideMaterials, depth, output, ct);
                }
            }
        }

        // Fallback: any standalone StaticMeshComponent / ChildActorComponent not referenced by SCS_Node
        foreach (var exp in exports)
        {
            ct.ThrowIfCancellationRequested();
            if (visitedComponents.Contains(exp)) continue;

            if (exp is UStaticMeshComponent smComp)
            {
                TryEmitStaticMeshComponent(smComp, parentWorldUe, extractOverrideMaterials, output);
            }
            else if (exp is USkeletalMeshComponent skComp)
            {
                TryEmitSkeletalMeshComponent(skComp, parentWorldUe, output);
            }
        }
    }

    private static void WalkScsNode(
        IFileProvider provider,
        UObject scsNode,
        Matrix4x4 parentWorldUe,
        HashSet<UObject> visitedComponents,
        Func<UStaticMeshComponent, FPackageIndex?[]?> extractOverrideMaterials,
        int depth,
        List<BlueprintMeshPiece> output,
        CancellationToken ct)
    {
        var currentWorldUe = parentWorldUe;

        if (scsNode.TryGetValue(out FPackageIndex? tmplRef, "ComponentTemplate") &&
            tmplRef is { IsNull: false } &&
            tmplRef.TryLoad(out var compObj) &&
            compObj != null)
        {
            visitedComponents.Add(compObj);
            var localUe = ReadComponentRelativeMatrixUe(compObj);
            currentWorldUe = localUe * parentWorldUe;

            if (compObj is UStaticMeshComponent smComp)
            {
                TryEmitStaticMeshComponent(smComp, currentWorldUe, extractOverrideMaterials, output);
            }
            else if (compObj is USkeletalMeshComponent skComp)
            {
                TryEmitSkeletalMeshComponent(skComp, currentWorldUe, output);
            }
            else if (compObj.ExportType.Equals("ChildActorComponent", StringComparison.OrdinalIgnoreCase) && depth < 4)
            {
                if (compObj.TryGetValue(out FPackageIndex? childClassRef, "ChildActorClass") &&
                    childClassRef is { IsNull: false })
                {
                    var childPath = ResolveBlueprintPackagePath(childClassRef);
                    if (!string.IsNullOrEmpty(childPath))
                    {
                        var childPieces = ExtractBlueprintMeshPieces(provider, childPath, extractOverrideMaterials, depth + 1, ct);
                        foreach (var cp in childPieces)
                        {
                            output.Add(new BlueprintMeshPiece
                            {
                                ComponentName = $"{CleanComponentName(compObj.Name)}/{cp.ComponentName}",
                                StaticMesh = cp.StaticMesh,
                                SkeletalMesh = cp.SkeletalMesh,
                                OverrideMaterials = cp.OverrideMaterials,
                                LocalMatrixUe = cp.LocalMatrixUe * currentWorldUe,
                                InstanceLocalMatricesUe = cp.InstanceLocalMatricesUe
                            });
                        }
                    }
                }
            }
        }

        if (scsNode.TryGetValue(out FPackageIndex[]? childNodes, "ChildNodes") && childNodes != null)
        {
            foreach (var childRef in childNodes)
            {
                ct.ThrowIfCancellationRequested();
                if (childRef is { IsNull: false } && childRef.TryLoad(out var childNodeObj) && childNodeObj != null)
                {
                    WalkScsNode(provider, childNodeObj, currentWorldUe, visitedComponents, extractOverrideMaterials, depth, output, ct);
                }
            }
        }
    }

    private static void TryEmitStaticMeshComponent(
        UStaticMeshComponent smComp,
        Matrix4x4 worldUe,
        Func<UStaticMeshComponent, FPackageIndex?[]?> extractOverrideMaterials,
        List<BlueprintMeshPiece> output)
    {
        if (!smComp.GetOrDefault("bVisible", true) ||
            smComp.GetOrDefault("bHiddenInGame", false) ||
            smComp.GetOrDefault("bIsEditorOnly", false))
            return;

        UStaticMesh? smAsset = null;
        try
        {
            smAsset = smComp.GetStaticMesh().Load<UStaticMesh>();
        }
        catch
        {
            if (smComp.TryGetValue(out FPackageIndex? smRef, "StaticMesh") && smRef is { IsNull: false } && smRef.TryLoad<UStaticMesh>(out var loadedSm))
                smAsset = loadedSm;
        }

        if (smAsset == null) return;

        // Skip invisible collision/blocker helper meshes
        var smName = smAsset.Name;
        if (smName.Contains("Collision", StringComparison.OrdinalIgnoreCase) ||
            smName.Contains("BlockerVolume", StringComparison.OrdinalIgnoreCase) ||
            smName.Contains("NavModifier", StringComparison.OrdinalIgnoreCase))
            return;

        List<Matrix4x4>? instMatrices = null;
        if (smComp is UInstancedStaticMeshComponent ism && ism.PerInstanceSMData is { Length: > 0 } instData)
        {
            instMatrices = new List<Matrix4x4>(instData.Length);
            foreach (var inst in instData)
            {
                var t = inst.TransformData;
                var pos = new Vector3(t.Translation.X, t.Translation.Y, t.Translation.Z);
                var rot = new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W);
                rot = rot.LengthSquared() < 1e-8f ? Quaternion.Identity : Quaternion.Normalize(rot);
                var scl = new Vector3(t.Scale3D.X, t.Scale3D.Y, t.Scale3D.Z);
                if (scl.LengthSquared() < 1e-8f) scl = Vector3.One;
                instMatrices.Add(Matrix4x4.CreateScale(scl) * Matrix4x4.CreateFromQuaternion(rot) * Matrix4x4.CreateTranslation(pos));
            }
        }

        output.Add(new BlueprintMeshPiece
        {
            ComponentName = CleanComponentName(smComp.Name),
            StaticMesh = smAsset,
            OverrideMaterials = extractOverrideMaterials(smComp),
            LocalMatrixUe = worldUe,
            InstanceLocalMatricesUe = instMatrices
        });
    }

    private static void TryEmitSkeletalMeshComponent(
        USkeletalMeshComponent skComp,
        Matrix4x4 worldUe,
        List<BlueprintMeshPiece> output)
    {
        if (!skComp.GetOrDefault("bVisible", true) ||
            skComp.GetOrDefault("bHiddenInGame", false) ||
            skComp.GetOrDefault("bIsEditorOnly", false))
            return;

        USkeletalMesh? skAsset = null;
        try
        {
            skAsset = skComp.GetSkeletalMesh().Load<USkeletalMesh>();
        }
        catch
        {
            if (skComp.TryGetValue(out FPackageIndex? skRef, "SkeletalMesh") && skRef is { IsNull: false } && skRef.TryLoad<USkeletalMesh>(out var loadedSk))
                skAsset = loadedSk;
        }

        if (skAsset == null) return;

        output.Add(new BlueprintMeshPiece
        {
            ComponentName = CleanComponentName(skComp.Name),
            SkeletalMesh = skAsset,
            LocalMatrixUe = worldUe
        });
    }

    private static Matrix4x4 ReadComponentRelativeMatrixUe(UObject comp)
    {
        var loc = comp.GetOrDefault("RelativeLocation", FVector.ZeroVector);
        var rot = comp.GetOrDefault("RelativeRotation", FRotator.ZeroRotator);
        var scl = comp.GetOrDefault("RelativeScale3D", FVector.OneVector);

        var s = new Vector3(scl.X, scl.Y, scl.Z);
        if (s.LengthSquared() < 1e-8f) s = Vector3.One;

        var q = rot.Quaternion();
        var nq = new Quaternion(q.X, q.Y, q.Z, q.W);
        nq = nq.LengthSquared() < 1e-8f ? Quaternion.Identity : Quaternion.Normalize(nq);

        var t = new Vector3(loc.X, loc.Y, loc.Z);
        return Matrix4x4.CreateScale(s) * Matrix4x4.CreateFromQuaternion(nq) * Matrix4x4.CreateTranslation(t);
    }

    private static string? ResolveBlueprintPackagePath(FPackageIndex classRef)
    {
        try
        {
            if (classRef.TryLoad(out var loaded) && loaded?.Owner != null)
                return loaded.Owner.Name;
        }
        catch { }

        try
        {
            var resolved = classRef.ResolvedObject;
            var outer = resolved?.Outer;
            if (outer != null)
                return outer.Name.Text;
        }
        catch { }

        return null;
    }

    private static string CleanComponentName(string name)
    {
        const string suffix = "_GEN_VARIABLE";
        return name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
            ? name[..^suffix.Length]
            : name;
    }
}
