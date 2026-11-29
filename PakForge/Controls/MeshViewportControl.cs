using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Input;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Rendering;
using PakForge.Models;

namespace PakForge.Controls;

public sealed class MeshViewportControl : OpenGlControlBase, ICustomHitTest
{
    // OpenGL constants (compatible with OpenGL ES 3.0 / ANGLE and Desktop OpenGL 3.3 Core)
    private const int GL_DEPTH_BUFFER_BIT = 0x00000100;
    private const int GL_COLOR_BUFFER_BIT = 0x00004000;
    private const int GL_LINES = 0x0001;
    private const int GL_TRIANGLES = 0x0004;
    private const int GL_LEQUAL = 0x0203;
    private const int GL_SRC_ALPHA = 0x0302;
    private const int GL_ONE_MINUS_SRC_ALPHA = 0x0303;
    private const int GL_CULL_FACE = 0x0B44;
    private const int GL_DEPTH_TEST = 0x0B71;
    private const int GL_BLEND = 0x0BE2;
    private const int GL_TEXTURE_2D = 0x0DE1;
    private const int GL_UNSIGNED_BYTE = 0x1401;
    private const int GL_UNSIGNED_INT = 0x1405;
    private const int GL_FLOAT = 0x1406;
    private const int GL_RGBA = 0x1908;
    private const int GL_LINEAR = 0x2601;
    private const int GL_LINEAR_MIPMAP_LINEAR = 0x2703;
    private const int GL_TEXTURE_MAG_FILTER = 0x2800;
    private const int GL_TEXTURE_MIN_FILTER = 0x2801;
    private const int GL_TEXTURE_WRAP_S = 0x2802;
    private const int GL_TEXTURE_WRAP_T = 0x2803;
    private const int GL_REPEAT = 0x2901;
    private const int GL_POLYGON_OFFSET_FILL = 0x8037;
    private const int GL_TEXTURE0 = 0x84C0;
    private const int GL_ARRAY_BUFFER = 0x8892;
    private const int GL_ELEMENT_ARRAY_BUFFER = 0x8893;
    private const int GL_STATIC_DRAW = 0x88E4;
    private const int GL_FRAGMENT_SHADER = 0x8B30;
    private const int GL_VERTEX_SHADER = 0x8B31;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void GlUniform1iDelegate(int location, int v0);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void GlUniform3fDelegate(int location, float v0, float v1, float v2);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void GlUniform4fDelegate(int location, float v0, float v1, float v2, float v3);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void GlBlendFuncDelegate(int sfactor, int dfactor);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void GlPolygonOffsetDelegate(float factor, float units);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void GlGenerateMipmapDelegate(int target);

    private sealed class GpuMaterialTextures
    {
        public int AlbedoTex { get; set; }
        public int NormalTex { get; set; }
        public int OrmTex { get; set; }
        public int OcclusionTex { get; set; }
        public int EmissiveTex { get; set; }
        public int OpacityTex { get; set; }

        public void Dispose(GlInterface gl)
        {
            if (AlbedoTex != 0) { gl.DeleteTexture(AlbedoTex); AlbedoTex = 0; }
            if (NormalTex != 0) { gl.DeleteTexture(NormalTex); NormalTex = 0; }
            if (OrmTex != 0) { gl.DeleteTexture(OrmTex); OrmTex = 0; }
            if (OcclusionTex != 0) { gl.DeleteTexture(OcclusionTex); OcclusionTex = 0; }
            if (EmissiveTex != 0) { gl.DeleteTexture(EmissiveTex); EmissiveTex = 0; }
            if (OpacityTex != 0) { gl.DeleteTexture(OpacityTex); OpacityTex = 0; }
        }
    }

    private sealed class GpuMeshResource
    {
        public required MeshPreviewData Mesh { get; init; }
        public int UploadedLodIndex { get; set; } = -1;
        public int Vao { get; set; }
        public int Vbo { get; set; }
        public int BoneVbo { get; set; }
        public bool HasSkinning { get; set; }
        public int Ebo { get; set; }
        public int WireEbo { get; set; }
        public int WireIndexCount { get; set; }
        public List<MeshSectionData> Sections { get; set; } = [];
        public Dictionary<int, GpuMaterialTextures> MaterialTextures { get; } = new();
    }

    public static readonly StyledProperty<MeshPreviewData?> MeshDataProperty =
        AvaloniaProperty.Register<MeshViewportControl, MeshPreviewData?>(nameof(MeshData));

    public static readonly StyledProperty<IReadOnlyList<SceneMeshEntry>?> SceneMeshesProperty =
        AvaloniaProperty.Register<MeshViewportControl, IReadOnlyList<SceneMeshEntry>?>(nameof(SceneMeshes));

    public static readonly StyledProperty<int> SceneVersionProperty =
        AvaloniaProperty.Register<MeshViewportControl, int>(nameof(SceneVersion), 0);

    public static readonly StyledProperty<int> SelectedLodIndexProperty =
        AvaloniaProperty.Register<MeshViewportControl, int>(nameof(SelectedLodIndex), 0);

    public static readonly StyledProperty<MeshShadingMode> ShadingModeProperty =
        AvaloniaProperty.Register<MeshViewportControl, MeshShadingMode>(nameof(ShadingMode), MeshShadingMode.Textured);

    public static readonly StyledProperty<bool> ShowWireframeOverlayProperty =
        AvaloniaProperty.Register<MeshViewportControl, bool>(nameof(ShowWireframeOverlay), false);

    public static readonly StyledProperty<bool> ShowGridProperty =
        AvaloniaProperty.Register<MeshViewportControl, bool>(nameof(ShowGrid), true);

    public static readonly StyledProperty<double> ExposureProperty =
        AvaloniaProperty.Register<MeshViewportControl, double>(nameof(Exposure), 1.0);

    public static readonly StyledProperty<AnimationClipData?> ActiveAnimationProperty =
        AvaloniaProperty.Register<MeshViewportControl, AnimationClipData?>(nameof(ActiveAnimation));

    public static readonly StyledProperty<double> AnimationFrameProperty =
        AvaloniaProperty.Register<MeshViewportControl, double>(nameof(AnimationFrame), 0.0);

    public MeshPreviewData? MeshData
    {
        get => GetValue(MeshDataProperty);
        set => SetValue(MeshDataProperty, value);
    }

    public IReadOnlyList<SceneMeshEntry>? SceneMeshes
    {
        get => GetValue(SceneMeshesProperty);
        set => SetValue(SceneMeshesProperty, value);
    }

    public int SceneVersion
    {
        get => GetValue(SceneVersionProperty);
        set => SetValue(SceneVersionProperty, value);
    }

    public int SelectedLodIndex
    {
        get => GetValue(SelectedLodIndexProperty);
        set => SetValue(SelectedLodIndexProperty, value);
    }

    public MeshShadingMode ShadingMode
    {
        get => GetValue(ShadingModeProperty);
        set => SetValue(ShadingModeProperty, value);
    }

    public bool ShowWireframeOverlay
    {
        get => GetValue(ShowWireframeOverlayProperty);
        set => SetValue(ShowWireframeOverlayProperty, value);
    }

    public bool ShowGrid
    {
        get => GetValue(ShowGridProperty);
        set => SetValue(ShowGridProperty, value);
    }

    public double Exposure
    {
        get => GetValue(ExposureProperty);
        set => SetValue(ExposureProperty, value);
    }

    public AnimationClipData? ActiveAnimation
    {
        get => GetValue(ActiveAnimationProperty);
        set => SetValue(ActiveAnimationProperty, value);
    }

    public double AnimationFrame
    {
        get => GetValue(AnimationFrameProperty);
        set => SetValue(AnimationFrameProperty, value);
    }

    private const int MaxSkinBones = 220;

