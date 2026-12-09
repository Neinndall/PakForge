using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using CommunityToolkit.Mvvm.ComponentModel;

namespace PakForge.Views.Models;

public enum MeshShadingMode
{
    Textured,
    Unlit,
    Clay,
    Wireframe,
    Normals
}

public enum SceneLightKind
{
    Directional = 0,
    Point = 1,
    Spot = 2
}

public sealed class SceneLightData
{
    public required string Name { get; init; }
    public required SceneLightKind Kind { get; init; }
    public Vector3 PositionOpenGl { get; init; }
    /// <summary>Normalized light emission direction in OpenGL space (for Directional/Spot lights).</summary>
    public Vector3 DirectionOpenGl { get; init; } = new(0f, -1f, 0f);
    /// <summary>Normalized linear RGB light color (0..1).</summary>
    public Vector3 Color { get; init; } = Vector3.One;
    public float Intensity { get; init; } = 1.0f;
    public float AttenuationRadius { get; init; } = 1200f;
    public float OuterConeCos { get; init; } = -2.0f;
    public float InnerConeCos { get; init; } = -2.0f;
}

public enum MaterialShadingProfile
{
    DefaultLit = 0,
    Hair = 1,
    SubsurfaceSkin = 2,
    Foliage = 3,
    Unlit = 4,
    ClearCoat = 5
}

public sealed record MeshTextureMap(int Width, int Height, byte[] RgbaPixels);

public sealed partial class SceneMeshEntry : ObservableObject
{
    public required MeshPreviewData Mesh { get; init; }
    public string CustomId { get; init; }
    public string CustomName { get; init; }
    public string Id => string.IsNullOrEmpty(CustomId) ? Mesh.AssetPath : CustomId;
    public string MeshId => Mesh.AssetPath;
    public string Name => string.IsNullOrEmpty(CustomName) ? Mesh.Name : CustomName;
    public string Kind => Mesh.MeshKind;

    /// <summary>
    /// World transform in OpenGL Y-up space (Identity for standalone/character meshes; actor transform for .umap levels).
    /// </summary>
    public Matrix4x4 WorldMatrixOpenGl { get; init; } = Matrix4x4.Identity;

    /// <summary>
    /// Optional additional instance matrices in OpenGL Y-up space for InstancedStaticMesh / HISM actors.
    /// </summary>
    public IReadOnlyList<Matrix4x4> InstanceMatricesOpenGl { get; init; }

    public int InstanceCount => InstanceMatricesOpenGl is { Count: > 0 } ? InstanceMatricesOpenGl.Count : 1;

    public string SummaryText
    {
        get
        {
            if (Mesh.Lods.Count == 0) return Mesh.MeshKind;
            var baseText = $"{Mesh.Lods[0].TriangleCount:N0} tris  •  {Mesh.Materials.Count} mat";
            return InstanceCount > 1 ? $"{baseText}  •  ×{InstanceCount}" : baseText;
        }
    }

    public string PositionText
    {
        get
        {
            var t = WorldMatrixOpenGl.Translation;
            return $"X {t.X:0.#}  Y {t.Y:0.#}  Z {t.Z:0.#}";
        }
    }

    public string GeometryDetailsText
    {
        get
        {
            if (Mesh.Lods.Count == 0) return Mesh.MeshKind;
            var lod0 = Mesh.Lods[0];
            int maps = Mesh.Materials.Sum(m => m.LoadedMapCount);
            return $"{lod0.VertexCount:N0} verts  •  {lod0.TriangleCount:N0} tris  •  {Mesh.Materials.Count} mat ({maps} PBR)";
        }
    }

    public IReadOnlyList<string> MaterialNames => Mesh.Materials.Select(m => m.Name).ToList();

    [ObservableProperty] private bool _isVisible = true;
    [ObservableProperty] private bool _isSelected;

