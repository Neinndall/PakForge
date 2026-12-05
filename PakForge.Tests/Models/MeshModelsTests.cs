using System.Numerics;
using PakForge.Controls;
using PakForge.Views.Models;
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

    [Fact]
    public void AnimationTrackData_InterpolatesPositionAndRotationBetweenFrames()
    {
        var track = new AnimationTrackData
        {
            BoneName = "root",
            PositionsUe = [new Vector3(0, 0, 0), new Vector3(10, 20, 30)],
            RotationsUe = [Quaternion.Identity, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f)],
            ScalesUe = [Vector3.One, new Vector3(2, 2, 2)]
        };

        var (pos, rot, scale) = track.Sample(0.5f, Vector3.Zero, Quaternion.Identity, Vector3.One);

        Assert.Equal(5f, pos.X, 2);
        Assert.Equal(10f, pos.Y, 2);
        Assert.Equal(15f, pos.Z, 2);
        Assert.Equal(1.5f, scale.X, 2);
        Assert.True(MathF.Abs(rot.Length() - 1f) < 0.001f);
    }

    [Fact]
    public void ComputeSkinMatricesOpenGl_ReturnsIdentityForBindPose()
    {
        var bindGlobal = Matrix4x4.CreateTranslation(0, 0, 100);
        Matrix4x4.Invert(bindGlobal, out var invBind);

        var mesh = new MeshPreviewData
        {
            Name = "TestSkel",
            AssetPath = "Content/TestSkel.uasset",
            MeshKind = "SkeletalMesh",
            BoneCount = 1,
            Bones =
            [
                new MeshBoneData
                {
                    Index = 0,
                    Name = "root",
                    ParentIndex = -1,
                    BindPositionUe = new Vector3(0, 0, 100),
                    BindRotationUe = Quaternion.Identity,
                    BindScaleUe = Vector3.One,
                    InverseBindUe = invBind
                }
            ],
            Lods = [],
            Materials = [],
            BoundsMin = Vector3.Zero,
            BoundsMax = Vector3.One,
            BoundsCenter = Vector3.Zero,
            BoundsRadius = 1f
        };

        var mats = mesh.ComputeSkinMatricesOpenGl(null, 0f);
        Assert.Single(mats);
        Assert.Equal(Matrix4x4.Identity, mats[0]);
    }

    [Fact]
    public void ComputeSkinMatricesOpenGl_MapsUnrealZDeltaToOpenGlYDelta()
    {
        var bindPos = new Vector3(0, 0, 100);
        Matrix4x4.Invert(Matrix4x4.CreateTranslation(bindPos), out var invBind);

        var mesh = new MeshPreviewData
        {
            Name = "TestSkel",
            AssetPath = "Content/TestSkel.uasset",
            MeshKind = "SkeletalMesh",
            BoneCount = 1,
            Bones =
            [
                new MeshBoneData
                {
                    Index = 0,
                    Name = "root",
                    ParentIndex = -1,
                    BindPositionUe = bindPos,
                    BindRotationUe = Quaternion.Identity,
                    BindScaleUe = Vector3.One,
                    InverseBindUe = invBind
                }
            ],
            Lods = [],
            Materials = [],
            BoundsMin = Vector3.Zero,
            BoundsMax = Vector3.One,
            BoundsCenter = Vector3.Zero,
            BoundsRadius = 1f
        };

        var clip = new AnimationClipData
        {
            Name = "Jump",
            AssetPath = "Content/Jump.uasset",
            FrameCount = 2,
            FrameRate = 30f,
            Duration = 1f / 30f,
            TracksByBone = new Dictionary<string, AnimationTrackData>(StringComparer.OrdinalIgnoreCase)
            {
                ["root"] = new AnimationTrackData
                {
                    BoneName = "root",
                    PositionsUe = [bindPos, new Vector3(0, 0, 125)],
                    RotationsUe = [Quaternion.Identity],
                    ScalesUe = [Vector3.One]
                }
            }
        };

        var mats = mesh.ComputeSkinMatricesOpenGl(clip, 1f);
        var vertGl = MeshPreviewData.UnrealPositionToOpenGl(0, 0, 100); // (0, 100, 0)
        var skinnedGl = Vector3.Transform(vertGl, mats[0]);

        Assert.Equal(0f, skinnedGl.X, 2);
        Assert.Equal(125f, skinnedGl.Y, 2); // +25 in UE Z became +25 in OpenGL Y
        Assert.Equal(0f, skinnedGl.Z, 2);
    }

    [Fact]
    public void CombineSceneBounds_AppliesActorWorldTransformsForWorldMaps()
    {
        var rockMesh = new MeshPreviewData
        {
            Name = "Rock",
            AssetPath = "Content/Rock.uasset",
            MeshKind = "StaticMesh",
            Lods = [],
            Materials = [],
            BoundsMin = new Vector3(-5f, -5f, -5f),
            BoundsMax = new Vector3(5f, 5f, 5f),
            BoundsCenter = Vector3.Zero,
            BoundsRadius = 8.66f
        };

        // Actor placed at Unreal (100, 200, 50) -> OpenGL (100, 50, 200)
        var worldGl = MeshPreviewData.UnrealTransformToOpenGlMatrix(
            new Vector3(100f, 200f, 50f),
            Quaternion.Identity,
            Vector3.One);

        var entry = new SceneMeshEntry
        {
            Mesh = rockMesh,
            CustomId = "Map#0",
            CustomName = "RockActor",
            WorldMatrixOpenGl = worldGl
        };

        var (min, max, center, _) = MeshPreviewData.CombineSceneBounds([entry]);
        Assert.Equal(100f, center.X, 2);
        Assert.Equal(50f, center.Y, 2);
        Assert.Equal(200f, center.Z, 2);
        Assert.Equal(95f, min.X, 2);
        Assert.Equal(55f, max.Y, 2);
    }

    [Fact]
    public void RayIntersectsAabb_DetectsDirectHitAndMissAccurately()
    {
        var min = new Vector3(-10, -10, -10);
        var max = new Vector3(10, 10, 10);

        bool hit = MeshPreviewData.RayIntersectsAabb(new Vector3(0, 0, -50), Vector3.UnitZ, min, max, out float dist);
        Assert.True(hit);
        Assert.Equal(40f, dist, 2);

        bool miss = MeshPreviewData.RayIntersectsAabb(new Vector3(25, 0, -50), Vector3.UnitZ, min, max, out _);
        Assert.False(miss);
    }
}
