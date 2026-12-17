using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NothingAudioHub.Core.Models;
using NothingAudioHub.Core.Protocol;

namespace NothingAudioHub.Core.Diagnostics;

/// <summary>
/// Thread-safe file diagnostic logger writing to %LOCALAPPDATA%\NothingAudioHub\log.txt.
/// Records detected device names, transport attempts, Win32/Winsock/GATT error codes,
/// raw protocol reply frames, and tray working-set trims while strictly scrubbing
/// any Bluetooth MAC addresses from all log output.
/// </summary>
public sealed class DiagnosticLogger
{
    private const long MaxLogBytes = 512 * 1024;
    private const int KeepTailBytes = 128 * 1024;

    // Matches colon/hyphen separated 6-byte MACs (e.g., AA:BB:CC:DD:EE:FF or aa-bb-cc-dd-ee-ff)
    private static readonly Regex ColonOrDashMacRegex = new(
        @"(?<![0-9A-Fa-f])(?:[0-9A-Fa-f]{2}[:-]){5}[0-9A-Fa-f]{2}(?![0-9A-Fa-f])",
        RegexOptions.Compiled);

    // Matches dot-separated 3-word MACs (e.g., AABB.CCDD.EEFF)
    private static readonly Regex DotMacRegex = new(
        @"(?<![0-9A-Fa-f])(?:[0-9A-Fa-f]{4}\.){2}[0-9A-Fa-f]{4}(?![0-9A-Fa-f])",
        RegexOptions.Compiled);

    // Matches Windows Bluetooth PnP / BLE interface paths embedding compact 12-hex MACs (e.g., DEV_AABBCCDDEEFF)
    private static readonly Regex CompactBtDevicePathMacRegex = new(
        @"(?i)\b((?:DEV_|BTHENUM\\|BTHLE\\|BTHLEDEVICE\\)[^\\\s#]*?)[0-9A-F]{12}\b",
        RegexOptions.Compiled);

    private readonly object _sync = new();

    public string LogFilePath { get; }

