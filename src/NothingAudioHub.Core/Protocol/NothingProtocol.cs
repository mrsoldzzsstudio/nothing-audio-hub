using System.Text;
using NothingAudioHub.Core.Models;

namespace NothingAudioHub.Core.Protocol;

public sealed record NothingFrame(
    byte HeaderType,
    ushort CommandId,
    byte OperationId,
    byte[] Payload,
    bool IsPushNotification,
    byte[]? RawBytes = null);

/// <summary>
/// Clean-room implementation of the community-documented Nothing RFCOMM / ear-web
/// binary framing protocol (header 55 60 01, little-endian command &amp; length,
/// sequence byte, payload, and CRC-16/MODBUS checksum).
/// </summary>
public static class NothingProtocol
{
    public static readonly Guid NothingSppServiceUuid = new("aeac4a03-dff5-498f-843a-34487cf133eb");
    public static readonly Guid FastPairServiceUuid = new("df21fe2c-2515-4fdb-8886-f12c4d67927c");
    public const int FallbackRfcommChannel = 15;

    public const byte MagicByte = 0x55;
    public const byte HeaderTypeStandard = 0x60;
    public const byte HeaderTypePush = 0x00;
    public const byte ProtocolVersion = 0x01;
    public const int HeaderLength = 8;
    public const int CrcLength = 2;
    public const int MinFrameLength = HeaderLength + CrcLength;

    // Request command IDs (little-endian wire values)
    public const ushort CmdReadDeviceInfo = 0xC006;
    public const ushort CmdReadBattery = 0xC007;
    public const ushort CmdReadInEar = 0xC00E;
    public const ushort CmdReadAnc = 0xC01E;
    public const ushort CmdReadEqSlot = 0xC01F;
    public const ushort CmdReadLowLatency = 0xC041;
    public const ushort CmdReadFirmware = 0xC042;
    public const ushort CmdReadFlatEqSwitch = 0xC060;

    // Write / Set command IDs (little-endian wire values)
    public const ushort CmdSetInEar = 0xF004;
    public const ushort CmdSetAnc = 0xF00F;
    public const ushort CmdSetEqSlot = 0xF01F;
    public const ushort CmdSetLowLatency = 0xF040;

    // Reply command IDs (device -> host)
    public const ushort ReplyDeviceInfo = 0x4006;
    public const ushort ReplyBattery = 0x4007;
    public const ushort ReplyInEar = 0x400E;
    public const ushort ReplyAnc = 0x401E;
    public const ushort ReplyEqSlot = 0x401F;
    public const ushort ReplyLowLatency = 0x4041;
    public const ushort ReplyFirmware = 0x4042;
    public const ushort ReplyFlatEqSwitch = 0x4060;

    // Unsolicited push notification command IDs (device -> host, header 55 00 01)
    public const ushort PushAnc = 0xE003;
    public const ushort PushBattery = 0xE007;
    public const ushort PushFlatEqSwitch = 0xE060;

    // ANC wire mode bytes
    public const byte AncWireHigh = 0x01;
    public const byte AncWireMid = 0x02;
    public const byte AncWireLow = 0x03;
    public const byte AncWireAdaptive = 0x04;
    public const byte AncWireOff = 0x05;
    public const byte AncWireTransparency = 0x07;

    /// <summary>
    /// Computes CRC-16/MODBUS (init 0xFFFF, reflected polynomial 0xA001).
    /// </summary>
    public static ushort ComputeCrc16Modbus(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xFFFF;
        for (int i = 0; i < data.Length; i++)
        {
            crc ^= data[i];
            for (int bit = 0; bit < 8; bit++)
            {
                if ((crc & 0x0001) != 0)
                    crc = (ushort)((crc >> 1) ^ 0xA001);
                else
                    crc >>= 1;
            }
        }
        return crc;
    }

