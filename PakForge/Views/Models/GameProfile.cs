using System;
using System.Collections.Generic;

namespace PakForge.Views.Models;

public sealed class AesKeyEntry
{
    public string Guid { get; set; } = "00000000000000000000000000000000";
    public string Key { get; set; } = string.Empty;
}

public sealed class FavoriteEntry
{
    public string Path { get; set; } = string.Empty;
    public bool IsFolder { get; set; }
    public string Alias { get; set; } = string.Empty;
}

public sealed class GameProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "New UE5 Game";
    public string DirectoryPath { get; set; } = string.Empty;
    public string EngineVersion { get; set; } = "GAME_UE5_4";
    public string MainAesKey { get; set; } = string.Empty;
    public List<AesKeyEntry> DynamicAesKeys { get; set; } = [];
    public string UsmapPath { get; set; } = string.Empty;
    public string ExportDirectory { get; set; } = string.Empty;
    public List<FavoriteEntry> Favorites { get; set; } = [];
    public DateTime LastOpenedUtc { get; set; } = DateTime.UtcNow;

    public GameProfile Clone() => new()
    {
        Id = Id,
        Name = Name,
        DirectoryPath = DirectoryPath,
        EngineVersion = EngineVersion,
        MainAesKey = MainAesKey,
        DynamicAesKeys = DynamicAesKeys.ConvertAll(k => new AesKeyEntry { Guid = k.Guid, Key = k.Key }),
        UsmapPath = UsmapPath,
        ExportDirectory = ExportDirectory,
        Favorites = Favorites.ConvertAll(f => new FavoriteEntry { Path = f.Path, IsFolder = f.IsFolder, Alias = f.Alias }),
        LastOpenedUtc = LastOpenedUtc
    };

    public override string ToString() => $"{Name} ({EngineVersion})";
}
