using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using CUE4Parse.FileProvider;
using CUE4Parse.GameTypes.DBD.Assets.Exports.Components;
using CUE4Parse.GameTypes.DBD.Objects.ProceduralMaps.Blueprints;
using CUE4Parse.GameTypes.DBD.Objects.ProceduralMaps.Layout;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Objects;
using CUE4Parse.UE4.Assets.Exports.Component;
using CUE4Parse.UE4.Assets.Exports.Component.SkeletalMesh;
using CUE4Parse.UE4.Assets.Exports.Component.StaticMesh;
using CUE4Parse.UE4.Assets.Exports.Engine;
using CUE4Parse.UE4.Assets.Exports.Paper2D;
using CUE4Parse.UE4.Assets.Exports.SkeletalMesh;
using CUE4Parse.UE4.Assets.Exports.StaticMesh;
using CUE4Parse.UE4.Objects.Core.i18N;
using CUE4Parse.UE4.Objects.Core.Math;
using CUE4Parse.UE4.Objects.Core.Misc;
using CUE4Parse.UE4.Objects.Engine;
using CUE4Parse.UE4.Objects.UObject;
using PakForge.Views.Models;

namespace PakForge.Services;

/// <summary>
/// Official Dead by Daylight procedural UPaperTileMap assembler powered by CUE4Parse's
/// FProceduralLevelLayout engine (matching FModel/Snooper seed layout, tiles, quadrants,
/// basement, gameplay actors, spawner activation, component variations, and event filtering),
/// with full Blueprint inheritance (SuperStruct, native CDO components, InheritableComponentHandler,
/// ParentComponentOrVariableName), parallel mesh/texture decoding, and shared caching.
/// </summary>
public static class DbdProceduralMapService
{
    public const float TileSizeUu = 1600f;
    private const int MaxChildActorDepth = 6;

    private sealed record MapPlacement(
        string Name,
        UBlueprintGeneratedClass Blueprint,
        FTransform Transform,
        IReadOnlyDictionary<string, bool>? SpawnerActivation = null,
        IReadOnlyDictionary<string, UBlueprintGeneratedClass>? ComponentVariations = null);

    private sealed class BlueprintMeshPiece
    {
        public required string ComponentName { get; init; }
        public UStaticMesh? StaticMesh { get; init; }
        public USkeletalMesh? SkeletalMesh { get; init; }
        public FPackageIndex?[]? OverrideMaterials { get; init; }
        public required Matrix4x4 LocalMatrixUe { get; init; }
        public List<Matrix4x4>? InstanceLocalMatricesUe { get; init; }
    }

    private sealed class CompNode
    {
        public required string Name { get; set; }
        public required UObject Template { get; init; }
        public CompNode? Parent { get; set; }
        public Matrix4x4 LocalMatrixUe { get; set; } = Matrix4x4.Identity;
        public bool IsScene { get; init; }
        public UBlueprintGeneratedClass? SpawnedChildBlueprint { get; set; }
        private Matrix4x4? _cachedWorldUe;

        public Matrix4x4 GetWorldMatrixUe()
        {
            if (_cachedWorldUe.HasValue) return _cachedWorldUe.Value;
            var world = Parent != null ? LocalMatrixUe * Parent.GetWorldMatrixUe() : LocalMatrixUe;
            _cachedWorldUe = world;
            return world;
        }
    }

    // Per-provider caches so Regenerate / Randomize is fast and reuses decoded meshes/textures
    private static readonly ConcurrentDictionary<string, FProceduralLevelLayout> LayoutCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, List<BlueprintMeshPiece>> BlueprintPieceCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, MeshPreviewData?> DecodedMeshCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, MeshTextureMap?> SharedTextureCache = new(StringComparer.OrdinalIgnoreCase);

    public static void ClearCache()
    {
        LayoutCache.Clear();
        BlueprintPieceCache.Clear();
        DecodedMeshCache.Clear();
        SharedTextureCache.Clear();
    }

