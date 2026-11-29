using System;
using System.Collections.Generic;
using System.Numerics;
using CommunityToolkit.Mvvm.ComponentModel;

namespace PakForge.Models;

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

public enum MeshShadingMode
{
    Textured,
    Clay,
    Wireframe,
    Normals
}

public sealed class MeshMaterialData
{
    public required int Index { get; init; }
    public required string Name { get; init; }
    public Vector4 BaseColor { get; init; } = new(0.76f, 0.80f, 0.85f, 1.0f);
    public int TextureWidth { get; init; }
    public int TextureHeight { get; init; }
    public byte[]? RgbaPixels { get; init; }
    public bool UseAlphaCutout { get; init; }

    public bool HasTexture => RgbaPixels is { Length: > 0 } && TextureWidth > 0 && TextureHeight > 0;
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
    public required int LodIndex { get; init; }
    public required string Label { get; init; }

    /// <summary>
    /// Interleaved vertex buffer: 8 floats per vertex [px, py, pz, nx, ny, nz, u, v] in right-handed Y-up space.
    /// </summary>
    public required float[] InterleavedVertices { get; init; }
    public required uint[] Indices { get; init; }
    public required List<MeshSectionData> Sections { get; init; }
    public int VertexCount => InterleavedVertices.Length / 8;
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
        if (interleavedVertices.Length < 8)
            return (Vector3.Zero, Vector3.Zero, Vector3.Zero, 1.0f);

        float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;

        for (int i = 0; i + 7 < interleavedVertices.Length; i += 8)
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
}