    public string RowBackground => IsSelected ? "#132238" : "Transparent";
    public string RowBorderBrush => IsSelected ? "#38BDF8" : "Transparent";
    public string EyeColor => IsVisible ? "#94A3B8" : "#334155";
    public double RowOpacity => IsVisible ? 1.0 : 0.45;

    partial void OnIsSelectedChanged(bool value)
    {
        OnPropertyChanged(nameof(RowBackground));
        OnPropertyChanged(nameof(RowBorderBrush));
    }

    partial void OnIsVisibleChanged(bool value)
    {
        OnPropertyChanged(nameof(EyeColor));
        OnPropertyChanged(nameof(RowOpacity));
    }
}

public sealed partial class MeshMaterialData : ObservableObject
{
    public required int Index { get; init; }
    public required string Name { get; init; }
    public Vector4 BaseColor { get; init; } = new(0.76f, 0.80f, 0.85f, 1.0f);
    public float Roughness { get; init; } = 0.62f;
    public float Metallic { get; init; } = 0.0f;
    public Vector3 EmissiveColor { get; init; } = Vector3.Zero;
    public float AlphaCutoff { get; init; } = 0.35f;
    public bool UseAlphaCutout { get; init; }
    public bool IsTranslucent { get; init; }
    public MaterialShadingProfile ShadingProfile { get; init; } = MaterialShadingProfile.DefaultLit;

    [ObservableProperty] private bool _isVisible = true;

    public string SlotIndexLabel => $"#{Index:00}";
    public string EyeColor => IsVisible ? "#94A3B8" : "#334155";
    public double RowOpacity => IsVisible ? 1.0 : 0.45;

    partial void OnIsVisibleChanged(bool value)
    {
        OnPropertyChanged(nameof(EyeColor));
        OnPropertyChanged(nameof(RowOpacity));
    }

    /// <summary>
    /// Channel indices inside OrmMap: X = AO (0..2 or -1), Y = Roughness (0..2), Z = Metallic (0..2).
    /// </summary>
    public Vector3 OrmChannelMap { get; init; } = new(0, 1, 2);

    public MeshTextureMap AlbedoMap { get; init; }
    public MeshTextureMap NormalMap { get; init; }
    public MeshTextureMap OrmMap { get; init; }
    public MeshTextureMap OcclusionMap { get; init; }
    public MeshTextureMap EmissiveMap { get; init; }
    public MeshTextureMap OpacityMap { get; init; }

    public bool HasTexture => AlbedoMap != null;
    public int LoadedMapCount =>
        (AlbedoMap != null ? 1 : 0) +
        (NormalMap != null ? 1 : 0) +
        (OrmMap != null ? 1 : 0) +
        (OcclusionMap != null ? 1 : 0) +
        (EmissiveMap != null ? 1 : 0) +
        (OpacityMap != null ? 1 : 0);
}

public sealed class MeshSectionData
{
    public required int MaterialIndex { get; init; }
    public required int FirstIndex { get; init; }
    public required int IndexCount { get; init; }
    public required string MaterialName { get; init; }
}

public sealed partial class SceneAnimationEntry : ObservableObject
{
    public required AnimationClipData Clip { get; init; }
    public string Id => Clip.AssetPath;
    public string Name => Clip.Name;
    public string SummaryText => $"{Clip.FrameCount}f • {Clip.FrameRate:0.#} fps • {Clip.Duration:0.00}s";

    [ObservableProperty] private bool _isActive;

    public string RowBackground => IsActive ? "#1A1633" : "#111722";
    public string RowBorderBrush => IsActive ? "#7C3AED" : "#1C2433";
    public string TitleForeground => IsActive ? "#F8FAFC" : "#CBD5E1";
    public string IndicatorText => IsActive ? "▶" : "•";
    public string IndicatorColor => IsActive ? "#C084FC" : "#475569";

    partial void OnIsActiveChanged(bool value)
    {
        OnPropertyChanged(nameof(RowBackground));
        OnPropertyChanged(nameof(RowBorderBrush));
        OnPropertyChanged(nameof(TitleForeground));
        OnPropertyChanged(nameof(IndicatorText));
        OnPropertyChanged(nameof(IndicatorColor));
    }
}

