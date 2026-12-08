using System.Collections.Generic;

namespace PakForge.Views.Models;

public enum ActivityLogLevel
{
    Info,
    Success,
    Warning,
    Error
}

public sealed class ActivityLogEntry
{
    public required string Timestamp { get; init; }
    public required ActivityLogLevel Level { get; init; }
    public required string Message { get; init; }

    public string LevelTag => Level switch
    {
        ActivityLogLevel.Success => "OK ",
        ActivityLogLevel.Warning => "WRN",
        ActivityLogLevel.Error => "ERR",
        _ => "INF"
    };

    public string LevelForeground => Level switch
    {
        ActivityLogLevel.Success => "#34D399",
        ActivityLogLevel.Warning => "#FBBF24",
        ActivityLogLevel.Error => "#F87171",
        _ => "#38BDF8"
    };

    public string LevelBackground => Level switch
    {
        ActivityLogLevel.Success => "#0A291E",
        ActivityLogLevel.Warning => "#2B1D08",
        ActivityLogLevel.Error => "#2E1117",
        _ => "#0C2238"
    };

    public string MessageForeground => Level switch
    {
        ActivityLogLevel.Success => "#D1FAE5",
        ActivityLogLevel.Warning => "#FDE68A",
        ActivityLogLevel.Error => "#FECACA",
        _ => "#CBD5E1"
    };

    public string RawLine => $"[{Timestamp}] [{LevelTag.Trim()}] {Message}";
}

public sealed class TableCellRow
{
    public required string Key { get; init; }
    public required Dictionary<string, string> Values { get; init; }

    public string this[string column] => Values.TryGetValue(column, out var val) ? val : string.Empty;
}

public sealed class StructuredTableData
{
    public required string TableName { get; init; }
    public required string TableKind { get; init; }
    public required List<string> Columns { get; init; }
    public required List<TableCellRow> Rows { get; init; }
}

public enum DiffLineKind
{
    Equal,
    Added,
    Removed,
    Modified,
    HunkHeader
}

public sealed class DiffLineItem
{
    public int? LeftLine { get; init; }
    public int? RightLine { get; init; }
    public required DiffLineKind Kind { get; init; }
    public required string Text { get; init; }
    public bool IsModifiedOrigin { get; init; }
    public IReadOnlyList<DiffInlineSegment>? InlineSegments { get; init; }
    public bool IsHunkHeader => Kind == DiffLineKind.HunkHeader;
    public bool IsChange => Kind is DiffLineKind.Added or DiffLineKind.Removed or DiffLineKind.Modified;

    public string Prefix => Kind switch
    {
        DiffLineKind.Added => "+",
        DiffLineKind.Removed => "-",
        DiffLineKind.Modified => "~",
        DiffLineKind.HunkHeader => "@@",
        _ => " "
    };

    public string LeftNumberText => LeftLine?.ToString() ?? string.Empty;
    public string RightNumberText => RightLine?.ToString() ?? string.Empty;

    public string RowBackground => Kind switch
    {
        DiffLineKind.Added => "#0F2F23",
        DiffLineKind.Removed => "#3B151D",
        DiffLineKind.Modified => "#2E220D",
        DiffLineKind.HunkHeader => "#0F1D30",
        _ => "Transparent"
    };

    public string GutterBackground => Kind switch
    {
        DiffLineKind.Added => "#0A231A",
        DiffLineKind.Removed => "#2C1016",
        DiffLineKind.Modified => "#241A09",
        DiffLineKind.HunkHeader => "#132640",
        _ => "#0B1018"
    };

    public string AccentBorder => Kind switch
    {
        DiffLineKind.Added => "#10B981",
        DiffLineKind.Removed => "#EF4444",
        DiffLineKind.Modified => "#F59E0B",
        DiffLineKind.HunkHeader => "#38BDF8",
        _ => "Transparent"
    };

    public string PrefixForeground => Kind switch
    {
        DiffLineKind.Added => "#34D399",
        DiffLineKind.Removed => "#F87171",
        DiffLineKind.Modified => "#FBBF24",
        DiffLineKind.HunkHeader => "#38BDF8",
        _ => "#475569"
    };

