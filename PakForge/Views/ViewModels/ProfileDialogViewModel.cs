using System;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PakForge.Views.Models;
using PakForge.Services;

namespace PakForge.Views.ViewModels;

public sealed partial class AesKeyItemViewModel : ObservableObject
{
    [ObservableProperty] private string _guid = "00000000000000000000000000000000";
    [ObservableProperty] private string _key = string.Empty;
}

public sealed partial class ProfileDialogViewModel : ObservableObject
{
    private readonly string _id;

    [ObservableProperty] private string _name = "New UE5 Game";
    [ObservableProperty] private string _directoryPath = string.Empty;
    [ObservableProperty] private string _selectedEngineVersion = "GAME_UE5_4";
    [ObservableProperty] private string _mainAesKey = string.Empty;
    [ObservableProperty] private string _usmapPath = string.Empty;
    [ObservableProperty] private string _exportDirectory = string.Empty;
    [ObservableProperty] private string _versionFilter = string.Empty;

    public ObservableCollection<string> FilteredEngineVersions { get; } = [];
    public ObservableCollection<AesKeyItemViewModel> DynamicKeys { get; } = [];

    private readonly System.Collections.Generic.IReadOnlyList<string> _allVersions;

    public ProfileDialogViewModel(GameProfile? existing = null)
    {
        _allVersions = UnrealWorkspaceService.GetAvailableEngineVersions();
        RefreshVersionList();

        if (existing != null)
        {
            _id = existing.Id;
            Name = existing.Name;
            DirectoryPath = existing.DirectoryPath;
            SelectedEngineVersion = existing.EngineVersion;
            MainAesKey = existing.MainAesKey;
            UsmapPath = existing.UsmapPath;
            ExportDirectory = existing.ExportDirectory;
            foreach (var k in existing.DynamicAesKeys)
            {
                DynamicKeys.Add(new AesKeyItemViewModel { Guid = k.Guid, Key = k.Key });
            }
        }
        else
        {
            _id = Guid.NewGuid().ToString("N");
            ExportDirectory = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "PakForge_Exports");
        }
    }

    partial void OnVersionFilterChanged(string value) => RefreshVersionList();

    private void RefreshVersionList()
    {
        FilteredEngineVersions.Clear();
        var query = VersionFilter?.Trim() ?? string.Empty;
        foreach (var v in _allVersions)
        {
            if (string.IsNullOrEmpty(query) || v.Contains(query, StringComparison.OrdinalIgnoreCase))
                FilteredEngineVersions.Add(v);
        }

        if (!string.IsNullOrEmpty(SelectedEngineVersion) && !FilteredEngineVersions.Contains(SelectedEngineVersion))
        {
            if (FilteredEngineVersions.Count > 0)
                SelectedEngineVersion = FilteredEngineVersions[0];
        }
    }

    [RelayCommand]
    private void AddDynamicKey()
    {
        DynamicKeys.Add(new AesKeyItemViewModel());
    }

    [RelayCommand]
    private void RemoveDynamicKey(AesKeyItemViewModel? item)
    {
        if (item != null)
            DynamicKeys.Remove(item);
    }

    public GameProfile BuildProfile()
    {
        return new GameProfile
        {
            Id = _id,
            Name = string.IsNullOrWhiteSpace(Name) ? "UE5 Profile" : Name.Trim(),
            DirectoryPath = DirectoryPath.Trim(),
            EngineVersion = string.IsNullOrWhiteSpace(SelectedEngineVersion) ? "GAME_UE5_4" : SelectedEngineVersion,
            MainAesKey = MainAesKey.Trim(),
            UsmapPath = UsmapPath.Trim(),
            ExportDirectory = ExportDirectory.Trim(),
            DynamicAesKeys = DynamicKeys
                .Where(k => !string.IsNullOrWhiteSpace(k.Key))
                .Select(k => new AesKeyEntry { Guid = k.Guid.Trim(), Key = k.Key.Trim() })
                .ToList(),
            LastOpenedUtc = DateTime.UtcNow
        };
    }
}