public sealed class MeshBoneData
{
    public required int Index { get; init; }
    public required string Name { get; init; }
    public required int ParentIndex { get; init; }
    public required Vector3 BindPositionUe { get; init; }
    public required Quaternion BindRotationUe { get; init; }
    public required Vector3 BindScaleUe { get; init; }
    public required Matrix4x4 InverseBindUe { get; init; }
}

public sealed class AnimationTrackData
{
    public required string BoneName { get; init; }
    public required Vector3[] PositionsUe { get; init; }
    public required Quaternion[] RotationsUe { get; init; }
    public required Vector3[] ScalesUe { get; init; }

    public (Vector3 Pos, Quaternion Rot, Vector3 Scale) Sample(
        float frame,
        Vector3 fallbackPos,
        Quaternion fallbackRot,
        Vector3 fallbackScale)
    {
        var pos = SampleVector(PositionsUe, frame, fallbackPos);
        var rot = SampleQuaternion(RotationsUe, frame, fallbackRot);
        var scale = SampleVector(ScalesUe, frame, fallbackScale);
        return (pos, rot, scale);
    }

    private static Vector3 SampleVector(Vector3[] keys, float frame, Vector3 fallback)
    {
        if (keys.Length == 0) return fallback;
        if (keys.Length == 1) return keys[0];

        float clamped = Math.Clamp(frame, 0f, keys.Length - 1);
        int i0 = (int)MathF.Floor(clamped);
        int i1 = Math.Min(i0 + 1, keys.Length - 1);
        float t = clamped - i0;
        return Vector3.Lerp(keys[i0], keys[i1], t);
    }

    private static Quaternion SampleQuaternion(Quaternion[] keys, float frame, Quaternion fallback)
    {
        if (keys.Length == 0) return fallback;
        if (keys.Length == 1) return Quaternion.Normalize(keys[0]);

        float clamped = Math.Clamp(frame, 0f, keys.Length - 1);
        int i0 = (int)MathF.Floor(clamped);
        int i1 = Math.Min(i0 + 1, keys.Length - 1);
        float t = clamped - i0;
        return Quaternion.Slerp(keys[i0], keys[i1], t);
    }
}

public sealed class AnimationClipData
{
    public required string Name { get; init; }
    public required string AssetPath { get; init; }
    public string SkeletonName { get; init; } = string.Empty;
    public required int FrameCount { get; init; }
    public required float FrameRate { get; init; }
    public required float Duration { get; init; }
    public bool IsAdditive { get; init; }
    public required Dictionary<string, AnimationTrackData> TracksByBone { get; init; }
    public int TrackCount => TracksByBone.Count;
}

public sealed class MeshLodData
{
    public const int VertexStrideFloats = 12;

    public required int LodIndex { get; init; }
    public required string Label { get; init; }

    /// <summary>
    /// Interleaved vertex buffer: 12 floats per vertex [px, py, pz, nx, ny, nz, tx, ty, tz, tw, u, v] in right-handed Y-up space.
    /// </summary>
    public required float[] InterleavedVertices { get; init; }
    public required uint[] Indices { get; init; }
    public required List<MeshSectionData> Sections { get; init; }

    /// <summary>
    /// Optional GPU skinning data: 4 bone indices and 4 normalized weights per vertex.
    /// </summary>
    public float[] BoneIndices { get; init; }
    public float[] BoneWeights { get; init; }
    public bool HasSkinning => BoneIndices != null && BoneWeights != null;

    public int VertexCount => InterleavedVertices.Length / VertexStrideFloats;
    public int TriangleCount => Indices.Length / 3;
}

public sealed class MeshPreviewData
{
    public static readonly Matrix4x4 UnrealToOpenGlBasis = new(
        1, 0, 0, 0,
        0, 0, 1, 0,
        0, 1, 0, 0,
        0, 0, 0, 1);

