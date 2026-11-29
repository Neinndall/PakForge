using System.Collections.Generic;

namespace PakForge.Models;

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
    Removed
}

public sealed class DiffLineItem
{
    public int? LeftLine { get; init; }
    public int? RightLine { get; init; }
    public required DiffLineKind Kind { get; init; }
    public required string Text { get; init; }

    public string Prefix => Kind switch
    {
        DiffLineKind.Added => "+",
        DiffLineKind.Removed => "-",
        _ => " "
    };

    public string LeftNumberText => LeftLine?.ToString() ?? string.Empty;
    public string RightNumberText => RightLine?.ToString() ?? string.Empty;

    public string RowBackground => Kind switch
    {
        DiffLineKind.Added => "#182E24",
        DiffLineKind.Removed => "#331C20",
        _ => "Transparent"
    };

    public string TextForeground => Kind switch
    {
        DiffLineKind.Added => "#6EE7B7",
        DiffLineKind.Removed => "#FCA5A5",
        _ => "#CBD5E1"
    };
}

public sealed class SideBySideDiffRow
{
    public string LeftNumber { get; init; } = string.Empty;
    public string LeftText { get; init; } = string.Empty;
    public string LeftBackground { get; init; } = "Transparent";
    public string LeftForeground { get; init; } = "#CBD5E1";

    public string RightNumber { get; init; } = string.Empty;
    public string RightText { get; init; } = string.Empty;
    public string RightBackground { get; init; } = "Transparent";
    public string RightForeground { get; init; } = "#CBD5E1";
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
    public AnimationClipData? Animation { get; set; }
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