    public string TextForeground => Kind switch
    {
        DiffLineKind.Added => "#A7F3D0",
        DiffLineKind.Removed => "#FECACA",
        DiffLineKind.Modified => "#FDE68A",
        DiffLineKind.HunkHeader => "#7DD3FC",
        _ => "#CBD5E1"
    };
}

public sealed class DiffInlineSegment
{
    public required string Text { get; init; }
    public bool IsHighlighted { get; init; }
    public string? HighlightBackground { get; init; }
    public string? HighlightForeground { get; init; }
}

public sealed class SideBySideDiffRow
{
    public bool IsHunkHeader { get; init; }
    public string HunkHeaderText { get; init; } = string.Empty;
    public bool IsChange { get; init; }
    public bool IsAdded { get; init; }
    public bool IsRemoved { get; init; }
    public bool IsModified { get; init; }

    public string LeftNumber { get; init; } = string.Empty;
    public string LeftPrefix { get; init; } = string.Empty;
    public string LeftPrefixForeground { get; init; } = "#475569";
    public string LeftAccent { get; init; } = "Transparent";
    public string LeftGutterBackground { get; init; } = "#0B1018";
    public string LeftText { get; init; } = string.Empty;
    public IReadOnlyList<DiffInlineSegment>? LeftSegments { get; init; }
    public string LeftBackground { get; init; } = "Transparent";
    public string LeftForeground { get; init; } = "#CBD5E1";

    public string RightNumber { get; init; } = string.Empty;
    public string RightPrefix { get; init; } = string.Empty;
    public string RightPrefixForeground { get; init; } = "#475569";
    public string RightAccent { get; init; } = "Transparent";
    public string RightGutterBackground { get; init; } = "#0B1018";
    public string RightText { get; init; } = string.Empty;
    public IReadOnlyList<DiffInlineSegment>? RightSegments { get; init; }
    public string RightBackground { get; init; } = "Transparent";
    public string RightForeground { get; init; } = "#CBD5E1";
}

public sealed class ComputedDiffResult
{
    public required List<SideBySideDiffRow> FullSideBySideRows { get; init; }
    public required List<SideBySideDiffRow> FoldedSideBySideRows { get; init; }
    public required List<DiffLineItem> FullUnifiedRows { get; init; }
    public required List<DiffLineItem> FoldedUnifiedRows { get; init; }
    public required int Added { get; init; }
    public required int Removed { get; init; }
    public required int Modified { get; init; }
    public required int TotalLines { get; init; }
    public required int ChangeHunkCount { get; init; }
}

public sealed class ProceduralMapMetadata
{
    public required string MapName { get; init; }
    public required string MapAssetPath { get; init; }
    public required string ThemeFolder { get; init; }
    public int Seed { get; init; }
    public int GridWidth { get; init; }
    public int GridHeight { get; init; }
    public int PlacedTileCount { get; init; }
    public int MeshEntryCount { get; init; }
}

public sealed class AssetInspectionResult
{
    public required string AssetPath { get; init; }
    public required string JsonText { get; init; }
    public required string HexPreview { get; init; }
    public required long RawByteLength { get; init; }
    public List<string> ExportTypes { get; init; } = [];
    public TexturePreviewData? Texture { get; set; }
    public MeshPreviewData? Mesh { get; set; }
    public List<SceneMeshEntry>? WorldSceneMeshes { get; set; }
    public List<SceneLightData>? WorldSceneLights { get; set; }
    public ProceduralMapMetadata? ProceduralMap { get; set; }
    public AnimationClipData? Animation { get; set; }
    public AudioPreviewData? Audio { get; set; }
    public StructuredTableData? Table { get; set; }
    public string? WarningMessage { get; set; }
}

public sealed class TexturePreviewData
{
    public required string Name { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required string PixelFormat { get; init; }
    public required int MipCount { get; init; }
    public required bool IsSRgb { get; init; }
    public required byte[] RgbaPixels { get; init; }
    public required byte[] PngBytes { get; init; }
    public byte[]? DdsBytes { get; init; }
}