    public required string Name { get; init; }
    public required string AssetPath { get; init; }
    public required string MeshKind { get; init; }
    public int BoneCount { get; init; }
    public List<MeshBoneData> Bones { get; init; } = [];
    public required List<MeshLodData> Lods { get; init; }
    public required List<MeshMaterialData> Materials { get; init; }
    public required Vector3 BoundsMin { get; init; }
    public required Vector3 BoundsMax { get; init; }
    public required Vector3 BoundsCenter { get; init; }
    public required float BoundsRadius { get; init; }

    /// <summary>
    /// Evaluates GPU skinning matrices in OpenGL Y-up space for all bones in this mesh at the given animation frame.
    /// Uses similarity transform (C * SkinUE * C) to preserve exact Unreal bone rotations and scales without handedness artifacts.
    /// </summary>
    public Matrix4x4[] ComputeSkinMatricesOpenGl(AnimationClipData clip, float frame)
    {
        int count = Bones.Count;
        if (count == 0)
            return [];

        var result = new Matrix4x4[count];
        if (clip == null || clip.TracksByBone.Count == 0)
        {
            for (int i = 0; i < count; i++)
                result[i] = Matrix4x4.Identity;
            return result;
        }

        var globalUe = new Matrix4x4[count];
        for (int i = 0; i < count; i++)
        {
            var bone = Bones[i];
            Vector3 pos = bone.BindPositionUe;
            Quaternion rot = bone.BindRotationUe;
            Vector3 scale = bone.BindScaleUe;

            if (clip.TracksByBone.TryGetValue(bone.Name, out var track))
            {
                var (sPos, sRot, sScale) = track.Sample(frame, pos, rot, scale);
                if (clip.IsAdditive)
                {
                    pos += sPos;
                    rot = Quaternion.Normalize(sRot * rot);
                    scale *= sScale;
                }
                else
                {
                    pos = sPos;
                    rot = sRot;
                    scale = sScale;
                }
            }

            var local = Matrix4x4.CreateScale(scale)
                      * Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(rot))
                      * Matrix4x4.CreateTranslation(pos);

            globalUe[i] = bone.ParentIndex >= 0 && bone.ParentIndex < i
                ? local * globalUe[bone.ParentIndex]
                : local;

            var skinUe = bone.InverseBindUe * globalUe[i];
            result[i] = UnrealToOpenGlBasis * skinUe * UnrealToOpenGlBasis;
        }