    /// <summary>
    /// Encodes a command frame: [55, type, 01, cmdLo, cmdHi, lenLo, lenHi, op, ...payload, crcLo, crcHi].
    /// </summary>
    public static byte[] EncodeFrame(ushort commandId, ReadOnlySpan<byte> payload, byte operationId = 0x01, bool isPush = false)
    {
        int totalLength = HeaderLength + payload.Length + CrcLength;
        var frame = new byte[totalLength];

        frame[0] = MagicByte;
        frame[1] = isPush ? HeaderTypePush : HeaderTypeStandard;
        frame[2] = ProtocolVersion;
        frame[3] = (byte)(commandId & 0xFF);
        frame[4] = (byte)((commandId >> 8) & 0xFF);
        frame[5] = (byte)(payload.Length & 0xFF);
        frame[6] = (byte)((payload.Length >> 8) & 0xFF);
        frame[7] = operationId;

        if (!payload.IsEmpty)
        {
            payload.CopyTo(frame.AsSpan(HeaderLength));
        }

        ushort crc = ComputeCrc16Modbus(frame.AsSpan(0, HeaderLength + payload.Length));
        frame[HeaderLength + payload.Length] = (byte)(crc & 0xFF);
        frame[HeaderLength + payload.Length + 1] = (byte)((crc >> 8) & 0xFF);

        return frame;
    }

    /// <summary>
    /// Validates and decodes a single complete Nothing wire frame.
    /// </summary>
    public static bool TryDecodeFrame(ReadOnlySpan<byte> buffer, out NothingFrame? frame, out int bytesConsumed)
    {
        frame = null;
        bytesConsumed = 0;

        if (buffer.Length < MinFrameLength)
            return false;

        int start = buffer.IndexOf(MagicByte);
        if (start < 0)
        {
            bytesConsumed = buffer.Length;
            return false;
        }

        if (start > 0)
        {
            bytesConsumed = start;
            return false;
        }

        byte headerType = buffer[1];
        byte version = buffer[2];
        if ((headerType != HeaderTypeStandard && headerType != HeaderTypePush) || version != ProtocolVersion)
        {
            bytesConsumed = 1;
            return false;
        }

        ushort commandId = (ushort)(buffer[3] | (buffer[4] << 8));
        int payloadLen = buffer[5] | (buffer[6] << 8);
        if (payloadLen > 1024)
        {
            bytesConsumed = 1;
            return false;
        }

        int fullFrameLen = HeaderLength + payloadLen + CrcLength;
        if (buffer.Length < fullFrameLen)
        {
            // Wait for remaining bytes
            bytesConsumed = 0;
            return false;
        }

        ushort expectedCrc = (ushort)(buffer[HeaderLength + payloadLen] | (buffer[HeaderLength + payloadLen + 1] << 8));
        ushort actualCrc = ComputeCrc16Modbus(buffer.Slice(0, HeaderLength + payloadLen));

        // Some unsolicited 55 00 01 push frames omit CRC validation on older firmwares; require valid CRC on standard 55 60 01 frames.
        bool isPush = headerType == HeaderTypePush;
        if (!isPush && actualCrc != expectedCrc)
        {
            bytesConsumed = 1;
            return false;
        }

        byte opId = buffer[7];
        var payload = payloadLen > 0
            ? buffer.Slice(HeaderLength, payloadLen).ToArray()
            : Array.Empty<byte>();
        var rawBytes = buffer.Slice(0, fullFrameLen).ToArray();

        frame = new NothingFrame(headerType, commandId, opId, payload, isPush, rawBytes);
        bytesConsumed = fullFrameLen;
        return true;
    }

    // ---- Command Builders ----

    public static byte[] BuildReadBatteryFrame(byte op = 0x01) =>
        EncodeFrame(CmdReadBattery, ReadOnlySpan<byte>.Empty, op);

    public static byte[] BuildReadFirmwareFrame(byte op = 0x03) =>
        EncodeFrame(CmdReadFirmware, ReadOnlySpan<byte>.Empty, op);

    public static byte[] BuildReadDeviceInfoFrame(byte op = 0x05) =>
        EncodeFrame(CmdReadDeviceInfo, ReadOnlySpan<byte>.Empty, op);

    public static byte[] BuildReadAncFrame(byte op = 0x0C) =>
        EncodeFrame(CmdReadAnc, new byte[] { 0x03 }, op);

    public static byte[] BuildSetAncFrame(NoiseControlMode mode, AncLevel level, byte op = 0x10)
    {
        byte modeByte = EncodeAncModeByte(mode, level);
        return EncodeFrame(CmdSetAnc, new byte[] { 0x01, modeByte, 0x00 }, op);
    }

    public static byte[] BuildReadInEarFrame(byte op = 0x20) =>
        EncodeFrame(CmdReadInEar, ReadOnlySpan<byte>.Empty, op);

    public static byte[] BuildSetInEarFrame(bool enabled, byte op = 0x25) =>
        EncodeFrame(CmdSetInEar, new byte[] { 0x01, 0x01, enabled ? (byte)0x01 : (byte)0x00 }, op);

