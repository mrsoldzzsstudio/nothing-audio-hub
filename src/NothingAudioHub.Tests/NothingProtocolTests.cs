using NothingAudioHub.Core.Models;
using NothingAudioHub.Core.Protocol;
using Xunit;

namespace NothingAudioHub.Tests;

public sealed class NothingProtocolTests
{
    [Theory]
    [InlineData("5560010FF00300CB010700C5AF")] // ANC Transparency
    [InlineData("5560010FF00300CD010500C447")] // ANC Off
    [InlineData("55600104F0030025010100B294")] // In-Ear Detection Off
    [InlineData("55600104F00300260101017310")] // In-Ear Detection On
    [InlineData("55600140F00200280200A704")]   // Low Latency Off
    [InlineData("55600140F0020027010097F7")]   // Low Latency On
    [InlineData("55600142C0000003E0D1")]       // Read Firmware Request
    [InlineData("55600106C000000590DC")]       // Read Device Info Request
    [InlineData("5560011EC001000C039819")]     // Read ANC Request
    [InlineData("5560011E4006000C010700020400107A")] // Read ANC Reply (Transparency)
    public void GoldenHardwarePackets_PassCrcAndDecode(string hex)
    {
        byte[] raw = Convert.FromHexString(hex);
        bool ok = NothingProtocol.TryDecodeFrame(raw, out var frame, out int consumed);

        Assert.True(ok);
        Assert.NotNull(frame);
        Assert.Equal(raw.Length, consumed);
    }

    [Fact]
    public void CommandBuilders_MatchExactGoldenBytes()
    {
        Assert.Equal(
            Convert.FromHexString("5560010FF00300CB010700C5AF"),
            NothingProtocol.BuildSetAncFrame(NoiseControlMode.Transparency, AncLevel.High, op: 0xCB));

        Assert.Equal(
            Convert.FromHexString("5560010FF00300CD010500C447"),
            NothingProtocol.BuildSetAncFrame(NoiseControlMode.Off, AncLevel.High, op: 0xCD));

        Assert.Equal(
            Convert.FromHexString("55600104F00300260101017310"),
            NothingProtocol.BuildSetInEarFrame(enabled: true, op: 0x26));

        Assert.Equal(
            Convert.FromHexString("55600140F0020027010097F7"),
            NothingProtocol.BuildSetLowLatencyFrame(enabled: true, op: 0x27));

        Assert.Equal(
            Convert.FromHexString("55600142C0000003E0D1"),
            NothingProtocol.BuildReadFirmwareFrame(op: 0x03));

        Assert.Equal(
            Convert.FromHexString("5560011EC001000C039819"),
            NothingProtocol.BuildReadAncFrame(op: 0x0C));
    }

