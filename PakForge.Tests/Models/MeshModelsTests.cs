using System.Numerics;
using PakForge.Controls;
using PakForge.Models;
using Xunit;

namespace PakForge.Tests.Models;

public class MeshModelsTests
{
    [Fact]
    public void ComputeBounds_CalculatesMinMaxCenterAndRadius()
    {
        // Two vertices (12 floats each): (-10, 0, -20) and (30, 40, 20)
        float[] verts =
        [
            -10f, 0f, -20f, 0f, 1f, 0f, 1f, 0f, 0f, 1f, 0f, 0f,
             30f, 40f, 20f, 0f, 1f, 0f, 1f, 0f, 0f, 1f, 1f, 1f
        ];

        var (min, max, center, radius) = MeshPreviewData.ComputeBounds(verts);

        Assert.Equal(new Vector3(-10f, 0f, -20f), min);
        Assert.Equal(new Vector3(30f, 40f, 20f), max);
        Assert.Equal(new Vector3(10f, 20f, 0f), center);
        Assert.True(radius > 34.6f && radius < 34.7f);
    }

    [Fact]
    public void ComputeBounds_EmptyVertices_ReturnsSafeDefaults()
    {
        var (min, max, center, radius) = MeshPreviewData.ComputeBounds([]);

        Assert.Equal(Vector3.Zero, min);
        Assert.Equal(Vector3.Zero, max);
        Assert.Equal(Vector3.Zero, center);
        Assert.Equal(1.0f, radius);
    }

    [Fact]
    public void UnrealToOpenGl_MapsZUpToYUpAndNormalizesNormal()
    {
        var pos = MeshPreviewData.UnrealPositionToOpenGl(10f, 20f, 30f);
        Assert.Equal(new Vector3(10f, 30f, 20f), pos);

        var normal = MeshPreviewData.UnrealNormalToOpenGl(0f, 0f, 5f);
        Assert.Equal(Vector3.UnitY, normal);

        var fallback = MeshPreviewData.UnrealNormalToOpenGl(0f, 0f, 0f);
        Assert.Equal(Vector3.UnitY, fallback);
    }

    [Fact]
    public void BuildWireframeIndices_GeneratesThreeEdgesPerTriangle()
    {
        uint[] tris = [0, 1, 2, 2, 3, 0];
        var wire = MeshViewportControl.BuildWireframeIndices(tris);

        Assert.Equal(12, wire.Length);
        Assert.Equal(new uint[] { 0, 1, 1, 2, 2, 0, 2, 3, 3, 0, 0, 2 }, wire);
    }

    [Fact]
    public void MeshLodData_ReportsAccurateVertexAndTriangleCounts()
    {
        var lod = new MeshLodData
        {
            LodIndex = 0,
            Label = "LOD0 (1 tris)",
            InterleavedVertices = new float[3 * MeshLodData.VertexStrideFloats], // 3 vertices * 12 floats
            Indices = [0, 1, 2],
            Sections = []
        };

        Assert.Equal(3, lod.VertexCount);
        Assert.Equal(1, lod.TriangleCount);
    }

    [Fact]
    public void UnrealTangentToOpenGl_NormalizesAndFlipsHandedness()
    {
        var t = MeshPreviewData.UnrealTangentToOpenGl(0f, 0f, 4f, 1f);
        Assert.Equal(new Vector4(0f, 1f, 0f, -1f), t);

        var tNeg = MeshPreviewData.UnrealTangentToOpenGl(2f, 0f, 0f, -1f);
        Assert.Equal(new Vector4(1f, 0f, 0f, 1f), tNeg);
    }

    [Fact]
    public void CombineBounds_MergesMultipleScenePartsAccurately()
    {
        var legs = new MeshPreviewData
        {
            Name = "Legs",
            AssetPath = "Content/Legs.uasset",
            MeshKind = "SkeletalMesh",
            Lods = [],
            Materials = [],
            BoundsMin = new Vector3(-20f, 0f, -15f),
            BoundsMax = new Vector3(20f, 90f, 15f),
            BoundsCenter = new Vector3(0f, 45f, 0f),
            BoundsRadius = 50f
        };

        var head = new MeshPreviewData
        {
            Name = "Head",
            AssetPath = "Content/Head.uasset",
            MeshKind = "SkeletalMesh",
            Lods = [],
            Materials = [],
            BoundsMin = new Vector3(-12f, 150f, -12f),
            BoundsMax = new Vector3(12f, 180f, 12f),
            BoundsCenter = new Vector3(0f, 165f, 0f),
            BoundsRadius = 20f
        };

        var (min, max, center, radius) = MeshPreviewData.CombineBounds([legs, head]);

        Assert.Equal(new Vector3(-20f, 0f, -15f), min);
        Assert.Equal(new Vector3(20f, 180f, 15f), max);
        Assert.Equal(new Vector3(0f, 90f, 0f), center);
        Assert.True(radius > 93f && radius < 94f);
    }
}
