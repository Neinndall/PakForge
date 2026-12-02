using System;
using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace PakForge.Models;

public sealed class VirtualFileItem
{
    public required string Path { get; init; }
    public required string Name { get; init; }
    public required string DirectoryPath { get; init; }
    public required string Extension { get; init; }
    public required long Size { get; init; }
    public required string ArchiveName { get; init; }
    public required bool IsEncrypted { get; init; }

    public FileDeltaStatus DeltaStatus { get; set; } = FileDeltaStatus.None;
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

    public string KindBadge => Extension.ToLowerInvariant() switch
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

    public string IconColor => Extension.ToLowerInvariant() switch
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

    public string BadgeBackground => Extension.ToLowerInvariant() switch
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

    public Geometry IconGeometry => Extension.ToLowerInvariant() switch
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

    public Geometry LockGeometry => IconCatalog.Lock;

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

    public bool IsRoot => string.IsNullOrEmpty(FullPath);
    public string CountLabel => FileCount > 0 ? $"{FileCount:N0}" : string.Empty;
    public string FolderIconColor => IsRoot ? "#38BDF8" : "#F59E0B";
    public Geometry FolderIconGeometry => IsRoot ? IconCatalog.Cube : IconCatalog.Folder;
    public IImage FolderIcon => IconCatalog.GetFolderIcon(Name, IsRoot);
}