    [Fact]
    public void BatteryFirmwareAncAndEqDecoders_ParseTelemetryAccurately()
    {
        // Ear (3) L=88% (charging), R=84%, Case=65%
        byte[] battEar3Frame = NothingProtocol.EncodeFrame(
            NothingProtocol.ReplyBattery,
            new byte[] { 0x03, 0x02, 0x80 | 88, 0x03, 84, 0x04, 65 },
            operationId: 0x09);

        Assert.True(NothingProtocol.TryDecodeFrame(battEar3Frame, out var parsedBatt, out _));
        Assert.True(NothingProtocol.TryParseBattery(parsedBatt!, hasSeparateBuds: true, out var status));
        Assert.True(status.HasSeparateBuds);
        Assert.True(status.IsCharging);
        Assert.Equal(88, status.LeftPercent);
        Assert.Equal(84, status.RightPercent);
        Assert.Equal(65, status.CasePercent);
        Assert.Equal(84, status.HeadlinePercent);

        // Headphone (1) single battery = 93%
        byte[] battHp1Frame = NothingProtocol.EncodeFrame(
            NothingProtocol.ReplyBattery,
            new byte[] { 0x01, 0x01, 93 },
            operationId: 0x0A);

        Assert.True(NothingProtocol.TryDecodeFrame(battHp1Frame, out var parsedHp1Batt, out _));
        Assert.True(NothingProtocol.TryParseBattery(parsedHp1Batt!, hasSeparateBuds: false, out var hp1Status));
        Assert.False(hp1Status.HasSeparateBuds);
        Assert.Equal(93, hp1Status.SinglePercent);
        Assert.Equal("93%", hp1Status.FormatHeadline());

        // Firmware reply ("1.0.1.101")
        byte[] fwRaw = Convert.FromHexString("5560014240090003312E302E312E313031FA36");
        Assert.True(NothingProtocol.TryDecodeFrame(fwRaw, out var fwFrame, out _));
        Assert.True(NothingProtocol.TryParseFirmware(fwFrame!, out string fw));
        Assert.Equal("1.0.1.101", fw);

        // ANC reply (Transparency)
        byte[] ancRaw = Convert.FromHexString("5560011E4006000C010700020400107A");
        Assert.True(NothingProtocol.TryDecodeFrame(ancRaw, out var ancFrame, out _));
        Assert.True(NothingProtocol.TryParseAnc(ancFrame!, out var ancMode, out _));
        Assert.Equal(NoiseControlMode.Transparency, ancMode);

        // Onboard EQ slot reply
        byte[] eqFrameBytes = NothingProtocol.EncodeFrame(NothingProtocol.ReplyEqSlot, new byte[] { (byte)OnboardEqSlot.Advanced }, operationId: 0x31);
        Assert.True(NothingProtocol.TryDecodeFrame(eqFrameBytes, out var eqFrame, out _));
        Assert.True(NothingProtocol.TryParseEqSlot(eqFrame!, out var slot));
        Assert.Equal(OnboardEqSlot.Advanced, slot);
    }

    [Theory]
    [InlineData(new byte[] { 0x01, 0x01, 78 }, 78, false)]           // Standard single unit ID 0x01
    [InlineData(new byte[] { 0x01, 0x04, 0x80 | 64 }, 64, true)]     // Over-ear firmware ID 0x04 + charging bit
    [InlineData(new byte[] { 0x01, 0x05, 91 }, 91, false)]           // Over-ear firmware ID 0x05
    [InlineData(new byte[] { 0x01, 0x09, 55 }, 55, false)]           // Unknown unit ID -> first valid 0-100 fallback
    [InlineData(new byte[] { 0x04, 82 }, 82, false)]                 // Compact 2-byte [id, level]
    [InlineData(new byte[] { 0x80 | 45 }, 45, true)]                 // Compact 1-byte [level | charging]
    public void SingleBatteryOverEar_ParsesAcrossFirmwareUnitIdsAndCompactPayloads(
        byte[] payload,
        int expectedPercent,
        bool expectedCharging)
    {
        byte[] wire = NothingProtocol.EncodeFrame(NothingProtocol.ReplyBattery, payload, operationId: 0x0B);
        Assert.True(NothingProtocol.TryDecodeFrame(wire, out var frame, out _));
        Assert.True(NothingProtocol.ParseBatteryResponse(frame!, hasSeparateBuds: false, out var status));
        Assert.False(status.HasSeparateBuds);
        Assert.Equal(expectedPercent, status.SinglePercent);
        Assert.Equal(expectedCharging, status.IsCharging);
        Assert.Equal($"{expectedPercent}%", status.FormatHeadline());
    }

