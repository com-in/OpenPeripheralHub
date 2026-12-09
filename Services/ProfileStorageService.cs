using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using OpenPeripheralHub.Models;

namespace OpenPeripheralHub.Services;

public sealed class ProfileStorageService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public string ProfilesDirectory { get; }

    public ProfileStorageService()
    {
        ProfilesDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "OpenPeripheralHub",
            "Profiles");
        Directory.CreateDirectory(ProfilesDirectory);
    }

    public async Task<string> ExportProfileAsync(GamepadProfile profile, string? customPath = null)
    {
        string path = customPath ?? Path.Combine(ProfilesDirectory, $"profile_{profile.ProfileIndex + 1}_{DateTime.Now:yyyyMMdd_HHmmss}.json");
        string json = JsonSerializer.Serialize(profile, JsonOptions);
        await File.WriteAllTextAsync(path, json);
        return path;
    }

    public async Task<GamepadProfile?> ImportProfileAsync(string filePath)
    {
        if (!File.Exists(filePath)) return null;
        string json = await File.ReadAllTextAsync(filePath);
        return JsonSerializer.Deserialize<GamepadProfile>(json, JsonOptions);
    }
}
