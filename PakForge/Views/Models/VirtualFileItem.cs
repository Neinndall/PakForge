using System;
using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace PakForge.Views.Models;

public enum AssetFilterCategory
{
    All,
    Images,
    Meshes,
    Audio,
    Data,
    Maps
}

public sealed partial class VirtualFileItem : ObservableObject
{
    public required string Path { get; init; }
    public required string Name { get; init; }
    public required string DirectoryPath { get; init; }
    public required string Extension { get; init; }
    public required long Size { get; init; }
    public required string ArchiveName { get; init; }
    public required bool IsEncrypted { get; init; }

    /// <summary>
    /// Real Unreal Engine class name populated from mounted AssetRegistry.bin (e.g. Texture2D, StaticMesh, SoundWave).
    /// </summary>
    public string AssetClass { get; set; }

    public string TypeToolTip => string.IsNullOrEmpty(AssetClass) ? KindBadge : AssetClass;

    [ObservableProperty] private bool _isFavorite;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDeltaBadge))]
    [NotifyPropertyChangedFor(nameof(DeltaBadge))]
    [NotifyPropertyChangedFor(nameof(DeltaForeground))]
    [NotifyPropertyChangedFor(nameof(DeltaBackground))]
    private FileDeltaStatus _deltaStatus = FileDeltaStatus.None;
    public long? PreviousSize { get; set; }

    public bool HasDeltaBadge => DeltaStatus != FileDeltaStatus.None;

    public string DeltaBadge => DeltaStatus switch
    {
        FileDeltaStatus.New => "NEW",
        FileDeltaStatus.Modified => "MOD",
        FileDeltaStatus.Removed => "DEL",
        _ => string.Empty
    };

    public string DeltaForeground => DeltaStatus switch
    {
        FileDeltaStatus.New => "#6EE7B7",
        FileDeltaStatus.Modified => "#FCD34D",
        FileDeltaStatus.Removed => "#FCA5A5",
        _ => "#94A3B8"
    };

    public string DeltaBackground => DeltaStatus switch
    {
        FileDeltaStatus.New => "#064E3B",
        FileDeltaStatus.Modified => "#451A03",
        FileDeltaStatus.Removed => "#450A0A",
        _ => "Transparent"
    };

    public string SizeFormatted => FormatBytes(Size);

    public string KindBadge
    {
        get
        {
            if (!string.IsNullOrEmpty(AssetClass))
                return GetKindBadgeForAssetClass(AssetClass);

            if (Extension.Equals(".bin", StringComparison.OrdinalIgnoreCase) &&
                Name.Contains("AssetRegistry", StringComparison.OrdinalIgnoreCase))
                return "REGISTRY";

            return Extension.ToLowerInvariant() switch
            {
                ".uasset" => "UASSET",
                ".umap" => "UMAP",
                ".uexp" => "UEXP",
                ".ubulk" => "UBULK",
                ".locres" => "LOCRES",
                ".ini" => "INI",
                ".json" => "JSON",
                ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".gif" or ".ico" or ".dds" or ".tga" or ".tif" or ".tiff" or ".svg" => "IMG",
                ".bnk" or ".pck" or ".wem" or ".ogg" or ".wav" or ".mp3" or ".binka" or ".rada" => "AUDIO",
                _ => string.IsNullOrEmpty(Extension) ? "FILE" : Extension.TrimStart('.').ToUpperInvariant()
            };
        }
    }

    public string IconColor => !string.IsNullOrEmpty(AssetClass)
        ? GetIconColorForAssetClass(AssetClass)
        : GetIconColorForExtension(Extension);

    public static string GetIconColorForExtension(string extension) => extension.ToLowerInvariant() switch
    {
        ".uasset" => "#38BDF8", // Cyan - UE Package
        ".umap" => "#34D399",   // Emerald - Level/Map
        ".uexp" or ".ubulk" => "#818CF8", // Indigo - Bulk/Export data
        ".locres" => "#C084FC", // Violet - Localization
        ".ini" or ".json" or ".cfg" or ".xml" or ".uproject" or ".uplugin" => "#FBBF24", // Amber - Config/Text
        ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".gif" or ".ico" or ".dds" or ".tga" or ".tif" or ".tiff" or ".svg" => "#2DD4BF", // Teal - Image
        ".bnk" or ".pck" or ".wem" or ".ogg" or ".wav" or ".mp3" or ".binka" or ".rada" => "#F472B6", // Pink - Audio
        _ => "#94A3B8"          // Slate - Generic
    };

    public string BadgeBackground
    {
        get
        {
            if (!string.IsNullOrEmpty(AssetClass))
                return GetBadgeBackgroundForAssetClass(AssetClass);

            if (Extension.Equals(".bin", StringComparison.OrdinalIgnoreCase) &&
                Name.Contains("AssetRegistry", StringComparison.OrdinalIgnoreCase))
                return "#3B2608";

            return Extension.ToLowerInvariant() switch
            {
                ".uasset" => "#0C2D48",
                ".umap" => "#0B3328",
                ".uexp" or ".ubulk" => "#1E1B4B",
                ".locres" => "#2E1065",
                ".ini" or ".json" or ".cfg" or ".xml" => "#3B2608",
                ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".gif" or ".ico" or ".dds" or ".tga" or ".tif" or ".tiff" or ".svg" => "#0D3331",
                ".bnk" or ".pck" or ".wem" or ".ogg" or ".wav" or ".mp3" or ".binka" or ".rada" => "#3D1229",
                _ => "#1E293B"
            };
        }
    }

    public Geometry IconGeometry => !string.IsNullOrEmpty(AssetClass)
        ? GetIconGeometryForAssetClass(AssetClass)
        : GetIconGeometryForExtension(Extension);

    public static Geometry GetIconGeometryForExtension(string extension) => extension.ToLowerInvariant() switch
    {
        ".uasset" => IconCatalog.Cube,
        ".umap" => IconCatalog.Map,
        ".uexp" or ".ubulk" => IconCatalog.Layers,
        ".locres" => IconCatalog.Globe,
        ".ini" or ".json" or ".cfg" or ".xml" or ".uproject" or ".uplugin" => IconCatalog.Code,
        ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".gif" or ".ico" or ".dds" or ".tga" or ".tif" or ".tiff" or ".svg" => IconCatalog.Image,
        ".bnk" or ".pck" or ".wem" or ".ogg" or ".wav" or ".mp3" or ".binka" or ".rada" => IconCatalog.Audio,
        _ => IconCatalog.File
    };

    public bool MatchesCategory(AssetFilterCategory category) => category switch
    {
        AssetFilterCategory.All => true,
        AssetFilterCategory.Images => IsImageAsset(),
        AssetFilterCategory.Meshes => IsMeshOrAnimAsset(),
        AssetFilterCategory.Audio => IsAudioAsset(),
        AssetFilterCategory.Data => IsDataAsset(),
        AssetFilterCategory.Maps => IsMapAsset(),
        _ => true
    };

    private bool IsImageAsset()
    {
        if (IsImageExtension(Extension))
            return true;

        return !string.IsNullOrEmpty(AssetClass) && IsImageClass(AssetClass);
    }

    private bool IsMeshOrAnimAsset()
    {
        var ext = Extension.ToLowerInvariant();
        if (ext is ".glb" or ".gltf" or ".psk" or ".pskx" or ".psa" or ".fbx" or ".obj")
            return true;

        return !string.IsNullOrEmpty(AssetClass) && (IsMeshClass(AssetClass) || IsAnimationClass(AssetClass));
    }

    private bool IsAudioAsset()
    {
        var ext = Extension.ToLowerInvariant();
        if (ext is ".bnk" or ".pck" or ".wem" or ".ogg" or ".wav" or ".mp3" or ".binka" or ".rada" or ".flac")
            return true;

        return !string.IsNullOrEmpty(AssetClass) && IsAudioClass(AssetClass);
    }

    private bool IsDataAsset()
    {
        var ext = Extension.ToLowerInvariant();
        if (ext is ".json" or ".ini" or ".cfg" or ".xml" or ".csv" or ".txt" or ".locres" or ".uproject" or ".uplugin")
            return true;

        if (ext == ".bin" && Name.Contains("AssetRegistry", StringComparison.OrdinalIgnoreCase))
            return true;

        return !string.IsNullOrEmpty(AssetClass) && IsDataClass(AssetClass);
    }

    private bool IsMapAsset()
    {
        if (Extension.Equals(".umap", StringComparison.OrdinalIgnoreCase))
            return true;

        return !string.IsNullOrEmpty(AssetClass) && IsMapClass(AssetClass);
    }

    public static bool IsImageExtension(string extension) => extension.ToLowerInvariant() switch
    {
        ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" or ".gif" or ".ico" or ".dds" or ".tga" or ".tif" or ".tiff" or ".svg" => true,
        _ => false
    };

    public static bool IsImageClass(string cls) =>
        cls.Equals("Texture2D", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("TextureCube", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("Texture2DArray", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("TextureRenderTarget2D", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("TextureLightProfile", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("VolumeTexture", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("MediaTexture", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("PaperSprite", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("PaperFlipbook", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("CurveLinearColorAtlas", StringComparison.OrdinalIgnoreCase);

    public static bool IsMeshClass(string cls) =>
        cls.Equals("StaticMesh", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("SkeletalMesh", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("Skeleton", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("PhysicsAsset", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("GeometryCollection", StringComparison.OrdinalIgnoreCase);

    public static bool IsAnimationClass(string cls) =>
        cls.Equals("AnimSequence", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("AnimMontage", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("AnimComposite", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("AnimBlueprint", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("BlendSpace", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("BlendSpace1D", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("AimOffsetBlendSpace", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("PoseAsset", StringComparison.OrdinalIgnoreCase);

    public static bool IsAudioClass(string cls) =>
        cls.Equals("SoundWave", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("SoundCue", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("SoundClass", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("SoundMix", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("SoundAttenuation", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("MetaSoundSource", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("AkAudioEvent", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("AkAudioBank", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("AkMediaAssetData", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("AkAuxBus", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("AkInitBank", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("DialogueWave", StringComparison.OrdinalIgnoreCase);

    public static bool IsDataClass(string cls) =>
        cls.Equals("DataTable", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("StringTable", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("CurveTable", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("CurveFloat", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("CurveVector", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("CurveLinearColor", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("DataAsset", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("PrimaryDataAsset", StringComparison.OrdinalIgnoreCase) ||
        cls.EndsWith("DataAsset", StringComparison.OrdinalIgnoreCase) ||
        cls.EndsWith("DataTable", StringComparison.OrdinalIgnoreCase);

    public static bool IsMapClass(string cls) =>
        cls.Equals("World", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("PaperTileMap", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("Level", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("LevelSequence", StringComparison.OrdinalIgnoreCase);

    public static bool IsMaterialClass(string cls) =>
        cls.Equals("Material", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("MaterialInstanceConstant", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("MaterialInstance", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("MaterialFunction", StringComparison.OrdinalIgnoreCase) ||
        cls.Equals("MaterialParameterCollection", StringComparison.OrdinalIgnoreCase);

    private static string GetKindBadgeForAssetClass(string cls)
    {
        if (cls.Equals("Texture2D", StringComparison.OrdinalIgnoreCase)) return "TEX2D";
        if (cls.Equals("TextureCube", StringComparison.OrdinalIgnoreCase)) return "TEXCUBE";
        if (cls.Equals("Texture2DArray", StringComparison.OrdinalIgnoreCase)) return "TEXARR";
        if (cls.Equals("PaperSprite", StringComparison.OrdinalIgnoreCase)) return "SPRITE";
        if (IsImageClass(cls)) return "TEXTURE";
        if (cls.Equals("StaticMesh", StringComparison.OrdinalIgnoreCase)) return "MESH";
        if (cls.Equals("SkeletalMesh", StringComparison.OrdinalIgnoreCase)) return "SKELMESH";
        if (cls.Equals("Skeleton", StringComparison.OrdinalIgnoreCase)) return "SKEL";
        if (IsMeshClass(cls)) return "3D";
        if (IsAnimationClass(cls)) return "ANIM";
        if (IsAudioClass(cls)) return "AUDIO";
        if (IsMaterialClass(cls)) return "MAT";
        if (cls.Equals("DataTable", StringComparison.OrdinalIgnoreCase)) return "TABLE";
        if (cls.Equals("StringTable", StringComparison.OrdinalIgnoreCase)) return "STRTAB";
        if (IsDataClass(cls)) return "DATA";
        if (IsMapClass(cls)) return "MAP";
        if (cls.Contains("Blueprint", StringComparison.OrdinalIgnoreCase)) return "BP";
        if (cls.Contains("Niagara", StringComparison.OrdinalIgnoreCase) || cls.Equals("ParticleSystem", StringComparison.OrdinalIgnoreCase)) return "FX";
        return "UASSET";
    }

    private static string GetIconColorForAssetClass(string cls)
    {
        if (IsImageClass(cls)) return "#2DD4BF";
        if (IsAudioClass(cls)) return "#F472B6";
        if (IsMapClass(cls)) return "#34D399";
        if (IsDataClass(cls)) return "#FBBF24";
        if (IsAnimationClass(cls) || IsMaterialClass(cls)) return "#A78BFA";
        return "#38BDF8";
    }

    private static string GetBadgeBackgroundForAssetClass(string cls)
    {
        if (IsImageClass(cls)) return "#0D3331";
        if (IsAudioClass(cls)) return "#3D1229";
        if (IsMapClass(cls)) return "#0B3328";
        if (IsDataClass(cls)) return "#3B2608";
        if (IsAnimationClass(cls) || IsMaterialClass(cls)) return "#24194A";
        return "#0C2D48";
    }

    private static Geometry GetIconGeometryForAssetClass(string cls)
    {
        if (IsImageClass(cls)) return IconCatalog.Image;
        if (IsAudioClass(cls)) return IconCatalog.Audio;
        if (IsMapClass(cls)) return IconCatalog.Map;
        if (IsDataClass(cls)) return IconCatalog.Code;
        return IconCatalog.Cube;
    }

    public Geometry LockGeometry => IconCatalog.Lock;
    public Geometry StarGeometry => IconCatalog.Star;

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        double kb = bytes / 1024.0;
        if (kb < 1024) return string.Format(CultureInfo.InvariantCulture, "{0:0.#} KB", kb);
        double mb = kb / 1024.0;
        if (mb < 1024) return string.Format(CultureInfo.InvariantCulture, "{0:0.##} MB", mb);
        return string.Format(CultureInfo.InvariantCulture, "{0:0.##} GB", mb / 1024.0);
    }
}

public sealed partial class FolderNode : ObservableObject
{
    public required string Name { get; init; }
    public required string FullPath { get; init; }
    public int FileCount { get; set; }
    public ObservableCollection<FolderNode> Children { get; } = [];
    [ObservableProperty] private bool _isExpanded;
    [ObservableProperty] private bool _isFavorite;

    public bool IsRoot => string.IsNullOrEmpty(FullPath);
    public string CountLabel => FileCount > 0 ? $"{FileCount:N0}" : string.Empty;
    public string FolderIconColor => IsRoot ? "#38BDF8" : "#F59E0B";
    public Geometry FolderIconGeometry => IsRoot ? IconCatalog.Cube : IconCatalog.Folder;
    public IImage FolderIcon => IconCatalog.GetFolderIcon(Name, IsRoot);
    public Geometry StarGeometry => IconCatalog.Star;
}

public sealed partial class FavoriteDisplayItem : ObservableObject
{
    public required string Path { get; init; }
    public required bool IsFolder { get; init; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    private string _alias = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToolTipText))]
    [NotifyPropertyChangedFor(nameof(RowOpacity))]
    private bool _isAvailable = true;

    public bool IsFile => !IsFolder;

    public string BaseName
    {
        get
        {
            var trimmed = Path.Trim('/');
            if (string.IsNullOrEmpty(trimmed)) return "All Files";
            int slash = trimmed.LastIndexOf('/');
            return slash >= 0 ? trimmed[(slash + 1)..] : trimmed;
        }
    }

    public string Extension => IsFolder ? string.Empty : System.IO.Path.GetExtension(BaseName);
    public string DisplayName => string.IsNullOrWhiteSpace(Alias) ? BaseName : Alias.Trim();
    public string ToolTipText => IsAvailable ? Path : $"{Path}\n(Not found in current mount)";
    public double RowOpacity => IsAvailable ? 1.0 : 0.45;

    public IImage FolderIcon => IsFolder ? IconCatalog.GetFolderIcon(BaseName, string.IsNullOrEmpty(Path.Trim('/'))) : null;
    public Geometry FileIconGeometry => IsFolder ? IconCatalog.Folder : VirtualFileItem.GetIconGeometryForExtension(Extension);
    public string FileIconColor => IsFolder ? "#F59E0B" : VirtualFileItem.GetIconColorForExtension(Extension);
}