    public static byte[] BuildReadLowLatencyFrame(byte op = 0x26) =>
        EncodeFrame(CmdReadLowLatency, ReadOnlySpan<byte>.Empty, op);

    public static byte[] BuildSetLowLatencyFrame(bool enabled, byte op = 0x27) =>
        EncodeFrame(CmdSetLowLatency, new byte[] { enabled ? (byte)0x01 : (byte)0x02, 0x00 }, op);

    public static byte[] BuildReadEqSlotFrame(byte op = 0x30) =>
        EncodeFrame(CmdReadEqSlot, ReadOnlySpan<byte>.Empty, op);

    public static byte[] BuildSetEqSlotFrame(OnboardEqSlot slot, byte op = 0x31) =>
        EncodeFrame(CmdSetEqSlot, new byte[] { (byte)slot, 0x00 }, op);

    public static byte[] BuildReadFlatEqSwitchFrame(byte op = 0x40) =>
        EncodeFrame(CmdReadFlatEqSwitch, ReadOnlySpan<byte>.Empty, op);

    // ---- Mode Mappers & Response Parsers ----

    public static byte EncodeAncModeByte(NoiseControlMode mode, AncLevel level) => mode switch
    {
        NoiseControlMode.Transparency => AncWireTransparency,
        NoiseControlMode.Off => AncWireOff,
        NoiseControlMode.Anc => level switch
        {
            AncLevel.High => AncWireHigh,
            AncLevel.Mid => AncWireMid,
            AncLevel.Low => AncWireLow,
            AncLevel.Adaptive => AncWireAdaptive,
            _ => AncWireHigh
        },
        _ => AncWireOff
    };

    public static bool TryDecodeAncModeByte(byte wireByte, out NoiseControlMode mode, out AncLevel level)
    {
        switch (wireByte)
        {
            case AncWireHigh:
                mode = NoiseControlMode.Anc;
                level = AncLevel.High;
                return true;
            case AncWireMid:
                mode = NoiseControlMode.Anc;
                level = AncLevel.Mid;
                return true;
            case AncWireLow:
                mode = NoiseControlMode.Anc;
                level = AncLevel.Low;
                return true;
            case AncWireAdaptive:
                mode = NoiseControlMode.Anc;
                level = AncLevel.Adaptive;
                return true;
            case AncWireOff:
                mode = NoiseControlMode.Off;
                level = AncLevel.High;
                return true;
            case AncWireTransparency:
                mode = NoiseControlMode.Transparency;
                level = AncLevel.High;
                return true;
            default:
                mode = NoiseControlMode.Off;
                level = AncLevel.High;
                return false;
        }
    }

    public static bool TryParseAnc(NothingFrame frame, out NoiseControlMode mode, out AncLevel level)
    {
        mode = NoiseControlMode.Off;
        level = AncLevel.High;

        if (frame.CommandId != ReplyAnc && frame.CommandId != PushAnc)
            return false;

        if (frame.Payload.Length >= 2)
        {
            return TryDecodeAncModeByte(frame.Payload[1], out mode, out level);
        }

        if (frame.Payload.Length == 1)
        {
            return TryDecodeAncModeByte(frame.Payload[0], out mode, out level);
        }

        return false;
    }

    public static bool TryParseFirmware(NothingFrame frame, out string firmwareVersion)
    {
        firmwareVersion = string.Empty;
        if (frame.CommandId != ReplyFirmware || frame.Payload.Length == 0)
            return false;

        firmwareVersion = Encoding.ASCII.GetString(frame.Payload).Trim('\0', ' ', '\r', '\n');
        return !string.IsNullOrEmpty(firmwareVersion);
    }

    /// <summary>
    /// Convenience alias for decoding battery reply (0x4007) and push (0xE007) frames.
    /// </summary>
    public static bool ParseBatteryResponse(NothingFrame frame, bool hasSeparateBuds, out BatteryStatus status) =>
        TryParseBattery(frame, hasSeparateBuds, out status);

