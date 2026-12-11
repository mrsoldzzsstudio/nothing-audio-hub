using NothingAudioHub.Core.Models;

namespace NothingAudioHub.Core.Protocol;

/// <summary>
/// BLE GATT protocol constants, ATT MTU packet chunking, and hardware Flat EQ switch
/// state parsing for Nothing Headphone (1) Pro (Bluetooth 6.1 BLE control channel).
/// </summary>
public static class NothingBleProtocol
{
    // Standard Bluetooth SIG GATT UUIDs for Battery & Firmware telemetry
    public static readonly Guid BatteryServiceUuid = new("0000180f-0000-1000-8000-00805f9b34fb");
    public static readonly Guid BatteryLevelCharUuid = new("00002a19-0000-1000-8000-00805f9b34fb");
    public static readonly Guid DeviceInfoServiceUuid = new("0000180a-0000-1000-8000-00805f9b34fb");
    public static readonly Guid FirmwareRevisionCharUuid = new("00002a26-0000-1000-8000-00805f9b34fb");

    // Nothing BT 6.1 BLE Control GATT Service (NT Link over BLE)
    public static readonly Guid ControlServiceUuid = new("aeac4a03-dff5-498f-843a-34487cf133eb");
    public static readonly Guid ControlWriteCharUuid = new("aeac4a04-dff5-498f-843a-34487cf133eb");
    public static readonly Guid ControlNotifyCharUuid = new("aeac4a05-dff5-498f-843a-34487cf133eb");

    // Fallback vendor GATT control UUIDs exposed by LE Audio / BT 6.1 Nothing stacks
    public static readonly Guid AltControlServiceUuid = new("0000fe2c-0000-1000-8000-00805f9b34fb");

    public const int DefaultBleAttPayloadSize = 20;
    public const int NegotiatedBleAttPayloadSize = 244;

    /// <summary>
    /// Splits an encoded Nothing control frame into ATT-MTU-safe BLE write chunks.
    /// </summary>
    public static IReadOnlyList<byte[]> ChunkForBleWrite(ReadOnlySpan<byte> frame, int maxPayloadBytes = DefaultBleAttPayloadSize)
    {
        if (maxPayloadBytes < 1)
            throw new ArgumentOutOfRangeException(nameof(maxPayloadBytes), "BLE chunk size must be >= 1 byte.");

        if (frame.IsEmpty)
            return Array.Empty<byte[]>();

        var chunks = new List<byte[]>((frame.Length + maxPayloadBytes - 1) / maxPayloadBytes);
        int offset = 0;
        while (offset < frame.Length)
        {
            int len = Math.Min(maxPayloadBytes, frame.Length - offset);
            chunks.Add(frame.Slice(offset, len).ToArray());
            offset += len;
        }

        return chunks;
    }

    /// <summary>
    /// Parses physical Flat EQ switch state frames (0x4060 reply / 0xE060 push) on Headphone (1) Pro.
    /// When active (payload[0] == 0x01), the physical earcup slider locks onboard EQ and Transparency mode.
    /// </summary>
    public static bool TryParsePhysicalFlatEqSwitch(NothingFrame frame, out bool isLocked)
    {
        isLocked = false;
        if (frame.CommandId != NothingProtocol.ReplyFlatEqSwitch
            && frame.CommandId != NothingProtocol.PushFlatEqSwitch)
            return false;

        if (frame.Payload.Length < 1)
            return false;

        isLocked = frame.Payload[0] == 0x01;
        return true;
    }

    /// <summary>
    /// Builds a simulated or device-style Flat EQ switch notification frame (useful for verification and unit testing).
    /// </summary>
    public static byte[] BuildFlatEqSwitchNotification(bool locked, byte op = 0x40) =>
        NothingProtocol.EncodeFrame(
            NothingProtocol.ReplyFlatEqSwitch,
            new byte[] { locked ? (byte)0x01 : (byte)0x00 },
            op,
            isPush: false);
}