    // GL state
    private bool _glReady;
    private GlUniform1iDelegate? _glUniform1i;
    private GlUniform3fDelegate? _glUniform3f;
    private GlUniform4fDelegate? _glUniform4f;
    private GlBlendFuncDelegate? _glBlendFunc;
    private GlPolygonOffsetDelegate? _glPolygonOffset;
    private GlGenerateMipmapDelegate? _glGenerateMipmap;

    private int _meshProgram;
    private int _uMvp = -1;
    private int _uHasSkinning = -1;
    private int _uBoneMatrices = -1;
    private int _uCameraPos = -1;
    private int _uKeyDir = -1;
    private int _uFillDir = -1;
    private int _uRimDir = -1;
    private int _uBaseColor = -1;
    private int _uEmissiveColor = -1;
    private int _uRoughness = -1;
    private int _uMetallic = -1;
    private int _uAlphaCutoff = -1;
    private int _uExposure = -1;
    private int _uOrmChannels = -1;
    private int _uShadingMode = -1;
    private int _uShadingProfile = -1;
    private int _uHasAlbedoTex = -1;
    private int _uHasNormalTex = -1;
    private int _uHasOrmTex = -1;
    private int _uHasOcclusionTex = -1;
    private int _uHasEmissiveTex = -1;
    private int _uHasOpacityTex = -1;
    private int _uUseAlphaCutout = -1;
    private int _uIsTranslucent = -1;
    private int _uAlbedoTex = -1;
    private int _uNormalTex = -1;
    private int _uOrmTex = -1;
    private int _uOcclusionTex = -1;
    private int _uEmissiveTex = -1;
    private int _uOpacityTex = -1;
    private int _uWireColor = -1;

    private int _gridProgram;
    private int _uGridMvp = -1;

    private int _whiteTexture;
    private readonly Dictionary<string, GpuMeshResource> _gpuMeshes = new(StringComparer.OrdinalIgnoreCase);

    private int _gridVao;
    private int _gridVbo;
    private int _gridVertexCount;

    private bool _sceneDirty = true;
    private string? _lastSingleMeshId;
    private int _lastMeshCount;

    // Orbit camera state
    private float _yaw = 0.65f;
    private float _pitch = 0.30f;
    private float _distance = 250f;
    private Vector3 _target = Vector3.Zero;
    private float _boundsRadius = 100f;

    // Pointer interaction
    private bool _isOrbiting;
    private bool _isPanning;
    private Point _lastPointerPos;

    static MeshViewportControl()
    {
        MeshDataProperty.Changed.AddClassHandler<MeshViewportControl>((ctrl, _) => ctrl.OnSceneUpdated());
        SceneMeshesProperty.Changed.AddClassHandler<MeshViewportControl>((ctrl, _) => ctrl.OnSceneUpdated());
        SceneVersionProperty.Changed.AddClassHandler<MeshViewportControl>((ctrl, _) => ctrl.OnSceneUpdated());
        SelectedLodIndexProperty.Changed.AddClassHandler<MeshViewportControl>((ctrl, _) => ctrl.OnLodChanged());
        ShadingModeProperty.Changed.AddClassHandler<MeshViewportControl>((ctrl, _) => ctrl.RequestNextFrameRendering());
        ShowWireframeOverlayProperty.Changed.AddClassHandler<MeshViewportControl>((ctrl, _) => ctrl.RequestNextFrameRendering());
        ShowGridProperty.Changed.AddClassHandler<MeshViewportControl>((ctrl, _) => ctrl.RequestNextFrameRendering());
        ExposureProperty.Changed.AddClassHandler<MeshViewportControl>((ctrl, _) => ctrl.RequestNextFrameRendering());
        ActiveAnimationProperty.Changed.AddClassHandler<MeshViewportControl>((ctrl, _) => ctrl.RequestNextFrameRendering());
        AnimationFrameProperty.Changed.AddClassHandler<MeshViewportControl>((ctrl, _) => ctrl.RequestNextFrameRendering());
    }