    /// <summary>
    /// Decodes battery telemetry packets (0x4007 reply / 0xE007 push).
    /// Supports standard multi-unit layout [count, id0, val0, id1, val1, ...] where:
    /// - Over-ear single-battery units (Headphone (1) / Pro) report ID 0x01, 0x04, 0x05, or first valid 0-100 value.
    /// - In-ear multi-unit buds (Ear (3)) report 0x02 = left, 0x03 = right, 0x04 = case.
    /// - Compact 1-byte [val] or 2-byte [id, val] single-battery responses are also decoded.
    /// Bit 7 (0x80) indicates charging; bits 0..6 (0x7F) hold battery percentage (0-100; 0x7F = absent).
    /// </summary>
    public static bool TryParseBattery(NothingFrame frame, bool hasSeparateBuds, out BatteryStatus status)
    {
        status = new BatteryStatus { HasSeparateBuds = hasSeparateBuds };

        if (frame.CommandId != ReplyBattery && frame.CommandId != PushBattery)
            return false;

        var p = frame.Payload;
        if (p.Length == 0)
            return false;

        // Compact 1-byte over-ear payload: [rawLevel]
        if (!hasSeparateBuds && p.Length == 1)
        {
            int level = p[0] & 0x7F;
            if (level <= 100)
            {
                status.SinglePercent = level;
                status.IsCharging = (p[0] & 0x80) != 0;
                status.HasSeparateBuds = false;
                return true;
            }
            return false;
        }

        // Compact 2-byte over-ear payload: [unitId, rawLevel]
        if (!hasSeparateBuds && p.Length == 2)
        {
            int level = p[1] & 0x7F;
            if (level <= 100)
            {
                status.SinglePercent = level;
                status.IsCharging = (p[1] & 0x80) != 0;
                status.HasSeparateBuds = false;
                return true;
            }
            return false;
        }

        int count = p[0];
        bool hasCountedPairs = count > 0 && p.Length >= 1 + count * 2;
        bool anyValid = false;
        int? firstValidFallback = null;
        bool firstFallbackCharging = false;

        if (hasCountedPairs)
        {
            for (int i = 0; i < count; i++)
            {
                byte unitId = p[1 + i * 2];
                byte rawVal = p[2 + i * 2];
                bool charging = (rawVal & 0x80) != 0;
                int level = rawVal & 0x7F;
                if (level > 100) continue;

                if (!firstValidFallback.HasValue)
                {
                    firstValidFallback = level;
                    firstFallbackCharging = charging;
                }

                if (!hasSeparateBuds)
                {
                    // Over-ear Headphone (1) / Headphone (1) Pro report single battery under 0x01, 0x04, or 0x05
                    if (unitId is 0x01 or 0x04 or 0x05)
                    {
                        status.SinglePercent = level;
                        if (charging) status.IsCharging = true;
                        status.HasSeparateBuds = false;
                        anyValid = true;
                    }
                    continue;
                }

                anyValid = true;
                if (charging) status.IsCharging = true;

                switch (unitId)
                {
                    case 0x01:
                        status.SinglePercent = level;
                        status.HasSeparateBuds = false;
                        break;
                    case 0x02:
                        status.LeftPercent = level;
                        status.HasSeparateBuds = true;
                        break;
                    case 0x03:
                        status.RightPercent = level;
                        status.HasSeparateBuds = true;
                        break;
                    case 0x04:
                        status.CasePercent = level;
                        status.HasSeparateBuds = true;
                        break;
                }
            }
        }

        // Over-ear fallback: accept first valid 0-100 level in counted pairs or arbitrary raw scan
        if (!hasSeparateBuds && !anyValid)
        {
            if (firstValidFallback.HasValue)
            {
                status.SinglePercent = firstValidFallback.Value;
                status.IsCharging = firstFallbackCharging;
                status.HasSeparateBuds = false;
                return true;
            }

            // Last-resort scan for pair-aligned valid battery byte (skipping index 0 header/count)
            for (int i = 1; i < p.Length; i++)
            {
                int level = p[i] & 0x7F;
                if (level is >= 1 and <= 100)
                {
                    status.SinglePercent = level;
                    status.IsCharging = (p[i] & 0x80) != 0;
                    status.HasSeparateBuds = false;
                    return true;
                }
            }
        }

        return anyValid;
    }

    public static bool TryParseLowLatency(NothingFrame frame, out bool enabled)
    {
        enabled = false;
        if (frame.CommandId != ReplyLowLatency || frame.Payload.Length < 1)
            return false;

        enabled = frame.Payload[0] == 0x01;
        return true;
    }

    public static bool TryParseInEar(NothingFrame frame, out bool enabled)
    {
        enabled = false;
        if (frame.CommandId != ReplyInEar || frame.Payload.Length < 1)
            return false;

        enabled = frame.Payload.Length >= 3 ? frame.Payload[2] == 0x01 : frame.Payload[0] == 0x01;
        return true;
    }

