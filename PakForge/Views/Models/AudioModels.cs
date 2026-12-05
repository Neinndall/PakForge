using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;

namespace PakForge.Views.Models;

public sealed partial class AudioTrackEntry : ObservableObject
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string SourceFormat { get; init; }
    public required byte[] RawBytes { get; init; }

    public string? EventName { get; set; }
    public string? Category { get; set; }

    public byte[]? WavBytes { get; set; }
    public int SampleRate { get; set; }
    public int Channels { get; set; }
    public double DurationSeconds { get; set; }
    public float[] WaveformPeaks { get; set; } = [];
    public string? DecodeError { get; set; }

    [ObservableProperty] private bool _isActive;

    public bool IsDecoded => WavBytes is { Length: > 44 };
    public bool HasEventName => !string.IsNullOrEmpty(EventName);
    public bool HasCategory => !string.IsNullOrEmpty(Category);
    public string DisplayTitle => HasEventName ? $"{EventName}  ({Name})" : Name;
    public string CategoryForeground => Category switch
    {
        "VO" => "#A78BFA",
        "MUS" => "#38BDF8",
        "AMB" => "#34D399",
        "UI" => "#FBBF24",
        "SFX" => "#F472B6",
        _ => "#94A3B8"
    };
    public string CategoryBackground => Category switch
    {
        "VO" => "#2E1065",
        "MUS" => "#0C2D48",
        "AMB" => "#064E3B",
        "UI" => "#3B2608",
        "SFX" => "#3D1229",
        _ => "#1E293B"
    };
    public string SizeFormatted => VirtualFileItem.FormatBytes(RawBytes.Length);
    public string FormatBadge => SourceFormat.TrimStart('.').ToUpperInvariant();
    public string DurationLabel => DurationSeconds > 0
        ? TimeSpan.FromSeconds(DurationSeconds).ToString(DurationSeconds >= 3600 ? @"hh\:mm\:ss" : @"mm\:ss")
        : "--:--";
}

public sealed class AudioPreviewData
{
    public required string Title { get; init; }
    public required string ContainerKind { get; init; }
    public required List<AudioTrackEntry> Tracks { get; init; }

    public bool IsBank => Tracks.Count > 1;
}
