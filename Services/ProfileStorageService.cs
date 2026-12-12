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
    private string DefaultStorePath => Path.Combine(ProfilesDirectory, "profiles_store.json");
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public ProfileStorageService() : this(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "OpenPeripheralHub", "Profiles")) { }

    internal ProfileStorageService(string directory) => ProfilesDirectory = directory;

    public System.Collections.Generic.List<GamepadProfile>? LoadAllProfiles(string? deviceKey = null)
    {
        string path = GetStorePath(deviceKey);
        return ReadStore(path) ?? ReadStore(path + ".bak");
    }

    private static List<GamepadProfile>? ReadStore(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            string json = File.ReadAllText(path);
            var profiles = JsonSerializer.Deserialize<List<GamepadProfile>>(json, JsonOptions);
            if (profiles == null || profiles.Count != 5 ||
                profiles.Any(profile => !IsValidProfile(profile)) ||
                profiles.Select(profile => profile.ProfileIndex).Order().Where((index, slot) => index != slot).Any())
                return null;

            return profiles.OrderBy(profile => profile.ProfileIndex).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public async Task SaveAllProfilesAsync(System.Collections.Generic.IEnumerable<GamepadProfile> profiles, string? deviceKey = null)
    {
        string path = GetStorePath(deviceKey);
        string json = JsonSerializer.Serialize(profiles, JsonOptions);
        string tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        await _writeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(ProfilesDirectory);
            await File.WriteAllTextAsync(tempPath, json).ConfigureAwait(false);
            if (ReadStore(tempPath) == null)
                throw new IOException("方案内容无效，已保留上次保存的配置。");
            if (File.Exists(path))
            {
                string backup = ReadStore(path) != null ? path + ".bak" : path + "." + Guid.NewGuid().ToString("N") + ".invalid";
                File.Replace(tempPath, path, backup);
            }
            else File.Move(tempPath, path);
        }
        finally
        {
            _writeLock.Release();
            try { File.Delete(tempPath); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private string GetStorePath(string? deviceKey)
    {
        if (string.IsNullOrWhiteSpace(deviceKey))
            return DefaultStorePath;
        string safe = System.Text.RegularExpressions.Regex.Replace(deviceKey, @"[^a-zA-Z0-9_\-]", "_");
        if (safe.Length > 64) safe = safe[..64];
        return Path.Combine(ProfilesDirectory, $"device_{safe}.json");
    }

    public async Task<string> ExportProfileAsync(GamepadProfile profile, string? customPath = null)
    {
        if (customPath == null) Directory.CreateDirectory(ProfilesDirectory);
        string path = customPath ?? Path.Combine(ProfilesDirectory, $"profile_{profile.ProfileIndex + 1}_{DateTime.Now:yyyyMMdd_HHmmss_fffffff}_{Guid.NewGuid():N}.json");
        string json = JsonSerializer.Serialize(profile, JsonOptions);
        await File.WriteAllTextAsync(path, json);
        return path;
    }

    public async Task<GamepadProfile?> ImportProfileAsync(string filePath)
    {
        try
        {
            string json = await File.ReadAllTextAsync(filePath);
            var profile = JsonSerializer.Deserialize<GamepadProfile>(json, JsonOptions);
            return IsValidProfile(profile) ? profile : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static bool IsValidProfile(GamepadProfile? profile) =>
        profile != null && !string.IsNullOrWhiteSpace(profile.Name) &&
        profile.LeftStick?.CurvePreset != null && profile.RightStick?.CurvePreset != null &&
        profile.LeftTrigger != null && profile.RightTrigger != null && profile.Motors != null &&
        profile.Lighting != null && profile.Motion?.ActivationKey != null && profile.Screen?.ThemeName != null &&
        profile.KeyMappings != null &&
        profile.KeyMappings.All(mapping => mapping?.SourceKey != null && mapping.TargetKey != null && mapping.TargetType != null) &&
        profile.Macros != null &&
        profile.Macros.All(macro => macro?.TriggerKey != null && macro.Steps != null &&
            macro.Steps.All(step => step?.KeyName != null));
}
