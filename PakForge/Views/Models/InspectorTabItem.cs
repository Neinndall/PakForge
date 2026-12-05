using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using PakForge.Services;

namespace PakForge.Views.Models;

public sealed partial class InspectorTabItem : ObservableObject
{
    public required VirtualFileItem File { get; init; }

    public string Title => File.Name;
    public string FullPath => File.Path;
    public Geometry IconGeometry => File.IconGeometry;
    public string IconColor => File.IconColor;

    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private bool _isPinned;
    [ObservableProperty] private bool _isPreview;

    /// <summary>
    /// Cached inspection result for instant tab switching (omitted for heavy .umap worlds).
    /// </summary>
    public AssetInspectionResult? CachedResult { get; set; }

    /// <summary>
    /// Remembers which inspector sub-tab (JSON, Texture, 3D, Table, Audio, Hex, Diff) was active.
    /// </summary>
    public int LastInspectorSubTab { get; set; }

    public string TabBackground => IsActive ? "#0E131B" : "Transparent";
    public string TopAccentColor => IsActive
        ? (IsPinned ? "#F59E0B" : "#38BDF8")
        : "Transparent";
    public string TitleForeground => IsActive ? "#F8FAFC" : "#94A3B8";
    public string PinStrokeColor => IsPinned ? "#F59E0B" : "#475569";
    public bool ShowCloseButton => !IsPinned;
    public FontStyle TitleFontStyle => IsPreview ? FontStyle.Italic : FontStyle.Normal;
    public string PinMenuHeader => IsPinned ? "Unpin Tab" : "Pin Tab";

    partial void OnIsActiveChanged(bool value)
    {
        OnPropertyChanged(nameof(TabBackground));
        OnPropertyChanged(nameof(TopAccentColor));
        OnPropertyChanged(nameof(TitleForeground));
    }

    partial void OnIsPreviewChanged(bool value)
    {
        OnPropertyChanged(nameof(TitleFontStyle));
    }

    partial void OnIsPinnedChanged(bool value)
    {
        if (value)
            IsPreview = false;
        OnPropertyChanged(nameof(TopAccentColor));
        OnPropertyChanged(nameof(PinStrokeColor));
        OnPropertyChanged(nameof(ShowCloseButton));
        OnPropertyChanged(nameof(PinMenuHeader));
    }
}