    public MeshViewportControl()
    {
        Focusable = true;
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    public bool HitTest(Point point) => true;

    private List<SceneMeshEntry> GetActiveEntries()
    {
        if (SceneMeshes is { Count: > 0 } scene)
            return scene.ToList();

        if (MeshData != null)
            return [new SceneMeshEntry { Mesh = MeshData, IsVisible = true }];

        return [];
    }

    public void ResetCamera()
    {
        var entries = GetActiveEntries();
        if (entries.Count > 0)
        {
            var (_, _, center, radius) = MeshPreviewData.CombineBounds(entries.Select(e => e.Mesh));
            _target = center;
            _boundsRadius = Math.Max(radius, 0.5f);
        }
        else
        {
            _target = Vector3.Zero;
            _boundsRadius = 100f;
        }

        _yaw = 0.65f;
        _pitch = 0.30f;
        _distance = _boundsRadius * 2.55f;
        RequestNextFrameRendering();
    }

    private void OnSceneUpdated()
    {
        _sceneDirty = true;
        var entries = GetActiveEntries();

        if (entries.Count == 1)
        {
            var id = entries[0].Id;
            if (_lastMeshCount != 1 || !string.Equals(_lastSingleMeshId, id, StringComparison.OrdinalIgnoreCase))
            {
                _lastSingleMeshId = id;
                _lastMeshCount = 1;
                ResetCamera();
                return;
            }
        }
        else if (entries.Count > 1)
        {
            var (_, _, center, radius) = MeshPreviewData.CombineBounds(entries.Select(e => e.Mesh));
            var safeRadius = Math.Max(radius, 0.5f);
            if (entries.Count != _lastMeshCount && (safeRadius > _boundsRadius * 1.2f || Vector3.Distance(center, _target) > _boundsRadius * 0.6f))
            {
                _target = center;
                _boundsRadius = safeRadius;
                _distance = _boundsRadius * 2.55f;
            }
            else
            {
                _boundsRadius = safeRadius;
            }
            _lastSingleMeshId = null;
            _lastMeshCount = entries.Count;
        }
        else
        {
            _lastSingleMeshId = null;
            _lastMeshCount = 0;
        }

        RequestNextFrameRendering();
    }

    private void OnLodChanged()
    {
        _sceneDirty = true;
        RequestNextFrameRendering();
    }

    public static uint[] BuildWireframeIndices(uint[] triangleIndices)
    {
        int triCount = triangleIndices.Length / 3;
        var wire = new uint[triCount * 6];
        for (int t = 0; t < triCount; t++)
        {
            uint i0 = triangleIndices[t * 3];
            uint i1 = triangleIndices[t * 3 + 1];
            uint i2 = triangleIndices[t * 3 + 2];
            int w = t * 6;
            wire[w] = i0;
            wire[w + 1] = i1;
            wire[w + 2] = i1;
            wire[w + 3] = i2;
            wire[w + 4] = i2;
            wire[w + 5] = i0;
        }
        return wire;
    }

    protected override unsafe void OnOpenGlInit(GlInterface gl)
    {
        base.OnOpenGlInit(gl);

        _glUniform1i = GetProc<GlUniform1iDelegate>(gl, "glUniform1i");
        _glUniform3f = GetProc<GlUniform3fDelegate>(gl, "glUniform3f");
        _glUniform4f = GetProc<GlUniform4fDelegate>(gl, "glUniform4f");
        _glBlendFunc = GetProc<GlBlendFuncDelegate>(gl, "glBlendFunc");
        _glPolygonOffset = GetProc<GlPolygonOffsetDelegate>(gl, "glPolygonOffset");
        _glGenerateMipmap = GetProc<GlGenerateMipmapDelegate>(gl, "glGenerateMipmap");

        bool isEs = GlVersion.Type == GlProfileType.OpenGLES;
        string header = isEs
            ? "#version 300 es\nprecision highp float;\n"
            : "#version 330 core\n";

        string meshVert = header + """
            layout(location = 0) in vec3 aPos;
            layout(location = 1) in vec3 aNormal;
            layout(location = 2) in vec4 aTangent;
            layout(location = 3) in vec2 aUv;
            layout(location = 4) in vec4 aBoneIds;
            layout(location = 5) in vec4 aBoneWeights;

            uniform mat4 uMvp;
            uniform int uHasSkinning;
            uniform mat4 uBoneMatrices[220];

            out vec3 vWorldPos;
            out vec3 vNormal;
            out vec4 vTangent;
            out vec2 vUv;

            void main()
            {
                vec3 pos = aPos;
                vec3 nrm = aNormal;
                vec3 tng = aTangent.xyz;

                if (uHasSkinning == 1)
                {
                    mat4 skin = mat4(0.0);
                    if (aBoneWeights.x > 0.0) skin += uBoneMatrices[clamp(int(aBoneIds.x + 0.5), 0, 219)] * aBoneWeights.x;
                    if (aBoneWeights.y > 0.0) skin += uBoneMatrices[clamp(int(aBoneIds.y + 0.5), 0, 219)] * aBoneWeights.y;
                    if (aBoneWeights.z > 0.0) skin += uBoneMatrices[clamp(int(aBoneIds.z + 0.5), 0, 219)] * aBoneWeights.z;
                    if (aBoneWeights.w > 0.0) skin += uBoneMatrices[clamp(int(aBoneIds.w + 0.5), 0, 219)] * aBoneWeights.w;

                    pos = (skin * vec4(aPos, 1.0)).xyz;
                    mat3 skin3 = mat3(skin);
                    vec3 sn = skin3 * aNormal;
                    vec3 st = skin3 * aTangent.xyz;
                    nrm = length(sn) > 0.0001 ? normalize(sn) : aNormal;
                    tng = length(st) > 0.0001 ? normalize(st) : aTangent.xyz;
                }

                vWorldPos = pos;
                vNormal = nrm;
                vTangent = vec4(tng, aTangent.w);
                vUv = aUv;
                gl_Position = uMvp * vec4(pos, 1.0);
            }
            """;

        string meshFrag = header + """
            in vec3 vWorldPos;
            in vec3 vNormal;
            in vec4 vTangent;
            in vec2 vUv;

            uniform vec3 uCameraPos;
            uniform vec3 uKeyDir;
            uniform vec3 uFillDir;
            uniform vec3 uRimDir;
            uniform vec4 uBaseColor;
            uniform vec3 uEmissiveColor;
            uniform float uRoughness;
            uniform float uMetallic;
            uniform float uAlphaCutoff;
            uniform float uExposure;
            uniform vec3 uOrmChannels;
            uniform int uShadingMode;
            uniform int uShadingProfile;
            uniform int uHasAlbedoTex;
            uniform int uHasNormalTex;
            uniform int uHasOrmTex;
            uniform int uHasOcclusionTex;
            uniform int uHasEmissiveTex;
            uniform int uHasOpacityTex;
            uniform int uUseAlphaCutout;
            uniform int uIsTranslucent;
            uniform sampler2D uAlbedoTex;
            uniform sampler2D uNormalTex;
            uniform sampler2D uOrmTex;
            uniform sampler2D uOcclusionTex;
            uniform sampler2D uEmissiveTex;
            uniform sampler2D uOpacityTex;
            uniform vec4 uWireColor;

            out vec4 FragColor;

            const float PI = 3.14159265359;

            float pickChannel(vec3 v, float idx, float fallback)
            {
                if (idx < -0.5) return fallback;
                if (idx < 0.5) return v.r;
                if (idx < 1.5) return v.g;
                return v.b;
            }

            float distributionGGX(vec3 N, vec3 H, float roughness)
            {
                float a = roughness * roughness;
                float a2 = a * a;
                float NdotH = max(dot(N, H), 0.0);
                float denom = (NdotH * NdotH * (a2 - 1.0) + 1.0);
                return a2 / max(PI * denom * denom, 0.0001);
            }

            float geometrySchlickGGX(float NdotV, float roughness)
            {
                float r = roughness + 1.0;
                float k = (r * r) / 8.0;
                return NdotV / max(NdotV * (1.0 - k) + k, 0.0001);
            }

            float geometrySmith(vec3 N, vec3 V, vec3 L, float roughness)
            {
                return geometrySchlickGGX(max(dot(N, V), 0.0), roughness)
                     * geometrySchlickGGX(max(dot(N, L), 0.0), roughness);
            }

            vec3 fresnelSchlick(float cosTheta, vec3 F0)
            {
                return F0 + (1.0 - F0) * pow(clamp(1.0 - cosTheta, 0.0, 1.0), 5.0);
            }

            // Roughness-attenuated Fresnel for ambient IBL (prevents fake chrome/gray halo on matte skin, cloth, and hair)
            vec3 fresnelSchlickRoughness(float cosTheta, vec3 F0, float roughness)
            {
                return F0 + (max(vec3(1.0 - roughness), F0) - F0) * pow(clamp(1.0 - cosTheta, 0.0, 1.0), 5.0);
            }

            vec3 evalPbrLight(vec3 N, vec3 V, vec3 L, vec3 radiance, vec3 albedo, float roughness, float metallic, vec3 F0)
            {
                float NdotL = max(dot(N, L), 0.0);
                if (NdotL <= 0.0) return vec3(0.0);
                vec3 H = normalize(V + L);
                float D = distributionGGX(N, H, roughness);
                float G = geometrySmith(N, V, L, roughness);
                vec3 F = fresnelSchlick(max(dot(H, V), 0.0), F0);

                vec3 spec = (D * G * F) / max(4.0 * max(dot(N, V), 0.0) * NdotL, 0.001);
                vec3 kD = (vec3(1.0) - F) * (1.0 - metallic);
                return (kD * albedo / PI + spec) * radiance * NdotL;
            }

            // Kajiya-Kay anisotropic hair highlight along strand bitangent
            float strandSpec(vec3 T, vec3 V, vec3 L, float exponent)
            {
                vec3 H = normalize(L + V);
                float dotTH = dot(T, H);
                float sinTH = sqrt(max(0.0, 1.0 - dotTH * dotTH));
                float dirAtten = smoothstep(-1.0, 0.0, dotTH);
                return dirAtten * pow(sinTH, exponent);
            }

            vec3 acesFilmic(vec3 x)
            {
                const float a = 2.51;
                const float b = 0.03;
                const float c = 2.43;
                const float d = 0.59;
                const float e = 0.14;
                return clamp((x * (a * x + b)) / (x * (c * x + d) + e), 0.0, 1.0);
            }

            void main()
            {
                if (uShadingMode == 4)
                {
                    FragColor = uWireColor;
                    return;
                }

                if (uShadingMode == 2)
                {
                    FragColor = vec4(0.055, 0.075, 0.115, 1.0);
                    return;
                }

                // Orthonormal TBN frame for tangent-space normal mapping & anisotropic hair
                vec3 Ngeom = normalize(vNormal);
                if (!gl_FrontFacing) Ngeom = -Ngeom;

                vec3 T = vTangent.xyz - dot(vTangent.xyz, Ngeom) * Ngeom;
                float tLen = length(T);
                T = tLen > 0.0001 ? T / tLen : normalize(abs(Ngeom.y) < 0.99 ? cross(vec3(0.0, 1.0, 0.0), Ngeom) : cross(vec3(1.0, 0.0, 0.0), Ngeom));
                vec3 B = normalize(cross(Ngeom, T) * vTangent.w);

                vec3 N = Ngeom;
                if (uHasNormalTex == 1 && uShadingMode != 1)
                {
                    vec2 nXY = texture(uNormalTex, vUv).rg * 2.0 - 1.0;
                    nXY.y = -nXY.y; // Unreal DirectX normal convention -> OpenGL
                    float nZ = sqrt(max(0.0, 1.0 - dot(nXY, nXY)));
                    N = normalize(T * nXY.x + B * nXY.y + Ngeom * nZ);
                }

                if (uShadingMode == 3)
                {
                    FragColor = vec4(N * 0.5 + 0.5, 1.0);
                    return;
                }

                vec3 V = normalize(uCameraPos - vWorldPos);
                vec3 keyDir  = normalize(uKeyDir);
                vec3 fillDir = normalize(uFillDir);
                vec3 rimDir  = normalize(uRimDir);

                if (uShadingMode == 1)
                {
                    // Clean Studio Clay mode
                    vec3 clay = vec3(0.46, 0.50, 0.56);
                    vec3 F0 = vec3(0.04);
                    vec3 lo = evalPbrLight(N, V, keyDir,  vec3(2.3, 2.25, 2.18), clay, 0.62, 0.0, F0)
                            + evalPbrLight(N, V, fillDir, vec3(0.85, 0.98, 1.15), clay, 0.62, 0.0, F0)
                            + evalPbrLight(N, V, rimDir,  vec3(0.95, 1.05, 1.25), clay, 0.62, 0.0, F0);
                    float hemi = N.y * 0.5 + 0.5;
                    vec3 amb = clay * mix(vec3(0.10, 0.12, 0.16), vec3(0.32, 0.36, 0.42), hemi);
                    vec3 col = pow(acesFilmic(lo + amb), vec3(1.0 / 2.2));
                    FragColor = vec4(col, 1.0);
                    return;
                }

                // Sample BaseColor & Opacity
                vec4 albedoTexel = uHasAlbedoTex == 1 ? texture(uAlbedoTex, vUv) : vec4(1.0);
                float alpha = albedoTexel.a;
                if (uHasOpacityTex == 1)
                {
                    vec4 op = texture(uOpacityTex, vUv);
                    alpha = (op.r < 0.999 || op.g < 0.999) ? op.r : op.a;
                }

                if (uUseAlphaCutout == 1 && uIsTranslucent == 0)
                {
                    if (alpha < uAlphaCutoff)
                        discard;
                }
                else if (uIsTranslucent == 1 && alpha < 0.02)
                {
                    discard;
                }

                // Shading mode 5: Unlit (raw texture albedo without lights)
                if (uShadingMode == 5)
                {
                    float outAlpha = uIsTranslucent == 1 ? alpha * uBaseColor.a : 1.0;
                    FragColor = vec4(clamp(albedoTexel.rgb * uBaseColor.rgb, 0.0, 1.0), outAlpha);
                    return;
                }

                vec3 albedo = pow(max(albedoTexel.rgb, vec3(0.0)), vec3(2.2)) * pow(max(uBaseColor.rgb, vec3(0.0)), vec3(2.2));

                // Sample PBR material maps (AO, Roughness, Metallic, Emissive)
                float ao = 1.0;
                float roughness = clamp(uRoughness, 0.06, 0.98);
                float metallic = clamp(uMetallic, 0.0, 1.0);

                if (uHasOrmTex == 1)
                {
                    vec3 orm = texture(uOrmTex, vUv).rgb;
                    ao = pickChannel(orm, uOrmChannels.x, 1.0);
                    roughness = clamp(pickChannel(orm, uOrmChannels.y, roughness), 0.08, 0.98);
                    metallic = clamp(pickChannel(orm, uOrmChannels.z, metallic), 0.0, 1.0);
                }
                if (uHasOcclusionTex == 1)
                {
                    ao *= texture(uOcclusionTex, vUv).r;
                }
                // Hair, Skin, Foliage, and Eyes are dielectrics (never metallic)
                if (uShadingProfile == 1 || uShadingProfile == 2 || uShadingProfile == 3 || uShadingProfile == 5)
                {
                    metallic = 0.0;
                }

                vec3 emissive = uEmissiveColor;
                if (uHasEmissiveTex == 1)
                {
                    emissive += pow(max(texture(uEmissiveTex, vUv).rgb, vec3(0.0)), vec3(2.2)) * 1.6;
                }

                // Profile 4: Unlit
                if (uShadingProfile == 4)
                {
                    vec3 unlitCol = pow(acesFilmic((albedo + emissive) * uExposure), vec3(1.0 / 2.2));
                    FragColor = vec4(unlitCol, 1.0);
                    return;
                }

                vec3 keyRad  = vec3(2.15, 2.10, 2.04);
                vec3 fillRad = vec3(0.45, 0.48, 0.54);
                vec3 rimRad  = vec3(0.70, 0.76, 0.86);

                vec3 F0 = mix(vec3(0.04), albedo, metallic);
                vec3 lo = vec3(0.0);

                if (uShadingProfile == 1)
                {
                    // Hair (subtle NdotL-masked Kajiya-Kay highlight + soft wrap diffuse, no silver blowout)
                    vec3 hairT = normalize(B + N * 0.12);
                    vec3 hairT2 = normalize(B - N * 0.14);
                    float kWrap = clamp((dot(N, keyDir) + 0.45) / 1.45, 0.0, 1.0);
                    float fWrap = clamp((dot(N, fillDir) + 0.45) / 1.45, 0.0, 1.0);
                    float kMask = max(dot(N, keyDir), 0.0);

                    vec3 diff = albedo * (kWrap * keyRad * 0.46 + fWrap * fillRad * 0.40);
                    float spec1 = strandSpec(hairT, V, keyDir, 84.0) * 0.07 * kMask;
                    float spec2 = strandSpec(hairT2, V, keyDir, 36.0) * 0.09 * kMask;
                    vec3 specCol = mix(vec3(1.0), albedo, 0.55) * spec1 + albedo * spec2;
                    lo = (diff + specCol) * mix(0.50, 1.0, ao);
                }
                else
                {
                    lo += evalPbrLight(N, V, keyDir,  keyRad,  albedo, roughness, metallic, F0);
                    lo += evalPbrLight(N, V, fillDir, fillRad, albedo, roughness, metallic, F0);
                    lo += evalPbrLight(N, V, rimDir,  rimRad,  albedo, roughness, metallic, F0);

                    // Profile 2: Subsurface Skin wrap in shadow terminator
                    if (uShadingProfile == 2)
                    {
                        float NdotL = dot(N, keyDir);
                        float sssBand = clamp(1.0 - abs(NdotL), 0.0, 1.0) * clamp(NdotL + 0.40, 0.0, 1.0);
                        lo += albedo * vec3(0.92, 0.34, 0.22) * sssBand * 0.16;
                    }
                    // Profile 3: Foliage backlit translucency
                    else if (uShadingProfile == 3)
                    {
                        float backLight = pow(clamp(dot(V, -keyDir), 0.0, 1.0), 3.0);
                        lo += albedo * keyRad * backLight * 0.28;
                    }
                    // Profile 5: ClearCoat secondary glossy lobe (eyes, lacquered surfaces)
                    else if (uShadingProfile == 5)
                    {
                        lo += evalPbrLight(N, V, keyDir, keyRad * 0.55, vec3(0.0), 0.08, 0.0, vec3(0.05));
                    }
                }

                // Studio Hemisphere Ambient + Roughness-aware Specular IBL approximation
                float hemi = N.y * 0.5 + 0.5;
                vec3 skyCol = vec3(0.22, 0.23, 0.25);
                vec3 groundCol = vec3(0.06, 0.06, 0.07);
                vec3 envDiff = mix(groundCol, skyCol, hemi);

                vec3 R = reflect(-V, N);
                float rHemi = R.y * 0.5 + 0.5;
                vec3 envSpec = mix(vec3(0.05, 0.05, 0.06), vec3(0.28, 0.29, 0.31), pow(rHemi, 1.4));
                vec3 F_env = fresnelSchlickRoughness(max(dot(N, V), 0.0), F0, roughness);
                vec3 kD_env = (vec3(1.0) - F_env) * (1.0 - metallic);

                vec3 ambient = (kD_env * albedo * envDiff + F_env * envSpec * (1.0 - roughness * 0.85)) * ao;
                vec3 color = lo + ambient + emissive;

                color = acesFilmic(color * 0.90 * uExposure);
                color = pow(color, vec3(1.0 / 2.2));

                float finalAlpha = uIsTranslucent == 1 ? clamp(alpha * uBaseColor.a, 0.0, 1.0) : 1.0;
                FragColor = vec4(color, finalAlpha);
            }
            """;

        string gridVert = header + """
            layout(location = 0) in vec3 aPos;
            layout(location = 1) in vec4 aColor;

            uniform mat4 uMvp;
            out vec4 vColor;

            void main()
            {
                vColor = aColor;
                gl_Position = uMvp * vec4(aPos, 1.0);
            }
            """;

        string gridFrag = header + """
            in vec4 vColor;
            out vec4 FragColor;

            void main()
            {
                FragColor = vColor;
            }
            """;

        _meshProgram = CompileProgram(gl, meshVert, meshFrag);
        _gridProgram = CompileProgram(gl, gridVert, gridFrag);

        if (_meshProgram != 0)
        {
            _uMvp = gl.GetUniformLocationString(_meshProgram, "uMvp");
            _uHasSkinning = gl.GetUniformLocationString(_meshProgram, "uHasSkinning");
            _uBoneMatrices = gl.GetUniformLocationString(_meshProgram, "uBoneMatrices[0]");
            if (_uBoneMatrices < 0)
                _uBoneMatrices = gl.GetUniformLocationString(_meshProgram, "uBoneMatrices");
            _uCameraPos = gl.GetUniformLocationString(_meshProgram, "uCameraPos");
            _uKeyDir = gl.GetUniformLocationString(_meshProgram, "uKeyDir");
            _uFillDir = gl.GetUniformLocationString(_meshProgram, "uFillDir");
            _uRimDir = gl.GetUniformLocationString(_meshProgram, "uRimDir");
            _uBaseColor = gl.GetUniformLocationString(_meshProgram, "uBaseColor");
            _uEmissiveColor = gl.GetUniformLocationString(_meshProgram, "uEmissiveColor");
            _uRoughness = gl.GetUniformLocationString(_meshProgram, "uRoughness");
            _uMetallic = gl.GetUniformLocationString(_meshProgram, "uMetallic");
            _uAlphaCutoff = gl.GetUniformLocationString(_meshProgram, "uAlphaCutoff");
            _uExposure = gl.GetUniformLocationString(_meshProgram, "uExposure");
            _uOrmChannels = gl.GetUniformLocationString(_meshProgram, "uOrmChannels");
            _uShadingMode = gl.GetUniformLocationString(_meshProgram, "uShadingMode");
            _uShadingProfile = gl.GetUniformLocationString(_meshProgram, "uShadingProfile");
            _uHasAlbedoTex = gl.GetUniformLocationString(_meshProgram, "uHasAlbedoTex");
            _uHasNormalTex = gl.GetUniformLocationString(_meshProgram, "uHasNormalTex");
            _uHasOrmTex = gl.GetUniformLocationString(_meshProgram, "uHasOrmTex");
            _uHasOcclusionTex = gl.GetUniformLocationString(_meshProgram, "uHasOcclusionTex");
            _uHasEmissiveTex = gl.GetUniformLocationString(_meshProgram, "uHasEmissiveTex");
            _uHasOpacityTex = gl.GetUniformLocationString(_meshProgram, "uHasOpacityTex");
            _uUseAlphaCutout = gl.GetUniformLocationString(_meshProgram, "uUseAlphaCutout");
            _uIsTranslucent = gl.GetUniformLocationString(_meshProgram, "uIsTranslucent");
            _uAlbedoTex = gl.GetUniformLocationString(_meshProgram, "uAlbedoTex");
            _uNormalTex = gl.GetUniformLocationString(_meshProgram, "uNormalTex");
            _uOrmTex = gl.GetUniformLocationString(_meshProgram, "uOrmTex");
            _uOcclusionTex = gl.GetUniformLocationString(_meshProgram, "uOcclusionTex");
            _uEmissiveTex = gl.GetUniformLocationString(_meshProgram, "uEmissiveTex");
            _uOpacityTex = gl.GetUniformLocationString(_meshProgram, "uOpacityTex");
            _uWireColor = gl.GetUniformLocationString(_meshProgram, "uWireColor");
        }

        if (_gridProgram != 0)
        {
            _uGridMvp = gl.GetUniformLocationString(_gridProgram, "uMvp");
        }

        // 1x1 white fallback texture
        _whiteTexture = gl.GenTexture();
        gl.BindTexture(GL_TEXTURE_2D, _whiteTexture);
        byte* whitePixel = stackalloc byte[4] { 255, 255, 255, 255 };
        gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, 1, 1, 0, GL_RGBA, GL_UNSIGNED_BYTE, (IntPtr)whitePixel);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
        gl.BindTexture(GL_TEXTURE_2D, 0);

        _sceneDirty = true;
        _glReady = _meshProgram != 0 && _gridProgram != 0;
    }

