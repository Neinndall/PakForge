using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;

namespace PakForge.Models;

public sealed partial class AudioTrackEntry : ObservableObject
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string SourceFormat { get; init; }
    public required byte[] RawBytes { get; init; }

    public byte[]? WavBytes { get; set; }
    public int SampleRate { get; set; }
    public int Channels { get; set; }
    public double DurationSeconds { get; set; }
    public float[] WaveformPeaks { get; set; } = [];
    public string? DecodeError { get; set; }

    [ObservableProperty] private bool _isActive;

    public bool IsDecoded => WavBytes is { Length: > 44 };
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
