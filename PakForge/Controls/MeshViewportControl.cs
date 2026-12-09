using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Input;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Rendering;
using Avalonia.Threading;
using PakForge.Views.Models;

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
    private const int GL_DEPTH_COMPONENT = 0x1902;
    private const int GL_DEPTH_COMPONENT24 = 0x81A6;
    private const int GL_NEAREST = 0x2600;
    private const int GL_LINEAR = 0x2601;
    private const int GL_LINEAR_MIPMAP_LINEAR = 0x2703;
    private const int GL_CLAMP_TO_EDGE = 0x812F;
    private const int GL_TEXTURE_MAG_FILTER = 0x2800;
    private const int GL_TEXTURE_MIN_FILTER = 0x2801;
    private const int GL_TEXTURE_WRAP_S = 0x2802;
    private const int GL_TEXTURE_WRAP_T = 0x2803;
    private const int GL_FRAMEBUFFER = 0x8D40;
    private const int GL_DEPTH_ATTACHMENT = 0x8D00;
    private const int GL_FRAMEBUFFER_COMPLETE = 0x8CD5;
    private const int ShadowMapSize = 3072;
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

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void GlColorMaskDelegate(byte r, byte g, byte b, byte a);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void GlBufferModeDelegate(int mode);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private unsafe delegate void GlUniform4fvDelegate(int location, int count, float* value);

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

    public static readonly StyledProperty<string?> SelectedEntryIdProperty =
        AvaloniaProperty.Register<MeshViewportControl, string?>(nameof(SelectedEntryId));

    public static readonly StyledProperty<bool> ShowShadowsProperty =
        AvaloniaProperty.Register<MeshViewportControl, bool>(nameof(ShowShadows), true);

    public static readonly StyledProperty<IReadOnlyList<SceneLightData>?> SceneLightsProperty =
        AvaloniaProperty.Register<MeshViewportControl, IReadOnlyList<SceneLightData>?>(nameof(SceneLights));

    public static readonly StyledProperty<bool> ShowSceneLightsProperty =
        AvaloniaProperty.Register<MeshViewportControl, bool>(nameof(ShowSceneLights), true);

    public event Action<SceneMeshEntry?>? ActorPicked;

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

    public string? SelectedEntryId
    {
        get => GetValue(SelectedEntryIdProperty);
        set => SetValue(SelectedEntryIdProperty, value);
    }

    public bool ShowShadows
    {
        get => GetValue(ShowShadowsProperty);
        set => SetValue(ShowShadowsProperty, value);
    }

    public IReadOnlyList<SceneLightData>? SceneLights
    {
        get => GetValue(SceneLightsProperty);
        set => SetValue(SceneLightsProperty, value);
    }

    public bool ShowSceneLights
    {
        get => GetValue(ShowSceneLightsProperty);
        set => SetValue(ShowSceneLightsProperty, value);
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
    private GlColorMaskDelegate? _glColorMask;
    private GlUniform4fvDelegate? _glUniform4fv;

    private int _meshProgram;
    private int _uMvp = -1;
    private int _uModel = -1;
    private int _uLightSpaceMatrix = -1;
    private int _uHasSkinning = -1;
    private int _uBoneMatrices = -1;
    private int _uIsSelected = -1;
    private int _uEnableShadows = -1;
    private int _uShadowMap = -1;
    private int _uLocalLightCount = -1;
    private int _uLocalLightPosRadius = -1;
    private int _uLocalLightColorInt = -1;
    private int _uLocalLightDirCone = -1;
    private int _uCameraPos = -1;
    private int _uKeyDir = -1;
    private int _uFillDir = -1;
    private int _uRimDir = -1;
    private int _uKeyLightColor = -1;
    private int _uSkyTint = -1;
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

    private int _shadowProgram;
    private int _uShadowMvp = -1;
    private int _uShadowHasSkinning = -1;
    private int _uShadowBoneMatrices = -1;
    private int _shadowFbo;
    private int _shadowDepthTex;
    private bool _shadowReady;
    private bool _shadowMapDirty = true;
    private int _cachedShadowSceneVersion = -1;
    private int _cachedShadowVisibleCount = -1;
    private Vector3 _cachedShadowKeyDir;
    private Matrix4x4 _cachedLightSpaceMatrix = Matrix4x4.Identity;
    private readonly Vector4[] _frustumPlanes = new Vector4[6];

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
    private Vector3 _sceneCenter = Vector3.Zero;
    private float _sceneShadowRadius = 100f;

    // Pointer & smooth 60 FPS keyboard fly interaction
    private bool _isOrbiting;
    private bool _isPanning;
    private bool _isFreeLooking;
    private bool _isWorldFreeCamera;
    private Point _lastPointerPos;
    private Point _pressPointerPos;
    private Matrix4x4 _lastViewProj = Matrix4x4.Identity;
    private Vector3 _lastCamPos = Vector3.Zero;
    private readonly HashSet<Key> _heldKeys = [];
    private readonly DispatcherTimer _flyTimer;
    private readonly Stopwatch _flyStopwatch = new();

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
        SelectedEntryIdProperty.Changed.AddClassHandler<MeshViewportControl>((ctrl, _) => ctrl.RequestNextFrameRendering());
        ShowShadowsProperty.Changed.AddClassHandler<MeshViewportControl>((ctrl, _) => ctrl.RequestNextFrameRendering());
        SceneLightsProperty.Changed.AddClassHandler<MeshViewportControl>((ctrl, _) => ctrl.RequestNextFrameRendering());
        ShowSceneLightsProperty.Changed.AddClassHandler<MeshViewportControl>((ctrl, _) => ctrl.RequestNextFrameRendering());
    }

    public MeshViewportControl()
    {
        Focusable = true;
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Hand);

        _flyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _flyTimer.Tick += OnFlyTimerTick;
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
            var (_, _, center, radius) = MeshPreviewData.ComputeFramingBounds(entries);
            _target = center;
            _boundsRadius = Math.Max(radius, 0.5f);
            _sceneCenter = center;
            _sceneShadowRadius = _boundsRadius;
        }
        else
        {
            _target = Vector3.Zero;
            _boundsRadius = 100f;
            _sceneCenter = Vector3.Zero;
            _sceneShadowRadius = 100f;
        }

        _isWorldFreeCamera = entries.Count > 8;
        _yaw = 0.65f;
        _pitch = _isWorldFreeCamera ? 0.35f : 0.30f;
        _distance = _isWorldFreeCamera
            ? Math.Max(_boundsRadius * 1.15f, 100f)
            : Math.Max(_boundsRadius * 2.55f, 1.5f);
        RequestNextFrameRendering();
    }

    public void FocusOnEntry(SceneMeshEntry entry)
    {
        _isWorldFreeCamera = false;
        var (_, _, center, radius) = MeshPreviewData.CombineSceneBounds([entry]);
        _target = center;
        _boundsRadius = Math.Max(radius, 0.5f);
        _distance = Math.Max(_boundsRadius * 2.4f, 40f);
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
            var (_, _, center, radius) = MeshPreviewData.ComputeFramingBounds(entries);
            var safeRadius = Math.Max(radius, 0.5f);
            _sceneCenter = center;
            _sceneShadowRadius = safeRadius;
            if (entries.Count != _lastMeshCount && (entries.Count > 8 || safeRadius > _boundsRadius * 1.2f || Vector3.Distance(center, _target) > _boundsRadius * 0.6f))
            {
                _lastSingleMeshId = null;
                _lastMeshCount = entries.Count;
                ResetCamera();
                return;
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
        _glColorMask = GetProc<GlColorMaskDelegate>(gl, "glColorMask");
        _glUniform4fv = GetProc<GlUniform4fvDelegate>(gl, "glUniform4fv");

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
            uniform mat4 uModel;
            uniform mat4 uLightSpaceMatrix;
            uniform int uHasSkinning;
            uniform mat4 uBoneMatrices[220];

            out vec3 vWorldPos;
            out vec3 vNormal;
            out vec4 vTangent;
            out vec2 vUv;
            out vec4 vLightSpacePos;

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

                vec4 worldPos = uModel * vec4(pos, 1.0);
                mat3 model3 = mat3(uModel);
                vec3 wn = model3 * nrm;
                vec3 wt = model3 * tng;

                vWorldPos = worldPos.xyz;
                vNormal = length(wn) > 0.0001 ? normalize(wn) : nrm;
                vTangent = vec4(length(wt) > 0.0001 ? normalize(wt) : tng, aTangent.w);
                vUv = aUv;
                vLightSpacePos = uLightSpaceMatrix * worldPos;
                gl_Position = uMvp * vec4(pos, 1.0);
            }
            """;

        string meshFrag = header + """
            in vec3 vWorldPos;
            in vec3 vNormal;
            in vec4 vTangent;
            in vec2 vUv;
            in vec4 vLightSpacePos;

            uniform vec3 uCameraPos;
            uniform vec3 uKeyDir;
            uniform vec3 uFillDir;
            uniform vec3 uRimDir;
            uniform vec3 uKeyLightColor;
            uniform vec3 uSkyTint;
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
            uniform int uIsSelected;
            uniform int uEnableShadows;
            uniform int uLocalLightCount;
            uniform vec4 uLocalLightPosRadius[32];
            uniform vec4 uLocalLightColorInt[32];
            uniform vec4 uLocalLightDirCone[32];
            uniform sampler2D uAlbedoTex;
            uniform sampler2D uNormalTex;
            uniform sampler2D uOrmTex;
            uniform sampler2D uOcclusionTex;
            uniform sampler2D uEmissiveTex;
            uniform sampler2D uOpacityTex;
            uniform sampler2D uShadowMap;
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

                vec3 keyRad  = uKeyLightColor;
                vec3 fillRad = vec3(0.38, 0.42, 0.49) * (uSkyTint / vec3(0.20, 0.22, 0.26));
                vec3 rimRad  = vec3(0.55, 0.62, 0.72) * (uSkyTint / vec3(0.20, 0.22, 0.26));

                vec3 F0 = mix(vec3(0.04), albedo, metallic);
                vec3 keyLo = vec3(0.0);
                vec3 fillRimLo = vec3(0.0);

                if (uShadingProfile == 1)
                {
                    // Hair (subtle NdotL-masked Kajiya-Kay highlight + soft wrap diffuse, no silver blowout)
                    vec3 hairT = normalize(B + N * 0.12);
                    vec3 hairT2 = normalize(B - N * 0.14);
                    float kWrap = clamp((dot(N, keyDir) + 0.45) / 1.45, 0.0, 1.0);
                    float fWrap = clamp((dot(N, fillDir) + 0.45) / 1.45, 0.0, 1.0);
                    float kMask = max(dot(N, keyDir), 0.0);

                    float spec1 = strandSpec(hairT, V, keyDir, 84.0) * 0.07 * kMask;
                    float spec2 = strandSpec(hairT2, V, keyDir, 36.0) * 0.09 * kMask;
                    vec3 specCol = mix(vec3(1.0), albedo, 0.55) * spec1 + albedo * spec2;
                    keyLo = (albedo * (kWrap * keyRad * 0.46) + specCol) * mix(0.50, 1.0, ao);
                    fillRimLo = (albedo * (fWrap * fillRad * 0.40)) * mix(0.50, 1.0, ao);
                }
                else
                {
                    keyLo += evalPbrLight(N, V, keyDir,  keyRad,  albedo, roughness, metallic, F0);
                    fillRimLo += evalPbrLight(N, V, fillDir, fillRad, albedo, roughness, metallic, F0);
                    fillRimLo += evalPbrLight(N, V, rimDir,  rimRad,  albedo, roughness, metallic, F0);

                    // Profile 2: Subsurface Skin wrap in shadow terminator
                    if (uShadingProfile == 2)
                    {
                        float NdotL = dot(N, keyDir);
                        float sssBand = clamp(1.0 - abs(NdotL), 0.0, 1.0) * clamp(NdotL + 0.40, 0.0, 1.0);
                        keyLo += albedo * vec3(0.92, 0.34, 0.22) * sssBand * 0.16;
                    }
                    // Profile 3: Foliage backlit translucency
                    else if (uShadingProfile == 3)
                    {
                        float backLight = pow(clamp(dot(V, -keyDir), 0.0, 1.0), 3.0);
                        keyLo += albedo * keyRad * backLight * 0.28;
                    }
                    // Profile 5: ClearCoat secondary glossy lobe (eyes, lacquered surfaces)
                    else if (uShadingProfile == 5)
                    {
                        keyLo += evalPbrLight(N, V, keyDir, keyRad * 0.55, vec3(0.0), 0.08, 0.0, vec3(0.05));
                    }
                }

                // Studio / Realm Hemisphere Ambient + Roughness-aware Specular IBL approximation
                float hemi = N.y * 0.5 + 0.5;
                vec3 skyCol = uSkyTint;
                vec3 groundCol = uSkyTint * 0.26;
                vec3 envDiff = mix(groundCol, skyCol, hemi);

                vec3 R = reflect(-V, N);
                float rHemi = R.y * 0.5 + 0.5;
                vec3 envSpec = mix(vec3(0.04, 0.045, 0.055), vec3(0.24, 0.26, 0.30), pow(rHemi, 1.4));
                vec3 F_env = fresnelSchlickRoughness(max(dot(N, V), 0.0), F0, roughness);
                vec3 kD_env = (vec3(1.0) - F_env) * (1.0 - metallic);

                vec3 ambient = (kD_env * albedo * envDiff + F_env * envSpec * (1.0 - roughness * 0.85)) * ao;

                // Crisp 5x5 PCF directional shadow attenuation (sun + subtle ambient occlusion in shadow)
                float shadowLit = 1.0;
                if (uEnableShadows == 1 && uIsTranslucent == 0)
                {
                    vec3 proj = vLightSpacePos.xyz / max(vLightSpacePos.w, 0.0001);
                    proj = proj * 0.5 + 0.5;
                    if (proj.x > 0.005 && proj.x < 0.995 && proj.y > 0.005 && proj.y < 0.995 && proj.z > 0.0 && proj.z < 1.0)
                    {
                        float ndotl = max(dot(N, keyDir), 0.0);
                        float bias = max(0.0022 * (1.0 - ndotl), 0.00045);
                        float texel = 1.0 / 3072.0;
                        float occ = 0.0;
                        for (int sx = -2; sx <= 2; sx++)
                        {
                            for (int sy = -2; sy <= 2; sy++)
                            {
                                float depthSample = texture(uShadowMap, proj.xy + vec2(float(sx), float(sy)) * texel).r;
                                occ += (proj.z - bias > depthSample) ? 1.0 : 0.0;
                            }
                        }
                        shadowLit = 1.0 - (occ / 25.0);
                    }
                }

                float sunFactor = mix(0.08, 1.0, shadowLit);
                float ambShadow = mix(0.62, 1.0, shadowLit);

                // Local .umap Scene Lights (PointLight & SpotLight components)
                vec3 localLo = vec3(0.0);
                if (uLocalLightCount > 0)
                {
                    for (int li = 0; li < 32; li++)
                    {
                        if (li >= uLocalLightCount) break;
                        vec3 lPos = uLocalLightPosRadius[li].xyz;
                        float lRad = uLocalLightPosRadius[li].w;
                        vec3 toLight = lPos - vWorldPos;
                        float dist = length(toLight);
                        if (dist >= lRad || dist < 0.001) continue;

                        vec3 L = toLight / dist;
                        float fall = clamp(1.0 - (dist / lRad), 0.0, 1.0);
                        float atten = fall * fall;

                        float outerCos = uLocalLightDirCone[li].w;
                        if (outerCos > -1.5)
                        {
                            vec3 spotDir = normalize(uLocalLightDirCone[li].xyz);
                            float theta = dot(-L, spotDir);
                            float innerCos = min(outerCos + 0.14, 0.999);
                            atten *= clamp((theta - outerCos) / max(innerCos - outerCos, 0.01), 0.0, 1.0);
                        }

                        if (atten > 0.001)
                        {
                            vec3 lRadiance = uLocalLightColorInt[li].rgb * uLocalLightColorInt[li].w * atten;
                            localLo += evalPbrLight(N, V, L, lRadiance, albedo, roughness, metallic, F0);
                        }
                    }
                }

                vec3 color = keyLo * sunFactor + fillRimLo * mix(0.55, 1.0, shadowLit) + localLo + ambient * ambShadow + emissive;

                color = acesFilmic(color * 0.90 * uExposure);
                color = pow(color, vec3(1.0 / 2.2));

                // Crisp Snooper-style Fresnel orange selection rim when picked in 3D or Hierarchy
                if (uIsSelected == 1)
                {
                    float rim = pow(clamp(1.0 - max(dot(Ngeom, V), 0.0), 0.0, 1.0), 2.2);
                    vec3 selCol = vec3(0.98, 0.58, 0.16);
                    color = mix(color, selCol, clamp(rim * 0.78 + 0.12, 0.0, 0.88));
                }

                float finalAlpha = uIsTranslucent == 1 ? clamp(alpha * uBaseColor.a, 0.0, 1.0) : 1.0;
                FragColor = vec4(color, finalAlpha);
            }
            """;

        string shadowVert = header + """
            layout(location = 0) in vec3 aPos;
            layout(location = 4) in vec4 aBoneIds;
            layout(location = 5) in vec4 aBoneWeights;

            uniform mat4 uShadowMvp;
            uniform int uHasSkinning;
            uniform mat4 uBoneMatrices[220];

            void main()
            {
                vec3 pos = aPos;
                if (uHasSkinning == 1)
                {
                    mat4 skin = mat4(0.0);
                    if (aBoneWeights.x > 0.0) skin += uBoneMatrices[clamp(int(aBoneIds.x + 0.5), 0, 219)] * aBoneWeights.x;
                    if (aBoneWeights.y > 0.0) skin += uBoneMatrices[clamp(int(aBoneIds.y + 0.5), 0, 219)] * aBoneWeights.y;
                    if (aBoneWeights.z > 0.0) skin += uBoneMatrices[clamp(int(aBoneIds.z + 0.5), 0, 219)] * aBoneWeights.z;
                    if (aBoneWeights.w > 0.0) skin += uBoneMatrices[clamp(int(aBoneIds.w + 0.5), 0, 219)] * aBoneWeights.w;
                    pos = (skin * vec4(aPos, 1.0)).xyz;
                }
                gl_Position = uShadowMvp * vec4(pos, 1.0);
            }
            """;

        string shadowFrag = header + """
            out vec4 FragColor;
            void main()
            {
                FragColor = vec4(1.0);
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
        _shadowProgram = CompileProgram(gl, shadowVert, shadowFrag);

        if (_meshProgram != 0)
        {
            _uMvp = gl.GetUniformLocationString(_meshProgram, "uMvp");
            _uModel = gl.GetUniformLocationString(_meshProgram, "uModel");
            _uLightSpaceMatrix = gl.GetUniformLocationString(_meshProgram, "uLightSpaceMatrix");
            _uHasSkinning = gl.GetUniformLocationString(_meshProgram, "uHasSkinning");
            _uBoneMatrices = gl.GetUniformLocationString(_meshProgram, "uBoneMatrices[0]");
            if (_uBoneMatrices < 0)
                _uBoneMatrices = gl.GetUniformLocationString(_meshProgram, "uBoneMatrices");
            _uIsSelected = gl.GetUniformLocationString(_meshProgram, "uIsSelected");
            _uEnableShadows = gl.GetUniformLocationString(_meshProgram, "uEnableShadows");
            _uShadowMap = gl.GetUniformLocationString(_meshProgram, "uShadowMap");
            _uLocalLightCount = gl.GetUniformLocationString(_meshProgram, "uLocalLightCount");
            _uLocalLightPosRadius = gl.GetUniformLocationString(_meshProgram, "uLocalLightPosRadius[0]");
            if (_uLocalLightPosRadius < 0) _uLocalLightPosRadius = gl.GetUniformLocationString(_meshProgram, "uLocalLightPosRadius");
            _uLocalLightColorInt = gl.GetUniformLocationString(_meshProgram, "uLocalLightColorInt[0]");
            if (_uLocalLightColorInt < 0) _uLocalLightColorInt = gl.GetUniformLocationString(_meshProgram, "uLocalLightColorInt");
            _uLocalLightDirCone = gl.GetUniformLocationString(_meshProgram, "uLocalLightDirCone[0]");
            if (_uLocalLightDirCone < 0) _uLocalLightDirCone = gl.GetUniformLocationString(_meshProgram, "uLocalLightDirCone");
            _uCameraPos = gl.GetUniformLocationString(_meshProgram, "uCameraPos");
            _uKeyDir = gl.GetUniformLocationString(_meshProgram, "uKeyDir");
            _uFillDir = gl.GetUniformLocationString(_meshProgram, "uFillDir");
            _uRimDir = gl.GetUniformLocationString(_meshProgram, "uRimDir");
            _uKeyLightColor = gl.GetUniformLocationString(_meshProgram, "uKeyLightColor");
            _uSkyTint = gl.GetUniformLocationString(_meshProgram, "uSkyTint");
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

        if (_shadowProgram != 0)
        {
            _uShadowMvp = gl.GetUniformLocationString(_shadowProgram, "uShadowMvp");
            _uShadowHasSkinning = gl.GetUniformLocationString(_shadowProgram, "uHasSkinning");
            _uShadowBoneMatrices = gl.GetUniformLocationString(_shadowProgram, "uBoneMatrices[0]");
            if (_uShadowBoneMatrices < 0)
                _uShadowBoneMatrices = gl.GetUniformLocationString(_shadowProgram, "uBoneMatrices");
        }

        // Shadow Map Depth FBO (2048x2048)
        try
        {
            _shadowFbo = gl.GenFramebuffer();
            _shadowDepthTex = gl.GenTexture();
            gl.BindTexture(GL_TEXTURE_2D, _shadowDepthTex);
            gl.TexImage2D(GL_TEXTURE_2D, 0, GL_DEPTH_COMPONENT24, ShadowMapSize, ShadowMapSize, 0, GL_DEPTH_COMPONENT, GL_UNSIGNED_INT, IntPtr.Zero);
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_NEAREST);
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_NEAREST);
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_CLAMP_TO_EDGE);
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE);
            gl.BindFramebuffer(GL_FRAMEBUFFER, _shadowFbo);
            gl.FramebufferTexture2D(GL_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, GL_TEXTURE_2D, _shadowDepthTex, 0);
            // Required on Desktop OpenGL Core for depth-only FBO completeness (harmless/no-op on GLES)
            GetProc<GlBufferModeDelegate>(gl, "glDrawBuffer")?.Invoke(0);
            GetProc<GlBufferModeDelegate>(gl, "glReadBuffer")?.Invoke(0);
            _shadowReady = _shadowProgram != 0 && gl.CheckFramebufferStatus(GL_FRAMEBUFFER) == GL_FRAMEBUFFER_COMPLETE;
            gl.BindFramebuffer(GL_FRAMEBUFFER, 0);
            gl.BindTexture(GL_TEXTURE_2D, 0);
        }
        catch
        {
            _shadowReady = false;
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
        if (_shadowDepthTex != 0) { gl.DeleteTexture(_shadowDepthTex); _shadowDepthTex = 0; }
        if (_shadowFbo != 0) { gl.DeleteFramebuffer(_shadowFbo); _shadowFbo = 0; }
        if (_shadowProgram != 0) { gl.DeleteProgram(_shadowProgram); _shadowProgram = 0; }
        _shadowReady = false;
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
        float nearPlane = Math.Clamp(_boundsRadius * 0.002f, 0.05f, 50f);
        float farPlane = Math.Max(_boundsRadius * 120f, _distance * 20f);

        var view = Matrix4x4.CreateLookAt(camPos, _target, Vector3.UnitY);
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 4.0f, aspect, nearPlane, farPlane);
        var viewProj = view * proj;
        _lastViewProj = viewProj;
        _lastCamPos = camPos;

        // Precompute GPU skinning matrices once per visible mesh for this frame (shared across shadow, opaque & translucent passes)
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

        // Studio lighting directions (fixed world sun for .umap worlds so shadows stay grounded; camera-relative 3/4 for characters)
        var camForward = Vector3.Normalize(_target - camPos);
        var camRight = Vector3.Normalize(Vector3.Cross(camForward, Vector3.UnitY));
        var camUp = Vector3.Normalize(Vector3.Cross(camRight, camForward));
        bool isWorld = entries.Count > 8;
        var sceneLights = ShowSceneLights ? SceneLights : null;
        var dirLight = sceneLights?.FirstOrDefault(l => l.Kind == SceneLightKind.Directional);
        var keyDir = dirLight != null
            ? Vector3.Normalize(-dirLight.DirectionOpenGl)
            : (isWorld
                ? Vector3.Normalize(new Vector3(0.58f, 0.62f, 0.52f))
                : Vector3.Normalize(-camForward * 0.58f + camRight * 0.54f + camUp * 0.61f));
        if (keyDir.Y < 0.15f && isWorld)
            keyDir = Vector3.Normalize(new Vector3(keyDir.X, 0.45f, keyDir.Z));
        var fillDir = isWorld
            ? Vector3.Normalize(new Vector3(-0.60f, 0.45f, -0.50f))
            : Vector3.Normalize(-camForward * 0.45f - camRight * 0.80f + camUp * 0.38f);
        var rimDir = Vector3.Normalize(camForward * 0.72f - camRight * 0.38f + camUp * 0.58f);

        // 0. Shadow Map Depth Pass (3072x3072 orthographic directional sun shadow — cached for static scenes!)
        Matrix4x4 lightSpaceMatrix = _cachedLightSpaceMatrix;
        bool shadowsActive = ShowShadows && _shadowReady && ShadingMode == MeshShadingMode.Textured;
        if (shadowsActive)
        {
            int visibleCount = 0;
            for (int i = 0; i < entries.Count; i++)
                if (entries[i].IsVisible) visibleCount++;

            bool needShadowRender = _shadowMapDirty ||
                                    frameSkinMatrices != null ||
                                    _cachedShadowSceneVersion != SceneVersion ||
                                    _cachedShadowVisibleCount != visibleCount ||
                                    Vector3.DistanceSquared(_cachedShadowKeyDir, keyDir) > 1e-6f;

            if (needShadowRender)
            {
                var sCenter = _sceneCenter;
                float sRadius = Math.Max(_sceneShadowRadius, 20f);
                float extent = Math.Max(sRadius * 1.95f, 40f);
                var lightPos = sCenter + keyDir * (sRadius * 2.8f);
                var lightUp = MathF.Abs(Vector3.Dot(keyDir, Vector3.UnitY)) > 0.98f ? Vector3.UnitZ : Vector3.UnitY;
                var lightView = Matrix4x4.CreateLookAt(lightPos, sCenter, lightUp);
                var lightProj = Matrix4x4.CreateOrthographic(extent, extent, 1.0f, Math.Max(sRadius * 7.0f, 200f));
                lightSpaceMatrix = lightView * lightProj;
                _cachedLightSpaceMatrix = lightSpaceMatrix;
                _cachedShadowSceneVersion = SceneVersion;
                _cachedShadowVisibleCount = visibleCount;
                _cachedShadowKeyDir = keyDir;
                _shadowMapDirty = false;

                gl.BindFramebuffer(GL_FRAMEBUFFER, _shadowFbo);
                gl.Viewport(0, 0, ShadowMapSize, ShadowMapSize);
                gl.DepthMask(1);
                gl.Disable(GL_BLEND);
                _glColorMask?.Invoke(0, 0, 0, 0);
                gl.Clear(GL_DEPTH_BUFFER_BIT);

                gl.UseProgram(_shadowProgram);
                foreach (var entry in entries)
                {
                    if (!entry.IsVisible) continue;
                    if (!_gpuMeshes.TryGetValue(entry.MeshId, out var res) || res.Vao == 0 || res.Sections.Count == 0)
                        continue;

                    if (res.HasSkinning && _uShadowBoneMatrices >= 0 &&
                        frameSkinMatrices != null &&
                        frameSkinMatrices.TryGetValue(entry.Id, out var mats) && mats.Length > 0)
                    {
                        int boneUploadCount = Math.Min(mats.Length, MaxSkinBones);
                        fixed (Matrix4x4* mPtr = mats)
                        {
                            gl.UniformMatrix4fv(_uShadowBoneMatrices, boneUploadCount, false, &mPtr->M11);
                        }
                        _glUniform1i?.Invoke(_uShadowHasSkinning, 1);
                    }
                    else
                    {
                        _glUniform1i?.Invoke(_uShadowHasSkinning, 0);
                    }

                    gl.BindVertexArray(res.Vao);
                    gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, res.Ebo);

                    int instCount = entry.InstanceMatricesOpenGl is { Count: > 0 } instList ? instList.Count : 1;
                    for (int instIdx = 0; instIdx < instCount; instIdx++)
                    {
                        var world = entry.InstanceMatricesOpenGl is { Count: > 0 } il ? il[instIdx] : entry.WorldMatrixOpenGl;
                        var shadowMvp = world * lightSpaceMatrix;
                        gl.UniformMatrix4fv(_uShadowMvp, 1, false, &shadowMvp.M11);

                        foreach (var sec in res.Sections)
                        {
                            var mat = sec.MaterialIndex >= 0 && sec.MaterialIndex < res.Mesh.Materials.Count
                                ? res.Mesh.Materials[sec.MaterialIndex]
                                : null;
                            if (mat != null && !mat.IsVisible)
                                continue;
                            if (mat?.IsTranslucent == true && mat.ShadingProfile != MaterialShadingProfile.Hair)
                                continue;
                            gl.DrawElements(GL_TRIANGLES, sec.IndexCount, GL_UNSIGNED_INT, (IntPtr)(sec.FirstIndex * sizeof(uint)));
                        }
                    }
                }

                _glColorMask?.Invoke(1, 1, 1, 1);
                gl.BindFramebuffer(GL_FRAMEBUFFER, fb);
                gl.Viewport(0, 0, width, height);
            }
        }

        // 1. Ground Grid
        if (ShowGrid && _gridVao != 0 && _gridVertexCount > 0)
        {
            gl.UseProgram(_gridProgram);
            gl.UniformMatrix4fv(_uGridMvp, 1, false, &viewProj.M11);
            gl.Enable(GL_BLEND);
            _glBlendFunc?.Invoke(GL_SRC_ALPHA, GL_ONE_MINUS_SRC_ALPHA);
            gl.BindVertexArray(_gridVao);
            gl.DrawArrays(GL_LINES, 0, (IntPtr)_gridVertexCount);
            gl.BindVertexArray(0);
            gl.Disable(GL_BLEND);
        }

        // 2. Render all visible scene meshes with PBR shader
        gl.UseProgram(_meshProgram);
        if (_uLightSpaceMatrix >= 0)
            gl.UniformMatrix4fv(_uLightSpaceMatrix, 1, false, &lightSpaceMatrix.M11);
        _glUniform3f?.Invoke(_uCameraPos, camPos.X, camPos.Y, camPos.Z);
        _glUniform3f?.Invoke(_uKeyDir, keyDir.X, keyDir.Y, keyDir.Z);
        _glUniform3f?.Invoke(_uFillDir, fillDir.X, fillDir.Y, fillDir.Z);
        _glUniform3f?.Invoke(_uRimDir, rimDir.X, rimDir.Y, rimDir.Z);
        var keyLightCol = new Vector3(2.35f, 2.28f, 2.18f);
        var skyTint = new Vector3(0.20f, 0.22f, 0.26f);
        if (dirLight != null && dirLight.Color.LengthSquared() > 0.001f)
        {
            float maxC = MathF.Max(dirLight.Color.X, MathF.Max(dirLight.Color.Y, dirLight.Color.Z));
            var hue = maxC > 1e-4f ? dirLight.Color / maxC : Vector3.One;
            // Preserve authentic realm color tint while maintaining comfortable inspection visibility
            keyLightCol = hue * 1.85f;
            skyTint = hue * 0.23f;
        }
        if (_uKeyLightColor >= 0) _glUniform3f?.Invoke(_uKeyLightColor, keyLightCol.X, keyLightCol.Y, keyLightCol.Z);
        if (_uSkyTint >= 0) _glUniform3f?.Invoke(_uSkyTint, skyTint.X, skyTint.Y, skyTint.Z);
        _glUniform1i?.Invoke(_uAlbedoTex, 0);
        _glUniform1i?.Invoke(_uNormalTex, 1);
        _glUniform1i?.Invoke(_uOrmTex, 2);
        _glUniform1i?.Invoke(_uOcclusionTex, 3);
        _glUniform1i?.Invoke(_uEmissiveTex, 4);
        _glUniform1i?.Invoke(_uOpacityTex, 5);
        _glUniform1i?.Invoke(_uShadowMap, 6);
        _glUniform1i?.Invoke(_uEnableShadows, shadowsActive ? 1 : 0);

        // Upload up to 32 local .umap PointLight & SpotLight components
        int localCount = 0;
        if (sceneLights is { Count: > 0 } && _uLocalLightCount >= 0 && _glUniform4fv != null)
        {
            float* posRad = stackalloc float[32 * 4];
            float* colInt = stackalloc float[32 * 4];
            float* dirCone = stackalloc float[32 * 4];
            for (int i = 0; i < sceneLights.Count && localCount < 32; i++)
            {
                var l = sceneLights[i];
                if (l.Kind == SceneLightKind.Directional) continue;
                int o = localCount * 4;
                posRad[o + 0] = l.PositionOpenGl.X;
                posRad[o + 1] = l.PositionOpenGl.Y;
                posRad[o + 2] = l.PositionOpenGl.Z;
                posRad[o + 3] = l.AttenuationRadius;

                colInt[o + 0] = l.Color.X;
                colInt[o + 1] = l.Color.Y;
                colInt[o + 2] = l.Color.Z;
                colInt[o + 3] = l.Intensity;

                dirCone[o + 0] = l.DirectionOpenGl.X;
                dirCone[o + 1] = l.DirectionOpenGl.Y;
                dirCone[o + 2] = l.DirectionOpenGl.Z;
                dirCone[o + 3] = l.Kind == SceneLightKind.Spot ? l.OuterConeCos : -2.0f;
                localCount++;
            }
            if (localCount > 0)
            {
                if (_uLocalLightPosRadius >= 0) _glUniform4fv(_uLocalLightPosRadius, localCount, posRad);
                if (_uLocalLightColorInt >= 0) _glUniform4fv(_uLocalLightColorInt, localCount, colInt);
                if (_uLocalLightDirCone >= 0) _glUniform4fv(_uLocalLightDirCone, localCount, dirCone);
            }
        }
        if (_uLocalLightCount >= 0)
            _glUniform1i?.Invoke(_uLocalLightCount, localCount);

        gl.ActiveTexture(GL_TEXTURE0 + 6);
        gl.BindTexture(GL_TEXTURE_2D, shadowsActive ? _shadowDepthTex : _whiteTexture);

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
        string? selectedId = SelectedEntryId;

        // Extract 6 view frustum planes once per frame for fast bounding-sphere culling
        ExtractFrustumPlanes(viewProj, _frustumPlanes);
        bool useFrustumCulling = entries.Count > 12;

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
                if (!_gpuMeshes.TryGetValue(entry.MeshId, out var res) || res.Vao == 0 || res.Sections.Count == 0)
                    continue;

                // Quick pass relevance check: skip VAO/texture/uniform overhead if no section belongs to this pass
                bool hasRelevantSection = false;
                for (int sIdx = 0; sIdx < res.Sections.Count; sIdx++)
                {
                    var s = res.Sections[sIdx];
                    var m = s.MaterialIndex >= 0 && s.MaterialIndex < res.Mesh.Materials.Count
                        ? res.Mesh.Materials[s.MaterialIndex]
                        : null;
                    if (m != null && !m.IsVisible) continue;
                    bool isTrans = m?.IsTranslucent == true && m.ShadingProfile != MaterialShadingProfile.Hair;
                    if (isTrans == translucentPass)
                    {
                        hasRelevantSection = true;
                        break;
                    }
                }
                if (!hasRelevantSection) continue;

                var instList = entry.InstanceMatricesOpenGl;
                int instCount = instList is { Count: > 0 } ? instList.Count : 1;

                // Single-instance fast frustum reject before binding VAO/textures/uniforms
                if (useFrustumCulling && instCount == 1 &&
                    !IsSphereInFrustum(_frustumPlanes, res.Mesh.BoundsCenter, res.Mesh.BoundsRadius, entry.WorldMatrixOpenGl))
                {
                    continue;
                }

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
                bool isEntrySelected = !string.IsNullOrEmpty(selectedId) &&
                                       entry.Id.Equals(selectedId, StringComparison.OrdinalIgnoreCase);
                _glUniform1i?.Invoke(_uIsSelected, isEntrySelected ? 1 : 0);
                gl.BindVertexArray(res.Vao);
                gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, res.Ebo);

                // Section-outer / instance-inner loop: binds 6 PBR textures & 10 material uniforms ONCE per section
                // instead of rebinding them for every foliage/prop instance!
                foreach (var sec in res.Sections)
                {
                    var mat = sec.MaterialIndex >= 0 && sec.MaterialIndex < res.Mesh.Materials.Count
                        ? res.Mesh.Materials[sec.MaterialIndex]
                        : null;

                    if (mat != null && !mat.IsVisible)
                        continue;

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

                    for (int instIdx = 0; instIdx < instCount; instIdx++)
                    {
                        var world = instList is { Count: > 0 } ? instList[instIdx] : entry.WorldMatrixOpenGl;
                        if (useFrustumCulling && instCount > 1 &&
                            !IsSphereInFrustum(_frustumPlanes, res.Mesh.BoundsCenter, res.Mesh.BoundsRadius, world))
                        {
                            continue;
                        }

                        var actorMvp = world * viewProj;
                        gl.UniformMatrix4fv(_uMvp, 1, false, &actorMvp.M11);
                        if (_uModel >= 0)
                            gl.UniformMatrix4fv(_uModel, 1, false, &world.M11);

                        gl.DrawElements(GL_TRIANGLES, sec.IndexCount, GL_UNSIGNED_INT, (IntPtr)(sec.FirstIndex * sizeof(uint)));
                    }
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
                    for (int instIdx = 0; instIdx < instCount; instIdx++)
                    {
                        var world = instList is { Count: > 0 } ? instList[instIdx] : entry.WorldMatrixOpenGl;
                        if (useFrustumCulling && instCount > 1 &&
                            !IsSphereInFrustum(_frustumPlanes, res.Mesh.BoundsCenter, res.Mesh.BoundsRadius, world))
                        {
                            continue;
                        }

                        var actorMvp = world * viewProj;
                        gl.UniformMatrix4fv(_uMvp, 1, false, &actorMvp.M11);
                        if (_uModel >= 0)
                            gl.UniformMatrix4fv(_uModel, 1, false, &world.M11);
                        gl.DrawElements(GL_LINES, res.WireIndexCount, GL_UNSIGNED_INT, IntPtr.Zero);
                    }
                    gl.Disable(GL_BLEND);
                    _glUniform1i?.Invoke(_uShadingMode, shaderMode);
                    gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, res.Ebo);
                }

                if (drawWire && !translucentPass)
                {
                    gl.Disable(GL_POLYGON_OFFSET_FILL);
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

    private static void ExtractFrustumPlanes(in Matrix4x4 m, Vector4[] planes)
    {
        // Row-vector System.Numerics clip planes: Left, Right, Bottom, Top, Near, Far
        planes[0] = NormalizePlane(new Vector4(m.M14 + m.M11, m.M24 + m.M21, m.M34 + m.M31, m.M44 + m.M41));
        planes[1] = NormalizePlane(new Vector4(m.M14 - m.M11, m.M24 - m.M21, m.M34 - m.M31, m.M44 - m.M41));
        planes[2] = NormalizePlane(new Vector4(m.M14 + m.M12, m.M24 + m.M22, m.M34 + m.M32, m.M44 + m.M42));
        planes[3] = NormalizePlane(new Vector4(m.M14 - m.M12, m.M24 - m.M22, m.M34 - m.M32, m.M44 - m.M42));
        planes[4] = NormalizePlane(new Vector4(m.M14 + m.M13, m.M24 + m.M23, m.M34 + m.M33, m.M44 + m.M43));
        planes[5] = NormalizePlane(new Vector4(m.M14 - m.M13, m.M24 - m.M23, m.M34 - m.M33, m.M44 - m.M43));
    }

    private static Vector4 NormalizePlane(Vector4 p)
    {
        float len = MathF.Sqrt(p.X * p.X + p.Y * p.Y + p.Z * p.Z);
        return len > 1e-6f ? p / len : p;
    }

    private static bool IsSphereInFrustum(Vector4[] planes, Vector3 localCenter, float localRadius, in Matrix4x4 world)
    {
        var wc = Vector3.Transform(localCenter, world);
        float sx = world.M11 * world.M11 + world.M12 * world.M12 + world.M13 * world.M13;
        float sy = world.M21 * world.M21 + world.M22 * world.M22 + world.M23 * world.M23;
        float sz = world.M31 * world.M31 + world.M32 * world.M32 + world.M33 * world.M33;
        float maxScale = MathF.Sqrt(MathF.Max(sx, MathF.Max(sy, sz)));
        float r = MathF.Max(localRadius * maxScale * 1.15f, 1.0f);

        for (int i = 0; i < 6; i++)
        {
            var p = planes[i];
            if (p.X * wc.X + p.Y * wc.Y + p.Z * wc.Z + p.W < -r)
                return false;
        }
        return true;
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
        var activeIds = new HashSet<string>(entries.Select(e => e.MeshId), StringComparer.OrdinalIgnoreCase);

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

            if (!_gpuMeshes.TryGetValue(entry.MeshId, out var res) || !ReferenceEquals(res.Mesh, entry.Mesh))
            {
                if (res != null) DisposeMeshResource(gl, res);
                res = new GpuMeshResource { Mesh = entry.Mesh };
                UploadMaterialTextures(gl, res);
                UploadLodGeometry(gl, res, targetLod);
                _gpuMeshes[entry.MeshId] = res;
            }
            else if (res.UploadedLodIndex != targetLod)
            {
                UploadLodGeometry(gl, res, targetLod);
            }
        }

        var (min, _, center, radius) = MeshPreviewData.ComputeFramingBounds(entries);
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
        Focus();
        var props = e.GetCurrentPoint(this).Properties;
        _lastPointerPos = e.GetPosition(this);
        _pressPointerPos = _lastPointerPos;

        if (props.IsLeftButtonPressed)
        {
            if (e.ClickCount == 2)
            {
                ResetCamera();
                e.Handled = true;
                return;
            }
            // In unfocused .umap world mode, LMB pivots camera smoothly in-place (no 100m crane swing);
            // after clicking Focus on an actor (or on characters/props), LMB orbits around the target.
            if (_isWorldFreeCamera)
                _isFreeLooking = true;
            else
                _isOrbiting = true;
            e.Pointer.Capture(this);
            e.Handled = true;
        }
        else if (props.IsRightButtonPressed)
        {
            _isPanning = true;
            e.Pointer.Capture(this);
            e.Handled = true;
        }
        else if (props.IsMiddleButtonPressed)
        {
            _isPanning = true;
            e.Pointer.Capture(this);
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_isOrbiting && !_isPanning && !_isFreeLooking) return;

        var pos = e.GetPosition(this);
        var dx = (float)(pos.X - _lastPointerPos.X);
        var dy = (float)(pos.Y - _lastPointerPos.Y);
        _lastPointerPos = pos;

        if (_isOrbiting)
        {
            _yaw -= dx * 0.0040f;
            _pitch = Math.Clamp(_pitch + dy * 0.0040f, -1.52f, 1.52f);
            RequestNextFrameRendering();
            e.Handled = true;
        }
        else if (_isFreeLooking)
        {
            // Keep camera eye position fixed and pivot the look target smoothly (Unreal Editor / Snooper style)
            float oldCos = MathF.Cos(_pitch);
            var camPos = _target + new Vector3(
                _distance * oldCos * MathF.Sin(_yaw),
                _distance * MathF.Sin(_pitch),
                _distance * oldCos * MathF.Cos(_yaw));

            _yaw -= dx * 0.0032f;
            _pitch = Math.Clamp(_pitch + dy * 0.0032f, -1.52f, 1.52f);

            float newCos = MathF.Cos(_pitch);
            var newOffset = new Vector3(
                _distance * newCos * MathF.Sin(_yaw),
                _distance * MathF.Sin(_pitch),
                _distance * newCos * MathF.Cos(_yaw));
            _target = camPos - newOffset;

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

            float panScale = Math.Clamp(_distance * 0.0010f, 0.02f, 2.5f);
            _target -= right * (dx * panScale);
            _target += up * (dy * panScale);
            RequestNextFrameRendering();
            e.Handled = true;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_isOrbiting || _isPanning || _isFreeLooking)
        {
            var releasePos = e.GetPosition(this);
            bool wasCleanLmbClick = e.InitialPressMouseButton == MouseButton.Left &&
                                    Math.Abs(releasePos.X - _pressPointerPos.X) < 4.0 &&
                                    Math.Abs(releasePos.Y - _pressPointerPos.Y) < 4.0;

            _isOrbiting = false;
            _isPanning = false;
            _isFreeLooking = false;
            e.Pointer.Capture(null);
            e.Handled = true;

            if (wasCleanLmbClick)
                PickActorAtPoint(releasePos);
        }
    }

    private void PickActorAtPoint(Point pointerPos)
    {
        var entries = GetActiveEntries();
        if (entries.Count == 0 || Bounds.Width < 1 || Bounds.Height < 1)
            return;

        if (!Matrix4x4.Invert(_lastViewProj, out var invViewProj))
            return;

        float ndcX = (float)(2.0 * pointerPos.X / Bounds.Width - 1.0);
        float ndcY = (float)(1.0 - 2.0 * pointerPos.Y / Bounds.Height);

        var nearClip = Vector4.Transform(new Vector4(ndcX, ndcY, -1f, 1f), invViewProj);
        var farClip = Vector4.Transform(new Vector4(ndcX, ndcY, 1f, 1f), invViewProj);
        if (MathF.Abs(nearClip.W) < 1e-6f || MathF.Abs(farClip.W) < 1e-6f)
            return;

        var rayOrigin = new Vector3(nearClip.X, nearClip.Y, nearClip.Z) / nearClip.W;
        var rayEnd = new Vector3(farClip.X, farClip.Y, farClip.Z) / farClip.W;
        var rayDir = Vector3.Normalize(rayEnd - rayOrigin);

        SceneMeshEntry? bestHit = null;
        float bestDist = float.MaxValue;

        foreach (var entry in entries)
        {
            if (!entry.IsVisible || entry.Mesh.Lods.Count == 0) continue;

            int instCount = entry.InstanceMatricesOpenGl is { Count: > 0 } instList ? instList.Count : 1;
            for (int i = 0; i < instCount; i++)
            {
                var world = entry.InstanceMatricesOpenGl is { Count: > 0 } il ? il[i] : entry.WorldMatrixOpenGl;
                if (!Matrix4x4.Invert(world, out var invWorld))
                    continue;

                var localOrigin = Vector3.Transform(rayOrigin, invWorld);
                var localDir = Vector3.TransformNormal(rayDir, invWorld);
                float dirLen = localDir.Length();
                if (dirLen < 1e-6f) continue;
                localDir /= dirLen;

                if (MeshPreviewData.RayIntersectsAabb(localOrigin, localDir, entry.Mesh.BoundsMin, entry.Mesh.BoundsMax, out float localT))
                {
                    var worldHit = Vector3.Transform(localOrigin + localDir * localT, world);
                    float worldDist = Vector3.Distance(_lastCamPos, worldHit);
                    if (worldDist < bestDist)
                    {
                        bestDist = worldDist;
                        bestHit = entry;
                    }
                }
            }
        }

        ActorPicked?.Invoke(bestHit);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        float factor = MathF.Pow(0.86f, (float)e.Delta.Y);
        _distance = Math.Clamp(_distance * factor, _boundsRadius * 0.02f, _boundsRadius * 24.0f);
        RequestNextFrameRendering();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (IsFlyKey(e.Key))
        {
            _heldKeys.Add(e.Key);
            if (!_flyTimer.IsEnabled)
            {
                _flyStopwatch.Restart();
                _flyTimer.Start();
            }
            e.Handled = true;
        }
        else if (e.Key is Key.LeftShift or Key.RightShift or Key.LeftCtrl or Key.RightCtrl)
        {
            _heldKeys.Add(e.Key);
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (_heldKeys.Remove(e.Key) && !HasActiveFlyKey())
        {
            _flyTimer.Stop();
            _flyStopwatch.Reset();
        }
    }

    protected override void OnLostFocus(Avalonia.Interactivity.RoutedEventArgs e)
    {
        base.OnLostFocus(e);
        _heldKeys.Clear();
        _flyTimer.Stop();
        _flyStopwatch.Reset();
    }

    private static bool IsFlyKey(Key key) => key is Key.W or Key.A or Key.S or Key.D or Key.Q or Key.E;

    private bool HasActiveFlyKey()
    {
        foreach (var k in _heldKeys)
        {
            if (IsFlyKey(k)) return true;
        }
        return false;
    }

    private void OnFlyTimerTick(object? sender, EventArgs e)
    {
        if (!HasActiveFlyKey())
        {
            _flyTimer.Stop();
            _flyStopwatch.Reset();
            return;
        }

        float dt = (float)Math.Clamp(_flyStopwatch.Elapsed.TotalSeconds, 0.001, 0.05);
        _flyStopwatch.Restart();

        float cosPitch = MathF.Cos(_pitch);
        var forward = Vector3.Normalize(new Vector3(
            -cosPitch * MathF.Sin(_yaw),
            -MathF.Sin(_pitch),
            -cosPitch * MathF.Cos(_yaw)));
        var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        var up = Vector3.UnitY;

        float boost = 1.0f;
        if (_heldKeys.Contains(Key.LeftShift) || _heldKeys.Contains(Key.RightShift))
            boost = 3.0f;
        else if (_heldKeys.Contains(Key.LeftCtrl) || _heldKeys.Contains(Key.RightCtrl))
            boost = 0.25f;

        // In model Orbit mode (without holding RMB Free-Look), W/S cleanly dolly zoom distance
        // so _target stays anchored on the model instead of drifting behind it during LMB orbit.
        if (!_isWorldFreeCamera && !_isFreeLooking)
        {
            bool changed = false;
            float zoomDir = 0f;
            if (_heldKeys.Contains(Key.W)) zoomDir -= 1f;
            if (_heldKeys.Contains(Key.S)) zoomDir += 1f;
            if (zoomDir != 0f)
            {
                float factor = MathF.Exp(zoomDir * 1.45f * boost * dt);
                _distance = Math.Clamp(_distance * factor, _boundsRadius * 0.05f, _boundsRadius * 24.0f);
                changed = true;
            }

            var panMove = Vector3.Zero;
            if (_heldKeys.Contains(Key.D)) panMove += right;
            if (_heldKeys.Contains(Key.A)) panMove -= right;
            if (_heldKeys.Contains(Key.E)) panMove += up;
            if (_heldKeys.Contains(Key.Q)) panMove -= up;
            if (panMove.LengthSquared() > 1e-6f)
            {
                panMove = Vector3.Normalize(panMove);
                float panSpeed = Math.Clamp(_distance * 0.45f, 20f, 600f);
                _target += panMove * (panSpeed * boost * dt);
                changed = true;
            }

            if (changed)
                RequestNextFrameRendering();
            return;
        }

        var move = Vector3.Zero;
        if (_heldKeys.Contains(Key.W)) move += forward;
        if (_heldKeys.Contains(Key.S)) move -= forward;
        if (_heldKeys.Contains(Key.D)) move += right;
        if (_heldKeys.Contains(Key.A)) move -= right;
        if (_heldKeys.Contains(Key.E)) move += up;
        if (_heldKeys.Contains(Key.Q)) move -= up;

        if (move.LengthSquared() > 1e-6f)
        {
            move = Vector3.Normalize(move);

            // Keep fly speed human-comfortable even in huge .umap worlds (never Mach 1)
            float baseSpeed = Math.Clamp(_distance * 0.32f, 40f, 900f);
            _target += move * (baseSpeed * boost * dt);
            RequestNextFrameRendering();
        }
    }
}