    protected override void OnOpenGlDeinit(GlInterface gl)
    {
        foreach (var res in _gpuMeshes.Values)
            DisposeMeshResource(gl, res);
        _gpuMeshes.Clear();

        DisposeGridBuffers(gl);

        if (_whiteTexture != 0) { gl.DeleteTexture(_whiteTexture); _whiteTexture = 0; }
        if (_meshProgram != 0) { gl.DeleteProgram(_meshProgram); _meshProgram = 0; }
        if (_gridProgram != 0) { gl.DeleteProgram(_gridProgram); _gridProgram = 0; }

        _glReady = false;
        base.OnOpenGlDeinit(gl);
    }

    protected override unsafe void OnOpenGlRender(GlInterface gl, int fb)
    {
        if (!_glReady) return;

        var scaling = VisualRoot?.RenderScaling ?? 1.0;
        int width = Math.Max(1, (int)Math.Round(Bounds.Width * scaling));
        int height = Math.Max(1, (int)Math.Round(Bounds.Height * scaling));

        gl.Viewport(0, 0, width, height);
        gl.ClearColor(0.039f, 0.055f, 0.082f, 1.0f); // #0A0E15 Obsidian Dark
        gl.ClearDepth(1.0f);
        gl.Enable(GL_DEPTH_TEST);
        gl.DepthFunc(GL_LEQUAL);
        gl.Disable(GL_CULL_FACE);
        gl.Clear(GL_COLOR_BUFFER_BIT | GL_DEPTH_BUFFER_BIT);

        var entries = GetActiveEntries();
        if (entries.Count == 0)
            return;

        if (_sceneDirty)
        {
            SyncGpuScene(gl, entries);
            _sceneDirty = false;
        }

        // Camera matrices
        float cosPitch = MathF.Cos(_pitch);
        var camOffset = new Vector3(
            _distance * cosPitch * MathF.Sin(_yaw),
            _distance * MathF.Sin(_pitch),
            _distance * cosPitch * MathF.Cos(_yaw));
        var camPos = _target + camOffset;

        float aspect = (float)width / height;
        float nearPlane = Math.Max(_boundsRadius * 0.005f, 0.05f);
        float farPlane = Math.Max(_boundsRadius * 80f, _distance * 10f);

        var view = Matrix4x4.CreateLookAt(camPos, _target, Vector3.UnitY);
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4.0f, aspect, nearPlane, farPlane);
        var mvp = view * proj;

