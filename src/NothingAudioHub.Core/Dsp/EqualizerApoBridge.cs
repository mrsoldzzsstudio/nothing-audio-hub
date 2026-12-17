using System.Globalization;
using System.Text;
using NothingAudioHub.Core.Models;

namespace NothingAudioHub.Core.Dsp;

public sealed record ApoSyncResult(
    bool Success,
    bool ApoInstalled,
    bool BridgeActive,
    double ComputedPreampDb,
    string IncludeFilePath,
    string StatusMessage);

/// <summary>
/// Manages system-wide Windows DSP integration via Equalizer APO.
/// Writes a dedicated nothing_audio_hub.txt PEQ include file with clip-free preamp headroom
/// and safely patches config.txt with backup and clean uninstall restoration.
/// </summary>
public sealed class EqualizerApoBridge
{
    public const string DefaultConfigDirectory = @"C:\Program Files\EqualizerAPO\config";
    public const string MainConfigFileName = "config.txt";
    public const string IncludeFileName = "nothing_audio_hub.txt";
    public const string BackupFileName = "config.txt.nothing_hub.bak";
    public const string IncludeDirective = "Include: nothing_audio_hub.txt";

    private const string ManagedComment = "# Managed by NOTHING AUDIO HUB (MRSOLDZ.STUDIO)";

    public string ConfigDirectory { get; }
    public string MainConfigPath => Path.Combine(ConfigDirectory, MainConfigFileName);
    public string IncludeFilePath => Path.Combine(ConfigDirectory, IncludeFileName);
    public string BackupConfigPath => Path.Combine(ConfigDirectory, BackupFileName);

    public EqualizerApoBridge(string? configDirectory = null)
    {
        ConfigDirectory = string.IsNullOrWhiteSpace(configDirectory)
            ? DefaultConfigDirectory
            : configDirectory;
    }

    public bool IsEqualizerApoInstalled() =>
        Directory.Exists(ConfigDirectory) && File.Exists(MainConfigPath);

    public bool IsBridgeIncluded()
    {
        if (!File.Exists(MainConfigPath))
            return false;

        try
        {
            var lines = File.ReadAllLines(MainConfigPath);
            return lines.Any(IsOurIncludeLine);
        }
        catch
        {
            return false;
        }
    }

    public bool IsBridgeActive() =>
        IsBridgeIncluded() && File.Exists(IncludeFilePath);

    /// <summary>
    /// Generates a complete, valid Equalizer APO Parametric EQ configuration file with
    /// exact calculated Preamp headroom (zero digital clipping).
    /// </summary>
    public static string GenerateApoConfigContent(
        DeviceProfile device,
        string presetName,
        IReadOnlyList<PeqBand> bands,
        string? acousticDescription = null,
        double? preampOverrideDb = null)
    {
        var inv = CultureInfo.InvariantCulture;
        double preampDb = preampOverrideDb ?? BiquadCalculator.ComputeRequiredPreampDb(bands);
        if (preampDb > 0.0)
            preampDb = 0.0;

        var sb = new StringBuilder();
        sb.AppendLine("# =====================================================================");
        sb.AppendLine("# NOTHING AUDIO HUB v1.1.4 — Equalizer APO Parametric EQ Profile");
        sb.AppendLine("# Author: MRSOLDZ.STUDIO (Independent Community Project)");
        sb.AppendLine($"# Device: {device.Name} ({device.FormFactor} | {device.DriverSpec})");
        sb.AppendLine($"# Preset: {presetName}");
        if (!string.IsNullOrWhiteSpace(acousticDescription))
        {
            sb.AppendLine($"# Acoustic Target: {acousticDescription}");
        }
        sb.AppendLine($"# Baseline: SoundGuys B&K 5128 Lab Measurement (Score {device.SoundGuysScore.ToString("0.0", inv)}/10)");
        sb.AppendLine("# =====================================================================");
        sb.AppendLine($"Preamp: {preampDb.ToString("0.0", inv)} dB");

        for (int i = 0; i < bands.Count; i++)
        {
            var b = bands[i];
            string apoType = ToEqualizerApoFilterType(b.FilterType);
            string fcStr = b.FrequencyHz >= 100.0 && Math.Abs(b.FrequencyHz - Math.Round(b.FrequencyHz)) < 1e-6
                ? Math.Round(b.FrequencyHz).ToString("0", inv)
                : b.FrequencyHz.ToString("0.#", inv);
            string gainStr = b.GainDb.ToString("0.0", inv);
            string qStr = b.Q.ToString("0.00", inv);

            sb.AppendLine($"Filter {i + 1}: ON {apoType} Fc {fcStr} Hz Gain {gainStr} dB Q {qStr}");
        }

        return sb.ToString();
    }