    [Fact]
    public void StreamParser_HandlesNoiseFragmentationAndBackToBackFrames()
    {
        var f1 = NothingProtocol.BuildSetAncFrame(NoiseControlMode.Anc, AncLevel.Adaptive, 0x11);
        var f2 = NothingProtocol.BuildSetLowLatencyFrame(true, 0x12);

        // Prepend random junk bytes and concatenate two valid frames
        var stream = new byte[] { 0x00, 0xFF, 0x42 }
            .Concat(f1)
            .Concat(new byte[] { 0x13 })
            .Concat(f2)
            .ToArray();

        var parser = new NothingFrameStreamParser();
        var decoded = new List<NothingFrame>();

        // Feed 3 bytes at a time to simulate fragmented RFCOMM / BLE reads
        for (int i = 0; i < stream.Length; i += 3)
        {
            int take = Math.Min(3, stream.Length - i);
            decoded.AddRange(parser.Feed(stream.AsSpan(i, take)));
        }

        Assert.Equal(2, decoded.Count);
        Assert.Equal(NothingProtocol.CmdSetAnc, decoded[0].CommandId);
        Assert.Equal(NothingProtocol.CmdSetLowLatency, decoded[1].CommandId);
    }

    [Fact]
    public void BleProtocol_ChunksAndDetectsPhysicalFlatEqSwitchLock()
    {
        byte[] lockFrame = NothingBleProtocol.BuildFlatEqSwitchNotification(locked: true, op: 0x44);
        var chunks = NothingBleProtocol.ChunkForBleWrite(lockFrame, maxPayloadBytes: 5);
        Assert.True(chunks.Count >= 3);

        var parser = new NothingFrameStreamParser();
        var frames = new List<NothingFrame>();
        foreach (var chunk in chunks)
            frames.AddRange(parser.Feed(chunk));

        Assert.Single(frames);
        Assert.True(NothingBleProtocol.TryParsePhysicalFlatEqSwitch(frames[0], out bool isLocked));
        Assert.True(isLocked);
    }

    [Fact]
    public void ConnectionGuard_MatchesOnlyThreeFlagshipModelsAndSurfacesExactHints()
    {
        Assert.Equal(DeviceModelId.Headphone1Pro, ConnectionGuard.MatchSupportedModel("Nothing Headphone (1) Pro"));
        Assert.Equal(DeviceModelId.Headphone1, ConnectionGuard.MatchSupportedModel("Nothing Headphone (1)"));
        Assert.Equal(DeviceModelId.Ear3, ConnectionGuard.MatchSupportedModel("Nothing Ear (3)"));
        Assert.Null(ConnectionGuard.MatchSupportedModel("CMF Buds Pro 2"));
        Assert.Null(ConnectionGuard.MatchSupportedModel("Sony WH-1000XM5"));

        // 1. Busy control channel
        var busyState = new LiveDeviceState { ModelId = DeviceModelId.Ear3, ControlChannelBusy = true };
        var busyNotice = ConnectionGuard.EvaluateNotice(busyState);
        Assert.Equal(ConnectionGuard.HintControlChannelBusy, busyNotice.Message);

        // 2. Headphone (1) USB-C audio-only mode
        var usbState = new LiveDeviceState
        {
            ModelId = DeviceModelId.Headphone1,
            Transport = ConnectionTransport.UsbCDspOnly,
            UsbCAudioActive = true
        };
        var usbNotice = ConnectionGuard.EvaluateNotice(usbState);
        Assert.Equal(ConnectionGuard.HintHeadphone1UsbC, usbNotice.Message);
        Assert.Equal("USB-C DSP", ConnectionGuard.FormatTransportPill(usbState));

        // 3. Headphone (1) Pro physical Flat EQ switch locking Transparency & EQ
        var flatLockState = new LiveDeviceState
        {
            ModelId = DeviceModelId.Headphone1Pro,
            Transport = ConnectionTransport.BluetoothBle,
            IsHardwareConnected = true,
            PhysicalFlatEqSwitchLocked = true
        };
        var lockNotice = ConnectionGuard.EvaluateNotice(flatLockState);
        Assert.Equal("FLAT_EQ_LOCK", lockNotice.Code);
        Assert.True(ConnectionGuard.IsControlLockedByFlatEqSwitch(flatLockState, NoiseControlMode.Transparency));
        Assert.False(ConnectionGuard.IsControlLockedByFlatEqSwitch(flatLockState, NoiseControlMode.Anc));
    }
}