        // 1. Ground Grid
        if (ShowGrid && _gridVao != 0 && _gridVertexCount > 0)
        {
            gl.UseProgram(_gridProgram);
            gl.UniformMatrix4fv(_uGridMvp, 1, false, &mvp.M11);
            gl.Enable(GL_BLEND);
            _glBlendFunc?.Invoke(GL_SRC_ALPHA, GL_ONE_MINUS_SRC_ALPHA);
            gl.BindVertexArray(_gridVao);
            gl.DrawArrays(GL_LINES, 0, (IntPtr)_gridVertexCount);
            gl.BindVertexArray(0);
            gl.Disable(GL_BLEND);
        }

        // 2. Render all visible scene meshes with PBR shader (sculptural 3/4 camera-relative studio lighting)
        var camForward = Vector3.Normalize(_target - camPos);
        var camRight = Vector3.Normalize(Vector3.Cross(camForward, Vector3.UnitY));
        var camUp = Vector3.Normalize(Vector3.Cross(camRight, camForward));
        var keyDir = Vector3.Normalize(-camForward * 0.58f + camRight * 0.54f + camUp * 0.61f);
        var fillDir = Vector3.Normalize(-camForward * 0.45f - camRight * 0.80f + camUp * 0.38f);
        var rimDir = Vector3.Normalize(camForward * 0.72f - camRight * 0.38f + camUp * 0.58f);

