using System;
using System.Collections.Generic;
using System.Numerics;
using CommunityToolkit.Mvvm.ComponentModel;

namespace PakForge.Models;

public enum MeshShadingMode
{
    Textured,
    Unlit,
    Clay,
    Wireframe,
    Normals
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
    public string Id => Mesh.AssetPath;
    public string Name => Mesh.Name;
    public string Kind => Mesh.MeshKind;
    public string SummaryText => Mesh.Lods.Count > 0
        ? $"{Mesh.Lods[0].TriangleCount:N0} tris  •  {Mesh.Materials.Count} mat"
        : Mesh.MeshKind;

    [ObservableProperty] private bool _isVisible = true;
}

public sealed class MeshMaterialData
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

    /// <summary>
    /// Channel indices inside OrmMap: X = AO (0..2 or -1), Y = Roughness (0..2), Z = Metallic (0..2).
    /// </summary>
    public Vector3 OrmChannelMap { get; init; } = new(0, 1, 2);

    public MeshTextureMap? AlbedoMap { get; init; }
    public MeshTextureMap? NormalMap { get; init; }
    public MeshTextureMap? OrmMap { get; init; }
    public MeshTextureMap? OcclusionMap { get; init; }
    public MeshTextureMap? EmissiveMap { get; init; }
    public MeshTextureMap? OpacityMap { get; init; }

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
    public int VertexCount => InterleavedVertices.Length / VertexStrideFloats;
    public int TriangleCount => Indices.Length / 3;
}

public sealed class MeshPreviewData
{
    public required string Name { get; init; }
    public required string AssetPath { get; init; }
    public required string MeshKind { get; init; }
    public int BoneCount { get; init; }
    public required List<MeshLodData> Lods { get; init; }
    public required List<MeshMaterialData> Materials { get; init; }
    public required Vector3 BoundsMin { get; init; }
    public required Vector3 BoundsMax { get; init; }
    public required Vector3 BoundsCenter { get; init; }
    public required float BoundsRadius { get; init; }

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
}
