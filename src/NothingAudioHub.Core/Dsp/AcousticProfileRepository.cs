using System.Reflection;
using System.Text.Json;
using NothingAudioHub.Core.Models;

namespace NothingAudioHub.Core.Dsp;

/// <summary>
/// Loads the grounded SoundGuys B&amp;K 5128 acoustic profiles database (disk or embedded resource)
/// and persists user-created custom 8-band PEQ presets locally.
/// </summary>
public sealed class AcousticProfileRepository
{
    private const string EmbeddedResourceName = "NothingAudioHub.Core.Data.acoustic_profiles.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public string UserPresetsFilePath { get; }

    public AcousticProfileRepository(string? userPresetsFilePath = null)
    {
        if (!string.IsNullOrWhiteSpace(userPresetsFilePath))
        {
            UserPresetsFilePath = userPresetsFilePath;
        }
        else
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            UserPresetsFilePath = Path.Combine(appData, "MRSOLDZ.STUDIO", "NothingAudioHub", "user_presets.json");
        }
    }

    public AcousticDatabase LoadDatabase(string? explicitJsonPath = null)
    {
        string json;

        if (!string.IsNullOrWhiteSpace(explicitJsonPath) && File.Exists(explicitJsonPath))
        {
            json = File.ReadAllText(explicitJsonPath);
        }
        else
        {
            string localDataPath = Path.Combine(AppContext.BaseDirectory, "data", "acoustic_profiles.json");
            if (File.Exists(localDataPath))
            {
                json = File.ReadAllText(localDataPath);
            }
            else
            {
                using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(EmbeddedResourceName)
                    ?? throw new InvalidOperationException($"Embedded acoustic database '{EmbeddedResourceName}' was not found.");
                using var reader = new StreamReader(stream);
                json = reader.ReadToEnd();
            }
        }

        var db = JsonSerializer.Deserialize<AcousticDatabase>(json, JsonOptions)
            ?? throw new InvalidOperationException("Failed to deserialize acoustic_profiles.json.");

        if (db.Devices.Count != 3)
            throw new InvalidOperationException($"Expected exactly 3 supported flagship Nothing models, found {db.Devices.Count}.");

        return db;
    }

    public List<UserPresetRecord> LoadUserPresets()
    {
        if (!File.Exists(UserPresetsFilePath))
            return new List<UserPresetRecord>();

        try
        {
            string json = File.ReadAllText(UserPresetsFilePath);
            return JsonSerializer.Deserialize<List<UserPresetRecord>>(json, JsonOptions) ?? new List<UserPresetRecord>();
        }
        catch
        {
            return new List<UserPresetRecord>();
        }
    }

    public void SaveUserPreset(UserPresetRecord record)
    {
        var all = LoadUserPresets();
        int idx = all.FindIndex(p => p.Id.Equals(record.Id, StringComparison.OrdinalIgnoreCase)
            || (p.DeviceId.Equals(record.DeviceId, StringComparison.OrdinalIgnoreCase)
                && p.Name.Equals(record.Name, StringComparison.OrdinalIgnoreCase)));

        if (idx >= 0)
            all[idx] = record;
        else
            all.Add(record);

        PersistUserPresets(all);
    }

    public bool DeleteUserPreset(string presetId)
    {
        var all = LoadUserPresets();
        int removed = all.RemoveAll(p => p.Id.Equals(presetId, StringComparison.OrdinalIgnoreCase));
        if (removed > 0)
        {
            PersistUserPresets(all);
            return true;
        }

        return false;
    }

    private void PersistUserPresets(List<UserPresetRecord> presets)
    {
        string? dir = Path.GetDirectoryName(UserPresetsFilePath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        string json = JsonSerializer.Serialize(presets, JsonOptions);
        File.WriteAllText(UserPresetsFilePath, json);
    }
}
