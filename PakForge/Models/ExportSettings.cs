using System;
using System.Collections.Generic;

namespace PakForge.Models;

public sealed class ExportSettings
{
    public static IReadOnlyList<string> TextureFormats { get; } = ["PNG", "DDS", "TGA", "WebP"];
    public static IReadOnlyList<string> MeshFormats { get; } = ["glTF (.glb)", "ActorX (.psk)"];
    public static IReadOnlyList<string> AnimationFormats { get; } = ["ActorX (.psa)"];
    public static IReadOnlyList<string> DirectoryLayouts { get; } = ["Preserve Folders", "Flat"];

    public string TextureFormat { get; set; } = "PNG";
    public string MeshFormat { get; set; } = "glTF (.glb)";
    public string AnimationFormat { get; set; } = "ActorX (.psa)";
    public bool PreserveDirectoryStructure { get; set; } = true;
    public bool OpenFolderAfterExport { get; set; }

    public string DirectoryLayoutLabel
    {
        get => PreserveDirectoryStructure ? "Preserve Folders" : "Flat";
        set => PreserveDirectoryStructure = !string.Equals(value, "Flat", StringComparison.OrdinalIgnoreCase);
    }

    public ExportSettings Clone() => new()
    {
        TextureFormat = TextureFormat,
        MeshFormat = MeshFormat,
        AnimationFormat = AnimationFormat,
        PreserveDirectoryStructure = PreserveDirectoryStructure,
        OpenFolderAfterExport = OpenFolderAfterExport
    };

    public string GetTextureExtension() => TextureFormat.ToUpperInvariant() switch
    {
        "DDS" => ".dds",
        "TGA" => ".tga",
        "WEBP" => ".webp",
        _ => ".png"
    };

    public string GetMeshExtension() => MeshFormat.Contains("psk", StringComparison.OrdinalIgnoreCase)
        ? ".psk"
        : ".glb";
}
