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

    private sealed class GpuMeshResource
    {
        public required MeshPreviewData Mesh { get; init; }
        public int UploadedLodIndex { get; set; } = -1;
        public int Vao { get; set; }
        public int Vbo { get; set; }
        public int Ebo { get; set; }
        public int WireEbo { get; set; }
        public int WireIndexCount { get; set; }
        public List<MeshSectionData> Sections { get; set; } = [];
        public Dictionary<int, int> MaterialTextures { get; } = new();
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

    // GL state
    private bool _glReady;
    private GlUniform1iDelegate? _glUniform1i;
    private GlUniform3fDelegate? _glUniform3f;
    private GlUniform4fDelegate? _glUniform4f;
    private GlBlendFuncDelegate? _glBlendFunc;
    private GlPolygonOffsetDelegate? _glPolygonOffset;

    private int _meshProgram;
    private int _uMvp = -1;
    private int _uCameraPos = -1;
    private int _uBaseColor = -1;
    private int _uShadingMode = -1;
    private int _uHasTexture = -1;
    private int _uAlphaCutout = -1;
    private int _uAlbedoTex = -1;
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
            // Smoothly re-frame target & distance when newly appended parts significantly expand the scene, preserving user orbit angle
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

        bool isEs = GlVersion.Type == GlProfileType.OpenGLES;
        string header = isEs
            ? "#version 300 es\nprecision highp float;\n"
            : "#version 330 core\n";

        string meshVert = header + """
            layout(location = 0) in vec3 aPos;
            layout(location = 1) in vec3 aNormal;
            layout(location = 2) in vec2 aUv;

            uniform mat4 uMvp;

            out vec3 vWorldPos;
            out vec3 vNormal;
            out vec2 vUv;

            void main()
            {
                vWorldPos = aPos;
                vNormal = aNormal;
                vUv = aUv;
                gl_Position = uMvp * vec4(aPos, 1.0);
            }
            """;

        string meshFrag = header + """
            in vec3 vWorldPos;
            in vec3 vNormal;
            in vec2 vUv;

            uniform vec3 uCameraPos;
            uniform vec4 uBaseColor;
            uniform int uShadingMode;
            uniform int uHasTexture;
            uniform int uAlphaCutout;
            uniform sampler2D uAlbedoTex;
            uniform vec4 uWireColor;

            out vec4 FragColor;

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

                vec3 N = normalize(vNormal);
                if (!gl_FrontFacing) N = -N;

                if (uShadingMode == 3)
                {
                    FragColor = vec4(N * 0.5 + 0.5, 1.0);
                    return;
                }

                vec3 albedo = vec3(0.73, 0.77, 0.82);
                if (uShadingMode == 0)
                {
                    if (uHasTexture == 1)
                    {
                        vec4 texel = texture(uAlbedoTex, vUv);
                        if (uAlphaCutout == 1 && texel.a < 0.35)
                            discard;
                        albedo = texel.rgb * uBaseColor.rgb;
                    }
                    else
                    {
                        albedo = uBaseColor.rgb;
                    }
                }

                // Studio 3-point + hemisphere lighting
                vec3 V = normalize(uCameraPos - vWorldPos);
                vec3 keyDir = normalize(vec3(0.55, 0.78, 0.45));
                vec3 fillDir = normalize(vec3(-0.65, 0.25, -0.55));

                float keyDiff = max(dot(N, keyDir), 0.0);
                float fillDiff = max(dot(N, fillDir), 0.0);
                float hemi = N.y * 0.5 + 0.5;
                vec3 ambient = mix(vec3(0.11, 0.13, 0.17), vec3(0.26, 0.30, 0.36), hemi);

                vec3 H = normalize(keyDir + V);
                float spec = pow(max(dot(N, H), 0.0), 36.0) * 0.22;
                float rim = pow(1.0 - max(dot(N, V), 0.0), 3.0) * 0.14;

                vec3 lit = albedo * (ambient + keyDiff * vec3(0.95, 0.94, 0.92) + fillDiff * vec3(0.24, 0.34, 0.46))
                         + vec3(spec) + vec3(0.22, 0.65, 0.95) * rim;

                FragColor = vec4(clamp(lit, 0.0, 1.0), 1.0);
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
            _uCameraPos = gl.GetUniformLocationString(_meshProgram, "uCameraPos");
            _uBaseColor = gl.GetUniformLocationString(_meshProgram, "uBaseColor");
            _uShadingMode = gl.GetUniformLocationString(_meshProgram, "uShadingMode");
            _uHasTexture = gl.GetUniformLocationString(_meshProgram, "uHasTexture");
            _uAlphaCutout = gl.GetUniformLocationString(_meshProgram, "uAlphaCutout");
            _uAlbedoTex = gl.GetUniformLocationString(_meshProgram, "uAlbedoTex");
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

        // 2. Render all visible scene meshes
        gl.UseProgram(_meshProgram);
        gl.UniformMatrix4fv(_uMvp, 1, false, &mvp.M11);
        _glUniform3f?.Invoke(_uCameraPos, camPos.X, camPos.Y, camPos.Z);
        _glUniform1i?.Invoke(_uAlbedoTex, 0);

        bool drawWire = ShadingMode == MeshShadingMode.Wireframe || ShowWireframeOverlay;
        int shaderMode = ShadingMode switch
        {
            MeshShadingMode.Textured => 0,
            MeshShadingMode.Clay => 1,
            MeshShadingMode.Wireframe => 2,
            MeshShadingMode.Normals => 3,
            _ => 0
        };

        gl.ActiveTexture(GL_TEXTURE0);

        foreach (var entry in entries)
        {
            if (!entry.IsVisible) continue;
            if (!_gpuMeshes.TryGetValue(entry.Id, out var res) || res.Vao == 0 || res.Sections.Count == 0)
                continue;

            if (drawWire)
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

                if (mat != null && res.MaterialTextures.TryGetValue(mat.Index, out int boundTex) && boundTex != 0)
                {
                    gl.BindTexture(GL_TEXTURE_2D, boundTex);
                    _glUniform1i?.Invoke(_uHasTexture, 1);
                    _glUniform1i?.Invoke(_uAlphaCutout, mat.UseAlphaCutout ? 1 : 0);
                }
                else
                {
                    gl.BindTexture(GL_TEXTURE_2D, _whiteTexture);
                    _glUniform1i?.Invoke(_uHasTexture, 0);
                    _glUniform1i?.Invoke(_uAlphaCutout, 0);
                }

                var color = mat?.BaseColor ?? new Vector4(0.76f, 0.80f, 0.85f, 1.0f);
                _glUniform4f?.Invoke(_uBaseColor, color.X, color.Y, color.Z, color.W);

                gl.DrawElements(GL_TRIANGLES, sec.IndexCount, GL_UNSIGNED_INT, (IntPtr)(sec.FirstIndex * sizeof(uint)));
            }

            if (drawWire)
            {
                gl.Disable(GL_POLYGON_OFFSET_FILL);
            }

            if (drawWire && res.WireEbo != 0 && res.WireIndexCount > 0)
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

        gl.BindVertexArray(0);
        gl.BindTexture(GL_TEXTURE_2D, 0);
        gl.UseProgram(0);
    }

    private void SyncGpuScene(GlInterface gl, List<SceneMeshEntry> entries)
    {
        var activeIds = new HashSet<string>(entries.Select(e => e.Id), StringComparer.OrdinalIgnoreCase);

        // Dispose removed meshes
        var toRemove = _gpuMeshes.Keys.Where(k => !activeIds.Contains(k)).ToList();
        foreach (var id in toRemove)
        {
            DisposeMeshResource(gl, _gpuMeshes[id]);
            _gpuMeshes.Remove(id);
        }

        // Upload new meshes or update LOD if changed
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

        int stride = 8 * sizeof(float);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 3, GL_FLOAT, 0, stride, IntPtr.Zero);
        gl.EnableVertexAttribArray(1);
        gl.VertexAttribPointer(1, 3, GL_FLOAT, 0, stride, (IntPtr)(3 * sizeof(float)));
        gl.EnableVertexAttribArray(2);
        gl.VertexAttribPointer(2, 2, GL_FLOAT, 0, stride, (IntPtr)(6 * sizeof(float)));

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

    private unsafe void UploadMaterialTextures(GlInterface gl, GpuMeshResource res)
    {
        foreach (var mat in res.Mesh.Materials)
        {
            if (!mat.HasTexture || mat.RgbaPixels == null) continue;

            int tex = gl.GenTexture();
            gl.BindTexture(GL_TEXTURE_2D, tex);
            fixed (byte* p = mat.RgbaPixels)
            {
                gl.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, mat.TextureWidth, mat.TextureHeight, 0, GL_RGBA, GL_UNSIGNED_BYTE, (IntPtr)p);
            }
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR);
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_REPEAT);
            gl.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_REPEAT);
            gl.BindTexture(GL_TEXTURE_2D, 0);
            res.MaterialTextures[mat.Index] = tex;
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
        if (res.Ebo != 0) { gl.DeleteBuffer(res.Ebo); res.Ebo = 0; }
        if (res.WireEbo != 0) { gl.DeleteBuffer(res.WireEbo); res.WireEbo = 0; }
        res.WireIndexCount = 0;
        res.Sections = [];
        res.UploadedLodIndex = -1;
    }

    private static void DisposeMeshResource(GlInterface gl, GpuMeshResource res)
    {
        DisposeMeshGeometry(gl, res);
        foreach (var tex in res.MaterialTextures.Values)
        {
            if (tex != 0) gl.DeleteTexture(tex);
        }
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