        return result;
    }

    public static (Vector3 Min, Vector3 Max, Vector3 Center, float Radius) ComputeBounds(float[] interleavedVertices)
    {
        const int stride = MeshLodData.VertexStrideFloats;
        if (interleavedVertices.Length < stride)
            return (Vector3.Zero, Vector3.Zero, Vector3.Zero, 1.0f);

        float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;

        for (int i = 0; i + stride - 1 < interleavedVertices.Length; i += stride)
        {
            float x = interleavedVertices[i];
            float y = interleavedVertices[i + 1];
            float z = interleavedVertices[i + 2];

            if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z))
                continue;

            if (x < minX) minX = x;
            if (y < minY) minY = y;
            if (z < minZ) minZ = z;
            if (x > maxX) maxX = x;
            if (y > maxY) maxY = y;
            if (z > maxZ) maxZ = z;
        }

        if (minX > maxX)
            return (Vector3.Zero, Vector3.Zero, Vector3.Zero, 1.0f);

        var min = new Vector3(minX, minY, minZ);
        var max = new Vector3(maxX, maxY, maxZ);
        var center = (min + max) * 0.5f;
        var radius = Math.Max(Vector3.Distance(min, max) * 0.5f, 0.01f);
        return (min, max, center, radius);
    }

    public static (Vector3 Min, Vector3 Max, Vector3 Center, float Radius) CombineBounds(IEnumerable<MeshPreviewData> meshes)
    {
        Vector3 min = new(float.MaxValue);
        Vector3 max = new(float.MinValue);
        bool any = false;

        foreach (var m in meshes)
        {
            min = Vector3.Min(min, m.BoundsMin);
            max = Vector3.Max(max, m.BoundsMax);
            any = true;
        }

        if (!any)
            return (Vector3.Zero, Vector3.Zero, Vector3.Zero, 1.0f);

        var center = (min + max) * 0.5f;
        var radius = Math.Max(Vector3.Distance(min, max) * 0.5f, 0.01f);
        return (min, max, center, radius);
    }

    public static (Vector3 Min, Vector3 Max, Vector3 Center, float Radius) CombineSceneBounds(IEnumerable<SceneMeshEntry> entries)
    {
        Vector3 min = new(float.MaxValue);
        Vector3 max = new(float.MinValue);
        bool any = false;

        foreach (var e in entries)
        {
            if (!e.IsVisible) continue;
            var bMin = e.Mesh.BoundsMin;
            var bMax = e.Mesh.BoundsMax;

            if (e.InstanceMatricesOpenGl is { Count: > 0 } insts)
            {
                // Sample up to 64 instances for fast bounds estimation on huge foliage fields
                int step = Math.Max(1, insts.Count / 64);
                for (int i = 0; i < insts.Count; i += step)
                {
                    ExpandTransformedBox(bMin, bMax, insts[i], ref min, ref max);
                    any = true;
                }
            }
            else
            {
                ExpandTransformedBox(bMin, bMax, e.WorldMatrixOpenGl, ref min, ref max);
                any = true;
            }
        }

        if (!any)
            return (Vector3.Zero, Vector3.Zero, Vector3.Zero, 1.0f);

        var center = (min + max) * 0.5f;
        var radius = Math.Max(Vector3.Distance(min, max) * 0.5f, 0.01f);
        return (min, max, center, radius);
    }

    /// <summary>
    /// Computes camera framing bounds for multi-actor .umap worlds, ignoring extreme skybox/VFX outliers
    /// so the main playable area fills the viewport cleanly instead of appearing tiny.
    /// </summary>
    public static (Vector3 Min, Vector3 Max, Vector3 Center, float Radius) ComputeFramingBounds(IReadOnlyList<SceneMeshEntry> entries)
    {
        var visible = entries.Where(e => e.IsVisible).ToList();
        if (visible.Count <= 8)
            return CombineSceneBounds(visible);

        // Compute world center of each actor and take component-wise median to resist far outliers
        var centers = new List<(SceneMeshEntry Entry, Vector3 Center)>(visible.Count);
        foreach (var e in visible)
        {
            var c = Vector3.Transform(e.Mesh.BoundsCenter, e.WorldMatrixOpenGl);
            if (float.IsFinite(c.X) && float.IsFinite(c.Y) && float.IsFinite(c.Z))
                centers.Add((e, c));
        }

        if (centers.Count == 0)
            return CombineSceneBounds(visible);

        var xs = centers.Select(p => p.Center.X).OrderBy(v => v).ToArray();
        var ys = centers.Select(p => p.Center.Y).OrderBy(v => v).ToArray();
        var zs = centers.Select(p => p.Center.Z).OrderBy(v => v).ToArray();
        int mid = centers.Count / 2;
        var median = new Vector3(xs[mid], ys[mid], zs[mid]);

        // Keep the inner 80% of actors closest to the median cluster
        var byDist = centers
            .Select(p => (p.Entry, Dist: Vector3.Distance(p.Center, median)))
            .OrderBy(p => p.Dist)
            .ToList();

        int keepCount = Math.Max(4, (int)Math.Ceiling(byDist.Count * 0.80));
        var coreEntries = byDist.Take(keepCount).Select(p => p.Entry).ToList();
        return CombineSceneBounds(coreEntries);
    }

    private static void ExpandTransformedBox(Vector3 bMin, Vector3 bMax, Matrix4x4 world, ref Vector3 min, ref Vector3 max)
    {
        if (world == Matrix4x4.Identity)
        {
            min = Vector3.Min(min, bMin);
            max = Vector3.Max(max, bMax);
            return;
        }

        for (int ix = 0; ix < 2; ix++)
        for (int iy = 0; iy < 2; iy++)
        for (int iz = 0; iz < 2; iz++)
        {
            var corner = new Vector3(
                ix == 0 ? bMin.X : bMax.X,
                iy == 0 ? bMin.Y : bMax.Y,
                iz == 0 ? bMin.Z : bMax.Z);
            var w = Vector3.Transform(corner, world);
            if (!float.IsFinite(w.X) || !float.IsFinite(w.Y) || !float.IsFinite(w.Z))
                continue;
            min = Vector3.Min(min, w);
            max = Vector3.Max(max, w);
        }
    }

    public static Matrix4x4 UnrealTransformToOpenGlMatrix(Vector3 posUe, Quaternion rotUe, Vector3 scaleUe)
    {
        if (rotUe.LengthSquared() < 1e-8f) rotUe = Quaternion.Identity;
        else rotUe = Quaternion.Normalize(rotUe);
        if (scaleUe.LengthSquared() < 1e-8f) scaleUe = Vector3.One;

        var ueMat = Matrix4x4.CreateScale(scaleUe)
                  * Matrix4x4.CreateFromQuaternion(rotUe)
                  * Matrix4x4.CreateTranslation(posUe);
        return UnrealToOpenGlBasis * ueMat * UnrealToOpenGlBasis;
    }

    public static Vector3 UnrealPositionToOpenGl(float x, float y, float z)
    {
        // Unreal is Z-up left-handed (cm); OpenGL viewport is Y-up right-handed.
        return new Vector3(x, z, y);
    }

    public static Vector3 UnrealNormalToOpenGl(float nx, float ny, float nz)
    {
        var v = new Vector3(nx, nz, ny);
        var len = v.Length();
        return len > 1e-6f ? v / len : Vector3.UnitY;
    }

    public static Vector4 UnrealTangentToOpenGl(float tx, float ty, float tz, float tw)
    {
        var v = new Vector3(tx, tz, ty);
        var len = v.Length();
        v = len > 1e-6f ? v / len : Vector3.UnitX;
        // Swapping Y and Z flips handedness, so invert the bitangent sign W
        float sign = tw < 0f ? 1f : -1f;
        return new Vector4(v, sign);
    }

    /// <summary>
    /// Slab-method Ray vs AABB intersection test in local or world space.
    /// Returns true and the entry hit distance t (>= 0) when the ray intersects the box.
    /// </summary>
    public static bool RayIntersectsAabb(Vector3 rayOrigin, Vector3 rayDir, Vector3 boxMin, Vector3 boxMax, out float hitDistance)
    {
        hitDistance = 0f;
        float tMin = 0f;
        float tMax = float.MaxValue;

        if (!SlabAxis(rayOrigin.X, rayDir.X, boxMin.X, boxMax.X, ref tMin, ref tMax)) return false;
        if (!SlabAxis(rayOrigin.Y, rayDir.Y, boxMin.Y, boxMax.Y, ref tMin, ref tMax)) return false;
        if (!SlabAxis(rayOrigin.Z, rayDir.Z, boxMin.Z, boxMax.Z, ref tMin, ref tMax)) return false;

        hitDistance = tMin;
        return tMax >= 0f;
    }

    private static bool SlabAxis(float origin, float dir, float minB, float maxB, ref float tMin, ref float tMax)
    {
        if (MathF.Abs(dir) < 1e-7f)
            return origin >= minB && origin <= maxB;

        float invD = 1f / dir;
        float t1 = (minB - origin) * invD;
        float t2 = (maxB - origin) * invD;
        if (t1 > t2) (t1, t2) = (t2, t1);

        tMin = MathF.Max(tMin, t1);
        tMax = MathF.Min(tMax, t2);
        return tMin <= tMax;
    }
}
