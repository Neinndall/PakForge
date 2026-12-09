using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using PakForge.Views.Models;

namespace PakForge.Services;

public sealed class ProfileStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _filePath;

    public ProfileStore()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var folder = Path.Combine(appData, "PakForge");
        Directory.CreateDirectory(folder);
        _filePath = Path.Combine(folder, "profiles.json");
    }

    public List<GameProfile> LoadProfiles()
    {
        try
        {
            if (!File.Exists(_filePath))
                return [];

            var json = File.ReadAllText(_filePath);
            return JsonSerializer.Deserialize<List<GameProfile>>(json, JsonOptions) ?? [];
        }
        catch
        {
            return [];
        }
    }

    public void SaveProfiles(IEnumerable<GameProfile> profiles)
    {
        var json = JsonSerializer.Serialize(profiles, JsonOptions);
        File.WriteAllText(_filePath, json);
    }
}
