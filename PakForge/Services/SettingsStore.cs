using System;
using System.IO;
using System.Text.Json;
using PakForge.Views.Models;

namespace PakForge.Services;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _filePath;

    public SettingsStore()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var folder = Path.Combine(appData, "PakForge");
        Directory.CreateDirectory(folder);
        _filePath = Path.Combine(folder, "settings.json");
    }

    public SettingsStore(string filePath)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        _filePath = filePath;
    }

    public ExportSettings Load()
    {
        try
        {
            if (!File.Exists(_filePath))
                return new ExportSettings();

            var json = File.ReadAllText(_filePath);
            return JsonSerializer.Deserialize<ExportSettings>(json, JsonOptions) ?? new ExportSettings();
        }
        catch
        {
            return new ExportSettings();
        }
    }

    public void Save(ExportSettings settings)
    {
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(_filePath, json);
    }
}