    public static bool TryParseEqSlot(NothingFrame frame, out OnboardEqSlot slot)
    {
        slot = OnboardEqSlot.Balanced;
        if (frame.CommandId != ReplyEqSlot || frame.Payload.Length < 1)
            return false;

        byte raw = frame.Payload[0];
        if (Enum.IsDefined(typeof(OnboardEqSlot), raw))
        {
            slot = (OnboardEqSlot)raw;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Builds the ordered initial handshake probe frames used to verify a live device responds
    /// before marking the session connected. Includes Flat EQ switch read (0xC060) for Headphone (1) Pro.
    /// </summary>
    public static IReadOnlyList<byte[]> BuildHandshakeProbeFrames(DeviceModelId modelId, Func<byte> nextOp)
    {
        var frames = new List<byte[]>(4)
        {
            BuildReadBatteryFrame(nextOp()),
            BuildReadFirmwareFrame(nextOp()),
            BuildReadAncFrame(nextOp())
        };

        if (modelId == DeviceModelId.Headphone1Pro)
        {
            frames.Add(BuildReadFlatEqSwitchFrame(nextOp()));
        }

        return frames;
    }

    /// <summary>
    /// Applies a decoded Nothing protocol reply or push frame to <paramref name="state"/>
    /// across both RFCOMM and BLE transports, including Headphone (1) Pro Flat EQ switch updates.
    /// </summary>
    public static bool ApplyFrameToState(LiveDeviceState state, NothingFrame frame, out string? summary)
    {
        summary = null;

        if (NothingBleProtocol.TryParsePhysicalFlatEqSwitch(frame, out bool flatLocked))
        {
            state.PhysicalFlatEqSwitchLocked = flatLocked;
            if (flatLocked && state.NoiseControl == NoiseControlMode.Transparency)
            {
                state.NoiseControl = NoiseControlMode.Off;
            }
            summary = $"FlatEqSwitchLocked={flatLocked}";
            return true;
        }

        if (ParseBatteryResponse(frame, state.ModelId == DeviceModelId.Ear3, out var battery))
        {
            state.Battery = battery;
            summary = $"Battery={battery.FormatDetail()}";
            return true;
        }

        if (TryParseFirmware(frame, out var fw))
        {
            state.FirmwareVersion = fw;
            summary = $"Firmware={fw}";
            return true;
        }

        if (TryParseAnc(frame, out var mode, out var level))
        {
            state.NoiseControl = mode;
            if (mode == NoiseControlMode.Anc)
                state.AncStrength = level;
            summary = mode == NoiseControlMode.Anc ? $"ANC={level}" : $"NoiseControl={mode}";
            return true;
        }

        if (TryParseLowLatency(frame, out var ll))
        {
            state.LowLatencyEnabled = ll;
            summary = $"LowLatency={ll}";
            return true;
        }

        if (TryParseInEar(frame, out var inEar))
        {
            state.InEarDetectionEnabled = inEar;
            summary = $"InEarDetection={inEar}";
            return true;
        }

        if (TryParseEqSlot(frame, out var eqSlot))
        {
            state.OnboardEq = eqSlot;
            summary = $"OnboardEq={eqSlot}";
            return true;
        }

        summary = $"UnhandledCmd=0x{frame.CommandId:X4} (len={frame.Payload.Length}, push={frame.IsPushNotification})";
        return false;
    }
}

/// <summary>
/// Stateful byte-stream accumulator that extracts validated NothingFrames from fragmented
/// RFCOMM or BLE GATT read buffers.
/// </summary>
public sealed class NothingFrameStreamParser
{
    private readonly List<byte> _buffer = new(256);

    public IReadOnlyList<NothingFrame> Feed(ReadOnlySpan<byte> chunk)
    {
        for (int i = 0; i < chunk.Length; i++)
            _buffer.Add(chunk[i]);

        var results = new List<NothingFrame>();

        while (_buffer.Count >= NothingProtocol.MinFrameLength)
        {
            var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_buffer);
            bool ok = NothingProtocol.TryDecodeFrame(span, out var frame, out int consumed);
            if (ok && frame is not null)
            {
                results.Add(frame);
                _buffer.RemoveRange(0, consumed);
            }
            else if (consumed > 0)
            {
                _buffer.RemoveRange(0, consumed);
            }
            else
            {
                break;
            }
        }

        if (_buffer.Count > 4096)
        {
            _buffer.Clear();
        }

        return results;
    }

    public void Reset() => _buffer.Clear();
}