    /// <summary>
    /// Formats an exact copy-ready 8-band specification for Nothing X mobile Advanced EQ.
    /// </summary>
    public static string FormatNothingXSpec(
        DeviceProfile device,
        string presetName,
        IReadOnlyList<PeqBand> bands,
        string? acousticDescription = null)
    {
        var inv = CultureInfo.InvariantCulture;
        double preampDb = BiquadCalculator.ComputeRequiredPreampDb(bands);

        var sb = new StringBuilder();
        sb.AppendLine($"NOTHING AUDIO HUB v1.1.4 — Nothing X 8-Band Advanced EQ Spec");
        sb.AppendLine($"Device : {device.Name}");
        sb.AppendLine($"Preset : {presetName}");
        if (!string.IsNullOrWhiteSpace(acousticDescription))
            sb.AppendLine($"Notes  : {acousticDescription}");
        sb.AppendLine($"Preamp : {preampDb.ToString("0.0", inv)} dB (recommended headroom)");
        sb.AppendLine(new string('-', 58));
        sb.AppendLine("BAND | TYPE |   FREQ (Hz) |  GAIN (dB) |     Q FACTOR");
        sb.AppendLine(new string('-', 58));

        for (int i = 0; i < bands.Count; i++)
        {
            var b = bands[i];
            string typeLabel = b.FilterType switch
            {
                PeqFilterType.PK => "PK  ",
                PeqFilterType.LS => "LS  ",
                PeqFilterType.HS => "HS  ",
                _ => "PK  "
            };
            string gainFormatted = (b.GainDb >= 0 ? "+" : "") + b.GainDb.ToString("0.0", inv);
            sb.AppendLine($"  {i + 1,2} | {typeLabel} | {b.FrequencyHz,8:0.#} Hz | {gainFormatted,7} dB | {b.Q,8:0.00}");
        }

        sb.AppendLine(new string('-', 58));
        sb.AppendLine("Tip: In Nothing X -> Equalizer -> Advanced, enter each band's Frequency, Gain, and Q.");
        sb.AppendLine("MRSOLDZ.STUDIO — SoundGuys B&K 5128 Lab Calibrated.");
        return sb.ToString();
    }

