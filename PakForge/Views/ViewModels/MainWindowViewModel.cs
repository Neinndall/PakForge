using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CUE4Parse_Conversion.Options;
using PakForge.Views.Models;
using PakForge.Services;

namespace PakForge.Views.ViewModels;

public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private readonly ProfileStore _profileStore = new();
    private readonly SettingsStore _settingsStore = new();
    private readonly UnrealWorkspaceService _workspace = new();
    private readonly UnrealWorkspaceService _baselineWorkspace = new();
    private readonly SimpleDiffService _diffService = new();
    private readonly SnapshotService _snapshotService = new();
    private readonly AudioService _audioPlayer = new();
    private readonly DispatcherTimer _audioTimer;

    private List<VirtualFileItem> _allFiles = [];
    private List<VirtualFileItem> _removedFiles = [];
    private FolderNode _fullRootFolder;
    private bool _suppressFilterRefresh;
    private Dictionary<string, VirtualFileItem> _baselineFilesByPath = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, string> _snapshotCachedJson;
    private string _activeSnapshotFilePath;
    private bool _activeSnapshotIsArchive;
    private int _activeSnapshotCachedCount;
    private PatchDeltaSummary _activeDelta;
    private ComputedDiffResult _currentDiffResult;
    private List<int> _diffChangeAnchorIndices = [];
    private CancellationTokenSource _loadCts;
    private CancellationTokenSource _inspectCts;
    private CancellationTokenSource _snapshotCts;
    private CancellationTokenSource _exportCts;
    private CancellationTokenSource _contentSearchCts;
    private CancellationTokenSource _searchDebounceCts;
    private List<VirtualFileItem> _lastContentSearchMatches;
    private bool _isTreeSearchFiltered;
    private string _preSearchSelectedFolderPath;
    private string _localSearchScopePath;
    public ExportSettings ExportSettings { get; private set; } = new();
    private TexturePreviewData _currentTextureData;
    private StructuredTableData _currentTableData;
    private string _baselineDiffText = string.Empty;

    public event Action<string> JsonDocumentUpdated;
    public event Action<StructuredTableData> TableDataUpdated;
    public event Action<int, bool> ScrollDiffToIndexRequested;

    // Profiles
    public ObservableCollection<GameProfile> Profiles { get; } = [];
    [ObservableProperty] private GameProfile _selectedProfile;

    // Tree & Filters
    public ObservableCollection<FolderNode> RootFolders { get; } = [];
    [ObservableProperty] private FolderNode _selectedFolder;
    [ObservableProperty] private string _explorerModeBadge = "PAK / UTOC";
    [ObservableProperty] private string _explorerModeBadgeColor = "#38BDF8";

    public ObservableCollection<string> ArchiveFilters { get; } = ["All Archives"];
    [ObservableProperty] private string _selectedArchiveFilter = "All Archives";

    public ObservableCollection<string> ExtensionFilters { get; } =
    [
        "All Types", ".uasset", ".umap", ".uexp", ".ubulk", ".locres", ".ini", ".json", ".txt", ".csv", ".png", ".bnk", ".pck", ".wem", ".wav", ".ogg"
    ];
    [ObservableProperty] private string _selectedExtensionFilter = "All Types";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCategoryAll))]
    [NotifyPropertyChangedFor(nameof(IsCategoryImages))]
    [NotifyPropertyChangedFor(nameof(IsCategoryMeshes))]
    [NotifyPropertyChangedFor(nameof(IsCategoryAudio))]
    [NotifyPropertyChangedFor(nameof(IsCategoryData))]
    [NotifyPropertyChangedFor(nameof(IsCategoryMaps))]
    private AssetFilterCategory _selectedCategory = AssetFilterCategory.All;

    public bool IsCategoryAll => SelectedCategory == AssetFilterCategory.All;
    public bool IsCategoryImages => SelectedCategory == AssetFilterCategory.Images;
    public bool IsCategoryMeshes => SelectedCategory == AssetFilterCategory.Meshes;
    public bool IsCategoryAudio => SelectedCategory == AssetFilterCategory.Audio;
    public bool IsCategoryData => SelectedCategory == AssetFilterCategory.Data;
    public bool IsCategoryMaps => SelectedCategory == AssetFilterCategory.Maps;

    [ObservableProperty] private bool _hasAssetRegistryClasses;
    [ObservableProperty] private string _assetRegistryToolTip = "No AssetRegistry.bin found in this mount (filtering by file extension only)";

    [ObservableProperty] private string _searchQuery = string.Empty;
    [ObservableProperty] private bool _useRegexSearch;
    [ObservableProperty] private bool _searchGlobally = true;
    [ObservableProperty] private bool _filterTreeOnSearch = true;
    [ObservableProperty] private bool _searchInContent;
    [ObservableProperty] private bool _includeUassetContent;
    [ObservableProperty] private bool _isSearchingContent;
    [ObservableProperty] private bool _isShowingSearchPaths;

    public bool HasSearchQuery => !string.IsNullOrWhiteSpace(SearchQuery);

    public string SearchWatermark => SearchInContent
        ? "Search inside files (press Enter)..."
        : "Search assets, paths, or regex...";

    // Snapshots & Comparison State
    [ObservableProperty] private bool _hasActiveComparison;
    [ObservableProperty] private bool _isDirectoryComparison;
    [ObservableProperty] private string _comparisonBadgeText = "SNAPSHOT DELTA";
    [ObservableProperty] private string _comparisonBadgeBackground = "#0284C7";
    [ObservableProperty] private string _comparisonBannerBackground = "#0C1E2E";
    [ObservableProperty] private string _comparisonBannerBorder = "#0369A1";
    [ObservableProperty] private string _activeComparisonLabel = "No comparison active";
    [ObservableProperty] private string _patchDeltaSummaryText = string.Empty;
    [ObservableProperty] private string _selectedDeltaMode = "All";
    [ObservableProperty] private string _selectedMountMode = "All";
    public IReadOnlyList<string> DeltaModes { get; } = ["All", "New + Mod", "New", "Modified", "Removed"];
    public IReadOnlyList<string> MountModes { get; } = ["All", "New + Mod", "New", "Modified", "Removed"];

    public bool HasSelectedProfile => SelectedProfile != null;
    partial void OnSelectedProfileChanged(GameProfile value)
    {
        OnPropertyChanged(nameof(HasSelectedProfile));
        RefreshFavoritesFromProfile();
    }

    // Profile Favorites (pinned folders & files)
    public ObservableCollection<FavoriteDisplayItem> Favorites { get; } = [];
    [ObservableProperty] private bool _isFavoritesExpanded = true;
    public bool HasFavorites => Favorites.Count > 0;
    public string FavoritesHeaderCount => Favorites.Count.ToString();
    public string FavoritesChevron => IsFavoritesExpanded ? "▾" : "▸";
    partial void OnIsFavoritesExpandedChanged(bool value) => OnPropertyChanged(nameof(FavoritesChevron));

    [RelayCommand]
    private void ToggleFavoritesSection() => IsFavoritesExpanded = !IsFavoritesExpanded;

    // Settings
    [ObservableProperty] private bool _autoSaveSnapshotOnMount;
    [ObservableProperty] private int _maxDisplayFiles = 5000;
    public string SnapshotsDirectory => _snapshotService.SnapshotsDirectory;
    public string AppVersion { get; } = ResolveDisplayVersion();
    public string StatusFooterVersion => $"PakForge {AppVersion}";

    private static string ResolveDisplayVersion()
    {
        var v = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
        if (v == null) return "v1.0.0";
        return v.Revision > 0
            ? $"v{v.Major}.{v.Minor}.{v.Build}.{v.Revision}"
            : $"v{v.Major}.{v.Minor}.{v.Build}";
    }

    public ObservableCollection<VirtualFileItem> FilteredFiles { get; } = [];
    [ObservableProperty] private VirtualFileItem _selectedFile;

    // Inspector State
    [ObservableProperty] private bool _hasSelectedAsset;
    public bool IsAssetListVisible => !HasSelectedAsset || ShowAssetListPanel;
    partial void OnHasSelectedAssetChanged(bool value) => OnPropertyChanged(nameof(IsAssetListVisible));
    private readonly InspectorTabManager _tabManager = new();
    public ObservableCollection<InspectorTabItem> InspectorTabs => _tabManager.Tabs;
    public bool HasInspectorTabs => _tabManager.Tabs.Count > 0;
    public bool HasPinnedTabs => _tabManager.Tabs.Any(t => t.IsPinned);

    [ObservableProperty] private int _selectedInspectorTab;
    partial void OnSelectedInspectorTabChanged(int value)
    {
        if (_tabManager.ActiveTab != null)
            _tabManager.ActiveTab.LastInspectorSubTab = value;
    }
    [ObservableProperty] private string _currentAssetTitle = "No asset selected";
    [ObservableProperty] private string _currentAssetBreadcrumb = string.Empty;
    [ObservableProperty] private string _currentAssetSizeText = string.Empty;
    [ObservableProperty] private string _currentAssetArchive = string.Empty;
    [ObservableProperty] private string _currentAssetIconColor = "#38BDF8";
    [ObservableProperty] private string _currentAssetBadgeBg = "#0C2D48";
    [ObservableProperty] private Avalonia.Media.Geometry _currentAssetIconGeometry;
    public ObservableCollection<string> CurrentExportBadges { get; } = [];
    [ObservableProperty] private string _jsonText = "// Select a .uasset, .umap, .ini, or .json file to inspect its contents.";
    [ObservableProperty] private string _hexText = "// Select any file to inspect its raw hexadecimal bytes.";

    // Texture Viewer State
    [ObservableProperty] private Bitmap _textureBitmap;
    [ObservableProperty] private bool _hasTexture;
    [ObservableProperty] private string _textureInfo = "No Texture2D in selected asset.";
    [ObservableProperty] private string _textureResolutionBadge = string.Empty;
    [ObservableProperty] private string _textureFormatBadge = string.Empty;
    [ObservableProperty] private string _textureMipsBadge = string.Empty;
    [ObservableProperty] private string _textureSrgbBadge = string.Empty;
    [ObservableProperty] private double _textureZoom = 1.0;
    public string TextureZoomPercentText => $"{Math.Round(TextureZoom * 100)}%";
    partial void OnTextureZoomChanged(double value) => OnPropertyChanged(nameof(TextureZoomPercentText));
    [ObservableProperty] private string _selectedChannelMode = "RGBA";
    public IReadOnlyList<string> ChannelModes { get; } = ["RGBA", "RGB", "R", "G", "B", "A"];

    // 3D Mesh Viewer State
    [ObservableProperty] private MeshPreviewData _currentMeshData;
    [ObservableProperty] private bool _hasMesh;
    [ObservableProperty] private string _meshKindBadge = string.Empty;
    [ObservableProperty] private string _meshVerticesBadge = string.Empty;
    [ObservableProperty] private string _meshTrianglesBadge = string.Empty;
    [ObservableProperty] private string _meshMaterialsBadge = string.Empty;
    [ObservableProperty] private string _meshBonesBadge = string.Empty;
    [ObservableProperty] private bool _hasMeshBones;
    [ObservableProperty] private int _selectedMeshLodIndex;
    public ObservableCollection<string> MeshLodLabels { get; } = [];
    public ObservableCollection<SceneMeshEntry> SceneMeshes { get; } = [];
    public ObservableCollection<SceneMeshEntry> FilteredSceneMeshes { get; } = [];
    public ObservableCollection<MeshMaterialData> SelectedMeshMaterials { get; } = [];
    [ObservableProperty] private string _hierarchySearchQuery = string.Empty;
    [ObservableProperty] private string _materialSearchQuery = string.Empty;
    [ObservableProperty] private int _sceneRightPanelTabIndex;
    public bool IsHierarchyTabActive => SceneRightPanelTabIndex == 0;
    public bool IsMaterialsTabActive => SceneRightPanelTabIndex == 1;
    public string HierarchyTabForeground => IsHierarchyTabActive ? "#E2E8F0" : "#64748B";
    public string MaterialsTabForeground => IsMaterialsTabActive ? "#E2E8F0" : "#64748B";
    public string HierarchyTabBorder => IsHierarchyTabActive ? "#38BDF8" : "Transparent";
    public string MaterialsTabBorder => IsMaterialsTabActive ? "#38BDF8" : "Transparent";
    public string SceneMaterialsHeader => $"MATERIALS ({SelectedMeshMaterials.Count})";

    [ObservableProperty] private SceneMeshEntry _selectedSceneEntry;
    public bool HasSelectedSceneEntry => SelectedSceneEntry != null;
    public string SelectedSceneEntryId => SelectedSceneEntry?.Id;
    public event Action<SceneMeshEntry> FocusSceneEntryRequested;
    public event Action<FolderNode, VirtualFileItem> RevealInExplorerRequested;
    [ObservableProperty] private int _sceneVersion;
    [ObservableProperty] private bool _isMeshAppendMode;
    [ObservableProperty] private bool _showScenePartsPanel;
    public string ScenePartsHeader => $"HIERARCHY ({SceneMeshes.Count})";

    // Procedural Map (DBD PaperTileMap) Controls
    [ObservableProperty] private bool _isInspectingAsset;
    [ObservableProperty] private bool _hasProceduralMap;
    [ObservableProperty] private bool _isProceduralMapPanelExpanded = true;

    [RelayCommand]
    private void ToggleProceduralMapPanel() => IsProceduralMapPanelExpanded = !IsProceduralMapPanelExpanded;

    [RelayCommand]
    private void CancelInspectAsset() => _inspectCts?.Cancel();
    [ObservableProperty] private string _proceduralMapTitle = string.Empty;
    [ObservableProperty] private string _proceduralMapTilesBadge = string.Empty;
    [ObservableProperty] private decimal? _proceduralMapSeed = 1;
    private string _activeProceduralMapPath;

    partial void OnHierarchySearchQueryChanged(string value) => RefreshFilteredSceneMeshes();
    partial void OnMaterialSearchQueryChanged(string value) => RefreshSelectedMeshMaterials();
    partial void OnSceneRightPanelTabIndexChanged(int value)
    {
        OnPropertyChanged(nameof(IsHierarchyTabActive));
        OnPropertyChanged(nameof(IsMaterialsTabActive));
        OnPropertyChanged(nameof(HierarchyTabForeground));
        OnPropertyChanged(nameof(MaterialsTabForeground));
        OnPropertyChanged(nameof(HierarchyTabBorder));
        OnPropertyChanged(nameof(MaterialsTabBorder));
    }
    partial void OnSelectedSceneEntryChanged(SceneMeshEntry value)
    {
        foreach (var item in SceneMeshes)
            item.IsSelected = ReferenceEquals(item, value);
        OnPropertyChanged(nameof(HasSelectedSceneEntry));
        OnPropertyChanged(nameof(SelectedSceneEntryId));
        RefreshSelectedMeshMaterials();
    }
    [ObservableProperty] private MeshShadingMode _selectedMeshShadingMode = MeshShadingMode.Textured;
    public IReadOnlyList<MeshShadingMode> MeshShadingModes { get; } =
    [
        MeshShadingMode.Textured,
        MeshShadingMode.Unlit,
        MeshShadingMode.Clay,
        MeshShadingMode.Wireframe,
        MeshShadingMode.Normals
    ];
    [ObservableProperty] private double _meshExposure = 1.0;
    public string MeshExposureLabel => $"{MeshExposure:0.0}×";
    partial void OnMeshExposureChanged(double value) => OnPropertyChanged(nameof(MeshExposureLabel));
    [ObservableProperty] private bool _showMeshWireframeOverlay;
    [ObservableProperty] private bool _showMeshGrid = true;
    [ObservableProperty] private bool _showMeshShadows = true;
    [ObservableProperty] private bool _showSceneLights = true;
    [ObservableProperty] private IReadOnlyList<SceneLightData> _sceneLights;
    public bool HasSceneLights => SceneLights is { Count: > 0 };
    partial void OnSceneLightsChanged(IReadOnlyList<SceneLightData> value) => OnPropertyChanged(nameof(HasSceneLights));

    // 3D Animation Playback State
    public ObservableCollection<SceneAnimationEntry> SceneAnimations { get; } = [];
    [ObservableProperty] private AnimationClipData _activeAnimation;
    [ObservableProperty] private bool _hasActiveAnimation;
    [ObservableProperty] private bool _isAnimationPlaying;
    [ObservableProperty] private bool _isAnimationLooping = true;
    [ObservableProperty] private double _animationFrame;
    [ObservableProperty] private double _animationMaxFrame = 1.0;
    [ObservableProperty] private double _animationSpeed = 1.0;
    public IReadOnlyList<double> AnimationSpeeds { get; } = [0.25, 0.5, 1.0, 1.5, 2.0];
    public string SceneAnimationsHeader => $"ANIMATIONS ({SceneAnimations.Count})";
    public bool HasSceneAnimations => SceneAnimations.Count > 0;
    public string ActiveAnimationName => ActiveAnimation?.Name ?? "Bind Pose";
    public string PlayPauseLabel => IsAnimationPlaying ? "⏸" : "▶";
    public string AnimationTimeLabel
    {
        get
        {
            if (ActiveAnimation == null) return string.Empty;
            float fps = Math.Max(ActiveAnimation.FrameRate, 1f);
            double curSec = AnimationFrame / fps;
            int curFrame = (int)Math.Round(AnimationFrame);
            return $"{curSec:0.00}s / {ActiveAnimation.Duration:0.00}s  •  Frame {curFrame} / {Math.Max(0, ActiveAnimation.FrameCount - 1)}  •  {fps:0.#} fps";
        }
    }

    private readonly DispatcherTimer _animTimer;
    private readonly Stopwatch _animStopwatch = new();

    partial void OnAnimationFrameChanged(double value) => OnPropertyChanged(nameof(AnimationTimeLabel));
    partial void OnIsAnimationPlayingChanged(bool value)
    {
        OnPropertyChanged(nameof(PlayPauseLabel));
        if (value && ActiveAnimation != null)
        {
            _animStopwatch.Restart();
            _animTimer.Start();
        }
        else
        {
            _animTimer.Stop();
            _animStopwatch.Reset();
        }
    }

    partial void OnActiveAnimationChanged(AnimationClipData value)
    {
        HasActiveAnimation = value != null;
        AnimationMaxFrame = value != null ? Math.Max(1.0, value.FrameCount - 1) : 1.0;
        OnPropertyChanged(nameof(ActiveAnimationName));
        OnPropertyChanged(nameof(AnimationTimeLabel));
    }

    // DataTable / StringTable State
    [ObservableProperty] private bool _hasTable;
    [ObservableProperty] private string _tableInfo = "No DataTable or StringTable in selected asset.";
    [ObservableProperty] private string _tableSearchQuery = string.Empty;

    // Audio Studio State
    private AudioPreviewData _currentAudioData;
    [ObservableProperty] private bool _hasAudio;
    [ObservableProperty] private bool _isAudioBank;
    [ObservableProperty] private string _audioTitle = string.Empty;
    [ObservableProperty] private string _audioContainerKind = string.Empty;
    [ObservableProperty] private string _audioFormatBadge = string.Empty;
    [ObservableProperty] private string _audioSampleRateBadge = string.Empty;
    [ObservableProperty] private string _audioChannelsBadge = string.Empty;
    [ObservableProperty] private string _audioDurationBadge = "00:00";
    [ObservableProperty] private string _audioDecodeError;
    public bool HasAudioDecodeError => !string.IsNullOrEmpty(AudioDecodeError);
    partial void OnAudioDecodeErrorChanged(string value) => OnPropertyChanged(nameof(HasAudioDecodeError));

    public ObservableCollection<AudioTrackEntry> AudioTracks { get; } = [];
    public ObservableCollection<AudioTrackEntry> FilteredAudioTracks { get; } = [];
    [ObservableProperty] private string _audioTrackSearchQuery = string.Empty;
    [ObservableProperty] private AudioTrackEntry _selectedAudioTrack;
    [ObservableProperty] private float[] _audioWaveformPeaks;
    [ObservableProperty] private double _audioProgress;
    [ObservableProperty] private string _audioTimecodeText = "00:00 / 00:00";
    [ObservableProperty] private bool _isAudioPlaying;
    [ObservableProperty] private bool _isAudioLooping;
    [ObservableProperty] private double _audioVolume = 85;

    partial void OnAudioVolumeChanged(double value) => _audioPlayer.Volume = (float)(Math.Clamp(value, 0, 100) / 100.0);
    partial void OnIsAudioLoopingChanged(bool value) => _audioPlayer.IsLooping = value;
    partial void OnAudioTrackSearchQueryChanged(string value) => RefreshFilteredAudioTracks();

    // Dual-View OLD vs NEW Diff State
    [ObservableProperty] private string _diffBaselineLabel = "No baseline loaded";
    [ObservableProperty] private string _diffTargetLabel = "Current";
    [ObservableProperty] private string _diffStats = "Compare against a Snapshot or an Old Profile to inspect OLD vs NEW differences (text & images).";
    [ObservableProperty] private bool _hasSideBySideTextDiff;
    [ObservableProperty] private bool _hasImageDiff;
    [ObservableProperty] private bool _showPixelHeatmap;
    [ObservableProperty] private Bitmap _diffOldTextureBitmap;
    [ObservableProperty] private Bitmap _diffNewTextureBitmap;
    [ObservableProperty] private Bitmap _diffHeatmapBitmap;
    [ObservableProperty] private string _diffOldTextureMeta = "OLD";
    [ObservableProperty] private string _diffNewTextureMeta = "NEW";
    [ObservableProperty] private string _diffPixelChangeText = string.Empty;
    [ObservableProperty] private bool _isDiffUnifiedView;
    [ObservableProperty] private bool _showDiffChangesOnly = true;
    [ObservableProperty] private bool _diffWordWrap = true;
    [ObservableProperty] private double _diffFontSize = 11.5;
    [ObservableProperty] private double _diffSplitRatio = 0.5;
    [ObservableProperty] private string _selectedDiffContextOption = "Context: 3 lines";
    [ObservableProperty] private string _diffChangeTypeFilter = string.Empty;
    [ObservableProperty] private string _diffSearchQuery = string.Empty;
    [ObservableProperty] private int _diffAddedCount;
    [ObservableProperty] private int _diffRemovedCount;
    [ObservableProperty] private int _diffModifiedCount;
    [ObservableProperty] private int _diffTotalLinesCount;
    [ObservableProperty] private int _currentDiffHunkIndex;
    public IReadOnlyList<string> DiffContextOptions { get; } = ["Changes Only", "Context: 3 lines", "Context: 5 lines", "Context: 10 lines", "Full File"];
    public ObservableCollection<SideBySideDiffRow> SideBySideDiffRows { get; } = [];
    public ObservableCollection<DiffLineItem> UnifiedDiffRows { get; } = [];

    public bool IsSplitDiffVisible => HasSideBySideTextDiff && !IsDiffUnifiedView;
    public bool IsUnifiedDiffVisible => HasSideBySideTextDiff && IsDiffUnifiedView;
    public bool HasDiffChanges => DiffAddedCount > 0 || DiffRemovedCount > 0 || DiffModifiedCount > 0;
    public bool IsDiffIdentical => HasSideBySideTextDiff && !HasDiffChanges;
    public bool HasDiffModified => DiffModifiedCount > 0;
    public bool HasDiffSearchQuery => !string.IsNullOrEmpty(DiffSearchQuery);
    public bool CanNavigateDiffHunks => _diffChangeAnchorIndices.Count > 0;
    public Avalonia.Media.TextWrapping DiffTextWrapping => DiffWordWrap ? Avalonia.Media.TextWrapping.Wrap : Avalonia.Media.TextWrapping.NoWrap;
    public Avalonia.Controls.Primitives.ScrollBarVisibility DiffHorizontalScrollBarVisibility =>
        DiffWordWrap ? Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled : Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
    public Avalonia.Controls.GridLength DiffOldColumnWidth => new(Math.Clamp(DiffSplitRatio, 0.15, 0.85), Avalonia.Controls.GridUnitType.Star);
    public Avalonia.Controls.GridLength DiffNewColumnWidth => new(1.0 - Math.Clamp(DiffSplitRatio, 0.15, 0.85), Avalonia.Controls.GridUnitType.Star);
    public bool IsDiffSplitCustom => IsSplitDiffVisible && Math.Abs(DiffSplitRatio - 0.5) > 0.01;
    public string DiffAddedPillBorder => DiffChangeTypeFilter == "Added" ? "#34D399" : "#065F46";
    public string DiffRemovedPillBorder => DiffChangeTypeFilter == "Removed" ? "#F87171" : "#7F1D1D";
    public string DiffModifiedPillBorder => DiffChangeTypeFilter == "Modified" ? "#FBBF24" : "#92400E";
    public string DiffAddedLabel => $"+{DiffAddedCount:N0} added";
    public string DiffRemovedLabel => $"-{DiffRemovedCount:N0} removed";
    public string DiffModifiedLabel => $"~{DiffModifiedCount:N0} modified";
    public string DiffTotalLinesLabel => $"{DiffTotalLinesCount:N0} lines";
    public string DiffHunkNavLabel => _diffChangeAnchorIndices.Count == 0 ? "0 / 0" : $"{CurrentDiffHunkIndex} / {_diffChangeAnchorIndices.Count}";
    public string SplitModeBackground => !IsDiffUnifiedView ? "#16263E" : "Transparent";
    public string UnifiedModeBackground => IsDiffUnifiedView ? "#16263E" : "Transparent";
    public string SplitModeForeground => !IsDiffUnifiedView ? "#38BDF8" : "#94A3B8";
    public string UnifiedModeForeground => IsDiffUnifiedView ? "#38BDF8" : "#94A3B8";

    partial void OnHasSideBySideTextDiffChanged(bool value)
    {
        OnPropertyChanged(nameof(IsSplitDiffVisible));
        OnPropertyChanged(nameof(IsUnifiedDiffVisible));
        OnPropertyChanged(nameof(IsDiffIdentical));
        OnPropertyChanged(nameof(IsDiffSplitCustom));
    }

    partial void OnIsDiffUnifiedViewChanged(bool value)
    {
        OnPropertyChanged(nameof(IsSplitDiffVisible));
        OnPropertyChanged(nameof(IsUnifiedDiffVisible));
        OnPropertyChanged(nameof(IsDiffSplitCustom));
        OnPropertyChanged(nameof(SplitModeBackground));
        OnPropertyChanged(nameof(UnifiedModeBackground));
        OnPropertyChanged(nameof(SplitModeForeground));
        OnPropertyChanged(nameof(UnifiedModeForeground));
        RebuildVisibleDiffRows();
    }

    partial void OnDiffWordWrapChanged(bool value)
    {
        OnPropertyChanged(nameof(DiffTextWrapping));
        OnPropertyChanged(nameof(DiffHorizontalScrollBarVisibility));
    }

    partial void OnDiffSplitRatioChanged(double value)
    {
        OnPropertyChanged(nameof(DiffOldColumnWidth));
        OnPropertyChanged(nameof(DiffNewColumnWidth));
        OnPropertyChanged(nameof(IsDiffSplitCustom));
    }

    partial void OnSelectedDiffContextOptionChanged(string value)
    {
        ShowDiffChangesOnly = !string.Equals(value, "Full File", StringComparison.OrdinalIgnoreCase);
        RebuildVisibleDiffRows();
    }

    partial void OnDiffChangeTypeFilterChanged(string value)
    {
        OnPropertyChanged(nameof(DiffAddedPillBorder));
        OnPropertyChanged(nameof(DiffRemovedPillBorder));
        OnPropertyChanged(nameof(DiffModifiedPillBorder));
        RebuildVisibleDiffRows();
    }

    partial void OnShowDiffChangesOnlyChanged(bool value) => RebuildVisibleDiffRows();

    partial void OnDiffSearchQueryChanged(string value)
    {
        OnPropertyChanged(nameof(HasDiffSearchQuery));
        RebuildVisibleDiffRows();
    }

    // Export
    public IReadOnlyList<string> ExportModes { get; } = ["JSON", "Raw", "PNG"];
    [ObservableProperty] private string _selectedExportMode = "JSON";

    // Status & Logs
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private bool _isSavingSnapshot;
    [ObservableProperty] private bool _isBatchExporting;
    [ObservableProperty] private string _statusText = "Ready — Create or select a Game Profile to mount .pak / .utoc archives.";
    [ObservableProperty] private string _workspaceStats = "0 archives | 0 files";
    [ObservableProperty] private bool _showLogDrawer;
    [ObservableProperty] private bool _showExplorerPanel = true;
    [ObservableProperty] private bool _showAssetListPanel = true;
    [ObservableProperty] private bool _isInspectorExpanded;
    private bool _preExpandExplorer = true;
    private bool _preExpandAssetList = true;
    private bool _suppressExpandSync;
    public ObservableCollection<ActivityLogEntry> ActivityLogs { get; } = [];
    public string ActivityLogCountText => ActivityLogs.Count.ToString();

    partial void OnIsInspectorExpandedChanged(bool value)
    {
        if (_suppressExpandSync) return;
        _suppressExpandSync = true;
        try
        {
            if (value)
            {
                _preExpandExplorer = ShowExplorerPanel;
                _preExpandAssetList = ShowAssetListPanel;
                ShowExplorerPanel = false;
                ShowAssetListPanel = false;
            }
            else
            {
                ShowExplorerPanel = _preExpandExplorer || !_preExpandAssetList;
                ShowAssetListPanel = _preExpandAssetList || !_preExpandExplorer;
            }
        }
        finally
        {
            _suppressExpandSync = false;
        }
    }

    partial void OnShowExplorerPanelChanged(bool value)
    {
        if (_suppressExpandSync) return;
        _suppressExpandSync = true;
        IsInspectorExpanded = !ShowExplorerPanel && !ShowAssetListPanel && HasSelectedAsset;
        _suppressExpandSync = false;
    }

    partial void OnShowAssetListPanelChanged(bool value)
    {
        OnPropertyChanged(nameof(IsAssetListVisible));
        if (_suppressExpandSync) return;
        _suppressExpandSync = true;
        IsInspectorExpanded = !ShowExplorerPanel && !ShowAssetListPanel && HasSelectedAsset;
        _suppressExpandSync = false;
    }

    public MainWindowViewModel()
    {
        _animTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _animTimer.Tick += OnAnimationTimerTick;

        _audioTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
        _audioTimer.Tick += OnAudioTimerTick;
        _audioPlayer.PlaybackEnded += () => Dispatcher.UIThread.Post(() =>
        {
            IsAudioPlaying = false;
            AudioProgress = 0;
            _audioTimer.Stop();
            UpdateAudioTimecode();
        });

        var saved = _profileStore.LoadProfiles();
        ExportSettings = _settingsStore.Load();
        foreach (var p in saved.OrderByDescending(x => x.LastOpenedUtc))
            Profiles.Add(p);

        if (Profiles.Count > 0)
            SelectedProfile = Profiles[0];

        AddLog("PakForge initialized with CUE4Parse (UE4 & UE5 IoStore / Pak support).");
    }

    public void AddProfile(GameProfile profile)
    {
        Profiles.Insert(0, profile);
        SelectedProfile = profile;
        SaveProfiles();
        AddLog($"Added profile '{profile.Name}' ({profile.EngineVersion}).");
    }

    public void UpdateProfile(GameProfile updated)
    {
        var idx = Profiles.ToList().FindIndex(p => p.Id == updated.Id);
        if (idx >= 0)
        {
            Profiles[idx] = updated;
            SelectedProfile = updated;
            SaveProfiles();
            AddLog($"Updated profile '{updated.Name}'.");
        }
    }

    [RelayCommand]
    private void DeleteSelectedProfile()
    {
        if (SelectedProfile == null) return;
        var name = SelectedProfile.Name;
        Profiles.Remove(SelectedProfile);
        SelectedProfile = Profiles.FirstOrDefault();
        SaveProfiles();
        AddLog($"Deleted profile '{name}'.");
    }

    private void SaveProfiles() => _profileStore.SaveProfiles(Profiles);

    private string _mountedProfileId;
    public bool IsSelectedProfileMounted =>
        _workspace.IsLoaded &&
        SelectedProfile != null &&
        string.Equals(_mountedProfileId, SelectedProfile.Id, StringComparison.OrdinalIgnoreCase);

    [RelayCommand]
    public Task LoadSelectedProfileAsync() => LoadSelectedProfileWithSnapshotAsync(null, "All");

    public async Task LoadSelectedProfileWithSnapshotAsync(string baselineSnapshotPath, string targetDeltaMode = null)
    {
        if (SelectedProfile == null)
        {
            StatusText = "Please create or select a Game Profile first.";
            return;
        }

        _loadCts?.Cancel();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        IsBusy = true;
        StatusText = $"Mounting '{SelectedProfile.Name}' ({SelectedProfile.EngineVersion})...";
        AddLog($"Loading '{SelectedProfile.Name}' from {SelectedProfile.DirectoryPath}...");

        try
        {
            var summary = await _workspace.LoadProfileAsync(SelectedProfile, ct);
            _mountedProfileId = SelectedProfile.Id;
            _allFiles = summary.Files;
            _fullRootFolder = summary.RootFolder;
            _searchDebounceCts?.Cancel();
            _lastContentSearchMatches = null;
            _isTreeSearchFiltered = false;
            _preSearchSelectedFolderPath = null;
            _localSearchScopePath = null;
            _tabManager.ClearAll();
            NotifyTabsChanged();
            HasSelectedAsset = false;
            InspectedFilePath = null;

            _suppressFilterRefresh = true;
            try
            {
                RootFolders.Clear();
                RootFolders.Add(summary.RootFolder);
                SelectedFolder = summary.RootFolder;

                ArchiveFilters.Clear();
                ArchiveFilters.Add("All Archives");
                foreach (var arch in summary.Archives)
                    ArchiveFilters.Add(arch);
                SelectedArchiveFilter = "All Archives";
            }
            finally
            {
                _suppressFilterRefresh = false;
            }

            foreach (var log in summary.Logs)
                AddLog(log);

            SelectedProfile.LastOpenedUtc = DateTime.UtcNow;
            SaveProfiles();

            HasAssetRegistryClasses = summary.AssetRegistryClassifiedCount > 0;
            AssetRegistryToolTip = summary.AssetRegistryClassifiedCount > 0
                ? $"AssetRegistry.bin active — {summary.AssetRegistryClassifiedCount:N0} .uasset/.umap files classified by real UE class"
                : "No AssetRegistry.bin found in this mount (filtering by file extension only)";

            WorkspaceStats = $"{summary.MountedArchiveCount} mounted ({summary.UnloadedArchiveCount} locked) | {summary.TotalFiles:N0} files";
            StatusText = $"Loaded '{SelectedProfile.Name}' — {summary.TotalFiles:N0} files ready.";
            ClearActiveSnapshot();
            RefreshFavoritesFromProfile();

            if (AutoSaveSnapshotOnMount && _allFiles.Count > 0)
            {
                var snapPath = _snapshotService.SaveSnapshot(SelectedProfile, _allFiles);
                AddLog($"Auto-saved snapshot: {Path.GetFileName(snapPath)}");
            }

            if (!string.IsNullOrWhiteSpace(baselineSnapshotPath) && File.Exists(baselineSnapshotPath))
            {
                LoadSnapshotAndCompare(baselineSnapshotPath, targetDeltaMode ?? "New + Mod");
            }
            else
            {
                ApplyFilters();
            }
        }
        catch (OperationCanceledException)
        {
            StatusText = "Mount cancelled.";
        }
        catch (Exception ex)
        {
            StatusText = $"Failed to load workspace: {ex.Message}";
            AddLog($"[ERROR] {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    partial void OnSelectedFolderChanged(FolderNode value)
    {
        if (_suppressFilterRefresh) return;
        if (SearchInContent && _lastContentSearchMatches != null)
        {
            ApplyContentMatchesForSelectedFolder();
            return;
        }
        ApplyFilters();
    }

    partial void OnSelectedArchiveFilterChanged(string value)
    {
        if (_suppressFilterRefresh) return;
        if (IsSearchTreeActive())
        {
            _ = RefreshSearchAndTreeAsync(immediate: true);
            return;
        }
        RebuildExplorerTree();
        ApplyFilters();
    }

    partial void OnSelectedExtensionFilterChanged(string value)
    {
        if (_suppressFilterRefresh) return;
        if (IsSearchTreeActive())
        {
            _ = RefreshSearchAndTreeAsync(immediate: true);
            return;
        }
        ApplyFilters();
    }

    partial void OnSearchQueryChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchQuery));
        if (_suppressFilterRefresh) return;
        _searchDebounceCts?.Cancel();

        if (SearchInContent)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                _contentSearchCts?.Cancel();
                _lastContentSearchMatches = null;
                RestoreTreeAfterSearchIfNeeded();
                ApplyFilters();
            }
            return;
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            _localSearchScopePath = null;
            RestoreTreeAfterSearchIfNeeded();
            ApplyFilters();
            return;
        }

        _ = RefreshSearchAndTreeAsync(immediate: false);
    }

    partial void OnUseRegexSearchChanged(bool value)
    {
        if (_suppressFilterRefresh) return;
        if (SearchInContent)
        {
            if (!string.IsNullOrWhiteSpace(SearchQuery))
                _ = ExecuteContentSearchAsync();
            return;
        }
        if (HasSearchQuery)
            _ = RefreshSearchAndTreeAsync(immediate: true);
        else
            ApplyFilters();
    }

    partial void OnSearchGloballyChanged(bool value)
    {
        if (_suppressFilterRefresh) return;
        if (value)
            _localSearchScopePath = null;
        else if (HasSearchQuery && !_isTreeSearchFiltered)
            _localSearchScopePath = SelectedFolder?.FullPath;

        if (SearchInContent)
        {
            if (!string.IsNullOrWhiteSpace(SearchQuery))
                _ = ExecuteContentSearchAsync();
            return;
        }

        if (HasSearchQuery)
            _ = RefreshSearchAndTreeAsync(immediate: true);
        else
            ApplyFilters();
    }

    partial void OnFilterTreeOnSearchChanged(bool value)
    {
        if (_suppressFilterRefresh) return;
        if (SearchInContent && _lastContentSearchMatches != null)
        {
            if (value)
                ApplyContentSearchTree(_lastContentSearchMatches);
            else
                RestoreTreeAfterSearchIfNeeded();
            ApplyContentMatchesForSelectedFolder();
            return;
        }

        if (HasSearchQuery)
        {
            if (value)
                _ = RefreshSearchAndTreeAsync(immediate: true);
            else
            {
                RestoreTreeAfterSearchIfNeeded();
                ApplyFilters();
            }
        }
    }

    partial void OnIncludeUassetContentChanged(bool value)
    {
        if (_suppressFilterRefresh) return;
        if (SearchInContent && !string.IsNullOrWhiteSpace(SearchQuery))
            _ = ExecuteContentSearchAsync();
    }

    partial void OnSearchInContentChanged(bool value)
    {
        OnPropertyChanged(nameof(SearchWatermark));
        if (_suppressFilterRefresh) return;
        if (!value)
        {
            _contentSearchCts?.Cancel();
            _lastContentSearchMatches = null;
            if (HasSearchQuery && FilterTreeOnSearch)
                _ = RefreshSearchAndTreeAsync(immediate: true);
            else
            {
                RestoreTreeAfterSearchIfNeeded();
                ApplyFilters();
            }
        }
        else if (!string.IsNullOrWhiteSpace(SearchQuery))
        {
            _ = ExecuteContentSearchAsync();
        }
    }

    partial void OnSelectedDeltaModeChanged(string value)
    {
        if (!string.IsNullOrEmpty(value) && !string.Equals(SelectedMountMode, value, StringComparison.Ordinal))
            SelectedMountMode = value;

        UpdatePatchDeltaSummaryText();

        if (_suppressFilterRefresh) return;
        if (IsSearchTreeActive())
        {
            _ = RefreshSearchAndTreeAsync(immediate: true);
            return;
        }
        RebuildExplorerTree();
        ApplyFilters();
    }

    partial void OnSelectedCategoryChanged(AssetFilterCategory value)
    {
        if (_suppressFilterRefresh) return;
        if (IsSearchTreeActive())
        {
            _ = RefreshSearchAndTreeAsync(immediate: true);
            return;
        }
        RebuildExplorerTree();
        ApplyFilters();
    }

    [RelayCommand]
    private void SetAssetCategory(string category)
    {
        if (!Enum.TryParse<AssetFilterCategory>(category, ignoreCase: true, out var parsed))
            parsed = AssetFilterCategory.All;

        SelectedCategory = SelectedCategory == parsed && parsed != AssetFilterCategory.All
            ? AssetFilterCategory.All
            : parsed;
    }

    private void RebuildExplorerTree()
    {
        if (_allFiles.Count == 0 && _removedFiles.Count == 0)
            return;

        string previousPath = SelectedFolder?.FullPath;
        bool isDeltaFiltered = HasActiveComparison && SelectedDeltaMode != "All";
        bool isArchiveFiltered = SelectedArchiveFilter != "All Archives";
        bool isCategoryFiltered = SelectedCategory != AssetFilterCategory.All;

        FolderNode nextRoot;
        if (!isDeltaFiltered && !isArchiveFiltered && !isCategoryFiltered && _fullRootFolder != null)
        {
            nextRoot = _fullRootFolder;
            ExplorerModeBadge = "PAK / UTOC";
            ExplorerModeBadgeColor = "#38BDF8";
        }
        else
        {
            var sourceList = SelectedDeltaMode == "Removed" ? _removedFiles : _allFiles;
            var filterArchive = isArchiveFiltered ? SelectedArchiveFilter : null;
            var filterCategory = SelectedCategory;

            IEnumerable<VirtualFileItem> matching = sourceList;
            if (isDeltaFiltered && SelectedDeltaMode != "Removed")
            {
                matching = SelectedDeltaMode switch
                {
                    "New" => matching.Where(f => f.DeltaStatus == FileDeltaStatus.New),
                    "Modified" => matching.Where(f => f.DeltaStatus == FileDeltaStatus.Modified),
                    "New + Mod" => matching.Where(f => f.DeltaStatus is FileDeltaStatus.New or FileDeltaStatus.Modified),
                    _ => matching
                };
            }

            if (filterArchive != null)
            {
                matching = matching.Where(f => f.ArchiveName.Equals(filterArchive, StringComparison.OrdinalIgnoreCase));
            }

            if (isCategoryFiltered)
            {
                matching = matching.Where(f => f.MatchesCategory(filterCategory));
            }

            string rootName = isDeltaFiltered
                ? SelectedDeltaMode switch
                {
                    "New + Mod" => "New + Modified",
                    "New" => "New Files",
                    "Modified" => "Modified Files",
                    "Removed" => "Removed Files",
                    _ => "Filtered Files"
                }
                : isCategoryFiltered
                    ? filterCategory switch
                    {
                        AssetFilterCategory.Images => "Images & Textures",
                        AssetFilterCategory.Meshes => "3D Meshes & Animations",
                        AssetFilterCategory.Audio => "Audio Assets",
                        AssetFilterCategory.Data => "Data & Config",
                        AssetFilterCategory.Maps => "Maps & Levels",
                        _ => "Filtered Files"
                    }
                    : SelectedArchiveFilter;

            nextRoot = UnrealWorkspaceService.BuildFolderTree(matching, rootName);
            nextRoot.IsExpanded = true;

            // Auto-expand top-level game folder(s) when viewing a focused delta or category tree
            if ((isDeltaFiltered || isCategoryFiltered) && nextRoot.Children.Count <= 3)
            {
                foreach (var child in nextRoot.Children)
                    child.IsExpanded = true;
            }

            ExplorerModeBadge = isDeltaFiltered
                ? "DIFF TREE"
                : isCategoryFiltered
                    ? filterCategory.ToString().ToUpperInvariant()
                    : "FILTERED";
            ExplorerModeBadgeColor = isDeltaFiltered
                ? SelectedDeltaMode switch
                {
                    "New" => "#34D399",
                    "Modified" => "#F59E0B",
                    "Removed" => "#F87171",
                    _ => "#38BDF8"
                }
                : filterCategory switch
                {
                    AssetFilterCategory.Images => "#2DD4BF",
                    AssetFilterCategory.Meshes => "#38BDF8",
                    AssetFilterCategory.Audio => "#F472B6",
                    AssetFilterCategory.Data => "#FBBF24",
                    AssetFilterCategory.Maps => "#34D399",
                    _ => "#38BDF8"
                };
        }

        _suppressFilterRefresh = true;
        try
        {
            SyncFavoriteFlagsOnTree(nextRoot);
            RootFolders.Clear();
            RootFolders.Add(nextRoot);

            FolderNode restored = !string.IsNullOrEmpty(previousPath)
                ? FindFolderByPath(nextRoot, previousPath)
                : null;
            SelectedFolder = restored ?? nextRoot;
        }
        finally
        {
            _suppressFilterRefresh = false;
        }
    }

    private static FolderNode FindFolderByPath(FolderNode root, string fullPath)
    {
        var segments = fullPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var current = root;
        foreach (var seg in segments)
        {
            var next = current.Children.FirstOrDefault(c => c.Name.Equals(seg, StringComparison.OrdinalIgnoreCase));
            if (next == null) return null;
            current.IsExpanded = true;
            current = next;
        }
        return current;
    }

    private bool IsSearchTreeActive() =>
        FilterTreeOnSearch && !SearchInContent && HasSearchQuery && (_allFiles.Count > 0 || _removedFiles.Count > 0);

    private void RestoreTreeAfterSearchIfNeeded()
    {
        if (!_isTreeSearchFiltered)
            return;

        _isTreeSearchFiltered = false;
        string restorePath = SelectedFolder?.FullPath;
        if (string.IsNullOrEmpty(restorePath))
            restorePath = _preSearchSelectedFolderPath;
        _preSearchSelectedFolderPath = null;

        RebuildExplorerTree();

        if (!string.IsNullOrEmpty(restorePath) && RootFolders.Count > 0)
        {
            var found = FindFolderByPath(RootFolders[0], restorePath);
            if (found != null)
            {
                _suppressFilterRefresh = true;
                try { SelectedFolder = found; }
                finally { _suppressFilterRefresh = false; }
            }
        }
    }

    public void ApplySearchImmediately()
    {
        if (SearchInContent)
        {
            _ = ExecuteContentSearchAsync();
            return;
        }
        _ = RefreshSearchAndTreeAsync(immediate: true);
    }

    [RelayCommand]
    private void ClearSearch()
    {
        SearchQuery = string.Empty;
    }

    private async Task RefreshSearchAndTreeAsync(bool immediate)
    {
        _searchDebounceCts?.Cancel();
        var cts = new CancellationTokenSource();
        _searchDebounceCts = cts;
        var ct = cts.Token;

        try
        {
            if (!immediate)
                await Task.Delay(180, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (ct.IsCancellationRequested || SearchInContent)
            return;

        var sourceList = SelectedDeltaMode == "Removed" ? _removedFiles : _allFiles;
        if (sourceList.Count == 0)
        {
            ApplyFilters();
            return;
        }

        var query = SearchQuery?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(query))
        {
            _localSearchScopePath = null;
            RestoreTreeAfterSearchIfNeeded();
            ApplyFilters();
            return;
        }

        var matcher = SearchQueryMatcher.TryParse(query, UseRegexSearch, out var parseError);
        if (parseError != null)
        {
            FilteredFiles.Clear();
            StatusText = $"Invalid regex: {parseError}";
            return;
        }

        if (matcher == null)
        {
            RestoreTreeAfterSearchIfNeeded();
            ApplyFilters();
            return;
        }

        if (!FilterTreeOnSearch)
        {
            RestoreTreeAfterSearchIfNeeded();
            ApplyFilters();
            return;
        }

        if (!_isTreeSearchFiltered)
        {
            _preSearchSelectedFolderPath = SelectedFolder?.FullPath;
            _localSearchScopePath = !SearchGlobally ? SelectedFolder?.FullPath : null;
        }
        else if (SearchGlobally)
        {
            _localSearchScopePath = null;
        }

        bool hasDelta = HasActiveComparison && SelectedDeltaMode != "All" && SelectedDeltaMode != "Removed";
        string deltaMode = SelectedDeltaMode;
        string filterArchive = SelectedArchiveFilter != "All Archives" ? SelectedArchiveFilter : null;
        string filterExt = SelectedExtensionFilter != "All Types" ? SelectedExtensionFilter : null;
        var filterCategory = SelectedCategory;
        string scopePrefix = !SearchGlobally && !string.IsNullOrEmpty(_localSearchScopePath)
            ? _localSearchScopePath
            : null;
        int maxDisplay = Math.Max(500, MaxDisplayFiles);

        var (searchRoot, displayItems, totalMatched) = await Task.Run(() =>
        {
            var allMatches = new List<VirtualFileItem>();
            var firstPage = new List<VirtualFileItem>(Math.Min(maxDisplay, 256));

            foreach (var f in sourceList)
            {
                if (ct.IsCancellationRequested)
                    return (null as FolderNode, firstPage, 0);

                if (hasDelta)
                {
                    bool passDelta = deltaMode switch
                    {
                        "New" => f.DeltaStatus == FileDeltaStatus.New,
                        "Modified" => f.DeltaStatus == FileDeltaStatus.Modified,
                        "New + Mod" => f.DeltaStatus is FileDeltaStatus.New or FileDeltaStatus.Modified,
                        _ => true
                    };
                    if (!passDelta) continue;
                }

                if (scopePrefix != null &&
                    !f.DirectoryPath.Equals(scopePrefix, StringComparison.OrdinalIgnoreCase) &&
                    !f.DirectoryPath.StartsWith(scopePrefix + "/", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (filterArchive != null && !f.ArchiveName.Equals(filterArchive, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (filterExt != null && !f.Extension.Equals(filterExt, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (filterCategory != AssetFilterCategory.All && !f.MatchesCategory(filterCategory))
                    continue;

                if (!matcher.IsMatch(f.Path))
                    continue;

                allMatches.Add(f);
                if (firstPage.Count < maxDisplay)
                    firstPage.Add(f);
            }

            if (ct.IsCancellationRequested)
                return (null as FolderNode, firstPage, 0);

            var root = UnrealWorkspaceService.BuildFolderTree(allMatches, "Search Results");
            UnrealWorkspaceService.AutoExpandSearchTree(root);
            return (root, firstPage, allMatches.Count);
        }, ct);

        if (ct.IsCancellationRequested || searchRoot == null)
            return;

        _isTreeSearchFiltered = true;
        ExplorerModeBadge = "SEARCH TREE";
        ExplorerModeBadgeColor = "#A78BFA";

        _suppressFilterRefresh = true;
        try
        {
            SyncFavoriteFlagsOnTree(searchRoot);
            RootFolders.Clear();
            RootFolders.Add(searchRoot);
            SelectedFolder = searchRoot;
        }
        finally
        {
            _suppressFilterRefresh = false;
        }

        IsShowingSearchPaths = SearchGlobally || SearchInContent;
        FilteredFiles.Clear();
        foreach (var item in displayItems)
            FilteredFiles.Add(item);

        StatusText = totalMatched > maxDisplay
            ? $"Showing first {maxDisplay:N0} of {totalMatched:N0} matching files ({SelectedDeltaMode})."
            : $"Showing {totalMatched:N0} of {sourceList.Count:N0} files ({SelectedDeltaMode}).";
    }

    private void ApplyContentSearchTree(List<VirtualFileItem> matches)
    {
        if (!_isTreeSearchFiltered)
            _preSearchSelectedFolderPath = SelectedFolder?.FullPath;

        var contentRoot = UnrealWorkspaceService.BuildFolderTree(matches, "Content Matches");
        UnrealWorkspaceService.AutoExpandSearchTree(contentRoot);

        _isTreeSearchFiltered = true;
        ExplorerModeBadge = "CONTENT TREE";
        ExplorerModeBadgeColor = "#C084FC";

        _suppressFilterRefresh = true;
        try
        {
            SyncFavoriteFlagsOnTree(contentRoot);
            RootFolders.Clear();
            RootFolders.Add(contentRoot);
            SelectedFolder = contentRoot;
        }
        finally
        {
            _suppressFilterRefresh = false;
        }
    }

    private void ApplyContentMatchesForSelectedFolder()
    {
        if (_lastContentSearchMatches == null) return;

        var folderPrefix = SelectedFolder != null && !string.IsNullOrEmpty(SelectedFolder.FullPath)
            ? SelectedFolder.FullPath
            : null;

        IsShowingSearchPaths = true;
        FilteredFiles.Clear();
        int shown = 0;
        foreach (var m in _lastContentSearchMatches)
        {
            if (folderPrefix != null &&
                !m.DirectoryPath.Equals(folderPrefix, StringComparison.OrdinalIgnoreCase) &&
                !m.DirectoryPath.StartsWith(folderPrefix + "/", StringComparison.OrdinalIgnoreCase))
                continue;

            FilteredFiles.Add(m);
            shown++;
        }

        StatusText = folderPrefix != null
            ? $"Content search: {shown:N0} of {_lastContentSearchMatches.Count:N0} matching files in {folderPrefix}."
            : $"Content search: {_lastContentSearchMatches.Count:N0} matching file{(_lastContentSearchMatches.Count == 1 ? "" : "s")}.";
    }

    [RelayCommand]
    private void SetDeltaMode(string mode) => SelectedDeltaMode = mode;

    [RelayCommand]
    private void ClearFilters()
    {
        _searchDebounceCts?.Cancel();
        _contentSearchCts?.Cancel();
        _lastContentSearchMatches = null;
        _localSearchScopePath = null;
        _preSearchSelectedFolderPath = null;
        SearchQuery = string.Empty;
        UseRegexSearch = false;
        SearchInContent = false;
        IncludeUassetContent = false;
        SelectedArchiveFilter = "All Archives";
        SelectedExtensionFilter = "All Types";
        SelectedCategory = AssetFilterCategory.All;
        SelectedDeltaMode = "All";
        if (_isTreeSearchFiltered)
        {
            _isTreeSearchFiltered = false;
            RebuildExplorerTree();
        }
        if (RootFolders.Count > 0)
            SelectedFolder = RootFolders[0];
    }

    [RelayCommand]
    private void CancelContentSearch()
    {
        _contentSearchCts?.Cancel();
        StatusText = "Cancelling content search...";
    }

    [RelayCommand]
    public async Task ExecuteContentSearchAsync()
    {
        var query = SearchQuery?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(query))
        {
            ApplyFilters();
            return;
        }

        if (_allFiles.Count == 0)
        {
            StatusText = "Mount a workspace before searching file contents.";
            return;
        }

        if (UseRegexSearch)
        {
            try { _ = new Regex(query, RegexOptions.IgnoreCase); }
            catch (Exception ex)
            {
                StatusText = $"Invalid Regex: {ex.Message}";
                return;
            }
        }

        _contentSearchCts?.Cancel();
        _contentSearchCts = new CancellationTokenSource();
        var ct = _contentSearchCts.Token;

        var candidates = CollectContentSearchCandidates();
        if (candidates.Count == 0)
        {
            FilteredFiles.Clear();
            StatusText = "No readable files in current scope to scan.";
            return;
        }

        IsBusy = true;
        IsSearchingContent = true;
        var scopeLabel = IncludeUassetContent ? "text, .locres & .uasset files" : "text & .locres files";
        StatusText = $"Scanning {candidates.Count:N0} {scopeLabel} for \"{query}\"...";
        AddLog($"Content search: scanning {candidates.Count:N0} {scopeLabel} for \"{query}\"...");

        try
        {
            var progress = new Progress<(int Scanned, int Total, int Matches)>(p =>
            {
                StatusText = $"Scanning {p.Scanned:N0}/{p.Total:N0} files... ({p.Matches:N0} match{(p.Matches == 1 ? "" : "es")})";
            });

            var matches = await _workspace.SearchInFilesAsync(candidates, query, UseRegexSearch, progress, ct);
            ct.ThrowIfCancellationRequested();

            _lastContentSearchMatches = matches;
            IsShowingSearchPaths = true;

            if (FilterTreeOnSearch)
                ApplyContentSearchTree(matches);

            FilteredFiles.Clear();
            foreach (var m in matches)
                FilteredFiles.Add(m);

            StatusText = $"Content search: {matches.Count:N0} file{(matches.Count == 1 ? "" : "s")} contain \"{query}\" (scanned {candidates.Count:N0} files).";
            AddLog(StatusText);
        }
        catch (OperationCanceledException)
        {
            StatusText = "Content search cancelled.";
            AddLog("[WARN] Content search cancelled by user.");
        }
        catch (Exception ex)
        {
            StatusText = $"Content search error: {ex.Message}";
            AddLog($"[ERROR] Content search: {ex.Message}");
        }
        finally
        {
            IsSearchingContent = false;
            IsBusy = false;
        }
    }

    private List<VirtualFileItem> CollectContentSearchCandidates()
    {
        if (HasActiveComparison && SelectedDeltaMode == "Removed")
            return [];

        var folderPrefix = !SearchGlobally && SelectedFolder != null && !string.IsNullOrEmpty(SelectedFolder.FullPath)
            ? SelectedFolder.FullPath
            : null;
        var filterArchive = SelectedArchiveFilter != "All Archives" ? SelectedArchiveFilter : null;
        var filterExt = SelectedExtensionFilter != "All Types" ? SelectedExtensionFilter : null;
        var filterCategory = SelectedCategory;

        var result = new List<VirtualFileItem>();
        foreach (var f in _allFiles)
        {
            if (HasActiveComparison && SelectedDeltaMode != "All")
            {
                bool passDelta = SelectedDeltaMode switch
                {
                    "New" => f.DeltaStatus == FileDeltaStatus.New,
                    "Modified" => f.DeltaStatus == FileDeltaStatus.Modified,
                    "New + Mod" => f.DeltaStatus is FileDeltaStatus.New or FileDeltaStatus.Modified,
                    _ => true
                };
                if (!passDelta) continue;
            }

            if (folderPrefix != null &&
                !f.DirectoryPath.Equals(folderPrefix, StringComparison.OrdinalIgnoreCase) &&
                !f.DirectoryPath.StartsWith(folderPrefix + "/", StringComparison.OrdinalIgnoreCase))
                continue;

            if (filterArchive != null && !f.ArchiveName.Equals(filterArchive, StringComparison.OrdinalIgnoreCase))
                continue;

            bool isReadable = UnrealWorkspaceService.IsTextContentExtension(f.Extension)
                || (IncludeUassetContent && (
                    f.Extension.Equals(".uasset", StringComparison.OrdinalIgnoreCase) ||
                    f.Extension.Equals(".umap", StringComparison.OrdinalIgnoreCase) ||
                    f.Extension.Equals(".uexp", StringComparison.OrdinalIgnoreCase)));
            if (!isReadable)
                continue;

            result.Add(f);
        }

        return result;
    }

    [RelayCommand]
    public Task SaveSnapshotAsync() => SaveSnapshotToPathAsync(null);

    [RelayCommand]
    private void CancelSaveSnapshot()
    {
        _snapshotCts?.Cancel();
        StatusText = "Cancelling snapshot...";
    }

    public async Task SaveSnapshotToPathAsync(string customFilePath = null)
    {
        if (SelectedProfile == null || _allFiles.Count == 0)
        {
            StatusText = "Mount a workspace before saving a Snapshot.";
            return;
        }

        if (IsSavingSnapshot)
            return;

        var targets = SelectAllReadableSmartSnapshotTargets();
        if (targets.Count == 0)
        {
            StatusText = "No readable assets found in current scope to save.";
            return;
        }

        _snapshotCts?.Cancel();
        _snapshotCts = new CancellationTokenSource();
        var ct = _snapshotCts.Token;

        IsBusy = true;
        IsSavingSnapshot = true;
        var sw = Stopwatch.StartNew();
        StatusText = $"Saving Snapshot (0 / {targets.Count:N0} assets)...";
        AddLog($"Saving Snapshot for {targets.Count:N0} readable assets...");

        try
        {
            var profile = SelectedProfile;
            var (path, cachedCount) = await Task.Run(() =>
                _snapshotService.SaveStreamingSmartSnapshot(
                    profile,
                    _allFiles,
                    targets,
                    item => _workspace.TryExportJsonFast(item, out var json) ? json : null,
                    customFilePath,
                    (done, total, cachedSoFar, currentName) =>
                    {
                        double pct = total > 0 ? done * 100.0 / total : 0;
                        double rate = sw.Elapsed.TotalSeconds > 0.2 ? done / sw.Elapsed.TotalSeconds : 0;
                        Dispatcher.UIThread.Post(() =>
                            StatusText = $"Saving Snapshot: {done:N0}/{total:N0} ({pct:0.#}%) • {cachedSoFar:N0} JSONs • {rate:0}/s — {currentName}");
                    },
                    ct), ct);

            sw.Stop();
            StatusText = $"Saved Snapshot ({_allFiles.Count:N0} files, {cachedCount:N0} JSONs in {sw.Elapsed.TotalSeconds:0.#}s) → {Path.GetFileName(path)}";
            AddLog($"Saved Snapshot: {path} ({cachedCount:N0} JSONs in {sw.Elapsed.TotalSeconds:0.#}s)");
        }
        catch (OperationCanceledException)
        {
            StatusText = "Snapshot cancelled.";
            AddLog("Snapshot save cancelled by user.");
        }
        catch (Exception ex)
        {
            StatusText = $"Snapshot failed: {ex.Message}";
            AddLog($"[ERROR] Snapshot: {ex.Message}");
        }
        finally
        {
            IsSavingSnapshot = false;
            IsBusy = false;
        }
    }

    private List<VirtualFileItem> SelectAllReadableSmartSnapshotTargets()
    {
        bool hasUserScope = !string.IsNullOrWhiteSpace(SearchQuery)
            || SelectedArchiveFilter != "All Archives"
            || SelectedExtensionFilter != "All Types"
            || (SelectedFolder != null && !string.IsNullOrEmpty(SelectedFolder.FullPath))
            || (HasActiveComparison && SelectedDeltaMode != "All");

        IEnumerable<VirtualFileItem> source = hasUserScope ? EnumerateAllMatchingFilteredFiles() : _allFiles;
        return source.Where(IsReadableSnapshotAsset).ToList();
    }

    private IEnumerable<VirtualFileItem> EnumerateAllMatchingFilteredFiles()
    {
        var sourceList = SelectedDeltaMode == "Removed" ? _removedFiles : _allFiles;
        var matcher = SearchQueryMatcher.TryParse(SearchQuery, UseRegexSearch, out var parseError);
        if (parseError != null)
            yield break;

        var hasQuery = matcher != null;
        var folderPrefix = (_isTreeSearchFiltered || !SearchGlobally || !hasQuery) && SelectedFolder != null && !string.IsNullOrEmpty(SelectedFolder.FullPath)
            ? SelectedFolder.FullPath
            : null;
        var filterArchive = SelectedArchiveFilter != "All Archives" ? SelectedArchiveFilter : null;
        var filterExt = SelectedExtensionFilter != "All Types" ? SelectedExtensionFilter : null;
        var filterCategory = SelectedCategory;

        foreach (var f in sourceList)
        {
            if (HasActiveComparison && SelectedDeltaMode != "All" && SelectedDeltaMode != "Removed")
            {
                bool passDelta = SelectedDeltaMode switch
                {
                    "New" => f.DeltaStatus == FileDeltaStatus.New,
                    "Modified" => f.DeltaStatus == FileDeltaStatus.Modified,
                    "New + Mod" => f.DeltaStatus is FileDeltaStatus.New or FileDeltaStatus.Modified,
                    _ => true
                };
                if (!passDelta) continue;
            }

            if (folderPrefix != null &&
                !f.DirectoryPath.Equals(folderPrefix, StringComparison.OrdinalIgnoreCase) &&
                !f.DirectoryPath.StartsWith(folderPrefix + "/", StringComparison.OrdinalIgnoreCase))
                continue;

            if (filterArchive != null && !f.ArchiveName.Equals(filterArchive, StringComparison.OrdinalIgnoreCase))
                continue;

            if (filterExt != null && !f.Extension.Equals(filterExt, StringComparison.OrdinalIgnoreCase))
                continue;

            if (filterCategory != AssetFilterCategory.All && !f.MatchesCategory(filterCategory))
                continue;

            if (matcher != null && !matcher.IsMatch(f.Path))
                continue;

            yield return f;
        }
    }

    private static bool IsReadableSnapshotAsset(VirtualFileItem f)
    {
        return f.Extension.Equals(".uasset", StringComparison.OrdinalIgnoreCase) ||
               f.Extension.Equals(".umap", StringComparison.OrdinalIgnoreCase) ||
               f.Extension.Equals(".locres", StringComparison.OrdinalIgnoreCase) ||
               f.Extension.Equals(".ini", StringComparison.OrdinalIgnoreCase) ||
               f.Extension.Equals(".json", StringComparison.OrdinalIgnoreCase) ||
               f.Extension.Equals(".cfg", StringComparison.OrdinalIgnoreCase) ||
               f.Extension.Equals(".csv", StringComparison.OrdinalIgnoreCase) ||
               f.Extension.Equals(".txt", StringComparison.OrdinalIgnoreCase) ||
               f.Extension.Equals(".xml", StringComparison.OrdinalIgnoreCase) ||
               f.Extension.Equals(".uproject", StringComparison.OrdinalIgnoreCase) ||
               f.Extension.Equals(".uplugin", StringComparison.OrdinalIgnoreCase);
    }

    public async Task CompareWithProfileAsync(GameProfile oldProfile)
    {
        if (_allFiles.Count == 0)
        {
            StatusText = "Mount your NEW workspace first, then choose an Old Profile to compare against.";
            return;
        }

        IsBusy = true;
        StatusText = $"Mounting OLD baseline profile '{oldProfile.Name}' for full OLD vs NEW comparison...";
        AddLog($"Mounting baseline profile '{oldProfile.Name}' ({oldProfile.EngineVersion})...");

        try
        {
            var oldSummary = await _baselineWorkspace.LoadProfileAsync(oldProfile);
            _baselineFilesByPath = oldSummary.Files.ToDictionary(f => f.Path, f => f, StringComparer.OrdinalIgnoreCase);
            _snapshotCachedJson = null;
            _activeSnapshotFilePath = null;
            _activeSnapshotIsArchive = false;
            _activeSnapshotCachedCount = 0;

            var virtualSnap = new WorkspaceSnapshot
            {
                Label = $"OLD Profile: {oldProfile.Name} ({oldProfile.EngineVersion})",
                ProfileName = oldProfile.Name,
                EngineVersion = oldProfile.EngineVersion,
                CreatedUtc = DateTime.UtcNow,
                FileCount = oldSummary.Files.Count,
                Files = oldSummary.Files.Select(f => new SnapshotFileEntry
                {
                    Path = f.Path,
                    Size = f.Size,
                    ArchiveName = f.ArchiveName
                }).ToList()
            };

            var delta = _snapshotService.ApplyDelta(virtualSnap, _allFiles);
            _activeDelta = delta;
            _removedFiles = delta.RemovedFiles;
            HasActiveComparison = true;
            IsDirectoryComparison = true;
            ComparisonBadgeText = "DIRECTORY DIFF";
            ComparisonBadgeBackground = "#7C3AED";
            ComparisonBannerBackground = "#17112B";
            ComparisonBannerBorder = "#6D28D9";
            ActiveComparisonLabel = $"{oldProfile.Name} ({oldProfile.EngineVersion})  →  {SelectedProfile?.Name}";
            DiffBaselineLabel = $"OLD Directory: {oldProfile.Name}";
            _suppressFilterRefresh = true;
            SelectedDeltaMode = "New + Mod";
            _suppressFilterRefresh = false;
            UpdatePatchDeltaSummaryText();
            AddLog($"Directory Diff active: {ActiveComparisonLabel} | {PatchDeltaSummaryText}");
            RebuildExplorerTree();
            ApplyFilters();

            if (SelectedFile != null)
                await InspectSelectedFileAsync(SelectedFile);
        }
        catch (Exception ex)
        {
            StatusText = $"Failed to mount old profile: {ex.Message}";
            AddLog($"[ERROR] CompareWithProfile: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void LoadSnapshotAndCompare(string filePath, string targetDeltaMode = "New + Mod")
    {
        if (_allFiles.Count == 0)
        {
            StatusText = "Mount a workspace first, then load a snapshot to compare against.";
            return;
        }

        try
        {
            _baselineWorkspace.Dispose();
            _baselineFilesByPath.Clear();

            var snap = _snapshotService.LoadSnapshot(filePath);
            _snapshotCachedJson = snap.CachedJsonByPath;
            _activeSnapshotFilePath = filePath;
            _activeSnapshotIsArchive = SnapshotService.IsArchiveSnapshot(filePath);
            _activeSnapshotCachedCount = snap.CachedJsonCount > 0
                ? snap.CachedJsonCount
                : (_snapshotCachedJson?.Count ?? 0);
            var delta = _snapshotService.ApplyDelta(snap, _allFiles);
            _activeDelta = delta;
            _removedFiles = delta.RemovedFiles;
            HasActiveComparison = true;
            IsDirectoryComparison = false;
            ComparisonBadgeText = "SNAPSHOT DELTA";
            ComparisonBadgeBackground = "#0284C7";
            ComparisonBannerBackground = "#0C1E2E";
            ComparisonBannerBorder = "#0369A1";
            ActiveComparisonLabel = snap.Label;
            DiffBaselineLabel = snap.Label;
            _suppressFilterRefresh = true;
            SelectedDeltaMode = targetDeltaMode;
            _suppressFilterRefresh = false;
            UpdatePatchDeltaSummaryText();
            AddLog($"Applied snapshot '{snap.Label}' (mode: {targetDeltaMode}): {PatchDeltaSummaryText}");
            RebuildExplorerTree();
            ApplyFilters();
        }
        catch (Exception ex)
        {
            StatusText = $"Failed to load snapshot: {ex.Message}";
            AddLog($"[ERROR] Load snapshot: {ex.Message}");
        }
    }

    private void UpdatePatchDeltaSummaryText()
    {
        if (!HasActiveComparison || _activeDelta == null)
        {
            PatchDeltaSummaryText = string.Empty;
            return;
        }

        string counts = SelectedDeltaMode switch
        {
            "New" => $"+{_activeDelta.NewCount:N0} New",
            "Modified" => $"~{_activeDelta.ModifiedCount:N0} Modified",
            "Removed" => $"-{_activeDelta.RemovedCount:N0} Removed",
            "New + Mod" => $"+{_activeDelta.NewCount:N0} New  •  ~{_activeDelta.ModifiedCount:N0} Modified",
            _ => $"+{_activeDelta.NewCount:N0} New  •  ~{_activeDelta.ModifiedCount:N0} Modified  •  -{_activeDelta.RemovedCount:N0} Removed"
        };

        if (IsDirectoryComparison)
        {
            PatchDeltaSummaryText = $"{counts} (Text + Images)";
        }
        else
        {
            var cachedNote = _activeSnapshotCachedCount > 0 && SelectedDeltaMode != "Removed"
                ? $"  •  {_activeSnapshotCachedCount:N0} JSONs cached"
                : string.Empty;
            PatchDeltaSummaryText = $"{counts}{cachedNote}";
        }
    }

    [RelayCommand]
    public void ClearActiveSnapshot()
    {
        SnapshotService.ClearDelta(_allFiles);
        _baselineWorkspace.Dispose();
        _baselineFilesByPath.Clear();
        _snapshotCachedJson = null;
        _activeSnapshotFilePath = null;
        _activeSnapshotIsArchive = false;
        _activeSnapshotCachedCount = 0;
        _activeDelta = null;
        _removedFiles = [];
        HasActiveComparison = false;
        IsDirectoryComparison = false;
        ActiveComparisonLabel = "No comparison active";
        PatchDeltaSummaryText = string.Empty;
        _suppressFilterRefresh = true;
        SelectedDeltaMode = "All";
        _suppressFilterRefresh = false;
        ClearDiffView();
        RebuildExplorerTree();
        ApplyFilters();
    }

    private void ClearDiffView()
    {
        _currentDiffResult = null;
        _diffChangeAnchorIndices.Clear();
        SideBySideDiffRows.Clear();
        UnifiedDiffRows.Clear();
        HasSideBySideTextDiff = false;
        HasImageDiff = false;
        ShowPixelHeatmap = false;
        DiffOldTextureBitmap = null;
        DiffNewTextureBitmap = null;
        DiffHeatmapBitmap = null;
        DiffOldTextureMeta = "OLD";
        DiffNewTextureMeta = "NEW";
        DiffPixelChangeText = string.Empty;
        DiffAddedCount = 0;
        DiffRemovedCount = 0;
        DiffModifiedCount = 0;
        DiffTotalLinesCount = 0;
        CurrentDiffHunkIndex = 0;
        DiffSearchQuery = string.Empty;
        NotifyDiffSummaryChanged();
        DiffStats = "Compare against a Snapshot or an Old Profile to inspect OLD vs NEW differences (text & images).";
    }

    public void ExportDeltaReport(string filePath)
    {
        if (_activeDelta == null)
        {
            StatusText = "No active snapshot delta to export.";
            return;
        }

        SnapshotService.ExportDeltaReport(filePath, _activeDelta, _allFiles);
        StatusText = $"Exported Patch Delta report → {filePath}";
        AddLog(StatusText);
    }

    public string GetSelectedUeObjectPath()
    {
        if (SelectedFile == null) return string.Empty;
        var p = SelectedFile.Path.Replace('\\', '/');
        var contentIdx = p.IndexOf("/Content/", StringComparison.OrdinalIgnoreCase);
        if (contentIdx >= 0)
        {
            var rel = p[(contentIdx + "/Content/".Length)..];
            var dot = rel.LastIndexOf('.');
            if (dot > 0) rel = rel[..dot];
            return "/Game/" + rel;
        }
        return "/" + p;
    }

    private void ApplyFilters()
    {
        FilteredFiles.Clear();
        var sourceList = SelectedDeltaMode == "Removed" ? _removedFiles : _allFiles;
        if (sourceList.Count == 0)
        {
            IsShowingSearchPaths = false;
            StatusText = SelectedDeltaMode == "Removed"
                ? "No removed files in this snapshot comparison."
                : "0 files loaded.";
            return;
        }

        var matcher = SearchQueryMatcher.TryParse(SearchQuery, UseRegexSearch, out var parseError);
        if (parseError != null)
        {
            IsShowingSearchPaths = false;
            StatusText = $"Invalid regex: {parseError}";
            return;
        }

        var hasQuery = matcher != null;
        IsShowingSearchPaths = hasQuery && (SearchGlobally || SearchInContent);

        var folderPrefix = (_isTreeSearchFiltered || !SearchGlobally || !hasQuery) && SelectedFolder != null && !string.IsNullOrEmpty(SelectedFolder.FullPath)
            ? SelectedFolder.FullPath
            : null;

        var filterArchive = SelectedArchiveFilter != "All Archives" ? SelectedArchiveFilter : null;
        var filterExt = SelectedExtensionFilter != "All Types" ? SelectedExtensionFilter : null;
        var filterCategory = SelectedCategory;

        int maxDisplay = Math.Max(500, MaxDisplayFiles);
        int matched = 0;

        foreach (var f in sourceList)
        {
            if (HasActiveComparison && SelectedDeltaMode != "All" && SelectedDeltaMode != "Removed")
            {
                bool passDelta = SelectedDeltaMode switch
                {
                    "New" => f.DeltaStatus == FileDeltaStatus.New,
                    "Modified" => f.DeltaStatus == FileDeltaStatus.Modified,
                    "New + Mod" => f.DeltaStatus is FileDeltaStatus.New or FileDeltaStatus.Modified,
                    _ => true
                };
                if (!passDelta) continue;
            }

            if (folderPrefix != null)
            {
                if (!f.DirectoryPath.Equals(folderPrefix, StringComparison.OrdinalIgnoreCase) &&
                    !f.DirectoryPath.StartsWith(folderPrefix + "/", StringComparison.OrdinalIgnoreCase))
                    continue;
            }

            if (filterArchive != null && !f.ArchiveName.Equals(filterArchive, StringComparison.OrdinalIgnoreCase))
                continue;

            if (filterExt != null && !f.Extension.Equals(filterExt, StringComparison.OrdinalIgnoreCase))
                continue;

            if (filterCategory != AssetFilterCategory.All && !f.MatchesCategory(filterCategory))
                continue;

            if (matcher != null && !matcher.IsMatch(f.Path))
                continue;

            matched++;
            if (FilteredFiles.Count < maxDisplay)
                FilteredFiles.Add(f);
        }

        StatusText = matched > maxDisplay
            ? $"Showing first {maxDisplay:N0} of {matched:N0} matching files ({SelectedDeltaMode})."
            : $"Showing {matched:N0} of {sourceList.Count:N0} files ({SelectedDeltaMode}).";
    }

    public bool SuppressNextInspect { get; set; }
    public string InspectedFilePath { get; private set; }

    public void InspectFile(VirtualFileItem item) => OpenFileInTab(item, asPreview: true);

    public void OpenFileInTab(VirtualFileItem item, bool asPreview, bool pin = false)
    {
        var tab = _tabManager.OpenOrActivate(item, asPreview, pin);
        NotifyTabsChanged();
        DisplayTab(tab);
    }

    public void PromoteInspectorTab(InspectorTabItem tab)
    {
        _tabManager.PromoteTab(tab);
        NotifyTabsChanged();
    }

    [RelayCommand]
    private void ActivateInspectorTab(InspectorTabItem tab)
    {
        if (tab == null) return;
        _tabManager.SetActive(tab);
        NotifyTabsChanged();
        DisplayTab(tab);
    }

    [RelayCommand]
    private void TogglePinInspectorTab(InspectorTabItem tab)
    {
        if (tab == null) return;
        _tabManager.TogglePin(tab);
        NotifyTabsChanged();
    }

    [RelayCommand]
    private void CloseInspectorTab(InspectorTabItem tab)
    {
        if (tab == null) return;
        var next = _tabManager.CloseTab(tab);
        NotifyTabsChanged();
        if (next != null)
            DisplayTab(next);
        else
            ClearInspectorViewportState();
    }

    [RelayCommand]
    private void CloseOtherInspectorTabs(InspectorTabItem tab)
    {
        if (tab == null) return;
        var next = _tabManager.CloseOtherTabs(tab);
        NotifyTabsChanged();
        if (next != null)
            DisplayTab(next);
        else
            ClearInspectorViewportState();
    }

    [RelayCommand]
    private void CloseUnpinnedInspectorTabs()
    {
        var next = _tabManager.CloseUnpinnedTabs();
        NotifyTabsChanged();
        if (next != null)
            DisplayTab(next);
        else
            ClearInspectorViewportState();
    }

    [RelayCommand]
    private void CloseAllInspectorTabs()
    {
        _tabManager.ClearAll();
        NotifyTabsChanged();
        ClearInspectorViewportState();
    }

    private void NotifyTabsChanged()
    {
        OnPropertyChanged(nameof(HasInspectorTabs));
        OnPropertyChanged(nameof(HasPinnedTabs));
    }

    private void DisplayTab(InspectorTabItem tab)
    {
        if (!ReferenceEquals(SelectedFile, tab.File))
        {
            SuppressNextInspect = true;
            SelectedFile = tab.File;
        }

        if (tab.CachedResult != null)
        {
            _inspectCts?.Cancel();
            InspectedFilePath = tab.File.Path;
            _ = ApplyInspectionResultAsync(tab.File, tab.CachedResult, tab.LastInspectorSubTab, CancellationToken.None);
            return;
        }

        _ = InspectSelectedFileAsync(tab.File, tab);
    }

    private void ClearInspectorViewportState()
    {
        _inspectCts?.Cancel();
        if (IsInspectorExpanded)
            IsInspectorExpanded = false;
        if (SelectedFile != null)
        {
            SuppressNextInspect = true;
            SelectedFile = null;
            SuppressNextInspect = false;
        }
        InspectedFilePath = null;
        HasSelectedAsset = false;
        HasProceduralMap = false;
        _activeProceduralMapPath = null;

        SceneLights = null;
        ShowScenePartsPanel = false;
        IsMeshAppendMode = false;
        ClearSceneAnimations();
        ClearSceneInternal();

        LoadAudioPreview(null);
        HasTexture = false;
        TextureBitmap = null;
        HasTable = false;
        _currentTableData = null;
        TableDataUpdated?.Invoke(null);
    }

    private void TrimTabResultCache()
    {
        const int maxCachedTabs = 16;
        int cachedCount = _tabManager.Tabs.Count(t => t.CachedResult != null);
        if (cachedCount <= maxCachedTabs)
            return;

        foreach (var t in _tabManager.Tabs)
        {
            if (cachedCount <= maxCachedTabs) break;
            if (t.CachedResult != null && !t.IsActive && !t.IsPinned)
            {
                t.CachedResult = null;
                cachedCount--;
            }
        }
    }

    partial void OnSelectedFileChanged(VirtualFileItem value)
    {
        if (SuppressNextInspect)
        {
            SuppressNextInspect = false;
            return;
        }
        if (value != null)
            OpenFileInTab(value, asPreview: true);
    }

    private async Task InspectSelectedFileAsync(VirtualFileItem item, InspectorTabItem targetTab = null)
    {
        InspectedFilePath = item.Path;
        _inspectCts?.Cancel();
        _inspectCts = new CancellationTokenSource();
        var ct = _inspectCts.Token;

        if (item.DeltaStatus == FileDeltaStatus.Removed)
        {
            ApplyInspectorHeader(item);
            HasSelectedAsset = true;
            JsonText = $"// This asset was REMOVED in the current patch.\n// Previous path: {item.Path}\n// Previous size: {item.SizeFormatted}\n// Previous container: {item.ArchiveName}";
            JsonDocumentUpdated?.Invoke(JsonText);
            HexText = "// Raw bytes unavailable — asset no longer exists in the mounted archives.";
            HasTexture = false;
            TextureBitmap = null;
            HasMesh = false;
            CurrentMeshData = null;
            MeshLodLabels.Clear();
            HasTable = false;
            TableDataUpdated?.Invoke(null);
            SelectedInspectorTab = 0;
            StatusText = $"Removed asset: {item.Name}";
            return;
        }

        bool isWorldAsset = item.Path.EndsWith(".umap", StringComparison.OrdinalIgnoreCase);
        StatusText = isWorldAsset ? $"Loading 3D World {item.Name}..." : $"Inspecting {item.Name}...";
        IsInspectingAsset = true;
        IsBusy = true;

        try
        {
            var result = await _workspace.InspectAssetAsync(item, ct, msg =>
            {
                if (!ct.IsCancellationRequested)
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        if (IsInspectingAsset && !ct.IsCancellationRequested)
                            StatusText = msg;
                    });
            });
            ct.ThrowIfCancellationRequested();

            if (targetTab != null && result.WorldSceneMeshes == null && result.ProceduralMap == null)
            {
                targetTab.CachedResult = result;
                TrimTabResultCache();
            }

            await ApplyInspectionResultAsync(item, result, preferredSubTab: null, ct);
        }
        catch (OperationCanceledException)
        {
            if (ct.IsCancellationRequested && _inspectCts?.Token == ct)
                StatusText = "Inspection cancelled.";
        }
        catch (Exception ex)
        {
            StatusText = $"Inspect error: {ex.Message}";
            AddLog($"[ERROR] Inspecting {item.Path}: {ex.Message}");
        }
        finally
        {
            // Only clear busy flags if this inspection wasn't superseded by a newer one
            if (_inspectCts == null || _inspectCts.Token == ct)
            {
                IsInspectingAsset = false;
                IsBusy = false;
            }
        }
    }

    private async Task ApplyInspectionResultAsync(VirtualFileItem item, AssetInspectionResult result, int? preferredSubTab, CancellationToken ct)
    {
        ApplyInspectorHeader(item);
        HasSelectedAsset = true;

        JsonText = result.JsonText;
        JsonDocumentUpdated?.Invoke(result.JsonText);

        HexText = result.HexPreview;

        CurrentAssetSizeText = VirtualFileItem.FormatBytes(result.RawByteLength);
        CurrentExportBadges.Clear();
        if (result.ExportTypes.Count > 0)
        {
            foreach (var t in result.ExportTypes.Take(4))
                CurrentExportBadges.Add(t);
        }
        else
        {
            CurrentExportBadges.Add(item.KindBadge);
        }

        var typesText = string.Join(", ", CurrentExportBadges);

        // Texture
        _currentTextureData = result.Texture;
        if (result.Texture != null)
        {
            HasTexture = true;
            TextureInfo = $"{result.Texture.Name}  •  {result.Texture.Width} × {result.Texture.Height}  •  {result.Texture.PixelFormat}";
            TextureResolutionBadge = $"{result.Texture.Width} × {result.Texture.Height}";
            TextureFormatBadge = result.Texture.PixelFormat;
            TextureMipsBadge = $"Mips: {result.Texture.MipCount}";
            TextureSrgbBadge = result.Texture.IsSRgb ? "sRGB" : "Linear";
            TextureZoom = 1.0;
            RefreshTextureBitmap();
        }
        else
        {
            HasTexture = false;
            TextureBitmap = null;
            TextureInfo = "No Texture2D export found in this asset.";
        }

        // 3D Mesh (StaticMesh / SkeletalMesh), World Map (.umap) & 3D Animation
        if (result.Mesh != null && result.Mesh.Lods.Count > 0)
        {
            if (IsMeshAppendMode && SceneMeshes.Count > 0)
            {
                AddMeshToSceneInternal(result.Mesh, autoOpenPartsPanel: true);
            }
            else
            {
                SceneLights = null;
                HasProceduralMap = false;
                _activeProceduralMapPath = null;
                SetSingleMeshSceneInternal(result.Mesh);
            }
        }
        else if (result.WorldSceneMeshes is { Count: > 0 } worldMeshes)
        {
            SceneLights = result.WorldSceneLights;
            if (result.ProceduralMap != null)
            {
                HasProceduralMap = true;
                _activeProceduralMapPath = result.ProceduralMap.MapAssetPath;
                ProceduralMapTitle = result.ProceduralMap.MapName;
                ProceduralMapTilesBadge = $"{result.ProceduralMap.PlacedTileCount} tiles ({result.ProceduralMap.GridWidth}×{result.ProceduralMap.GridHeight})";
                ProceduralMapSeed = result.ProceduralMap.Seed;
            }
            else
            {
                HasProceduralMap = false;
                _activeProceduralMapPath = null;
            }
            SetWorldMapSceneInternal(worldMeshes);
        }
        else if (result.Animation != null)
        {
            // Keep existing 3D scene intact when selecting an animation so it plays right on the loaded character
            AddAndPlayAnimationInternal(result.Animation, autoOpenPartsPanel: SceneMeshes.Count > 0);
        }
        else if (!IsMeshAppendMode || SceneMeshes.Count == 0)
        {
            SceneLights = null;
            HasProceduralMap = false;
            _activeProceduralMapPath = null;
            ClearSceneInternal();
        }

        // Audio (USoundWave, UAkMediaAssetData, .wem, .bnk, .pck, .wav, .ogg, .mp3)
        LoadAudioPreview(result.Audio);

        // DataTable / StringTable / LocRes
        _currentTableData = result.Table;
        if (result.Table != null)
        {
            HasTable = true;
            TableInfo = $"{result.Table.TableKind}: {result.Table.TableName}  •  {result.Table.Rows.Count:N0} rows × {result.Table.Columns.Count} columns";
            TableDataUpdated?.Invoke(result.Table);
        }
        else
        {
            HasTable = false;
            TableInfo = "No DataTable or StringTable export found in this asset.";
            TableDataUpdated?.Invoke(null);
        }

        if (!string.IsNullOrEmpty(result.WarningMessage))
        {
            AddLog($"[WARN] {item.Name}: {result.WarningMessage}");
            StatusText = result.WarningMessage;
        }
        else
        {
            StatusText = $"Inspected {item.Name} ({typesText}).";
        }

        // Automatically populate OLD vs NEW Dual-View Diff when a comparison is active
        await UpdateAutomaticOldVsNewDiffAsync(item, result, ct);

        if (preferredSubTab.HasValue)
        {
            SelectedInspectorTab = preferredSubTab.Value;
        }
        else if (HasActiveComparison && item.DeltaStatus == FileDeltaStatus.Modified && (HasSideBySideTextDiff || HasImageDiff))
        {
            SelectedInspectorTab = 5; // OLD vs NEW
        }
        else if (HasAudio)
        {
            SelectedInspectorTab = 6; // Audio Studio
        }
        else if (HasTexture)
        {
            SelectedInspectorTab = 1; // Texture2D Studio
        }
        else if (HasMesh && (result.Mesh != null || result.Animation != null))
        {
            SelectedInspectorTab = 2; // 3D Mesh Studio
        }
        else if (HasMesh)
        {
            SelectedInspectorTab = 2; // 3D Mesh Studio
        }
        else
        {
            SelectedInspectorTab = 0; // JSON default
        }
    }

    private void ApplyInspectorHeader(VirtualFileItem item)
    {
        CurrentAssetTitle = item.Name;
        int lastSlash = item.Path.LastIndexOf('/');
        string parentDir = lastSlash > 0 ? item.Path[..lastSlash] : item.Path;
        CurrentAssetBreadcrumb = parentDir.Replace("/", " › ");
        CurrentAssetSizeText = item.SizeFormatted;
        CurrentAssetArchive = item.ArchiveName;
        CurrentAssetIconColor = item.IconColor;
        CurrentAssetBadgeBg = item.BadgeBackground;
        CurrentAssetIconGeometry = item.IconGeometry;
        CurrentExportBadges.Clear();
        CurrentExportBadges.Add(item.KindBadge);
    }

    partial void OnSelectedChannelModeChanged(string value) => RefreshTextureBitmap();

    private void RefreshTextureBitmap()
    {
        if (_currentTextureData == null)
        {
            TextureBitmap = null;
            return;
        }

        TextureBitmap = TextureBitmapHelper.CreateBitmap(_currentTextureData, SelectedChannelMode);
    }

    [RelayCommand]
    public void GoToFolderInExplorer(VirtualFileItem item)
    {
        var targetItem = item ?? SelectedFile;
        if (targetItem == null || RootFolders.Count == 0)
            return;

        var root = RootFolders[0];
        root.IsExpanded = true;

        var dirPath = (targetItem.DirectoryPath ?? string.Empty).Trim('/');
        if (string.IsNullOrEmpty(dirPath))
        {
            int slash = targetItem.Path.LastIndexOf('/');
            if (slash > 0)
                dirPath = targetItem.Path[..slash].Trim('/');
        }

        FolderNode current = root;
        if (!string.IsNullOrEmpty(dirPath))
        {
            var segments = dirPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            foreach (var seg in segments)
            {
                var next = current.Children.FirstOrDefault(c => c.Name.Equals(seg, StringComparison.OrdinalIgnoreCase));
                if (next == null) break;
                current.IsExpanded = true;
                current = next;
            }
        }

        // Reveal Explorer + Asset List if user was in Focus Mode
        if (IsInspectorExpanded)
            IsInspectorExpanded = false;
        ShowExplorerPanel = true;
        ShowAssetListPanel = true;

        // Exit global/content search so sibling files in the target folder are listed
        SearchGlobally = false;
        SearchInContent = false;
        SearchQuery = string.Empty;
        SelectedExtensionFilter = "All Types";

        SelectedFolder = current;

        var matchInFolder = FilteredFiles.FirstOrDefault(f => f.Path.Equals(targetItem.Path, StringComparison.OrdinalIgnoreCase));
        if (matchInFolder != null)
            SelectedFile = matchInFolder;

        RevealInExplorerRequested?.Invoke(current, matchInFolder ?? targetItem);
        StatusText = $"Navigated to folder: {(string.IsNullOrEmpty(current.FullPath) ? "All Files" : current.FullPath)}";
    }

    // ── Profile Favorites (Folders & Files) ──

    public static string NormalizeFavoritePath(string path)
        => string.IsNullOrWhiteSpace(path) ? string.Empty : path.Replace('\\', '/').Trim('/');

    public void RefreshFavoritesFromProfile()
    {
        Favorites.Clear();
        if (SelectedProfile != null)
        {
            foreach (var entry in SelectedProfile.Favorites)
            {
                var norm = NormalizeFavoritePath(entry.Path);
                if (string.IsNullOrEmpty(norm)) continue;
                Favorites.Add(new FavoriteDisplayItem
                {
                    Path = norm,
                    IsFolder = entry.IsFolder,
                    Alias = entry.Alias ?? string.Empty
                });
            }
        }

        OnPropertyChanged(nameof(HasFavorites));
        OnPropertyChanged(nameof(FavoritesHeaderCount));
        RefreshFavoritesAvailability();
        SyncFavoriteFlags();
    }

    private void RefreshFavoritesAvailability()
    {
        if (Favorites.Count == 0) return;

        if (_allFiles.Count == 0)
        {
            foreach (var fav in Favorites)
                fav.IsAvailable = true;
            return;
        }

        var fileSet = new HashSet<string>(_allFiles.Select(f => NormalizeFavoritePath(f.Path)), StringComparer.OrdinalIgnoreCase);
        var root = _fullRootFolder ?? RootFolders.FirstOrDefault();

        foreach (var fav in Favorites)
        {
            fav.IsAvailable = fav.IsFolder
                ? root != null && FindFolderByPath(root, fav.Path) != null
                : fileSet.Contains(fav.Path);
        }
    }

    private void SyncFavoriteFlags()
    {
        var favFolders = new HashSet<string>(
            Favorites.Where(f => f.IsFolder).Select(f => f.Path),
            StringComparer.OrdinalIgnoreCase);
        var favFiles = new HashSet<string>(
            Favorites.Where(f => !f.IsFolder).Select(f => f.Path),
            StringComparer.OrdinalIgnoreCase);

        foreach (var file in _allFiles)
            file.IsFavorite = favFiles.Contains(NormalizeFavoritePath(file.Path));

        if (_fullRootFolder != null)
            ApplyFavoriteFlagsRecursive(_fullRootFolder, favFolders);

        foreach (var root in RootFolders)
        {
            if (!ReferenceEquals(root, _fullRootFolder))
                ApplyFavoriteFlagsRecursive(root, favFolders);
        }
    }

    private void SyncFavoriteFlagsOnTree(FolderNode root)
    {
        var favFolders = new HashSet<string>(
            Favorites.Where(f => f.IsFolder).Select(f => f.Path),
            StringComparer.OrdinalIgnoreCase);
        ApplyFavoriteFlagsRecursive(root, favFolders);
    }

    private static void ApplyFavoriteFlagsRecursive(FolderNode node, HashSet<string> favFolders)
    {
        node.IsFavorite = !node.IsRoot && favFolders.Contains(NormalizeFavoritePath(node.FullPath));
        foreach (var child in node.Children)
            ApplyFavoriteFlagsRecursive(child, favFolders);
    }

    public bool IsFolderFavorited(FolderNode folder)
    {
        if (folder == null || folder.IsRoot) return false;
        var norm = NormalizeFavoritePath(folder.FullPath);
        return Favorites.Any(f => f.IsFolder && f.Path.Equals(norm, StringComparison.OrdinalIgnoreCase));
    }

    public bool IsFileFavorited(VirtualFileItem file)
    {
        if (file == null) return false;
        var norm = NormalizeFavoritePath(file.Path);
        return Favorites.Any(f => !f.IsFolder && f.Path.Equals(norm, StringComparison.OrdinalIgnoreCase));
    }

    public void ToggleFolderFavorite(FolderNode folder)
    {
        if (SelectedProfile == null || folder == null || folder.IsRoot) return;
        var norm = NormalizeFavoritePath(folder.FullPath);
        if (string.IsNullOrEmpty(norm)) return;

        int existingIdx = SelectedProfile.Favorites.FindIndex(f =>
            f.IsFolder && NormalizeFavoritePath(f.Path).Equals(norm, StringComparison.OrdinalIgnoreCase));

        if (existingIdx >= 0)
        {
            SelectedProfile.Favorites.RemoveAt(existingIdx);
            StatusText = $"Removed folder from favorites: {folder.Name}";
        }
        else
        {
            SelectedProfile.Favorites.Add(new FavoriteEntry { Path = norm, IsFolder = true });
            IsFavoritesExpanded = true;
            StatusText = $"Added folder to favorites: {folder.Name}";
        }

        SaveProfiles();
        RefreshFavoritesFromProfile();
    }

    public void ToggleFilesFavorite(IReadOnlyList<VirtualFileItem> items)
    {
        if (SelectedProfile == null || items.Count == 0) return;

        bool allFavorited = items.All(IsFileFavorited);
        if (allFavorited)
        {
            var targets = new HashSet<string>(items.Select(i => NormalizeFavoritePath(i.Path)), StringComparer.OrdinalIgnoreCase);
            SelectedProfile.Favorites.RemoveAll(f => !f.IsFolder && targets.Contains(NormalizeFavoritePath(f.Path)));
            StatusText = items.Count == 1
                ? $"Removed from favorites: {items[0].Name}"
                : $"Removed {items.Count:N0} files from favorites.";
        }
        else
        {
            int added = 0;
            foreach (var item in items)
            {
                var norm = NormalizeFavoritePath(item.Path);
                if (string.IsNullOrEmpty(norm)) continue;
                bool exists = SelectedProfile.Favorites.Any(f =>
                    !f.IsFolder && NormalizeFavoritePath(f.Path).Equals(norm, StringComparison.OrdinalIgnoreCase));
                if (!exists)
                {
                    SelectedProfile.Favorites.Add(new FavoriteEntry { Path = norm, IsFolder = false });
                    added++;
                }
            }
            if (added > 0) IsFavoritesExpanded = true;
            StatusText = added == 1
                ? $"Added to favorites: {items[0].Name}"
                : $"Added {added:N0} files to favorites.";
        }

        SaveProfiles();
        RefreshFavoritesFromProfile();
    }

    [RelayCommand]
    public void RemoveFavorite(FavoriteDisplayItem item)
    {
        if (SelectedProfile == null || item == null) return;
        int idx = SelectedProfile.Favorites.FindIndex(f =>
            f.IsFolder == item.IsFolder &&
            NormalizeFavoritePath(f.Path).Equals(item.Path, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) return;

        SelectedProfile.Favorites.RemoveAt(idx);
        SaveProfiles();
        RefreshFavoritesFromProfile();
        StatusText = $"Removed favorite: {item.DisplayName}";
    }

    public void RenameFavorite(FavoriteDisplayItem item, string newAlias)
    {
        if (SelectedProfile == null || item == null) return;
        var entry = SelectedProfile.Favorites.FirstOrDefault(f =>
            f.IsFolder == item.IsFolder &&
            NormalizeFavoritePath(f.Path).Equals(item.Path, StringComparison.OrdinalIgnoreCase));
        if (entry == null) return;

        var trimmed = (newAlias ?? string.Empty).Trim();
        entry.Alias = trimmed;
        item.Alias = trimmed;
        SaveProfiles();
        StatusText = string.IsNullOrEmpty(trimmed)
            ? $"Restored default name for favorite: {item.BaseName}"
            : $"Renamed favorite to: {trimmed}";
    }

    public void MoveFavorite(FavoriteDisplayItem item, int delta)
    {
        if (SelectedProfile == null || item == null || delta == 0) return;
        int idx = SelectedProfile.Favorites.FindIndex(f =>
            f.IsFolder == item.IsFolder &&
            NormalizeFavoritePath(f.Path).Equals(item.Path, StringComparison.OrdinalIgnoreCase));
        int targetIdx = idx + delta;
        if (idx < 0 || targetIdx < 0 || targetIdx >= SelectedProfile.Favorites.Count) return;

        var entry = SelectedProfile.Favorites[idx];
        SelectedProfile.Favorites.RemoveAt(idx);
        SelectedProfile.Favorites.Insert(targetIdx, entry);
        SaveProfiles();
        RefreshFavoritesFromProfile();
    }

    public void NavigateToFavorite(FavoriteDisplayItem item)
    {
        if (item == null) return;
        if (RootFolders.Count == 0 || _allFiles.Count == 0)
        {
            StatusText = "Mount the profile first to jump to favorites.";
            return;
        }

        if (!item.IsFolder)
        {
            var targetFile = _allFiles.FirstOrDefault(f =>
                NormalizeFavoritePath(f.Path).Equals(item.Path, StringComparison.OrdinalIgnoreCase));
            if (targetFile == null)
            {
                StatusText = $"Favorite file not found in current mount: {item.Path}";
                return;
            }

            if (SelectedArchiveFilter != "All Archives" &&
                !targetFile.ArchiveName.Equals(SelectedArchiveFilter, StringComparison.OrdinalIgnoreCase))
            {
                SelectedArchiveFilter = "All Archives";
            }

            GoToFolderInExplorer(targetFile);
            StatusText = $"Opened favorite: {item.DisplayName}";
            return;
        }

        // Folder favorite: ensure it's reachable even if an archive filter was active
        var root = RootFolders[0];
        if (FindFolderByPath(root, item.Path) == null)
        {
            if (SelectedArchiveFilter != "All Archives" && _fullRootFolder != null && FindFolderByPath(_fullRootFolder, item.Path) != null)
            {
                SelectedArchiveFilter = "All Archives";
                root = RootFolders[0];
            }
            else
            {
                StatusText = $"Favorite folder not found in current mount: {item.Path}";
                return;
            }
        }

        root.IsExpanded = true;
        var current = root;
        var segments = item.Path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (var seg in segments)
        {
            var next = current.Children.FirstOrDefault(c => c.Name.Equals(seg, StringComparison.OrdinalIgnoreCase));
            if (next == null) break;
            current.IsExpanded = true;
            current = next;
        }

        if (IsInspectorExpanded)
            IsInspectorExpanded = false;
        ShowExplorerPanel = true;
        ShowAssetListPanel = true;

        SearchGlobally = false;
        SearchInContent = false;
        SearchQuery = string.Empty;
        SelectedExtensionFilter = "All Types";

        SelectedFolder = current;
        RevealInExplorerRequested?.Invoke(current, null);
        StatusText = $"Jumped to favorite folder: {item.DisplayName}";
    }

    [RelayCommand]
    private void CloseInspector()
    {
        CloseAllInspectorTabs();
    }

    [RelayCommand]
    private async Task RegenerateProceduralMapAsync()
    {
        if (string.IsNullOrWhiteSpace(_activeProceduralMapPath) || IsBusy)
            return;

        int seed = (int)Math.Clamp((long)(ProceduralMapSeed ?? 1), 0, int.MaxValue);
        _inspectCts?.Cancel();
        _inspectCts = new CancellationTokenSource();
        var ct = _inspectCts.Token;

        IsInspectingAsset = true;
        IsBusy = true;
        StatusText = $"Generating '{ProceduralMapTitle}' (Seed {seed})...";
        try
        {
            var (entries, lights, meta, warn) = await _workspace.RegenerateProceduralMapAsync(_activeProceduralMapPath, seed, ct, msg =>
            {
                if (!ct.IsCancellationRequested)
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        if (IsInspectingAsset && !ct.IsCancellationRequested)
                            StatusText = msg;
                    });
            });
            ct.ThrowIfCancellationRequested();

            if (entries.Count > 0)
            {
                SetWorldMapSceneInternal(entries);
                SceneLights = lights.Count > 0 ? lights : null;
                ProceduralMapTilesBadge = $"{meta.PlacedTileCount} tiles ({meta.GridWidth}×{meta.GridHeight})";
                StatusText = $"Generated '{meta.MapName}' (Seed {meta.Seed}) — {meta.PlacedTileCount} tiles, {meta.MeshEntryCount:N0} mesh components.";
                AddLog($"[OK] Procedural map '{meta.MapName}' regenerated with Seed {meta.Seed} ({meta.PlacedTileCount} tiles, {meta.MeshEntryCount:N0} meshes).");
            }
            else if (!string.IsNullOrEmpty(warn))
            {
                StatusText = warn;
                AddLog($"[WARN] {warn}");
            }
        }
        catch (OperationCanceledException)
        {
            StatusText = "Map generation cancelled.";
        }
        catch (Exception ex)
        {
            StatusText = $"Procedural map generation failed: {ex.Message}";
            AddLog($"[ERROR] Procedural map generation failed: {ex.Message}");
        }
        finally
        {
            IsInspectingAsset = false;
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RandomizeProceduralMapAsync()
    {
        ProceduralMapSeed = Random.Shared.Next(1, 100000);
        await RegenerateProceduralMapAsync();
    }

    [RelayCommand]
    private void ZoomIn() => TextureZoom = Math.Min(8.0, Math.Round(TextureZoom * 1.25, 2));

    [RelayCommand]
    private void ZoomOut() => TextureZoom = Math.Max(0.1, Math.Round(TextureZoom / 1.25, 2));

    [RelayCommand]
    private void ZoomReset() => TextureZoom = 1.0;

    private async Task UpdateAutomaticOldVsNewDiffAsync(VirtualFileItem item, AssetInspectionResult newResult, CancellationToken ct)
    {
        ClearDiffView();
        if (!HasActiveComparison) return;

        DiffTargetLabel = item.Path;

        // Case 1: Full live OLD profile mounted -> supports BOTH Text/JSON AND Texture2D images!
        if (_baselineWorkspace.IsLoaded)
        {
            if (_baselineFilesByPath.TryGetValue(item.Path, out var oldItem))
            {
                var oldResult = await _baselineWorkspace.InspectAssetAsync(oldItem, ct);
                ct.ThrowIfCancellationRequested();

                DiffBaselineLabel = $"OLD Directory — {oldItem.Name}";
                await RunSideBySideDiffAsync(oldResult.JsonText, newResult.JsonText, ct);

                if (oldResult.Texture != null && newResult.Texture != null)
                {
                    HasImageDiff = true;
                    DiffOldTextureBitmap = TextureBitmapHelper.CreateBitmap(oldResult.Texture, "RGBA");
                    DiffNewTextureBitmap = TextureBitmapHelper.CreateBitmap(newResult.Texture, "RGBA");
                    DiffHeatmapBitmap = TextureBitmapHelper.CreatePixelDiffBitmap(oldResult.Texture, newResult.Texture, out var pct);
                    DiffOldTextureMeta = $"OLD  •  {oldResult.Texture.Width}×{oldResult.Texture.Height}  •  {oldResult.Texture.PixelFormat}";
                    DiffNewTextureMeta = $"NEW  •  {newResult.Texture.Width}×{newResult.Texture.Height}  •  {newResult.Texture.PixelFormat}";
                    DiffPixelChangeText = $"{pct:0.##}% pixels changed";
                }
                else if (newResult.Texture != null)
                {
                    HasImageDiff = true;
                    DiffNewTextureBitmap = TextureBitmapHelper.CreateBitmap(newResult.Texture, "RGBA");
                    DiffOldTextureMeta = "OLD (no texture)";
                    DiffNewTextureMeta = $"NEW  •  {newResult.Texture.Width}×{newResult.Texture.Height}  •  {newResult.Texture.PixelFormat}";
                    DiffPixelChangeText = "New texture added";
                }
            }
            else
            {
                // Brand new file in the patch
                DiffBaselineLabel = "OLD (did not exist)";
                await RunSideBySideDiffAsync(string.Empty, newResult.JsonText, ct);
                if (newResult.Texture != null)
                {
                    HasImageDiff = true;
                    DiffNewTextureBitmap = TextureBitmapHelper.CreateBitmap(newResult.Texture, "RGBA");
                    DiffOldTextureMeta = "OLD (did not exist)";
                    DiffNewTextureMeta = $"NEW  •  {newResult.Texture.Width}×{newResult.Texture.Height}  •  {newResult.Texture.PixelFormat}";
                    DiffPixelChangeText = "Brand new texture in this patch";
                }
            }
            return;
        }

        // Case 2: Streaming ZIP Smart Snapshot v2 (on-demand lookup for ALL cached readable assets)
        if (_activeSnapshotIsArchive && !string.IsNullOrEmpty(_activeSnapshotFilePath))
        {
            var snapPath = _activeSnapshotFilePath;
            var oldArchiveJson = await Task.Run(
                () => SnapshotService.TryReadCachedJsonFromArchive(snapPath, item.Path, out var j) ? j : null,
                ct);
            ct.ThrowIfCancellationRequested();

            if (oldArchiveJson != null)
            {
                DiffBaselineLabel = ActiveComparisonLabel;
                await RunSideBySideDiffAsync(oldArchiveJson, newResult.JsonText, ct);
                return;
            }
        }

        // Case 3: Legacy GZip Smart Snapshot v1 with in-memory cached JSON dictionary
        if (_snapshotCachedJson != null && _snapshotCachedJson.TryGetValue(item.Path, out var oldJson))
        {
            DiffBaselineLabel = ActiveComparisonLabel;
            await RunSideBySideDiffAsync(oldJson, newResult.JsonText, ct);
            return;
        }

        DiffStats = item.DeltaStatus switch
        {
            FileDeltaStatus.New => "NEW file in this patch (did not exist in the baseline snapshot).",
            FileDeltaStatus.Modified when _activeSnapshotCachedCount > 0 =>
                $"MODIFIED file, but its old JSON was not included in this snapshot ({_activeSnapshotCachedCount:N0} cached JSONs).\n\nUse 'Directory / Profile...' (if you have the old Paks folder) or save a new snapshot with JSON diffs.",
            FileDeltaStatus.Modified =>
                "MODIFIED file. For full OLD vs NEW diffs (JSON + Images), use 'Directory / Profile...' or load a snapshot with JSON diffs (.pfsnap).",
            _ => "Unchanged file compared to baseline."
        };
    }

    public void LoadExternalBaselineForDiff(string filePath)
    {
        _baselineDiffText = File.ReadAllText(filePath, Encoding.UTF8);
        DiffBaselineLabel = Path.GetFileName(filePath);
        DiffTargetLabel = SelectedFile?.Path ?? "Current JSON";
        RunSideBySideDiff(_baselineDiffText, JsonText);
        SelectedInspectorTab = 5;
        AddLog($"Compared external snapshot '{DiffBaselineLabel}' against '{DiffTargetLabel}'.");
    }

    partial void OnSelectedMeshLodIndexChanged(int value) => UpdateSelectedLodBadges();

    private void SetSingleMeshSceneInternal(MeshPreviewData mesh)
    {
        DetachSceneEntries();
        SceneMeshes.Clear();
        AddSceneEntry(mesh);
        CurrentMeshData = mesh;
        HasMesh = true;

        SelectedMeshLodIndex = -1;
        MeshLodLabels.Clear();
        foreach (var lod in mesh.Lods)
            MeshLodLabels.Add(lod.Label);
        SelectedMeshLodIndex = 0;

        RefreshSceneMetadata();
        SceneVersion++;
    }

    private void AddMeshToSceneInternal(MeshPreviewData mesh, bool autoOpenPartsPanel)
    {
        var existing = SceneMeshes.FirstOrDefault(e => e.Id.Equals(mesh.AssetPath, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            existing.IsVisible = true;
            CurrentMeshData = mesh;
            SceneVersion++;
            return;
        }

        AddSceneEntry(mesh);
        CurrentMeshData = mesh;
        HasMesh = true;

        if (MeshLodLabels.Count == 0)
        {
            SelectedMeshLodIndex = -1;
            foreach (var lod in mesh.Lods)
                MeshLodLabels.Add(lod.Label);
            SelectedMeshLodIndex = 0;
        }

        if (autoOpenPartsPanel && SceneMeshes.Count > 1)
            ShowScenePartsPanel = true;

        RefreshSceneMetadata();
        SceneVersion++;
    }

    private void ClearSceneInternal()
    {
        DetachSceneEntries();
        SceneMeshes.Clear();
        HasMesh = false;
        CurrentMeshData = null;
        MeshLodLabels.Clear();
        HasMeshBones = false;
        RefreshSceneMetadata();
        SceneVersion++;
    }

    private void AddSceneEntry(MeshPreviewData mesh)
    {
        var entry = new SceneMeshEntry { Mesh = mesh, IsVisible = true };
        entry.PropertyChanged += OnSceneEntryPropertyChanged;
        SceneMeshes.Add(entry);
    }

    private void DetachSceneEntries()
    {
        foreach (var entry in SceneMeshes)
            entry.PropertyChanged -= OnSceneEntryPropertyChanged;
    }

    private void OnSceneEntryPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SceneMeshEntry.IsVisible))
        {
            RefreshSceneMetadata();
            SceneVersion++;
        }
    }

    private void SetWorldMapSceneInternal(List<SceneMeshEntry> worldEntries)
    {
        StopAndResetPose();
        foreach (var existing in SceneMeshes)
            existing.PropertyChanged -= OnSceneEntryPropertyChanged;
        SceneMeshes.Clear();

        foreach (var entry in worldEntries)
        {
            entry.PropertyChanged += OnSceneEntryPropertyChanged;
            SceneMeshes.Add(entry);
        }

        CurrentMeshData = worldEntries[0].Mesh;
        HasMesh = true;
        ShowScenePartsPanel = true;

        MeshLodLabels.Clear();
        MeshLodLabels.Add("LOD0 (World)");
        SelectedMeshLodIndex = -1;
        SelectedMeshLodIndex = 0;

        RefreshSceneMetadata();
        SceneVersion++;
    }

    private void RefreshFilteredSceneMeshes()
    {
        FilteredSceneMeshes.Clear();
        var q = HierarchySearchQuery?.Trim();
        bool hasQuery = !string.IsNullOrEmpty(q);
        foreach (var entry in SceneMeshes)
        {
            if (!hasQuery ||
                entry.Name.Contains(q!, StringComparison.OrdinalIgnoreCase) ||
                entry.Mesh.Name.Contains(q!, StringComparison.OrdinalIgnoreCase))
            {
                FilteredSceneMeshes.Add(entry);
            }
        }
    }

    [RelayCommand]
    private void SelectSceneEntry(SceneMeshEntry entry)
    {
        SelectedSceneEntry = entry;
    }

    [RelayCommand]
    private void SelectHierarchyTab() => SceneRightPanelTabIndex = 0;

    [RelayCommand]
    private void SelectMaterialsTab() => SceneRightPanelTabIndex = 1;

    [RelayCommand]
    private void ToggleMaterialVisibility(MeshMaterialData material)
    {
        if (material == null) return;
        material.IsVisible = !material.IsVisible;
        SceneVersion++;
    }

    [RelayCommand]
    private void ShowAllSelectedMaterials()
    {
        var target = SelectedSceneEntry ?? (SceneMeshes.Count > 0 ? SceneMeshes[0] : null);
        if (target == null) return;
        foreach (var mat in target.Mesh.Materials)
            mat.IsVisible = true;
        SceneVersion++;
    }

    [RelayCommand]
    private void HideAllSelectedMaterials()
    {
        var target = SelectedSceneEntry ?? (SceneMeshes.Count > 0 ? SceneMeshes[0] : null);
        if (target == null) return;
        foreach (var mat in target.Mesh.Materials)
            mat.IsVisible = false;
        SceneVersion++;
    }

    private void RefreshSelectedMeshMaterials()
    {
        SelectedMeshMaterials.Clear();
        var target = SelectedSceneEntry ?? (SceneMeshes.Count > 0 ? SceneMeshes[0] : null);
        if (target != null)
        {
            var q = MaterialSearchQuery?.Trim();
            bool hasQuery = !string.IsNullOrEmpty(q);
            foreach (var mat in target.Mesh.Materials)
            {
                if (!hasQuery ||
                    mat.Name.Contains(q!, StringComparison.OrdinalIgnoreCase) ||
                    mat.SlotIndexLabel.Contains(q!, StringComparison.OrdinalIgnoreCase))
                {
                    SelectedMeshMaterials.Add(mat);
                }
            }
        }
        OnPropertyChanged(nameof(SceneMaterialsHeader));
    }

    [RelayCommand]
    private void ToggleSceneEntryVisibility(SceneMeshEntry entry)
    {
        if (entry == null) return;
        entry.IsVisible = !entry.IsVisible;
    }

    [RelayCommand]
    private void FocusSelectedSceneEntry(SceneMeshEntry entry)
    {
        var target = entry ?? SelectedSceneEntry;
        if (target == null) return;
        SelectedSceneEntry = target;
        FocusSceneEntryRequested?.Invoke(target);
    }

    private void RefreshSceneMetadata()
    {
        OnPropertyChanged(nameof(ScenePartsHeader));
        RefreshFilteredSceneMeshes();
        if (SelectedSceneEntry != null && !SceneMeshes.Contains(SelectedSceneEntry))
            SelectedSceneEntry = null;
        RefreshSelectedMeshMaterials();
        if (SceneMeshes.Count == 0)
        {
            MeshKindBadge = string.Empty;
            MeshMaterialsBadge = string.Empty;
            MeshBonesBadge = string.Empty;
            HasMeshBones = false;
            UpdateSelectedLodBadges();
            return;
        }

        if (SceneMeshes.Count == 1)
        {
            var m = SceneMeshes[0].Mesh;
            MeshKindBadge = m.MeshKind;
            int mapCount = m.Materials.Sum(mat => mat.LoadedMapCount);
            MeshMaterialsBadge = mapCount > 0 ? $"{m.Materials.Count} mat(s) • {mapCount} PBR maps" : $"{m.Materials.Count} mat(s)";
            HasMeshBones = m.BoneCount > 0;
            MeshBonesBadge = $"{m.BoneCount} bones";
        }
        else
        {
            int uniqueMeshCount = SceneMeshes.Select(e => e.MeshId).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            int totalInstances = SceneMeshes.Sum(e => e.InstanceCount);
            MeshKindBadge = uniqueMeshCount < SceneMeshes.Count
                ? $"World ({totalInstances:N0} actors • {uniqueMeshCount} unique)"
                : $"Scene ({SceneMeshes.Count} parts)";

            var uniqueMeshes = SceneMeshes.GroupBy(e => e.MeshId, StringComparer.OrdinalIgnoreCase).Select(g => g.First().Mesh).ToList();
            int totalMats = uniqueMeshes.Sum(m => m.Materials.Count);
            int totalMaps = uniqueMeshes.Sum(m => m.Materials.Sum(mat => mat.LoadedMapCount));
            MeshMaterialsBadge = totalMaps > 0 ? $"{totalMats} mat(s) • {totalMaps} PBR maps" : $"{totalMats} mat(s)";
            int maxBones = uniqueMeshes.Max(m => m.BoneCount);
            HasMeshBones = maxBones > 0;
            MeshBonesBadge = $"{maxBones} bones";
        }

        UpdateSelectedLodBadges();
    }

    private void UpdateSelectedLodBadges()
    {
        if (SceneMeshes.Count == 0)
        {
            MeshVerticesBadge = string.Empty;
            MeshTrianglesBadge = string.Empty;
            return;
        }

        int totalVerts = 0;
        int totalTris = 0;
        foreach (var entry in SceneMeshes)
        {
            if (!entry.IsVisible || entry.Mesh.Lods.Count == 0) continue;
            int idx = Math.Clamp(SelectedMeshLodIndex, 0, entry.Mesh.Lods.Count - 1);
            var lod = entry.Mesh.Lods[idx];
            totalVerts += lod.VertexCount;
            totalTris += lod.TriangleCount;
        }

        MeshVerticesBadge = $"{totalVerts:N0} verts";
        MeshTrianglesBadge = $"{totalTris:N0} tris";
    }

    [RelayCommand]
    private void RemoveScenePart(SceneMeshEntry entry)
    {
        if (entry == null) return;
        entry.PropertyChanged -= OnSceneEntryPropertyChanged;
        SceneMeshes.Remove(entry);

        if (SceneMeshes.Count == 0)
        {
            HasMesh = false;
            CurrentMeshData = null;
            MeshLodLabels.Clear();
            ShowScenePartsPanel = false;
        }
        else
        {
            CurrentMeshData = SceneMeshes[^1].Mesh;
        }

        RefreshSceneMetadata();
        SceneVersion++;
    }

    [RelayCommand]
    private void ClearSceneParts()
    {
        ClearSceneInternal();
        ShowScenePartsPanel = false;
        StatusText = "Cleared 3D scene.";
    }

    [RelayCommand]
    private void ToggleScenePartsPanel() => ShowScenePartsPanel = !ShowScenePartsPanel;

    public async Task AppendAssetToSceneAsync(VirtualFileItem item)
    {
        if (item == null || item.DeltaStatus == FileDeltaStatus.Removed) return;

        IsBusy = true;
        StatusText = $"Loading '{item.Name}' into 3D scene...";
        try
        {
            var result = await _workspace.InspectAssetAsync(item);
            if (result.Mesh == null || result.Mesh.Lods.Count == 0)
            {
                StatusText = $"'{item.Name}' does not contain a renderable StaticMesh or SkeletalMesh.";
                return;
            }

            HasSelectedAsset = true;
            if (SceneMeshes.Count == 0)
            {
                SetSingleMeshSceneInternal(result.Mesh);
                ShowScenePartsPanel = true;
            }
            else
            {
                AddMeshToSceneInternal(result.Mesh, autoOpenPartsPanel: true);
            }

            SelectedInspectorTab = 2; // 3D Mesh
            StatusText = $"Added '{result.Mesh.Name}' to 3D scene ({SceneMeshes.Count} part(s)).";
            AddLog(StatusText);
        }
        catch (Exception ex)
        {
            StatusText = $"Failed to append mesh: {ex.Message}";
            AddLog($"[ERROR] Append to 3D scene: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ToggleMeshWireframeOverlay() => ShowMeshWireframeOverlay = !ShowMeshWireframeOverlay;

    [RelayCommand]
    private void ToggleMeshGrid() => ShowMeshGrid = !ShowMeshGrid;

    public async Task ExportCurrentMeshAsync(string filePath, bool asPsk)
    {
        if (CurrentMeshData == null) return;
        IsBusy = true;
        var format = asPsk ? EMeshFormat.ActorX : EMeshFormat.Gltf2;
        StatusText = $"Exporting 3D mesh ({(asPsk ? "PSK" : "glTF")})...";
        try
        {
            var written = await _workspace.ExportMeshAsync(CurrentMeshData.AssetPath, filePath, format);
            StatusText = written.Count == 1
                ? $"Exported 3D mesh → {written[0]}"
                : $"Exported {written.Count} mesh file(s) → {Path.GetDirectoryName(filePath)}";
            AddLog(StatusText);
        }
        catch (Exception ex)
        {
            StatusText = $"Mesh export failed: {ex.Message}";
            AddLog($"[ERROR] Mesh export: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void OnAnimationTimerTick(object sender, EventArgs e)
    {
        if (!IsAnimationPlaying || ActiveAnimation == null || ActiveAnimation.FrameCount <= 1)
            return;

        double dt = _animStopwatch.Elapsed.TotalSeconds;
        _animStopwatch.Restart();
        if (dt <= 0 || dt > 0.25)
            dt = 0.016;

        double maxFrame = Math.Max(1.0, ActiveAnimation.FrameCount - 1);
        double next = AnimationFrame + dt * ActiveAnimation.FrameRate * AnimationSpeed;
        if (next >= maxFrame)
        {
            if (IsAnimationLooping)
                next %= maxFrame;
            else
            {
                next = maxFrame;
                IsAnimationPlaying = false;
            }
        }

        AnimationFrame = next;
    }

    private void AddAndPlayAnimationInternal(AnimationClipData clip, bool autoOpenPartsPanel)
    {
        var existing = SceneAnimations.FirstOrDefault(a => a.Id.Equals(clip.AssetPath, StringComparison.OrdinalIgnoreCase));
        if (existing == null)
        {
            existing = new SceneAnimationEntry { Clip = clip };
            SceneAnimations.Add(existing);
            OnPropertyChanged(nameof(SceneAnimationsHeader));
            OnPropertyChanged(nameof(HasSceneAnimations));
        }

        ActivateAnimationEntry(existing);
        if (autoOpenPartsPanel)
            ShowScenePartsPanel = true;
    }

    private void ActivateAnimationEntry(SceneAnimationEntry entry)
    {
        foreach (var item in SceneAnimations)
            item.IsActive = ReferenceEquals(item, entry);

        ActiveAnimation = entry.Clip;
        AnimationFrame = 0.0;
        IsAnimationPlaying = entry.Clip.FrameCount > 1;
    }

    [RelayCommand]
    private void ToggleAnimationPlay()
    {
        if (ActiveAnimation == null) return;
        if (!IsAnimationPlaying && AnimationFrame >= AnimationMaxFrame - 0.01)
            AnimationFrame = 0.0;
        IsAnimationPlaying = !IsAnimationPlaying;
    }

    [RelayCommand]
    private void JumpAnimationStart()
    {
        if (ActiveAnimation == null) return;
        AnimationFrame = 0.0;
    }

    [RelayCommand]
    private void StepAnimationPrevFrame()
    {
        if (ActiveAnimation == null) return;
        IsAnimationPlaying = false;
        AnimationFrame = Math.Max(0.0, Math.Floor(AnimationFrame) - 1.0);
    }

    [RelayCommand]
    private void StepAnimationNextFrame()
    {
        if (ActiveAnimation == null) return;
        IsAnimationPlaying = false;
        AnimationFrame = Math.Min(AnimationMaxFrame, Math.Floor(AnimationFrame) + 1.0);
    }

    [RelayCommand]
    private void SelectSceneAnimation(SceneAnimationEntry entry)
    {
        if (entry == null) return;
        ActivateAnimationEntry(entry);
        StatusText = $"Playing animation '{entry.Name}' ({entry.SummaryText}).";
    }

    [RelayCommand]
    private void RemoveSceneAnimation(SceneAnimationEntry entry)
    {
        if (entry == null) return;
        bool wasActive = ReferenceEquals(ActiveAnimation, entry.Clip);
        SceneAnimations.Remove(entry);
        OnPropertyChanged(nameof(SceneAnimationsHeader));
        OnPropertyChanged(nameof(HasSceneAnimations));

        if (wasActive)
        {
            if (SceneAnimations.Count > 0)
            {
                ActivateAnimationEntry(SceneAnimations[0]);
            }
            else
            {
                StopAndResetPose();
            }
        }
    }

    [RelayCommand]
    private void StopAndResetPose()
    {
        IsAnimationPlaying = false;
        AnimationFrame = 0.0;
        ActiveAnimation = null;
        foreach (var item in SceneAnimations)
            item.IsActive = false;
    }

    [RelayCommand]
    private void ClearSceneAnimations()
    {
        StopAndResetPose();
        SceneAnimations.Clear();
        OnPropertyChanged(nameof(SceneAnimationsHeader));
        OnPropertyChanged(nameof(HasSceneAnimations));
    }

    public async Task AppendAssetsToSceneAsync(IReadOnlyList<VirtualFileItem> items)
    {
        if (!_workspace.IsLoaded || items.Count == 0) return;

        IsBusy = true;
        int addedMeshes = 0;
        int addedAnims = 0;
        try
        {
            foreach (var item in items)
            {
                var result = await _workspace.InspectAssetAsync(item);
                if (result.Mesh != null && result.Mesh.Lods.Count > 0)
                {
                    if (SceneMeshes.Count == 0)
                    {
                        SetSingleMeshSceneInternal(result.Mesh);
                        ShowScenePartsPanel = true;
                    }
                    else
                    {
                        AddMeshToSceneInternal(result.Mesh, autoOpenPartsPanel: true);
                    }
                    addedMeshes++;
                }
                else if (result.Animation != null)
                {
                    AddAndPlayAnimationInternal(result.Animation, autoOpenPartsPanel: true);
                    addedAnims++;
                }
                else if (!string.IsNullOrEmpty(result.WarningMessage))
                {
                    AddLog($"[WARN] {item.Name}: {result.WarningMessage}");
                    StatusText = result.WarningMessage;
                }
            }

            if (addedMeshes > 0 || addedAnims > 0)
            {
                HasSelectedAsset = true;
                if (HasMesh)
                    SelectedInspectorTab = 2;
                StatusText = $"Added {addedMeshes} mesh(es) and {addedAnims} animation(s) to 3D scene.";
                AddLog(StatusText);
            }
        }
        catch (Exception ex)
        {
            StatusText = $"Failed to add asset(s) to 3D scene: {ex.Message}";
            AddLog($"[ERROR] Add to 3D scene: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ExportCurrentAnimationAsync(string filePath)
    {
        if (ActiveAnimation == null) return;
        IsBusy = true;
        StatusText = "Exporting animation (.psa)...";
        try
        {
            var written = await _workspace.ExportAnimationAsync(ActiveAnimation.AssetPath, filePath);
            StatusText = written.Count == 1
                ? $"Exported animation → {written[0]}"
                : $"Exported {written.Count} animation file(s) → {Path.GetDirectoryName(filePath)}";
            AddLog(StatusText);
        }
        catch (Exception ex)
        {
            StatusText = $"Animation export failed: {ex.Message}";
            AddLog($"[ERROR] Animation export: {ex.Message}");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RunSideBySideDiffAsync(string left, string right, CancellationToken ct)
    {
        var computed = await Task.Run(() => _diffService.ComputeDiff(left, right, contextLines: 3), ct);
        ct.ThrowIfCancellationRequested();
        ApplyComputedDiff(computed);
    }

    private void RunSideBySideDiff(string left, string right)
    {
        var computed = _diffService.ComputeDiff(left, right, contextLines: 3);
        ApplyComputedDiff(computed);
    }

    private void ApplyComputedDiff(ComputedDiffResult computed)
    {
        _currentDiffResult = null;
        DiffChangeTypeFilter = string.Empty;
        _currentDiffResult = computed;
        DiffAddedCount = _currentDiffResult.Added;
        DiffRemovedCount = _currentDiffResult.Removed;
        DiffModifiedCount = _currentDiffResult.Modified;
        DiffTotalLinesCount = _currentDiffResult.TotalLines;
        HasSideBySideTextDiff = _currentDiffResult.TotalLines > 0;

        RebuildVisibleDiffRows();

        string modPart = DiffModifiedCount > 0 ? $"  •  ~{DiffModifiedCount:N0} modified" : string.Empty;
        DiffStats = $"+{DiffAddedCount:N0} added  •  -{DiffRemovedCount:N0} removed{modPart}  •  {DiffTotalLinesCount:N0} lines";
        NotifyDiffSummaryChanged();
    }

    private void RebuildVisibleDiffRows()
    {
        SideBySideDiffRows.Clear();
        UnifiedDiffRows.Clear();
        _diffChangeAnchorIndices.Clear();
        CurrentDiffHunkIndex = 0;

        if (_currentDiffResult == null)
        {
            NotifyDiffSummaryChanged();
            return;
        }

        string query = DiffSearchQuery?.Trim() ?? string.Empty;
        bool hasQuery = !string.IsNullOrEmpty(query);
        bool hasTypeFilter = !string.IsNullOrEmpty(DiffChangeTypeFilter);
        int contextLines = SelectedDiffContextOption switch
        {
            "Changes Only" => 0,
            "Context: 5 lines" => 5,
            "Context: 10 lines" => 10,
            "Full File" => -1,
            _ => 3
        };
        bool useFolded = ShowDiffChangesOnly && contextLines >= 0 && HasDiffChanges && !hasQuery && !hasTypeFilter;

        if (IsDiffUnifiedView)
        {
            var source = useFolded
                ? (contextLines == 3
                    ? _currentDiffResult.FoldedUnifiedRows
                    : SimpleDiffService.BuildFoldedUnified(_currentDiffResult.FullUnifiedRows, contextLines))
                : _currentDiffResult.FullUnifiedRows;

            bool prevWasChange = false;
            for (int i = 0; i < source.Count; i++)
            {
                var row = source[i];
                if (hasTypeFilter && !MatchesUnifiedTypeFilter(row, DiffChangeTypeFilter))
                    continue;
                if (hasQuery && !row.IsHunkHeader && !row.Text.Contains(query, StringComparison.OrdinalIgnoreCase))
                    continue;

                int idx = UnifiedDiffRows.Count;
                UnifiedDiffRows.Add(row);

                if (row.IsChange && !prevWasChange)
                    _diffChangeAnchorIndices.Add(idx);
                prevWasChange = row.IsChange;
            }
        }
        else
        {
            var source = useFolded
                ? (contextLines == 3
                    ? _currentDiffResult.FoldedSideBySideRows
                    : SimpleDiffService.BuildFoldedSideBySide(_currentDiffResult.FullSideBySideRows, contextLines).Rows)
                : _currentDiffResult.FullSideBySideRows;

            bool prevWasChange = false;
            for (int i = 0; i < source.Count; i++)
            {
                var row = source[i];
                if (hasTypeFilter && !MatchesSideBySideTypeFilter(row, DiffChangeTypeFilter))
                    continue;
                if (hasQuery && !row.IsHunkHeader &&
                    !row.LeftText.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                    !row.RightText.Contains(query, StringComparison.OrdinalIgnoreCase))
                    continue;

                int idx = SideBySideDiffRows.Count;
                SideBySideDiffRows.Add(row);

                if (row.IsChange && !prevWasChange)
                    _diffChangeAnchorIndices.Add(idx);
                prevWasChange = row.IsChange;
            }
        }

        if (_diffChangeAnchorIndices.Count > 0)
            CurrentDiffHunkIndex = 1;

        NotifyDiffSummaryChanged();
    }

    private void NotifyDiffSummaryChanged()
    {
        OnPropertyChanged(nameof(HasDiffChanges));
        OnPropertyChanged(nameof(IsDiffIdentical));
        OnPropertyChanged(nameof(HasDiffModified));
        OnPropertyChanged(nameof(DiffAddedLabel));
        OnPropertyChanged(nameof(DiffRemovedLabel));
        OnPropertyChanged(nameof(DiffModifiedLabel));
        OnPropertyChanged(nameof(DiffTotalLinesLabel));
        OnPropertyChanged(nameof(DiffHunkNavLabel));
        OnPropertyChanged(nameof(CanNavigateDiffHunks));
    }

    private static bool MatchesSideBySideTypeFilter(SideBySideDiffRow row, string filter) => filter switch
    {
        "Added" => row.IsAdded,
        "Removed" => row.IsRemoved,
        "Modified" => row.IsModified,
        _ => true
    };

    private static bool MatchesUnifiedTypeFilter(DiffLineItem row, string filter) => filter switch
    {
        "Added" => row.Kind == DiffLineKind.Added && !row.IsModifiedOrigin,
        "Removed" => row.Kind == DiffLineKind.Removed && !row.IsModifiedOrigin,
        "Modified" => row.IsModifiedOrigin,
        _ => true
    };

    [RelayCommand]
    private void SetDiffViewMode(string mode)
    {
        IsDiffUnifiedView = mode.Equals("Unified", StringComparison.OrdinalIgnoreCase);
    }

    [RelayCommand]
    private void ToggleDiffChangeFilter(string kind)
    {
        DiffChangeTypeFilter = string.Equals(DiffChangeTypeFilter, kind, StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : kind;
    }

    [RelayCommand]
    private void ClearDiffSearch()
    {
        DiffSearchQuery = string.Empty;
    }

    [RelayCommand]
    private void ZoomInDiffFont()
    {
        DiffFontSize = Math.Min(18.0, Math.Round(DiffFontSize + 1.0, 1));
    }

    [RelayCommand]
    private void ZoomOutDiffFont()
    {
        DiffFontSize = Math.Max(9.5, Math.Round(DiffFontSize - 1.0, 1));
    }

    [RelayCommand]
    private void ResetDiffSplit()
    {
        DiffSplitRatio = 0.5;
    }

    public void SetDiffSplitRatio(double ratio)
    {
        DiffSplitRatio = Math.Clamp(ratio, 0.15, 0.85);
    }

    [RelayCommand]
    private void NextDiffChange()
    {
        if (_diffChangeAnchorIndices.Count == 0) return;
        CurrentDiffHunkIndex = CurrentDiffHunkIndex >= _diffChangeAnchorIndices.Count ? 1 : CurrentDiffHunkIndex + 1;
        OnPropertyChanged(nameof(DiffHunkNavLabel));
        ScrollDiffToIndexRequested?.Invoke(_diffChangeAnchorIndices[CurrentDiffHunkIndex - 1], IsDiffUnifiedView);
    }

    [RelayCommand]
    private void PrevDiffChange()
    {
        if (_diffChangeAnchorIndices.Count == 0) return;
        CurrentDiffHunkIndex = CurrentDiffHunkIndex <= 1 ? _diffChangeAnchorIndices.Count : CurrentDiffHunkIndex - 1;
        OnPropertyChanged(nameof(DiffHunkNavLabel));
        ScrollDiffToIndexRequested?.Invoke(_diffChangeAnchorIndices[CurrentDiffHunkIndex - 1], IsDiffUnifiedView);
    }

    public string GetCurrentUnifiedPatchText()
    {
        if (_currentDiffResult == null) return string.Empty;
        return SimpleDiffService.BuildUnifiedPatchText(DiffBaselineLabel, DiffTargetLabel, _currentDiffResult);
    }

    public async Task ExportCurrentTextureAsync(string filePath, bool asDds)
    {
        if (_currentTextureData == null) return;
        var bytes = asDds ? _currentTextureData.DdsBytes : _currentTextureData.PngBytes;
        if (bytes == null || bytes.Length == 0)
        {
            StatusText = asDds ? "DDS encoding is not available for this texture." : "No PNG data available.";
            return;
        }

        await File.WriteAllBytesAsync(filePath, bytes);
        StatusText = $"Exported texture to {filePath}";
        AddLog($"Exported texture: {filePath}");
    }

    public async Task ExportCurrentJsonAsync(string filePath)
    {
        await File.WriteAllTextAsync(filePath, JsonText, Encoding.UTF8);
        StatusText = $"Exported JSON to {filePath}";
        AddLog($"Exported JSON: {filePath}");
    }

    public async Task ExportCurrentRawAsync(string filePath)
    {
        if (SelectedFile == null) return;
        if (_workspace.TryReadRawBytes(SelectedFile.Path, out var bytes))
        {
            await File.WriteAllBytesAsync(filePath, bytes);
            StatusText = $"Exported raw file ({VirtualFileItem.FormatBytes(bytes.Length)}) to {filePath}";
            AddLog($"Exported raw asset: {filePath}");
        }
        else
        {
            StatusText = "Unable to read raw bytes for this asset.";
        }
    }

    public async Task ExportTableCsvAsync(string filePath)
    {
        if (_currentTableData == null) return;
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", _currentTableData.Columns.Select(EscapeCsv)));
        foreach (var row in _currentTableData.Rows)
        {
            sb.AppendLine(string.Join(",", _currentTableData.Columns.Select(c => EscapeCsv(row[c]))));
        }

        await File.WriteAllTextAsync(filePath, sb.ToString(), Encoding.UTF8);
        StatusText = $"Exported CSV ({_currentTableData.Rows.Count:N0} rows) to {filePath}";
        AddLog($"Exported table CSV: {filePath}");
    }

    private static string EscapeCsv(string val)
    {
        if (val.Contains(',') || val.Contains('"') || val.Contains('\n') || val.Contains('\r'))
            return $"\"{val.Replace("\"", "\"\"")}\"";
        return val;
    }

    public void SaveExportSettings(ExportSettings updated)
    {
        ExportSettings = updated.Clone();
        _settingsStore.Save(ExportSettings);
        StatusText = $"Export settings saved (Textures: {ExportSettings.TextureFormat}, Meshes: {ExportSettings.MeshFormat}, Layout: {ExportSettings.DirectoryLayoutLabel}).";
        AddLog(StatusText);
    }

    public void AssignGeneratedUsmapToSelectedProfile(string usmapPath)
    {
        if (SelectedProfile == null || string.IsNullOrWhiteSpace(usmapPath))
            return;

        SelectedProfile.UsmapPath = usmapPath;
        SaveProfiles();
        StatusText = $"Assigned static mappings '{Path.GetFileName(usmapPath)}' to profile '{SelectedProfile.Name}'. Remount to apply.";
        AddLog(StatusText);
    }

    public string GetExportDirectory()
    {
        var outputDir = SelectedProfile?.ExportDirectory;
        if (string.IsNullOrWhiteSpace(outputDir))
            outputDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PakForge_Exports");
        Directory.CreateDirectory(outputDir);
        return outputDir;
    }

    public List<VirtualFileItem> GetFilesInFolder(FolderNode folder)
    {
        bool isDeltaFiltered = HasActiveComparison && SelectedDeltaMode != "All";
        bool isArchiveFiltered = !string.IsNullOrEmpty(SelectedArchiveFilter) && SelectedArchiveFilter != "All Archives";

        if (isDeltaFiltered && SelectedDeltaMode == "Removed")
            return [];

        IEnumerable<VirtualFileItem> matching = _allFiles;
        if (isDeltaFiltered)
        {
            matching = SelectedDeltaMode switch
            {
                "New" => matching.Where(f => f.DeltaStatus == FileDeltaStatus.New),
                "Modified" => matching.Where(f => f.DeltaStatus == FileDeltaStatus.Modified),
                "New + Mod" => matching.Where(f => f.DeltaStatus is FileDeltaStatus.New or FileDeltaStatus.Modified),
                _ => matching
            };
        }

        if (isArchiveFiltered)
            matching = matching.Where(f => f.ArchiveName.Equals(SelectedArchiveFilter, StringComparison.OrdinalIgnoreCase));

        if (!folder.IsRoot && !string.IsNullOrEmpty(folder.FullPath))
        {
            var prefix = folder.FullPath + "/";
            matching = matching.Where(f =>
                f.DirectoryPath.Equals(folder.FullPath, StringComparison.OrdinalIgnoreCase) ||
                f.DirectoryPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        }

        return matching.ToList();
    }

    public Task ExportFolderAsync(FolderNode folder, string mode)
    {
        var items = GetFilesInFolder(folder);
        var label = folder.IsRoot ? "All Files" : folder.FullPath;
        return ExportItemsAsync(items, mode, label);
    }

    public async Task ExportItemsAsync(IReadOnlyList<VirtualFileItem> items, string mode, string scopeLabel)
    {
        if (items.Count == 0)
        {
            StatusText = $"No exportable files in {scopeLabel}.";
            return;
        }

        var outputDir = GetExportDirectory();
        _exportCts?.Cancel();
        _exportCts = new CancellationTokenSource();
        var ct = _exportCts.Token;

        IsBusy = true;
        IsBatchExporting = true;
        AddLog($"Exporting {items.Count:N0} file(s) from '{scopeLabel}' ({mode}) to {outputDir}...");

        try
        {
            var progress = new Progress<(int Done, int Total, string Current)>(p =>
            {
                StatusText = $"Exporting ({mode}) {p.Done:N0}/{p.Total:N0}: {p.Current}";
            });

            var (succeeded, failed) = await _workspace.BatchExportAsync(items, outputDir, mode, ExportSettings, progress, ct);
            StatusText = $"Export finished: {succeeded:N0} succeeded, {failed:N0} failed → {outputDir}";
            AddLog(StatusText);

            if (ExportSettings.OpenFolderAfterExport && succeeded > 0)
            {
                try
                {
                    Process.Start(new ProcessStartInfo { FileName = outputDir, UseShellExecute = true });
                }
                catch { }
            }
        }
        catch (OperationCanceledException)
        {
            StatusText = "Export cancelled.";
            AddLog("[WARN] Export cancelled by user.");
        }
        catch (Exception ex)
        {
            StatusText = $"Export error: {ex.Message}";
            AddLog($"[ERROR] Export: {ex.Message}");
        }
        finally
        {
            IsBatchExporting = false;
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void CancelBatchExport()
    {
        _exportCts?.Cancel();
        StatusText = "Cancelling export...";
    }

    public async Task ExportSingleFileSaveAsAsync(VirtualFileItem item, string targetFilePath)
    {
        try
        {
            var targetExt = Path.GetExtension(targetFilePath).ToLowerInvariant();
            if (targetExt == ".json" && item.Extension.ToLowerInvariant() is ".uasset" or ".umap" or ".locres")
            {
                if (_workspace.TryExportJsonFast(item, out var json))
                {
                    await File.WriteAllTextAsync(targetFilePath, json, Encoding.UTF8);
                    StatusText = $"Saved JSON → {targetFilePath}";
                    AddLog(StatusText);
                    return;
                }
            }

            if (_workspace.TryReadRawBytes(item.Path, out var rawBytes))
            {
                await File.WriteAllBytesAsync(targetFilePath, rawBytes);
                StatusText = $"Saved file → {targetFilePath}";
                AddLog(StatusText);
            }
            else
            {
                StatusText = $"Could not extract raw bytes for {item.Name}.";
                AddLog($"[ERROR] {StatusText}");
            }
        }
        catch (Exception ex)
        {
            StatusText = $"Save As failed: {ex.Message}";
            AddLog($"[ERROR] {StatusText}");
        }
    }

    [RelayCommand]
    public Task BatchExportFilteredAsync()
    {
        return ExportItemsAsync(FilteredFiles.ToList(), "Smart", "Filtered List");
    }

    [RelayCommand]
    private void ToggleLogDrawer() => ShowLogDrawer = !ShowLogDrawer;

    [RelayCommand]
    private void ClearLogs()
    {
        ActivityLogs.Clear();
        OnPropertyChanged(nameof(ActivityLogCountText));
    }

    public string GetAllActivityLogsText()
    {
        if (ActivityLogs.Count == 0) return string.Empty;
        return string.Join(Environment.NewLine, ActivityLogs.Select(e => e.RawLine));
    }

    public void AddLog(string message)
    {
        var raw = (message ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(raw)) return;

        var level = ActivityLogLevel.Info;
        if (raw.StartsWith("[ERROR]", StringComparison.OrdinalIgnoreCase))
        {
            level = ActivityLogLevel.Error;
            raw = raw["[ERROR]".Length..].Trim();
        }
        else if (raw.StartsWith("[WARN]", StringComparison.OrdinalIgnoreCase))
        {
            level = ActivityLogLevel.Warning;
            raw = raw["[WARN]".Length..].Trim();
        }
        else if (raw.StartsWith("[INFO]", StringComparison.OrdinalIgnoreCase))
        {
            level = ActivityLogLevel.Info;
            raw = raw["[INFO]".Length..].Trim();
        }
        else if (raw.Contains("failed", StringComparison.OrdinalIgnoreCase) ||
                 raw.Contains("error", StringComparison.OrdinalIgnoreCase))
        {
            level = ActivityLogLevel.Error;
        }
        else if (raw.Contains("cancelled", StringComparison.OrdinalIgnoreCase) ||
                 raw.Contains("warning", StringComparison.OrdinalIgnoreCase))
        {
            level = ActivityLogLevel.Warning;
        }
        else if (raw.StartsWith("Saved ", StringComparison.OrdinalIgnoreCase) ||
                 raw.StartsWith("Exported ", StringComparison.OrdinalIgnoreCase) ||
                 raw.StartsWith("Export finished", StringComparison.OrdinalIgnoreCase) ||
                 raw.StartsWith("Export settings saved", StringComparison.OrdinalIgnoreCase) ||
                 raw.StartsWith("Mounted ", StringComparison.OrdinalIgnoreCase) ||
                 raw.StartsWith("Indexed ", StringComparison.OrdinalIgnoreCase) ||
                 raw.StartsWith("Applied ", StringComparison.OrdinalIgnoreCase) ||
                 raw.StartsWith("Batch export finished", StringComparison.OrdinalIgnoreCase) ||
                 raw.StartsWith("Directory Diff active", StringComparison.OrdinalIgnoreCase))
        {
            level = ActivityLogLevel.Success;
        }

        ActivityLogs.Insert(0, new ActivityLogEntry
        {
            Timestamp = DateTime.Now.ToString("HH:mm:ss"),
            Level = level,
            Message = raw
        });

        while (ActivityLogs.Count > 300)
            ActivityLogs.RemoveAt(ActivityLogs.Count - 1);

        OnPropertyChanged(nameof(ActivityLogCountText));
    }

    public void Dispose()
    {
        _loadCts?.Cancel();
        _inspectCts?.Cancel();
        _snapshotCts?.Cancel();
        _exportCts?.Cancel();
        _contentSearchCts?.Cancel();
        _searchDebounceCts?.Cancel();
        _audioTimer.Stop();
        _audioPlayer.Dispose();
        _workspace.Dispose();
        _baselineWorkspace.Dispose();
    }

    // ─── Audio Studio Playback & Bank Track Management ───

    private void LoadAudioPreview(AudioPreviewData audio)
    {
        _audioTimer.Stop();
        _audioPlayer.Stop();
        IsAudioPlaying = false;
        AudioProgress = 0;
        _currentAudioData = audio;
        AudioTracks.Clear();
        FilteredAudioTracks.Clear();
        AudioTrackSearchQuery = string.Empty;

        if (audio == null || audio.Tracks.Count == 0)
        {
            HasAudio = false;
            IsAudioBank = false;
            SelectedAudioTrack = null;
            AudioWaveformPeaks = null;
            AudioDecodeError = null;
            return;
        }

        HasAudio = true;
        IsAudioBank = audio.IsBank;
        AudioTitle = audio.Title;
        AudioContainerKind = audio.ContainerKind;

        foreach (var t in audio.Tracks)
            AudioTracks.Add(t);

        RefreshFilteredAudioTracks();
        ApplyActiveAudioTrack(audio.Tracks[0], autoPlay: false);
    }

    private void RefreshFilteredAudioTracks()
    {
        FilteredAudioTracks.Clear();
        var q = AudioTrackSearchQuery?.Trim() ?? string.Empty;
        foreach (var t in AudioTracks)
        {
            if (string.IsNullOrEmpty(q)
                || t.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                || t.Id.Contains(q, StringComparison.OrdinalIgnoreCase)
                || (t.EventName != null && t.EventName.Contains(q, StringComparison.OrdinalIgnoreCase))
                || (t.Category != null && t.Category.Equals(q, StringComparison.OrdinalIgnoreCase)))
                FilteredAudioTracks.Add(t);
        }
    }

    public async Task SelectAudioTrackAsync(AudioTrackEntry track, bool autoPlay = true)
    {
        if (!track.IsDecoded && string.IsNullOrEmpty(track.DecodeError))
        {
            StatusText = $"Decoding audio track {track.Name}...";
            await Task.Run(() => AudioService.EnsureDecoded(track));
        }

        ApplyActiveAudioTrack(track, autoPlay);
    }

    private void ApplyActiveAudioTrack(AudioTrackEntry track, bool autoPlay)
    {
        _audioTimer.Stop();
        _audioPlayer.Stop();
        IsAudioPlaying = false;
        AudioProgress = 0;

        foreach (var t in AudioTracks)
            t.IsActive = ReferenceEquals(t, track);

        SelectedAudioTrack = track;
        AudioTitle = IsAudioBank ? $"{_currentAudioData?.Title}  —  {track.DisplayTitle}" : track.DisplayTitle;
        AudioFormatBadge = track.FormatBadge;
        AudioDecodeError = track.DecodeError;

        if (track.IsDecoded && track.WavBytes != null)
        {
            AudioSampleRateBadge = $"{track.SampleRate:N0} Hz";
            AudioChannelsBadge = track.Channels == 1 ? "Mono" : track.Channels == 2 ? "Stereo" : $"{track.Channels} ch";
            AudioDurationBadge = track.DurationLabel;
            AudioWaveformPeaks = track.WaveformPeaks;

            _audioPlayer.LoadWav(track.WavBytes);
            _audioPlayer.Volume = (float)(Math.Clamp(AudioVolume, 0, 100) / 100.0);
            _audioPlayer.IsLooping = IsAudioLooping;
            UpdateAudioTimecode();

            if (autoPlay)
            {
                _audioPlayer.Play();
                IsAudioPlaying = true;
                _audioTimer.Start();
            }
        }
        else
        {
            AudioSampleRateBadge = "-- Hz";
            AudioChannelsBadge = "--";
            AudioDurationBadge = "--:--";
            AudioWaveformPeaks = null;
            AudioTimecodeText = "00:00 / 00:00";
        }
    }

    [RelayCommand]
    private void ToggleAudioPlayPause()
    {
        if (!HasAudio || !_audioPlayer.IsLoaded) return;
        if (_audioPlayer.IsPlaying)
        {
            _audioPlayer.Pause();
            IsAudioPlaying = false;
            _audioTimer.Stop();
        }
        else
        {
            _audioPlayer.Play();
            IsAudioPlaying = true;
            _audioTimer.Start();
        }
    }

    [RelayCommand]
    private void StopAudio()
    {
        _audioTimer.Stop();
        _audioPlayer.Stop();
        IsAudioPlaying = false;
        AudioProgress = 0;
        UpdateAudioTimecode();
    }

    [RelayCommand]
    private void ToggleAudioLoop() => IsAudioLooping = !IsAudioLooping;

    public void SeekAudio(double normalized01)
    {
        if (!_audioPlayer.IsLoaded) return;
        _audioPlayer.Seek(normalized01);
        AudioProgress = Math.Clamp(normalized01, 0.0, 1.0);
        UpdateAudioTimecode();
    }

    private void OnAudioTimerTick(object sender, EventArgs e)
    {
        if (!_audioPlayer.IsLoaded) return;
        var total = _audioPlayer.TotalTime.TotalSeconds;
        var cur = _audioPlayer.CurrentTime.TotalSeconds;
        AudioProgress = total > 0 ? Math.Clamp(cur / total, 0.0, 1.0) : 0.0;
        UpdateAudioTimecode();
    }

    private void UpdateAudioTimecode()
    {
        var cur = _audioPlayer.CurrentTime;
        var tot = _audioPlayer.TotalTime;
        var fmt = tot.TotalHours >= 1 ? @"hh\:mm\:ss" : @"mm\:ss";
        AudioTimecodeText = $"{cur.ToString(fmt)} / {tot.ToString(fmt)}";
    }

    public async Task ExportCurrentAudioTrackAsync(string targetPath, bool asWav)
    {
        var track = SelectedAudioTrack;
        if (track == null) return;

        try
        {
            if (asWav)
            {
                if (!track.IsDecoded)
                    await Task.Run(() => AudioService.EnsureDecoded(track));
                if (track.WavBytes == null)
                {
                    StatusText = $"Could not decode {track.Name} to WAV.";
                    return;
                }
                await File.WriteAllBytesAsync(targetPath, track.WavBytes);
            }
            else
            {
                await File.WriteAllBytesAsync(targetPath, track.RawBytes);
            }

            StatusText = $"Exported audio → {targetPath}";
            AddLog(StatusText);
        }
        catch (Exception ex)
        {
            StatusText = $"Audio export failed: {ex.Message}";
            AddLog($"[ERROR] {StatusText}");
        }
    }

    [RelayCommand]
    public async Task ExportAllBankTracksAsync()
    {
        if (_currentAudioData == null || _currentAudioData.Tracks.Count == 0) return;

        var outDir = Path.Combine(GetExportDirectory(), Path.GetFileNameWithoutExtension(_currentAudioData.Title));
        Directory.CreateDirectory(outDir);
        bool asWav = ExportSettings.AudioFormat.Equals("WAV", StringComparison.OrdinalIgnoreCase);

        IsBusy = true;
        int ok = 0, fail = 0;
        var tracks = _currentAudioData.Tracks.ToList();
        AddLog($"Exporting {tracks.Count:N0} track(s) from {_currentAudioData.Title} ({ExportSettings.AudioFormat}) to {outDir}...");

        try
        {
            await Task.Run(() =>
            {
                for (int i = 0; i < tracks.Count; i++)
                {
                    var t = tracks[i];
                    try
                    {
                        var safeName = t.HasEventName && !t.EventName!.StartsWith("Event_", StringComparison.Ordinal)
                            ? $"{t.Id}_{t.EventName}"
                            : t.Id;
                        if (asWav && AudioService.EnsureDecoded(t) && t.WavBytes != null)
                        {
                            File.WriteAllBytes(Path.Combine(outDir, $"{safeName}.wav"), t.WavBytes);
                            ok++;
                        }
                        else
                        {
                            var ext = "." + t.SourceFormat.TrimStart('.').ToLowerInvariant();
                            File.WriteAllBytes(Path.Combine(outDir, $"{safeName}{ext}"), t.RawBytes);
                            ok++;
                        }
                    }
                    catch
                    {
                        fail++;
                    }
                }
            });

            StatusText = $"Exported {ok:N0} bank track(s) ({fail} failed) → {outDir}";
            AddLog(StatusText);

            if (ExportSettings.OpenFolderAfterExport && ok > 0)
            {
                try { Process.Start(new ProcessStartInfo { FileName = outDir, UseShellExecute = true }); } catch { }
            }
        }
        finally
        {
            IsBusy = false;
        }
    }
}