    public DiagnosticLogger(string? logFilePath = null)
    {
        if (!string.IsNullOrWhiteSpace(logFilePath))
        {
            LogFilePath = logFilePath;
        }
        else
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(localAppData))
                localAppData = Path.GetTempPath();
            LogFilePath = Path.Combine(localAppData, "NothingAudioHub", "log.txt");
        }
    }

    public static string SanitizeNoMacAddresses(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        string sanitized = ColonOrDashMacRegex.Replace(text, "[MAC-REDACTED]");
        sanitized = DotMacRegex.Replace(sanitized, "[MAC-REDACTED]");
        sanitized = CompactBtDevicePathMacRegex.Replace(sanitized, "$1[MAC-REDACTED]");
        return sanitized;
    }

    public void EnsureLogFileExists(string versionBanner = "NOTHING AUDIO HUB v1.1.4")
    {
        lock (_sync)
        {
            try
            {
                string? dir = Path.GetDirectoryName(LogFilePath);
                if (!string.IsNullOrWhiteSpace(dir))
                    Directory.CreateDirectory(dir);

                if (!File.Exists(LogFilePath))
                {
                    string header = $"[{FormatTimestamp()}] [INIT] {SanitizeNoMacAddresses(versionBanner)} diagnostic log initialized (MAC addresses excluded).{Environment.NewLine}";
                    File.WriteAllText(LogFilePath, header, Encoding.UTF8);
                }
            }
            catch
            {
                // Diagnostic logging must never crash the desktop app.
            }
        }
    }

    public void LogInfo(string category, string message) =>
        WriteEntry(category, message);

    public void LogDiscovery(
        IReadOnlyList<string> allBluetoothDeviceNames,
        IReadOnlyList<DiscoveredNothingDevice> matchedDevices,
        int? win32ErrorCode = null)
    {
        if (allBluetoothDeviceNames.Count == 0)
        {
            string errPart = win32ErrorCode.HasValue ? $" (Win32 {win32ErrorCode.Value})" : string.Empty;
            WriteEntry("DISCOVERY", $"Paired Bluetooth devices detected: none{errPart}.");
        }
        else
        {
            string names = string.Join(", ", allBluetoothDeviceNames.Select(n => $"\"{n}\""));
            WriteEntry("DISCOVERY", $"Detected Bluetooth device names ({allBluetoothDeviceNames.Count}): {names}");
        }

        if (matchedDevices.Count == 0)
        {
            WriteEntry("DISCOVERY", "Matched supported Nothing models: none.");
        }
        else
        {
            var summary = matchedDevices.Select(d =>
                $"{d.ModelId} (name=\"{d.Name}\", btConnected={d.IsConnected}, usbCAudio={d.IsUsbCAudioActive})");
            WriteEntry("DISCOVERY", $"Matched supported Nothing models ({matchedDevices.Count}): {string.Join("; ", summary)}");
        }
    }

    public void LogTransportAttempt(DeviceModelId modelId, string transport, string detail) =>
        WriteEntry("TRANSPORT", $"model={modelId} transport={transport} — {detail}");

    public void LogError(string category, int? errorCode, string message)
    {
        string codePart = errorCode.HasValue ? $" [code={errorCode.Value} / 0x{unchecked((uint)errorCode.Value):X8}]" : string.Empty;
        WriteEntry(category, $"ERROR{codePart}: {message}");
    }

    public void LogRawReplyFrame(string transport, ReadOnlySpan<byte> rawBytes, string? decodedSummary = null)
    {
        string hex = rawBytes.IsEmpty ? "<empty>" : Convert.ToHexString(rawBytes);
        string suffix = string.IsNullOrWhiteSpace(decodedSummary) ? string.Empty : $" -> {decodedSummary}";
        WriteEntry($"RX:{transport}", $"RAW={hex} ({rawBytes.Length} bytes){suffix}");
    }

    public void LogMemoryTrim(string reason, long workingSetBeforeBytes, long workingSetAfterBytes, long managedBeforeBytes, long managedAfterBytes, bool osTrimSucceeded)
    {
        var inv = CultureInfo.InvariantCulture;
        double wsBeforeMb = workingSetBeforeBytes / (1024.0 * 1024.0);
        double wsAfterMb = workingSetAfterBytes / (1024.0 * 1024.0);
        double wsDeltaMb = wsAfterMb - wsBeforeMb;
        double mgBeforeMb = managedBeforeBytes / (1024.0 * 1024.0);
        double mgAfterMb = managedAfterBytes / (1024.0 * 1024.0);

        WriteEntry(
            "MEMORY",
            string.Create(
                inv,
                $"Tray trim ({reason}): WorkingSet {wsBeforeMb:F2} MB -> {wsAfterMb:F2} MB (delta {wsDeltaMb:+0.00;-0.00;0.00} MB), ManagedHeap {mgBeforeMb:F2} MB -> {mgAfterMb:F2} MB, OsTrim={osTrimSucceeded}"));
    }

    private void WriteEntry(string category, string message)
    {
        string cleanCategory = SanitizeNoMacAddresses(category).Trim();
        string cleanMessage = SanitizeNoMacAddresses(message).Replace("\r", " ").Replace("\n", " ");
        string line = $"[{FormatTimestamp()}] [{cleanCategory}] {cleanMessage}{Environment.NewLine}";

        lock (_sync)
        {
            try
            {
                string? dir = Path.GetDirectoryName(LogFilePath);
                if (!string.IsNullOrWhiteSpace(dir))
                    Directory.CreateDirectory(dir);

                TruncateIfOversizedLocked();
                File.AppendAllText(LogFilePath, line, Encoding.UTF8);
            }
            catch
            {
                // Ignore file lock or disk errors during diagnostic logging.
            }
        }
    }

    private void TruncateIfOversizedLocked()
    {
        if (!File.Exists(LogFilePath))
            return;

        var info = new FileInfo(LogFilePath);
        if (info.Length <= MaxLogBytes)
            return;

        byte[] all = File.ReadAllBytes(LogFilePath);
        int start = Math.Max(0, all.Length - KeepTailBytes);
        int newlineIdx = Array.IndexOf(all, (byte)'\n', start);
        if (newlineIdx >= 0 && newlineIdx + 1 < all.Length)
            start = newlineIdx + 1;

        var header = Encoding.UTF8.GetBytes($"[{FormatTimestamp()}] [INIT] Log trimmed to latest entries.{Environment.NewLine}");
        using var fs = new FileStream(LogFilePath, FileMode.Create, FileAccess.Write, FileShare.Read);
        fs.Write(header);
        fs.Write(all, start, all.Length - start);
    }

    private static string FormatTimestamp() =>
        DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture);
}