        gl.UseProgram(_meshProgram);
        gl.UniformMatrix4fv(_uMvp, 1, false, &mvp.M11);
        _glUniform3f?.Invoke(_uCameraPos, camPos.X, camPos.Y, camPos.Z);
        _glUniform3f?.Invoke(_uKeyDir, keyDir.X, keyDir.Y, keyDir.Z);
        _glUniform3f?.Invoke(_uFillDir, fillDir.X, fillDir.Y, fillDir.Z);
        _glUniform3f?.Invoke(_uRimDir, rimDir.X, rimDir.Y, rimDir.Z);
        _glUniform1i?.Invoke(_uAlbedoTex, 0);
        _glUniform1i?.Invoke(_uNormalTex, 1);
        _glUniform1i?.Invoke(_uOrmTex, 2);
        _glUniform1i?.Invoke(_uOcclusionTex, 3);
        _glUniform1i?.Invoke(_uEmissiveTex, 4);
        _glUniform1i?.Invoke(_uOpacityTex, 5);

        bool drawWire = ShadingMode == MeshShadingMode.Wireframe || ShowWireframeOverlay;
        int shaderMode = ShadingMode switch
        {
            MeshShadingMode.Textured => 0,
            MeshShadingMode.Clay => 1,
            MeshShadingMode.Wireframe => 2,
            MeshShadingMode.Normals => 3,
            MeshShadingMode.Unlit => 5,
            _ => 0
        };
        gl.Uniform1f(_uExposure, (float)Math.Clamp(Exposure, 0.2, 3.0));