    /// <summary>
    /// Writes nothing_audio_hub.txt and idempotently adds Include: nothing_audio_hub.txt to config.txt
    /// (creating a one-time backup of the original config.txt first).
    /// </summary>
    public ApoSyncResult SyncPreset(
        DeviceProfile device,
        string presetName,
        IReadOnlyList<PeqBand> bands,
        string? acousticDescription = null)
    {
        double preampDb = BiquadCalculator.ComputeRequiredPreampDb(bands);

        if (!IsEqualizerApoInstalled())
        {
            return new ApoSyncResult(
                Success: false,
                ApoInstalled: false,
                BridgeActive: false,
                ComputedPreampDb: preampDb,
                IncludeFilePath: IncludeFilePath,
                StatusMessage: "Equalizer APO not detected in C:\\Program Files\\EqualizerAPO\\config\\.");
        }

        try
        {
            string content = GenerateApoConfigContent(device, presetName, bands, acousticDescription, preampDb);
            WriteAtomicText(IncludeFilePath, content);
            EnsureIncludeInMainConfig();

            return new ApoSyncResult(
                Success: true,
                ApoInstalled: true,
                BridgeActive: true,
                ComputedPreampDb: preampDb,
                IncludeFilePath: IncludeFilePath,
                StatusMessage: $"APO synced: {presetName} (Preamp {preampDb.ToString("0.0", CultureInfo.InvariantCulture)} dB)");
        }
        catch (UnauthorizedAccessException)
        {
            return new ApoSyncResult(
                Success: false,
                ApoInstalled: true,
                BridgeActive: IsBridgeActive(),
                ComputedPreampDb: preampDb,
                IncludeFilePath: IncludeFilePath,
                StatusMessage: "Permission denied writing to Equalizer APO config. Run scripts/install_apo_bridge.ps1 as Administrator once.");
        }
        catch (Exception ex)
        {
            return new ApoSyncResult(
                Success: false,
                ApoInstalled: true,
                BridgeActive: IsBridgeActive(),
                ComputedPreampDb: preampDb,
                IncludeFilePath: IncludeFilePath,
                StatusMessage: $"APO sync failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Writes a neutral bypass (0.0 dB) include file without removing the bridge hook.
    /// </summary>
    public ApoSyncResult WriteBypass()
    {
        if (!IsEqualizerApoInstalled())
        {
            return new ApoSyncResult(false, false, false, 0.0, IncludeFilePath, "Equalizer APO not installed.");
        }

        try
        {
            var bypass = "# NOTHING AUDIO HUB — DSP Bypassed (Flat 0.0 dB)\nPreamp: 0.0 dB\n";
            WriteAtomicText(IncludeFilePath, bypass);
            return new ApoSyncResult(true, true, IsBridgeIncluded(), 0.0, IncludeFilePath, "APO DSP bypassed (0.0 dB flat).");
        }
        catch (Exception ex)
        {
            return new ApoSyncResult(false, true, IsBridgeActive(), 0.0, IncludeFilePath, $"Bypass failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Safely removes Include: nothing_audio_hub.txt from config.txt and deletes nothing_audio_hub.txt.
    /// Optionally restores config.txt.nothing_hub.bak if restoreBackup is true and backup exists.
    /// </summary>
    public ApoSyncResult UninstallBridge(bool restoreBackup = false)
    {
        if (!Directory.Exists(ConfigDirectory))
        {
            return new ApoSyncResult(true, false, false, 0.0, IncludeFilePath, "Equalizer APO directory not found; nothing to clean.");
        }

        try
        {
            if (restoreBackup && File.Exists(BackupConfigPath))
            {
                File.Copy(BackupConfigPath, MainConfigPath, overwrite: true);
                File.Delete(BackupConfigPath);
            }
            else if (File.Exists(MainConfigPath))
            {
                var lines = File.ReadAllLines(MainConfigPath);
                var cleaned = lines
                    .Where(line => !IsOurIncludeLine(line) && !line.Trim().Equals(ManagedComment, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                while (cleaned.Count > 0 && string.IsNullOrWhiteSpace(cleaned[^1]))
                    cleaned.RemoveAt(cleaned.Count - 1);

                string updated = cleaned.Count > 0
                    ? string.Join(Environment.NewLine, cleaned) + Environment.NewLine
                    : string.Empty;

                WriteAtomicText(MainConfigPath, updated);
            }

            if (File.Exists(IncludeFilePath))
            {
                File.Delete(IncludeFilePath);
            }

            return new ApoSyncResult(true, File.Exists(MainConfigPath), false, 0.0, IncludeFilePath, "Equalizer APO bridge cleanly removed.");
        }
        catch (Exception ex)
        {
            return new ApoSyncResult(false, File.Exists(MainConfigPath), IsBridgeActive(), 0.0, IncludeFilePath, $"Uninstall failed: {ex.Message}");
        }
    }

    private void EnsureIncludeInMainConfig()
    {
        if (!File.Exists(MainConfigPath))
            throw new FileNotFoundException("Equalizer APO config.txt not found.", MainConfigPath);

        var lines = File.ReadAllLines(MainConfigPath);
        if (lines.Any(IsOurIncludeLine))
            return;

        if (!File.Exists(BackupConfigPath))
        {
            File.Copy(MainConfigPath, BackupConfigPath, overwrite: false);
        }

        var updated = new List<string>(lines);
        if (updated.Count > 0 && !string.IsNullOrWhiteSpace(updated[^1]))
        {
            updated.Add(string.Empty);
        }
        updated.Add(ManagedComment);
        updated.Add(IncludeDirective);

        WriteAtomicText(MainConfigPath, string.Join(Environment.NewLine, updated) + Environment.NewLine);
    }

    private static bool IsOurIncludeLine(string line)
    {
        string trimmed = line.Trim();
        return trimmed.Equals(IncludeDirective, StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("Include:", StringComparison.OrdinalIgnoreCase)
               && trimmed.EndsWith(IncludeFileName, StringComparison.OrdinalIgnoreCase);
    }

    public static string ToEqualizerApoFilterType(PeqFilterType filterType) => filterType switch
    {
        PeqFilterType.PK => "PK",
        PeqFilterType.LS => "LSC",
        PeqFilterType.HS => "HSC",
        _ => "PK"
    };

    private static void WriteAtomicText(string path, string content)
    {
        string tempPath = path + ".tmp";
        File.WriteAllText(tempPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(tempPath, path, overwrite: true);
    }
}
