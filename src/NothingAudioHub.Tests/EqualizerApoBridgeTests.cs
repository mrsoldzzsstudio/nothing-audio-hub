using NothingAudioHub.Core.Dsp;
using NothingAudioHub.Core.Models;
using Xunit;

namespace NothingAudioHub.Tests;

public sealed class EqualizerApoBridgeTests : IDisposable
{
    private readonly string _tempDir;
    private readonly AcousticDatabase _db;

    public EqualizerApoBridgeTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nothing_hub_apo_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _db = new AcousticProfileRepository().LoadDatabase();
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void GenerateApoConfigContent_WritesValidPreampAndAllEightFilters()
    {
        var device = _db.Devices.Single(d => d.Id == "headphone-1-pro");
        var preset = device.Presets[0];

        string content = EqualizerApoBridge.GenerateApoConfigContent(device, preset.DisplayTitle, preset.Bands, preset.AcousticDescription);

        Assert.Contains("NOTHING AUDIO HUB v1.1.4", content);
        Assert.Contains("MRSOLDZ.STUDIO", content);
        Assert.Contains("Preamp: -3.0 dB", content);
        Assert.Contains("Filter 1: ON LSC Fc 65 Hz Gain -0.8 dB Q 0.71", content);
        Assert.Contains("Filter 5: ON PK Fc 4000 Hz Gain 3.6 dB Q 4.50", content);
        Assert.Contains("Filter 8: ON HSC Fc 12500 Hz Gain 0.8 dB Q 0.71", content);
    }

    [Fact]
    public void Headphone1_GamePreset_GeneratesExactLscHscFiltersAndPreamp()
    {
        var hp1 = _db.Devices.Single(d => d.Id == "headphone-1");
        Assert.Equal(6, hp1.Presets.Count);
        var game = hp1.Presets[5];

        Assert.Equal("06", game.Code);
        Assert.Equal("GAME", game.Name);
        Assert.Equal(-5.3, game.PreampDb);
        Assert.Equal(-5.3, BiquadCalculator.ComputeRequiredPreampDb(game.Bands));

        string content = EqualizerApoBridge.GenerateApoConfigContent(hp1, game.DisplayTitle, game.Bands, game.AcousticDescription);
        Assert.Contains("NOTHING AUDIO HUB v1.1.4", content);
        Assert.Contains("# Preset: 06 GAME", content);
        Assert.Contains("Preamp: -5.3 dB", content);
        Assert.Contains("Filter 1: ON LSC Fc 85 Hz Gain -5.2 dB Q 0.71", content);
        Assert.Contains("Filter 2: ON PK Fc 240 Hz Gain -0.4 dB Q 1.40", content);
        Assert.Contains("Filter 3: ON PK Fc 450 Hz Gain 1.6 dB Q 1.30", content);
        Assert.Contains("Filter 4: ON PK Fc 1000 Hz Gain -1.2 dB Q 1.40", content);
        Assert.Contains("Filter 5: ON PK Fc 2400 Hz Gain 2.5 dB Q 1.40", content);
        Assert.Contains("Filter 6: ON PK Fc 4200 Hz Gain 4.5 dB Q 1.80", content);
        Assert.Contains("Filter 7: ON PK Fc 7500 Hz Gain -1.6 dB Q 2.20", content);
        Assert.Contains("Filter 8: ON HSC Fc 10500 Hz Gain 4.4 dB Q 0.71", content);
    }