        // Precompute GPU skinning matrices once per visible mesh for this frame (shared across opaque & translucent passes)
        var activeAnim = ActiveAnimation;
        float animFrame = (float)AnimationFrame;
        Dictionary<string, Matrix4x4[]>? frameSkinMatrices = null;
        if (activeAnim != null)
        {
            frameSkinMatrices = new Dictionary<string, Matrix4x4[]>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in entries)
            {
                if (!entry.IsVisible || entry.Mesh.Bones.Count == 0) continue;
                frameSkinMatrices[entry.Id] = entry.Mesh.ComputeSkinMatricesOpenGl(activeAnim, animFrame);
            }
        }

        // Pass 0 = Opaque & Masked, Pass 1 = Translucent (eye cornea, glass, veils)
        for (int pass = 0; pass < 2; pass++)
        {
            bool translucentPass = pass == 1;
            if (translucentPass)
            {
                gl.Enable(GL_BLEND);
                _glBlendFunc?.Invoke(GL_SRC_ALPHA, GL_ONE_MINUS_SRC_ALPHA);
                gl.DepthMask(0);
            }
            else
            {
                gl.Disable(GL_BLEND);
                gl.DepthMask(1);
            }

            foreach (var entry in entries)
            {
                if (!entry.IsVisible) continue;
                if (!_gpuMeshes.TryGetValue(entry.Id, out var res) || res.Vao == 0 || res.Sections.Count == 0)
                    continue;

                if (res.HasSkinning && _uBoneMatrices >= 0 &&
                    frameSkinMatrices != null &&
                    frameSkinMatrices.TryGetValue(entry.Id, out var mats) && mats.Length > 0)
                {
                    int boneUploadCount = Math.Min(mats.Length, MaxSkinBones);
                    fixed (Matrix4x4* mPtr = mats)
                    {
                        gl.UniformMatrix4fv(_uBoneMatrices, boneUploadCount, false, &mPtr->M11);
                    }
                    _glUniform1i?.Invoke(_uHasSkinning, 1);
                }
                else
                {
                    _glUniform1i?.Invoke(_uHasSkinning, 0);
                }

                if (drawWire && !translucentPass)
                {
                    gl.Enable(GL_POLYGON_OFFSET_FILL);
                    _glPolygonOffset?.Invoke(1.0f, 1.0f);
                }

                _glUniform1i?.Invoke(_uShadingMode, shaderMode);
                gl.BindVertexArray(res.Vao);
                gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, res.Ebo);

                foreach (var sec in res.Sections)
                {
                    var mat = sec.MaterialIndex >= 0 && sec.MaterialIndex < res.Mesh.Materials.Count
                        ? res.Mesh.Materials[sec.MaterialIndex]
                        : null;

                    bool isMatTranslucent = mat?.IsTranslucent == true && mat.ShadingProfile != MaterialShadingProfile.Hair;
                    if (isMatTranslucent != translucentPass)
                        continue;

                    res.MaterialTextures.TryGetValue(mat?.Index ?? -1, out var texSet);

                    BindMaterialSlot(gl, 0, texSet?.AlbedoTex ?? 0, _uHasAlbedoTex);
                    BindMaterialSlot(gl, 1, texSet?.NormalTex ?? 0, _uHasNormalTex);
                    BindMaterialSlot(gl, 2, texSet?.OrmTex ?? 0, _uHasOrmTex);
                    BindMaterialSlot(gl, 3, texSet?.OcclusionTex ?? 0, _uHasOcclusionTex);
                    BindMaterialSlot(gl, 4, texSet?.EmissiveTex ?? 0, _uHasEmissiveTex);
                    BindMaterialSlot(gl, 5, texSet?.OpacityTex ?? 0, _uHasOpacityTex);

                    var color = mat?.BaseColor ?? new Vector4(0.76f, 0.80f, 0.85f, 1.0f);
                    var emi = mat?.EmissiveColor ?? Vector3.Zero;
                    var ormCh = mat?.OrmChannelMap ?? new Vector3(0, 1, 2);

                    _glUniform4f?.Invoke(_uBaseColor, color.X, color.Y, color.Z, color.W);
                    _glUniform3f?.Invoke(_uEmissiveColor, emi.X, emi.Y, emi.Z);
                    gl.Uniform1f(_uRoughness, mat?.Roughness ?? 0.62f);
                    gl.Uniform1f(_uMetallic, mat?.Metallic ?? 0.0f);
                    gl.Uniform1f(_uAlphaCutoff, mat?.AlphaCutoff ?? 0.35f);
                    _glUniform3f?.Invoke(_uOrmChannels, ormCh.X, ormCh.Y, ormCh.Z);
                    _glUniform1i?.Invoke(_uShadingProfile, (int)(mat?.ShadingProfile ?? MaterialShadingProfile.DefaultLit));
                    _glUniform1i?.Invoke(_uUseAlphaCutout, mat?.UseAlphaCutout == true ? 1 : 0);
                    _glUniform1i?.Invoke(_uIsTranslucent, isMatTranslucent ? 1 : 0);

                    gl.DrawElements(GL_TRIANGLES, sec.IndexCount, GL_UNSIGNED_INT, (IntPtr)(sec.FirstIndex * sizeof(uint)));
                }

                if (drawWire && !translucentPass)
                {
                    gl.Disable(GL_POLYGON_OFFSET_FILL);
                }

                if (drawWire && !translucentPass && res.WireEbo != 0 && res.WireIndexCount > 0)
                {
                    _glUniform1i?.Invoke(_uShadingMode, 4);
                    if (ShadingMode == MeshShadingMode.Wireframe)
                        _glUniform4f?.Invoke(_uWireColor, 0.22f, 0.74f, 0.97f, 0.92f);
                    else
                        _glUniform4f?.Invoke(_uWireColor, 0.22f, 0.74f, 0.97f, 0.35f);

                    gl.Enable(GL_BLEND);
                    _glBlendFunc?.Invoke(GL_SRC_ALPHA, GL_ONE_MINUS_SRC_ALPHA);
                    gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, res.WireEbo);
                    gl.DrawElements(GL_LINES, res.WireIndexCount, GL_UNSIGNED_INT, IntPtr.Zero);
                    gl.Disable(GL_BLEND);
                }
            }
        }

        gl.DepthMask(1);
        gl.Disable(GL_BLEND);

        gl.ActiveTexture(GL_TEXTURE0);
        gl.BindVertexArray(0);
        gl.BindTexture(GL_TEXTURE_2D, 0);
        gl.UseProgram(0);
    }

    private void BindMaterialSlot(GlInterface gl, int unit, int texId, int hasUniformLoc)
    {
        gl.ActiveTexture(GL_TEXTURE0 + unit);
        if (texId != 0)
        {
            gl.BindTexture(GL_TEXTURE_2D, texId);
            _glUniform1i?.Invoke(hasUniformLoc, 1);
        }
        else
        {
            gl.BindTexture(GL_TEXTURE_2D, _whiteTexture);
            _glUniform1i?.Invoke(hasUniformLoc, 0);
        }
    }

    private void SyncGpuScene(GlInterface gl, List<SceneMeshEntry> entries)
    {
        var activeIds = new HashSet<string>(entries.Select(e => e.Id), StringComparer.OrdinalIgnoreCase);

        var toRemove = _gpuMeshes.Keys.Where(k => !activeIds.Contains(k)).ToList();
        foreach (var id in toRemove)
        {
            DisposeMeshResource(gl, _gpuMeshes[id]);
            _gpuMeshes.Remove(id);
        }

        foreach (var entry in entries)
        {
            if (entry.Mesh.Lods.Count == 0) continue;
            int targetLod = Math.Clamp(SelectedLodIndex, 0, entry.Mesh.Lods.Count - 1);

            if (!_gpuMeshes.TryGetValue(entry.Id, out var res) || !ReferenceEquals(res.Mesh, entry.Mesh))
            {
                if (res != null) DisposeMeshResource(gl, res);
                res = new GpuMeshResource { Mesh = entry.Mesh };
                UploadMaterialTextures(gl, res);
                UploadLodGeometry(gl, res, targetLod);
                _gpuMeshes[entry.Id] = res;
            }
            else if (res.UploadedLodIndex != targetLod)
            {
                UploadLodGeometry(gl, res, targetLod);
            }
        }

        var (min, _, center, radius) = MeshPreviewData.CombineBounds(entries.Select(e => e.Mesh));
        UploadGroundGrid(gl, min.Y, center.X, center.Z, radius);
    }

    private unsafe void UploadLodGeometry(GlInterface gl, GpuMeshResource res, int lodIndex)
    {
        DisposeMeshGeometry(gl, res);

        var lod = res.Mesh.Lods[lodIndex];
        res.Vao = gl.GenVertexArray();
        res.Vbo = gl.GenBuffer();
        res.Ebo = gl.GenBuffer();
        res.WireEbo = gl.GenBuffer();

        gl.BindVertexArray(res.Vao);

        gl.BindBuffer(GL_ARRAY_BUFFER, res.Vbo);
        fixed (float* vPtr = lod.InterleavedVertices)
        {
            gl.BufferData(GL_ARRAY_BUFFER, (IntPtr)(lod.InterleavedVertices.Length * sizeof(float)), (IntPtr)vPtr, GL_STATIC_DRAW);
        }

        int stride = MeshLodData.VertexStrideFloats * sizeof(float);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 3, GL_FLOAT, 0, stride, IntPtr.Zero);
        gl.EnableVertexAttribArray(1);
        gl.VertexAttribPointer(1, 3, GL_FLOAT, 0, stride, (IntPtr)(3 * sizeof(float)));
        gl.EnableVertexAttribArray(2);
        gl.VertexAttribPointer(2, 4, GL_FLOAT, 0, stride, (IntPtr)(6 * sizeof(float)));
        gl.EnableVertexAttribArray(3);
        gl.VertexAttribPointer(3, 2, GL_FLOAT, 0, stride, (IntPtr)(10 * sizeof(float)));

        if (lod.HasSkinning && lod.BoneIndices != null && lod.BoneWeights != null)
        {
            int vertCount = lod.VertexCount;
            var boneData = new float[vertCount * 8];
            for (int v = 0; v < vertCount; v++)
            {
                int src = v * 4;
                int dst = v * 8;
                boneData[dst + 0] = lod.BoneIndices[src + 0];
                boneData[dst + 1] = lod.BoneIndices[src + 1];
                boneData[dst + 2] = lod.BoneIndices[src + 2];
                boneData[dst + 3] = lod.BoneIndices[src + 3];
                boneData[dst + 4] = lod.BoneWeights[src + 0];
                boneData[dst + 5] = lod.BoneWeights[src + 1];
                boneData[dst + 6] = lod.BoneWeights[src + 2];
                boneData[dst + 7] = lod.BoneWeights[src + 3];
            }

            res.BoneVbo = gl.GenBuffer();
            gl.BindBuffer(GL_ARRAY_BUFFER, res.BoneVbo);
            fixed (float* bPtr = boneData)
            {
                gl.BufferData(GL_ARRAY_BUFFER, (IntPtr)(boneData.Length * sizeof(float)), (IntPtr)bPtr, GL_STATIC_DRAW);
            }

            int boneStride = 8 * sizeof(float);
            gl.EnableVertexAttribArray(4);
            gl.VertexAttribPointer(4, 4, GL_FLOAT, 0, boneStride, IntPtr.Zero);
            gl.EnableVertexAttribArray(5);
            gl.VertexAttribPointer(5, 4, GL_FLOAT, 0, boneStride, (IntPtr)(4 * sizeof(float)));
            res.HasSkinning = true;
        }
        else
        {
            res.HasSkinning = false;
        }

        gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, res.Ebo);
        fixed (uint* iPtr = lod.Indices)
        {
            gl.BufferData(GL_ELEMENT_ARRAY_BUFFER, (IntPtr)(lod.Indices.Length * sizeof(uint)), (IntPtr)iPtr, GL_STATIC_DRAW);
        }

        var wireIndices = BuildWireframeIndices(lod.Indices);
        res.WireIndexCount = wireIndices.Length;
        gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, res.WireEbo);
        fixed (uint* wPtr = wireIndices)
        {
            gl.BufferData(GL_ELEMENT_ARRAY_BUFFER, (IntPtr)(wireIndices.Length * sizeof(uint)), (IntPtr)wPtr, GL_STATIC_DRAW);
        }

        gl.BindVertexArray(0);
        res.Sections = lod.Sections;
        res.UploadedLodIndex = lodIndex;
    }

    private unsafe int UploadTextureMap(GlInterface gl, MeshTextureMap? map)
    {
        if (map == null || map.RgbaPixels.Length < map.Width * map.Height * 4)
            return 0;

        int tex = gl.GenTexture();
        gl.BindTexture(GL_TEXTURE_2D, tex);
        fixed (byte* p = map.RgbaPixels)
        {
            gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, map.Width, map.Height, 0, GL_RGBA, GL_UNSIGNED_BYTE, (IntPtr)p);
        }
        if (_glGenerateMipmap != null)
        {
            _glGenerateMipmap(GL_TEXTURE_2D);
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR_MIPMAP_LINEAR);
        }
        else
        {
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR);
        }
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_REPEAT);
        gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_REPEAT);
        gl.BindTexture(GL_TEXTURE_2D, 0);
        return tex;
    }

    private void UploadMaterialTextures(GlInterface gl, GpuMeshResource res)
    {
        foreach (var mat in res.Mesh.Materials)
        {
            var texSet = new GpuMaterialTextures
            {
                AlbedoTex = UploadTextureMap(gl, mat.AlbedoMap),
                NormalTex = UploadTextureMap(gl, mat.NormalMap),
                OrmTex = UploadTextureMap(gl, mat.OrmMap),
                OcclusionTex = UploadTextureMap(gl, mat.OcclusionMap),
                EmissiveTex = UploadTextureMap(gl, mat.EmissiveMap),
                OpacityTex = UploadTextureMap(gl, mat.OpacityMap)
            };
            res.MaterialTextures[mat.Index] = texSet;
        }
    }

    private unsafe void UploadGroundGrid(GlInterface gl, float y, float cx, float cz, float radius)
    {
        DisposeGridBuffers(gl);

        float extent = Math.Max(radius * 2.2f, 10f);
        const int halfLines = 10;
        float step = extent / halfLines;

        var verts = new List<float>((halfLines * 2 + 1) * 2 * 2 * 7);
        void AddLine(float x1, float z1, float x2, float z2, float r, float g, float b, float a)
        {
            verts.Add(cx + x1); verts.Add(y); verts.Add(cz + z1); verts.Add(r); verts.Add(g); verts.Add(b); verts.Add(a);
            verts.Add(cx + x2); verts.Add(y); verts.Add(cz + z2); verts.Add(r); verts.Add(g); verts.Add(b); verts.Add(a);
        }

        for (int i = -halfLines; i <= halfLines; i++)
        {
            float d = i * step;
            if (i == 0)
            {
                AddLine(-extent, 0, extent, 0, 0.85f, 0.28f, 0.34f, 0.55f); // X axis
                AddLine(0, -extent, 0, extent, 0.22f, 0.56f, 0.92f, 0.55f); // Z axis
            }
            else
            {
                float alpha = (i % 5 == 0) ? 0.34f : 0.18f;
                AddLine(-extent, d, extent, d, 0.35f, 0.45f, 0.60f, alpha);
                AddLine(d, -extent, d, extent, 0.35f, 0.45f, 0.60f, alpha);
            }
        }

        var data = verts.ToArray();
        _gridVertexCount = data.Length / 7;

        _gridVao = gl.GenVertexArray();
        _gridVbo = gl.GenBuffer();
        gl.BindVertexArray(_gridVao);
        gl.BindBuffer(GL_ARRAY_BUFFER, _gridVbo);
        fixed (float* ptr = data)
        {
            gl.BufferData(GL_ARRAY_BUFFER, (IntPtr)(data.Length * sizeof(float)), (IntPtr)ptr, GL_STATIC_DRAW);
        }

        int stride = 7 * sizeof(float);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 3, GL_FLOAT, 0, stride, IntPtr.Zero);
        gl.EnableVertexAttribArray(1);
        gl.VertexAttribPointer(1, 4, GL_FLOAT, 0, stride, (IntPtr)(3 * sizeof(float)));
        gl.BindVertexArray(0);
    }

    private static void DisposeMeshGeometry(GlInterface gl, GpuMeshResource res)
    {
        if (res.Vao != 0) { gl.DeleteVertexArray(res.Vao); res.Vao = 0; }
        if (res.Vbo != 0) { gl.DeleteBuffer(res.Vbo); res.Vbo = 0; }
        if (res.BoneVbo != 0) { gl.DeleteBuffer(res.BoneVbo); res.BoneVbo = 0; }
        res.HasSkinning = false;
        if (res.Ebo != 0) { gl.DeleteBuffer(res.Ebo); res.Ebo = 0; }
        if (res.WireEbo != 0) { gl.DeleteBuffer(res.WireEbo); res.WireEbo = 0; }
        res.WireIndexCount = 0;
        res.Sections = [];
        res.UploadedLodIndex = -1;
    }

    private static void DisposeMeshResource(GlInterface gl, GpuMeshResource res)
    {
        DisposeMeshGeometry(gl, res);
        foreach (var texSet in res.MaterialTextures.Values)
            texSet.Dispose(gl);
        res.MaterialTextures.Clear();
    }

    private void DisposeGridBuffers(GlInterface gl)
    {
        if (_gridVao != 0) { gl.DeleteVertexArray(_gridVao); _gridVao = 0; }
        if (_gridVbo != 0) { gl.DeleteBuffer(_gridVbo); _gridVbo = 0; }
        _gridVertexCount = 0;
    }

    private static int CompileProgram(GlInterface gl, string vertSource, string fragSource)
    {
        int vs = gl.CreateShader(GL_VERTEX_SHADER);
        var vsErr = gl.CompileShaderAndGetError(vs, vertSource);
        if (!string.IsNullOrEmpty(vsErr))
        {
            gl.DeleteShader(vs);
            return 0;
        }

        int fs = gl.CreateShader(GL_FRAGMENT_SHADER);
        var fsErr = gl.CompileShaderAndGetError(fs, fragSource);
        if (!string.IsNullOrEmpty(fsErr))
        {
            gl.DeleteShader(vs);
            gl.DeleteShader(fs);
            return 0;
        }

        int prog = gl.CreateProgram();
        gl.AttachShader(prog, vs);
        gl.AttachShader(prog, fs);
        var linkErr = gl.LinkProgramAndGetError(prog);
        gl.DeleteShader(vs);
        gl.DeleteShader(fs);

        if (!string.IsNullOrEmpty(linkErr))
        {
            gl.DeleteProgram(prog);
            return 0;
        }

        return prog;
    }

    private static T? GetProc<T>(GlInterface gl, string name) where T : Delegate
    {
        var ptr = gl.GetProcAddress(name);
        return ptr != IntPtr.Zero ? Marshal.GetDelegateForFunctionPointer<T>(ptr) : null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var props = e.GetCurrentPoint(this).Properties;
        _lastPointerPos = e.GetPosition(this);

        if (props.IsLeftButtonPressed)
        {
            if (e.ClickCount == 2)
            {
                ResetCamera();
                e.Handled = true;
                return;
            }
            _isOrbiting = true;
            e.Pointer.Capture(this);
            e.Handled = true;
        }
        else if (props.IsRightButtonPressed || props.IsMiddleButtonPressed)
        {
            _isPanning = true;
            e.Pointer.Capture(this);
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_isOrbiting && !_isPanning) return;

        var pos = e.GetPosition(this);
        var dx = (float)(pos.X - _lastPointerPos.X);
        var dy = (float)(pos.Y - _lastPointerPos.Y);
        _lastPointerPos = pos;

        if (_isOrbiting)
        {
            _yaw -= dx * 0.0085f;
            _pitch = Math.Clamp(_pitch + dy * 0.0085f, -1.52f, 1.52f);
            RequestNextFrameRendering();
            e.Handled = true;
        }
        else if (_isPanning)
        {
            float cosPitch = MathF.Cos(_pitch);
            var forward = Vector3.Normalize(new Vector3(
                -cosPitch * MathF.Sin(_yaw),
                -MathF.Sin(_pitch),
                -cosPitch * MathF.Cos(_yaw)));
            var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
            var up = Vector3.Cross(right, forward);

            float panScale = _distance * 0.0018f;
            _target -= right * (dx * panScale);
            _target += up * (dy * panScale);
            RequestNextFrameRendering();
            e.Handled = true;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_isOrbiting || _isPanning)
        {
            _isOrbiting = false;
            _isPanning = false;
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        float factor = MathF.Pow(0.86f, (float)e.Delta.Y);
        _distance = Math.Clamp(_distance * factor, _boundsRadius * 0.12f, _boundsRadius * 24.0f);
        RequestNextFrameRendering();
        e.Handled = true;
    }
}
