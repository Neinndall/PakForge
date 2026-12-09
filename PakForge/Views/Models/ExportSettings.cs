using System;
using System.Collections.Generic;

namespace PakForge.Views.Models;

public sealed class ExportSettings
{
    public static IReadOnlyList<string> TextureFormats { get; } = ["PNG", "DDS", "TGA", "WebP"];
    public static IReadOnlyList<string> MeshFormats { get; } = ["glTF (.glb)", "ActorX (.psk)"];
    public static IReadOnlyList<string> AnimationFormats { get; } = ["ActorX (.psa)"];
    public static IReadOnlyList<string> AudioFormats { get; } = ["WAV", "Raw (Original)"];
    public static IReadOnlyList<string> DirectoryLayouts { get; } = ["Preserve Folders", "Flat"];

    public string TextureFormat { get; set; } = "PNG";
    public string MeshFormat { get; set; } = "glTF (.glb)";
    public string AnimationFormat { get; set; } = "ActorX (.psa)";
    public string AudioFormat { get; set; } = "WAV";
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
        AudioFormat = AudioFormat,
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