    [Fact]
    public void SyncPreset_And_UninstallBridge_SafelyBackupPatchAndRestore()
    {
        string configPath = Path.Combine(_tempDir, EqualizerApoBridge.MainConfigFileName);
        string originalConfig = "# Existing User APO Config\nPreamp: -2.0 dB\nInclude: my_speakers.txt\n";
        File.WriteAllText(configPath, originalConfig);

        var bridge = new EqualizerApoBridge(_tempDir);
        Assert.True(bridge.IsEqualizerApoInstalled());
        Assert.False(bridge.IsBridgeActive());

        var device = _db.Devices.Single(d => d.Id == "ear-3");
        var preset1 = device.Presets[0];
        var preset2 = device.Presets[2];

        // First sync: writes include file, backs up config.txt, adds Include directive
        var res1 = bridge.SyncPreset(device, preset1.DisplayTitle, preset1.Bands, preset1.AcousticDescription);
        Assert.True(res1.Success);
        Assert.True(res1.BridgeActive);
        Assert.True(File.Exists(bridge.BackupConfigPath));
        Assert.True(File.Exists(bridge.IncludeFilePath));

        string configAfter1 = File.ReadAllText(configPath);
        Assert.Contains("Include: my_speakers.txt", configAfter1);
        Assert.Contains("Include: nothing_audio_hub.txt", configAfter1);

        // Second sync: must remain idempotent (no duplicate Include lines)
        var res2 = bridge.SyncPreset(device, preset2.DisplayTitle, preset2.Bands, preset2.AcousticDescription);
        Assert.True(res2.Success);
        int includeCount = File.ReadAllLines(configPath)
            .Count(l => l.Trim().Equals(EqualizerApoBridge.IncludeDirective, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(1, includeCount);
        Assert.Contains("03 MICRO (3)", File.ReadAllText(bridge.IncludeFilePath));

        // Bypass writes 0.0 dB neutral include
        var bypass = bridge.WriteBypass();
        Assert.True(bypass.Success);
        Assert.Contains("Preamp: 0.0 dB", File.ReadAllText(bridge.IncludeFilePath));

        // Clean uninstall (preserve user lines, remove ours)
        var uninst = bridge.UninstallBridge(restoreBackup: false);
        Assert.True(uninst.Success);
        Assert.False(bridge.IsBridgeActive());
        Assert.False(File.Exists(bridge.IncludeFilePath));

        string cleanedConfig = File.ReadAllText(configPath);
        Assert.Contains("Include: my_speakers.txt", cleanedConfig);
        Assert.DoesNotContain("nothing_audio_hub.txt", cleanedConfig);
    }

    [Fact]
    public void FormatNothingXSpec_And_UserPresetRepository_WorkCleanly()
    {
        var device = _db.Devices.Single(d => d.Id == "headphone-1");
        var preset = device.Presets[0];

        string spec = EqualizerApoBridge.FormatNothingXSpec(device, preset.DisplayTitle, preset.Bands, preset.AcousticDescription);
        Assert.Contains("Nothing X 8-Band Advanced EQ Spec", spec);
        Assert.Contains("Nothing Headphone (1)", spec);
        Assert.Contains("10500 Hz", spec);

        string userPath = Path.Combine(_tempDir, "user_presets.json");
        var repo = new AcousticProfileRepository(userPath);
        var record = new UserPresetRecord
        {
            DeviceId = device.Id,
            Name = "STUDIO TEST",
            Bands = preset.Bands.Select(b => b.Clone()).ToList()
        };

        repo.SaveUserPreset(record);
        var loaded = repo.LoadUserPresets();
        Assert.Single(loaded);
        Assert.Equal("STUDIO TEST", loaded[0].Name);
        Assert.Equal(8, loaded[0].Bands.Count);

        Assert.True(repo.DeleteUserPreset(record.Id));
        Assert.Empty(repo.LoadUserPresets());
    }

    [Fact]
    public void StandaloneApoPresetFiles_All16ExistAndMatchBridgeGenerator()
    {
        // Locate repository root relative to test assembly bin directory
        string? dir = AppContext.BaseDirectory;
        string? presetsDir = null;
        for (int i = 0; i < 8 && dir is not null; i++)
        {
            string candidate = Path.Combine(dir, "presets", "equalizer-apo");
            if (Directory.Exists(candidate))
            {
                presetsDir = candidate;
                break;
            }
            dir = Directory.GetParent(dir)?.FullName;
        }

        Assert.NotNull(presetsDir);
        var txtFiles = Directory.GetFiles(presetsDir!, "*.txt");
        Assert.Equal(16, txtFiles.Length);

        foreach (var device in _db.Devices)
        {
            foreach (var preset in device.Presets)
            {
                string expectedFile = Path.Combine(presetsDir!, $"nothing-{device.Id}_{preset.Code}-{preset.Id}.txt");
                Assert.True(File.Exists(expectedFile), $"Missing standalone APO file: {expectedFile}");

                string actual = File.ReadAllText(expectedFile).Replace("\r\n", "\n");
                string expected = EqualizerApoBridge.GenerateApoConfigContent(
                    device, preset.DisplayTitle, preset.Bands, preset.AcousticDescription)
                    .Replace("\r\n", "\n");

                Assert.Equal(expected, actual);
            }
        }
    }
}