    /// <summary>
    /// Detects whether a loaded package's exports represent a DBD procedural UPaperTileMap.
    /// </summary>
    public static bool IsDbdProceduralTileMap(IReadOnlyList<UObject> exports, string assetPath)
    {
        var tileMap = exports.OfType<UPaperTileMap>().FirstOrDefault();
        if (tileMap == null) return false;

        foreach (var exp in exports)
        {
            if (exp is UPaperTileLayer && exp.TryGetValue(out FText? layerName, "LayerName"))
            {
                var ln = layerName?.Text ?? string.Empty;
                if (ln.Equals("Base", StringComparison.OrdinalIgnoreCase) ||
                    ln.Equals("Paths", StringComparison.OrdinalIgnoreCase) ||
                    ln.Equals("Types", StringComparison.OrdinalIgnoreCase) ||
                    ln.Equals("Numbers", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return assetPath.Contains("ProceduralLevelGeneration", StringComparison.OrdinalIgnoreCase);
    }

    public static (List<SceneMeshEntry> Entries, List<SceneLightData> Lights, ProceduralMapMetadata Metadata, string? Warning) BuildProceduralMap(
        IFileProvider provider,
        IReadOnlyList<VirtualFileItem> allFiles,
        IReadOnlyList<UObject> mapExports,
        string mapAssetPath,
        int seed,
        Func<UStaticMesh, string, IDictionary<string, MeshTextureMap?>, FPackageIndex?[]?, MeshPreviewData?> decodeStaticMesh,
        Func<USkeletalMesh, string, IDictionary<string, MeshTextureMap?>, FPackageIndex?[]?, MeshPreviewData?> decodeSkeletalMesh,
        Func<UObject, FPackageIndex?[]?> extractOverrideMaterials,
        Func<string, FPackageIndex?[]?, string> buildMeshCacheKey,
        CancellationToken ct,
        Action<string>? onProgress = null)
    {
        var mapName = System.IO.Path.GetFileNameWithoutExtension(mapAssetPath);
        var (themeFolder, _, _) = ParseThemeFromMapPath(mapAssetPath);
        var tileMap = mapExports.OfType<UPaperTileMap>().FirstOrDefault();
        if (tileMap == null)
        {
            return ([], [], new ProceduralMapMetadata
            {
                MapName = mapName,
                MapAssetPath = mapAssetPath,
                ThemeFolder = themeFolder,
                Seed = seed
            }, "No UPaperTileMap export found.");
        }

        string providerPrefix = $"{provider.GetHashCode()}|";
        string layoutKey = providerPrefix + mapAssetPath;

        onProgress?.Invoke($"Generating '{mapName}' layout (Seed {seed})...");
        FProceduralLevelLayout layout;
        try
        {
            if (LayoutCache.TryGetValue(layoutKey, out var cachedLayout))
            {
                layout = cachedLayout.Seed == seed
                    ? cachedLayout
                    : cachedLayout.Regenerate(seed, ct);
            }
            else
            {
                layout = new FProceduralLevelLayout(tileMap, seed, ct);
            }
            LayoutCache[layoutKey] = layout;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ([], [], new ProceduralMapMetadata
            {
                MapName = mapName,
                MapAssetPath = mapAssetPath,
                ThemeFolder = themeFolder,
                Seed = seed
            }, $"DBD layout generation failed: {ex.Message}");
        }

        // Collect all placements from FProceduralLevelLayout (tiles + quadrants + basement + gameplay actors)
        var placements = new List<MapPlacement>(layout.Placements.Count + layout.Quadrants.Count + layout.BasementActors.Count + layout.GameplayActors.Count);
        foreach (var tile in layout.Placements)
        {
            placements.Add(new MapPlacement(
                $"Tile_{tile.X}_{tile.Y}_{tile.Tile.Blueprint.Name}",
                tile.Tile.Blueprint,
                tile.Transform(layout.TileSize, layout.Width, layout.Height),
                tile.SpawnerActivation,
                tile.ComponentVariations));
        }
        foreach (var actor in layout.Quadrants.Concat(layout.BasementActors).Concat(layout.GameplayActors))
        {
            placements.Add(new MapPlacement(
                actor.Name,
                actor.Blueprint,
                actor.Transform,
                actor.SpawnerActivation));
        }

        // Spawn 7 generators on InteractableSpawn01 TileSpawnPoints if CUE4Parse's GameplayActors didn't include them yet
        TryAddGeneratorPlacements(provider, layout, placements, seed);

        var parallelOpts = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount, 2, 12),
            CancellationToken = ct
        };

        // Phase 1: Extract full Blueprint inheritance + SCS pieces for every placement in parallel
        var placementPieces = new List<BlueprintMeshPiece>[placements.Count];
        int extractedCount = 0;
        onProgress?.Invoke($"Extracting {placements.Count} procedural actors for {mapName} (Seed {seed})...");

        Parallel.For(0, placements.Count, parallelOpts, i =>
        {
            var p = placements[i];
            placementPieces[i] = ExtractBlueprintActorPieces(
                providerPrefix,
                p.Blueprint,
                p.SpawnerActivation,
                p.ComponentVariations,
                extractOverrideMaterials,
                ancestry: [],
                depth: 0,
                ct);
            int done = Interlocked.Increment(ref extractedCount);
            if (done % 10 == 0 || done == placements.Count)
                onProgress?.Invoke($"Extracting procedural actors ({done}/{placements.Count}) for {mapName}...");
        });

        // Phase 2: Collect all unique StaticMesh/SkeletalMesh decode jobs and decode in parallel
        var pendingStatic = new Dictionary<string, (string RawKey, UStaticMesh Mesh, FPackageIndex?[]? Overrides)>(StringComparer.OrdinalIgnoreCase);
        var pendingSkeletal = new Dictionary<string, (string RawKey, USkeletalMesh Mesh, FPackageIndex?[]? Overrides)>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < placementPieces.Length; i++)
        {
            var pieces = placementPieces[i];
            if (pieces == null) continue;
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

        // Phase 3: Assemble SceneMeshEntry list from cached decoded meshes
        var entries = new List<SceneMeshEntry>(placements.Count * 16);
        int actorIdx = 0;

        for (int i = 0; i < placements.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var pieces = placementPieces[i];
            if (pieces == null || pieces.Count == 0) continue;

            var placement = placements[i];
            var placementWorldUe = TransformToMatrixUe(placement.Transform);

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

                var compWorldUe = piece.LocalMatrixUe * placementWorldUe;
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
                    CustomName = $"{placement.Name} / {piece.ComponentName}",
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
            Seed = layout.Seed,
            GridWidth = layout.Width,
            GridHeight = layout.Height,
            PlacedTileCount = layout.Placements.Count,
            MeshEntryCount = entries.Count
        };

        var lights = ExtractLightingBlueprintLights(layout.LightingBlueprint);

        string? warning = entries.Count == 0
            ? $"Generated '{mapName}' ({layout.Width}x{layout.Height}, {layout.Placements.Count} tiles) but no renderable meshes were decoded."
            : null;

        return (entries, lights, meta, warning);
    }

    /// <summary>
    /// Extracts the realm directional moonlight/sunlight and skylight tint from FProceduralLevelLayout.LightingBlueprint
    /// (e.g. BP_IndustrialLighting_01_C, BP_Qatar_Lighting_C, BP_FarmLighting_01_C).
    /// </summary>
    private static List<SceneLightData> ExtractLightingBlueprintLights(UBlueprintGeneratedClass? lightingBp)
    {
        var result = new List<SceneLightData>();
        if (lightingBp?.Owner == null)
            return result;

        try
        {
            UObject? shadowDirComp = null;
            UObject? fallbackDirComp = null;
            Vector3? skyColor = null;

            foreach (var exp in lightingBp.Owner.GetExports())
            {
                if (exp.ExportType.Equals("DirectionalLightComponent", StringComparison.OrdinalIgnoreCase))
                {
                    if (exp.Name.Contains("Shadow", StringComparison.OrdinalIgnoreCase))
                        shadowDirComp = exp;
                    else
                        fallbackDirComp ??= exp;
                }
                else if (exp.ExportType.Equals("SkyLightComponent", StringComparison.OrdinalIgnoreCase))
                {
                    if (exp.TryGetValue(out FColor sc, "LightColor") && (sc.R > 0 || sc.G > 0 || sc.B > 0))
                        skyColor = new Vector3(sc.R / 255f, sc.G / 255f, sc.B / 255f);
                }
            }

            var chosenDir = shadowDirComp ?? fallbackDirComp;
            if (chosenDir != null)
            {
                chosenDir.TryGetValue(out FRotator rot, "RelativeRotation");
                Vector3 dirGl = RotatorToDirectionOpenGl(rot);

                Vector3 color = Vector3.Zero;
                if (chosenDir.TryGetValue(out FColor dc, "LightColor") && (dc.R > 0 || dc.G > 0 || dc.B > 0))
                    color = new Vector3(dc.R / 255f, dc.G / 255f, dc.B / 255f);
                else if (skyColor.HasValue)
                    color = skyColor.Value;
                else
                    color = new Vector3(0.68f, 0.78f, 0.90f); // Default cool DBD moonlight

                chosenDir.TryGetValue(out float intensity, "Intensity");
                if (intensity <= 0.01f) intensity = 1.0f;

                result.Add(new SceneLightData
                {
                    Name = chosenDir.Name,
                    Kind = SceneLightKind.Directional,
                    DirectionOpenGl = dirGl,
                    Color = color,
                    Intensity = intensity
                });
            }
        }
        catch
        {
            // Non-fatal: fall back to studio lighting
        }

        return result;
    }

    private static Vector3 RotatorToDirectionOpenGl(FRotator rot)
    {
        float pitch = rot.Pitch * (MathF.PI / 180f);
        float yaw = rot.Yaw * (MathF.PI / 180f);
        float cp = MathF.Cos(pitch);
        float sp = MathF.Sin(pitch);
        float cy = MathF.Cos(yaw);
        float sy = MathF.Sin(yaw);

        // Unreal forward (+X) rotated by Pitch & Yaw, converted to OpenGL (X, Z, -Y)
        var dirGl = new Vector3(cp * cy, sp, -(cp * sy));
        return dirGl.LengthSquared() > 1e-6f ? Vector3.Normalize(dirGl) : new Vector3(-0.5f, -0.7f, -0.5f);
    }

    /// <summary>
    /// Deterministically places up to 7 generators (BP_Editor_Generator_C) on playable tiles'
    /// InteractableSpawn01 (TileSpawnPoint) sockets if FProceduralLevelLayout.GameplayActors did not already emit them.
    /// </summary>
    private static void TryAddGeneratorPlacements(
        IFileProvider provider,
        FProceduralLevelLayout layout,
        List<MapPlacement> placements,
        int seed)
    {
        if (layout.GameplayActors.Any(a => a.Blueprint.Name.Contains("Generator", StringComparison.OrdinalIgnoreCase)))
            return;

        UBlueprintGeneratedClass? genBp = null;
        try
        {
            if (provider.TryLoadPackage("DeadByDaylight/Content/Blueprints/Editor/BP_Editor_Generator.uasset", out var genPkg) && genPkg != null)
                genBp = genPkg.GetExports().OfType<UBlueprintGeneratedClass>().FirstOrDefault();
        }
        catch
        {
            return;
        }

        if (genBp == null)
            return;

        var candidates = new List<(string Name, FTransform WorldTransform, Vector3 PosUe)>();
        foreach (var tile in layout.Placements)
        {
            string bpName = tile.Tile.Blueprint.Name;
            // Skip perimeter/border/escape tiles so generators spawn on interior playable tiles
            if (bpName.Contains("_Bd_", StringComparison.OrdinalIgnoreCase) ||
                bpName.Contains("Border", StringComparison.OrdinalIgnoreCase) ||
                bpName.Contains("Escape", StringComparison.OrdinalIgnoreCase))
                continue;

            var spawnTemplate = FindInteractableSpawnPoint(tile.Tile.Blueprint);
            if (spawnTemplate == null)
                continue;

            spawnTemplate.TryGetValue(out FVector relLoc, "RelativeLocation");
            spawnTemplate.TryGetValue(out FRotator relRot, "RelativeRotation");

            var tileTf = tile.Transform(layout.TileSize, layout.Width, layout.Height);
            var localTf = new FTransform(relRot.Quaternion(), relLoc, FVector.OneVector);
            var worldTf = ComposeTransform(localTf, tileTf);
            var posUe = new Vector3(worldTf.Translation.X, worldTf.Translation.Y, worldTf.Translation.Z);
            candidates.Add(($"Tile_{tile.X}_{tile.Y}_TileSpawnPoint_Generator", worldTf, posUe));
        }

        if (candidates.Count == 0)
            return;

        // Deterministic Fisher-Yates shuffle seeded by map seed, then select up to 7 spaced >= 18m (1800 UU) apart
        var rng = new Random(seed ^ 0x47454E37);
        for (int i = candidates.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (candidates[i], candidates[j]) = (candidates[j], candidates[i]);
        }

        const int targetCount = 7;
        const float minDistSq = 1800f * 1800f;
        var chosen = new List<(string Name, FTransform WorldTransform, Vector3 PosUe)>(targetCount);

        foreach (var c in candidates)
        {
            if (chosen.Count >= targetCount) break;
            if (chosen.All(e => Vector3.DistanceSquared(e.PosUe, c.PosUe) >= minDistSq))
                chosen.Add(c);
        }

        // Fill remaining slots if the map is compact (e.g. small indoor maps)
        if (chosen.Count < targetCount)
        {
            foreach (var c in candidates)
            {
                if (chosen.Count >= targetCount) break;
                if (!chosen.Contains(c))
                    chosen.Add(c);
            }
        }

        foreach (var g in chosen)
            placements.Add(new MapPlacement(g.Name, genBp, g.WorldTransform));
    }

    private static UObject? FindInteractableSpawnPoint(UBlueprintGeneratedClass tileBp)
    {
        try
        {
            if (tileBp.TryGetValue(out FPackageIndex? ichIdx, "InheritableComponentHandler") &&
                ichIdx != null && ichIdx.TryLoad<UObject>(out var ichObj) && ichObj != null &&
                ichObj.TryGetValue(out FStructFallback[]? records, "Records") && records != null)
            {
                foreach (var rec in records)
                {
                    if (rec.TryGetValue(out FStructFallback? key, "ComponentKey") && key != null &&
                        key.TryGetValue(out FName scsVar, "SCSVariableName") &&
                        scsVar.Text.Equals("InteractableSpawn01", StringComparison.OrdinalIgnoreCase) &&
                        rec.TryGetValue(out FPackageIndex? tplIdx, "ComponentTemplate") &&
                        tplIdx != null && tplIdx.TryLoad<UObject>(out var tplObj) && tplObj != null)
                    {
                        return tplObj;
                    }
                }
            }
        }
        catch
        {
            // Ignore malformed tile ICH records
        }
        return null;
    }

    private static FTransform ComposeTransform(FTransform local, FTransform parent)
    {
        var rot = parent.Rotation * local.Rotation;
        var scaledLocal = new FVector(
            local.Translation.X * parent.Scale3D.X,
            local.Translation.Y * parent.Scale3D.Y,
            local.Translation.Z * parent.Scale3D.Z);
        var rotatedLocal = parent.Rotation.RotateVector(scaledLocal);
        var trans = parent.Translation + rotatedLocal;
        var scale = new FVector(
            local.Scale3D.X * parent.Scale3D.X,
            local.Scale3D.Y * parent.Scale3D.Y,
            local.Scale3D.Z * parent.Scale3D.Z);
        return new FTransform(rot, trans, scale);
    }

    /// <summary>
    /// Faithfully reconstructs a UBlueprintGeneratedClass component tree following Unreal Engine's
    /// class inheritance chain, native CDO subobjects, UInheritableComponentHandler overrides,
    /// USimpleConstructionScript (ParentComponentOrVariableName), FProceduralComponentReader preview
    /// transforms, ComponentVariations, and SpawnerActivation.
    /// </summary>
    private static List<BlueprintMeshPiece> ExtractBlueprintActorPieces(
        string providerPrefix,
        UBlueprintGeneratedClass blueprint,
        IReadOnlyDictionary<string, bool>? spawnerActivation,
        IReadOnlyDictionary<string, UBlueprintGeneratedClass>? componentVariations,
        Func<UObject, FPackageIndex?[]?> extractOverrideMaterials,
        HashSet<string> ancestry,
        int depth,
        CancellationToken ct)
    {
        if (depth > MaxChildActorDepth) return [];

        string bpPath = blueprint.GetPathName();
        if (ancestry.Contains(bpPath) || FActorSpawnerVisualization.IsEventAsset(bpPath))
            return [];

        bool hasOverrides = (spawnerActivation is { Count: > 0 }) || (componentVariations is { Count: > 0 });
        string cacheKey = $"{providerPrefix}d{depth}|{bpPath}";
        if (!hasOverrides && BlueprintPieceCache.TryGetValue(cacheKey, out var cached))
            return cached;

        var output = new List<BlueprintMeshPiece>();
        try
        {
            // 1. Collect inheritance chain (most-derived -> base)
            var chain = new List<UBlueprintGeneratedClass>();
            var seenChain = new HashSet<string>(StringComparer.Ordinal);
            var cur = blueprint;
            while (cur != null && seenChain.Add(cur.GetPathName()))
            {
                chain.Add(cur);
                cur = cur.SuperStruct is { IsNull: false } super && super.TryLoad<UBlueprintGeneratedClass>(out var parent)
                    ? parent
                    : null;
            }

            var components = new List<CompNode>();
            var nativeByName = new Dictionary<string, CompNode>(StringComparer.Ordinal);
            var byTemplatePtr = new Dictionary<FPackageIndex, CompNode>();
            var scsByVariable = new Dictionary<(string OwnerClass, string Variable), CompNode>();
            var scsByName = new Dictionary<string, CompNode>(StringComparer.Ordinal);
            var visitedNodes = new HashSet<FPackageIndex>();
            var overridesByGuid = new Dictionary<FGuid, FPackageIndex>();
            var overridesByKey = new Dictionary<(string OwnerClass, string Variable), FPackageIndex>();
            CompNode? rootComp = null;

            // 2. Build native CDO subobjects (most-derived wins)
            var nativeSubobjects = new Dictionary<string, FPackageIndex>(StringComparer.Ordinal);
            UObject? mostDerivedCdo = null;
            foreach (var bp in chain)
            {
                var cdoPtr = bp.ClassDefaultObject;
                if (cdoPtr is not { IsNull: false } || cdoPtr.ResolvedObject is not { ExportIndex: >= 0 } cdo) continue;
                mostDerivedCdo ??= cdoPtr.Load();

                var pkg = cdo.Package;
                for (int i = 0; i < pkg.ExportMapLength; i++)
                {
                    var ptr = new FPackageIndex(pkg, i + 1);
                    var resolved = pkg.ResolvePackageIndex(ptr);
                    if (resolved?.Outer is not { } outer || outer.ExportIndex != cdo.ExportIndex || !ReferenceEquals(outer.Package, pkg))
                        continue;
                    nativeSubobjects.TryAdd(resolved.Name.Text, ptr);
                }
            }

            var nativeCreated = new List<(CompNode Node, FPackageIndex? ParentPtr)>();
            foreach (var (name, ptr) in nativeSubobjects)
            {
                if (!ptr.TryLoad<UActorComponent>(out var actorComp) || actorComp == null) continue;
                var node = new CompNode
                {
                    Name = name,
                    Template = actorComp,
                    IsScene = actorComp is USceneComponent,
                    LocalMatrixUe = ReadComponentRelativeMatrixUe(actorComp)
                };
                var attachParent = actorComp.GetOrDefault<FPackageIndex?>("AttachParent");
                nativeCreated.Add((node, attachParent));
                nativeByName[name] = node;
                byTemplatePtr[ptr] = node;
            }

            foreach (var (node, parentPtr) in nativeCreated)
            {
                if (parentPtr is { IsNull: false } && nativeByName.TryGetValue(parentPtr.Name, out var parentNode) && !ReferenceEquals(parentNode, node))
                    node.Parent = parentNode;
            }

            if (mostDerivedCdo?.GetOrDefault<FPackageIndex?>("RootComponent") is { IsNull: false } rootPtr)
                nativeByName.TryGetValue(rootPtr.Name, out rootComp);
            rootComp ??= nativeCreated.FirstOrDefault(c => c.Node.IsScene && c.Node.Parent == null).Node;
            if (rootComp != null) components.Add(rootComp);
            foreach (var (node, _) in nativeCreated)
            {
                if (!ReferenceEquals(node, rootComp))
                    components.Add(node);
            }

            // 3. Build UInheritableComponentHandler override table (base -> derived so most-derived wins)
            for (int i = chain.Count - 1; i >= 0; i--)
            {
                var handler = chain[i].InheritableComponentHandler?.Load<UInheritableComponentHandler>();
                if (handler == null) continue;
                foreach (var record in handler.Records)
                {
                    if (record.ComponentTemplate is not { IsNull: false } tmpl) continue;
                    var key = record.ComponentKey;
                    if (key.AssociatedGuid.IsValid())
                        overridesByGuid[key.AssociatedGuid] = tmpl;
                    var ownerName = key.OwnerClass?.Name;
                    if (ownerName != null && key.SCSVariableName is { IsNone: false } variable)
                        overridesByKey[(ownerName, variable.Text)] = tmpl;
                }
            }

            // 4. Execute SimpleConstructionScript from base -> derived
            void ProcessScsNode(FPackageIndex nodePtr, UBlueprintGeneratedClass owner, CompNode? parentFromRecursion)
            {
                ct.ThrowIfCancellationRequested();
                if (!visitedNodes.Add(nodePtr) || !nodePtr.TryLoad<USCS_Node>(out var scsNode) || scsNode == null) return;

                string variableName = scsNode.InternalVariableName.Text;
                FPackageIndex? templatePtr = null;
                if (scsNode.VariableGuid.IsValid() && overridesByGuid.TryGetValue(scsNode.VariableGuid, out var byGuid))
                    templatePtr = byGuid;
                else if (overridesByKey.TryGetValue((owner.Name, variableName), out var byKey))
                    templatePtr = byKey;
                else
                    templatePtr = scsNode.ComponentTemplate;

                if (templatePtr is not { IsNull: false } || !templatePtr.TryLoad(out var compObj) || compObj == null)
                {
                    foreach (var childPtr in scsNode.ChildNodes)
                        if (childPtr is { IsNull: false }) ProcessScsNode(childPtr, owner, parentFromRecursion);
                    return;
                }

                if (!byTemplatePtr.TryGetValue(templatePtr, out var compNode))
                {
                    CompNode? resolvedParent = parentFromRecursion;
                    if (scsNode.GetOrDefault<FName?>("ParentComponentOrVariableName") is { IsNone: false } parentName)
                    {
                        var pName = parentName.Text;
                        if (scsNode.GetOrDefault("bIsParentComponentNative", false))
                        {
                            nativeByName.TryGetValue(pName, out resolvedParent);
                        }
                        else
                        {
                            if (scsNode.GetOrDefault<FName?>("ParentComponentOwnerClassName") is { IsNone: false } ownerClassName &&
                                scsByVariable.TryGetValue((ownerClassName.Text, pName), out var scoped))
                                resolvedParent = scoped;
                            else if (scsByName.TryGetValue(pName, out var byName))
                                resolvedParent = byName;
                            else if (nativeByName.TryGetValue(pName, out var native))
                                resolvedParent = native;
                            else
                                resolvedParent = null;
                        }
                    }

                    bool isScene = compObj is USceneComponent;
                    compNode = new CompNode
                    {
                        Name = variableName,
                        Template = compObj,
                        IsScene = isScene,
                        LocalMatrixUe = ReadComponentRelativeMatrixUe(compObj)
                    };

                    if (rootComp == null && isScene && resolvedParent == null)
                    {
                        rootComp = compNode;
                    }
                    else
                    {
                        compNode.Parent = resolvedParent ?? rootComp;
                    }

                    // Determine default child actor / spawner visualization
                    if (compObj is UChildActorComponent childActorComp)
                    {
                        if (childActorComp.GetOrDefault<FPackageIndex?>("ChildActorClass") is { IsNull: false } classPtr &&
                            classPtr.TryLoad<UBlueprintGeneratedClass>(out var childClass))
                        {
                            compNode.SpawnedChildBlueprint = childClass;
                        }
                    }
                    else if (FActorSpawnerVisualization.GetBlueprint(compObj) is { } visClass)
                    {
                        compNode.SpawnedChildBlueprint = visClass;
                    }

                    components.Add(compNode);
                    byTemplatePtr[templatePtr] = compNode;
                    scsByVariable[(owner.Name, variableName)] = compNode;
                    scsByName.TryAdd(variableName, compNode);
                }

                foreach (var childPtr in scsNode.ChildNodes)
                    if (childPtr is { IsNull: false }) ProcessScsNode(childPtr, owner, compNode);
            }

            for (int i = chain.Count - 1; i >= 0; i--)
            {
                var owner = chain[i];
                var script = owner.SimpleConstructionScript?.Load<USimpleConstructionScript>();
                if (script == null) continue;

                bool processedAny = false;
                foreach (var nodePtr in script.RootNodes)
                {
                    if (nodePtr is not { IsNull: false }) continue;
                    processedAny = true;
                    ProcessScsNode(nodePtr, owner, null);
                }

                if (!processedAny && rootComp == null && script.DefaultSceneRootNode is { IsNull: false } defaultRoot)
                    ProcessScsNode(defaultRoot, owner, null);
            }

            // 5. Zero actor root local transform (matching Snooper BlueprintActor root reset)
            if (rootComp != null)
                rootComp.LocalMatrixUe = Matrix4x4.Identity;

            // 6. Apply FProceduralComponentReader preview transforms (for root placement)
            if (depth == 0)
            {
                var previewTransforms = FProceduralComponentReader.ReadPreviewTransforms(blueprint);
                if (previewTransforms.Count > 0)
                {
                    foreach (var comp in components)
                    {
                        if (previewTransforms.TryGetValue(comp.Name, out var pt))
                            comp.LocalMatrixUe = TransformToMatrixUe(pt);
                    }
                }
            }

            // 7. Apply ComponentVariations and SpawnerActivation from FProceduralLevelLayout
            if (componentVariations is { Count: > 0 })
            {
                foreach (var comp in components)
                {
                    if (componentVariations.TryGetValue(comp.Name, out var variationBp))
                        comp.SpawnedChildBlueprint = variationBp;
                }
            }

            if (spawnerActivation is { Count: > 0 })
            {
                foreach (var comp in components)
                {
                    if (!spawnerActivation.TryGetValue(comp.Name, out bool active))
                        continue;

                    if (!active)
                    {
                        comp.SpawnedChildBlueprint = null;
                    }
                    else if (comp.SpawnedChildBlueprint == null && comp.Template is UActorSpawner spawner)
                    {
                        comp.SpawnedChildBlueprint = FActorSpawnerVisualization.GetBlueprint(spawner, true);
                    }
                }
            }

            // 8. Emit all visible mesh components & recursively expand child/spawner Blueprints
            var nextAncestry = new HashSet<string>(ancestry, StringComparer.Ordinal) { bpPath };
            foreach (var comp in components)
            {
                ct.ThrowIfCancellationRequested();
                var worldUe = comp.GetWorldMatrixUe();

                if (comp.SpawnedChildBlueprint != null)
                {
                    var childPieces = ExtractBlueprintActorPieces(
                        providerPrefix,
                        comp.SpawnedChildBlueprint,
                        null,
                        null,
                        extractOverrideMaterials,
                        nextAncestry,
                        depth + 1,
                        ct);

                    foreach (var cp in childPieces)
                    {
                        output.Add(new BlueprintMeshPiece
                        {
                            ComponentName = $"{comp.Name}/{cp.ComponentName}",
                            StaticMesh = cp.StaticMesh,
                            SkeletalMesh = cp.SkeletalMesh,
                            OverrideMaterials = cp.OverrideMaterials,
                            LocalMatrixUe = cp.LocalMatrixUe * worldUe,
                            InstanceLocalMatricesUe = cp.InstanceLocalMatricesUe
                        });
                    }
                }

                if (comp.Template is UStaticMeshComponent smComp)
                {
                    TryEmitStaticMeshComponent(smComp, comp.Name, worldUe, extractOverrideMaterials, output);
                }
                else if (comp.Template is USkeletalMeshComponent skComp)
                {
                    TryEmitSkeletalMeshComponent(skComp, comp.Name, worldUe, extractOverrideMaterials, output);
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Skip unreadable blueprint gracefully
        }

        if (!hasOverrides)
            BlueprintPieceCache[cacheKey] = output;

        return output;
    }

    private static void TryEmitStaticMeshComponent(
        UStaticMeshComponent smComp,
        string displayName,
        Matrix4x4 worldUe,
        Func<UObject, FPackageIndex?[]?> extractOverrideMaterials,
        List<BlueprintMeshPiece> output)
    {
        if (!smComp.GetOrDefault("bVisible", true) ||
            smComp.GetOrDefault("bHiddenInGame", false) ||
            smComp.GetOrDefault("bIsEditorOnly", false) ||
            !smComp.GetOrDefault("bRenderInMainPass", true))
            return;

        if (displayName.Contains("Shadowblocker", StringComparison.OrdinalIgnoreCase) ||
            displayName.Contains("LightCone", StringComparison.OrdinalIgnoreCase) ||
            displayName.Contains("WallRays", StringComparison.OrdinalIgnoreCase))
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

        string smPath = smAsset.GetPathName();
        if (FActorSpawnerVisualization.IsEventAsset(smPath))
            return;

        var smName = smAsset.Name;
        if (smName.Contains("Collision", StringComparison.OrdinalIgnoreCase) ||
            smName.Contains("BlockerVolume", StringComparison.OrdinalIgnoreCase) ||
            smName.Contains("NavModifier", StringComparison.OrdinalIgnoreCase) ||
            smName.Contains("NavCol", StringComparison.OrdinalIgnoreCase) ||
            smName.Contains("Shadowblocker", StringComparison.OrdinalIgnoreCase) ||
            smName.Contains("WallRays", StringComparison.OrdinalIgnoreCase) ||
            smName.Contains("SkySphere", StringComparison.OrdinalIgnoreCase))
            return;

        var overrideMats = extractOverrideMaterials(smComp);
        // Filter out engine debug/grid planes (e.g. Plane/Cube with WorldGridMaterial)
        if (smName.Equals("Plane", StringComparison.OrdinalIgnoreCase) ||
            smName.Equals("Cube", StringComparison.OrdinalIgnoreCase))
        {
            if (overrideMats == null || overrideMats.All(m => m == null || m.Name.Contains("WorldGrid", StringComparison.OrdinalIgnoreCase)))
                return;
        }

        List<Matrix4x4>? instMatrices = null;
        if (smComp is UInstancedStaticMeshComponent ism && ism.PerInstanceSMData is { Length: > 0 } instData)
        {
            instMatrices = new List<Matrix4x4>(instData.Length);
            foreach (var inst in instData)
                instMatrices.Add(TransformToMatrixUe(inst.TransformData));
        }

        output.Add(new BlueprintMeshPiece
        {
            ComponentName = displayName,
            StaticMesh = smAsset,
            OverrideMaterials = overrideMats,
            LocalMatrixUe = worldUe,
            InstanceLocalMatricesUe = instMatrices
        });
    }

    private static void TryEmitSkeletalMeshComponent(
        USkeletalMeshComponent skComp,
        string displayName,
        Matrix4x4 worldUe,
        Func<UObject, FPackageIndex?[]?> extractOverrideMaterials,
        List<BlueprintMeshPiece> output)
    {
        if (!skComp.GetOrDefault("bVisible", true) ||
            skComp.GetOrDefault("bHiddenInGame", false) ||
            skComp.GetOrDefault("bIsEditorOnly", false) ||
            !skComp.GetOrDefault("bRenderInMainPass", true))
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

        if (FActorSpawnerVisualization.IsEventAsset(skAsset.GetPathName()))
            return;

        output.Add(new BlueprintMeshPiece
        {
            ComponentName = displayName,
            SkeletalMesh = skAsset,
            OverrideMaterials = extractOverrideMaterials(skComp),
            LocalMatrixUe = worldUe
        });
    }

    private static Matrix4x4 TransformToMatrixUe(FTransform t)
    {
        var pos = new Vector3(t.Translation.X, t.Translation.Y, t.Translation.Z);
        var rot = new Quaternion(t.Rotation.X, t.Rotation.Y, t.Rotation.Z, t.Rotation.W);
        rot = rot.LengthSquared() < 1e-8f ? Quaternion.Identity : Quaternion.Normalize(rot);
        var scl = new Vector3(t.Scale3D.X, t.Scale3D.Y, t.Scale3D.Z);
        if (scl.LengthSquared() < 1e-8f) scl = Vector3.One;
        return Matrix4x4.CreateScale(scl) * Matrix4x4.CreateFromQuaternion(rot) * Matrix4x4.CreateTranslation(pos);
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

    internal static (string ThemeFolder, bool IsCalamari, string? PluginPrefix) ParseThemeFromMapPath(string mapAssetPath)
    {
        var norm = mapAssetPath.Replace('\\', '/');
        bool isCalamari = norm.Contains("/Calamari/", StringComparison.OrdinalIgnoreCase);

        string? pluginPrefix = null;
        int pluginsIdx = norm.IndexOf("/Plugins/", StringComparison.OrdinalIgnoreCase);
        int contentIdx = norm.IndexOf("/Content/", StringComparison.OrdinalIgnoreCase);
        if (pluginsIdx >= 0 && contentIdx > pluginsIdx)
            pluginPrefix = norm[..(contentIdx + "/Content/".Length)];

        var segments = norm.Split('/', StringSplitOptions.RemoveEmptyEntries);
        string folder = segments.Length >= 2 ? segments[^2] : string.Empty;
        if (folder.Equals("TiledMaps", StringComparison.OrdinalIgnoreCase) && pluginPrefix != null)
        {
            var realmSeg = segments.FirstOrDefault(s => s.StartsWith("Realm_", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(realmSeg))
                folder = realmSeg;
        }

        return (folder, isCalamari, pluginPrefix);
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
}
