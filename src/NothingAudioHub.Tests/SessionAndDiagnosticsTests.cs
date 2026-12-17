using NothingAudioHub.Core.Diagnostics;
using NothingAudioHub.Core.Models;
using NothingAudioHub.Core.Protocol;
using Xunit;

namespace NothingAudioHub.Tests;

public sealed class SessionAndDiagnosticsTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _logPath;

    public SessionAndDiagnosticsTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nothing_hub_v112_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _logPath = Path.Combine(_tempDir, "log.txt");
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public async Task Headphone1Pro_TriesRfcommFirst_AndSkipsBleWhenRfcommVerifies()
    {
        var rfcomm = new FakeTransport(ConnectionTransport.BluetoothRfcomm, shouldConnect: true);
        var ble = new FakeTransport(ConnectionTransport.BluetoothBle, shouldConnect: true);
        var logger = new DiagnosticLogger(_logPath);

        var proDevice = new DiscoveredNothingDevice(
            DeviceModelId.Headphone1Pro,
            "Nothing Headphone (1) Pro",
            "AA:BB:CC:DD:EE:01",
            0xAABBCCDDEE01,
            IsConnected: true,
            IsBleCapable: true,
            IsUsbCAudioActive: false);

        await using var coordinator = new HardwareSessionCoordinator(
            rfcomm,
            ble,
            () => new BluetoothDiscoverySnapshot(new[] { proDevice.Name }, new[] { proDevice }),
            logger);

        var state = await coordinator.SelectModelAndProbeAsync(DeviceModelId.Headphone1Pro);

        Assert.Equal(1, rfcomm.ConnectAttempts);
        Assert.Equal(0, ble.ConnectAttempts);
        Assert.True(state.IsHardwareConnected);
        Assert.Equal(ConnectionTransport.BluetoothRfcomm, state.Transport);
        Assert.Equal(1, rfcomm.RefreshCount);

        string log = File.ReadAllText(_logPath);
        Assert.Contains("Nothing Headphone (1) Pro", log);
        Assert.Contains("RFCOMM (primary)", log);
        Assert.DoesNotContain("AA:BB:CC:DD:EE:01", log, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Headphone1Pro_FallsBackToBleSecondary_OnlyWhenRfcommFails()
    {
        var rfcomm = new FakeTransport(ConnectionTransport.BluetoothRfcomm, shouldConnect: false);
        var ble = new FakeTransport(ConnectionTransport.BluetoothBle, shouldConnect: true);
        var logger = new DiagnosticLogger(_logPath);

        var proDevice = new DiscoveredNothingDevice(
            DeviceModelId.Headphone1Pro,
            "Nothing Headphone (1) Pro",
            "11:22:33:44:55:66",
            0x112233445566,
            IsConnected: true,
            IsBleCapable: true,
            IsUsbCAudioActive: false);

        await using var coordinator = new HardwareSessionCoordinator(
            rfcomm,
            ble,
            () => new BluetoothDiscoverySnapshot(new[] { proDevice.Name }, new[] { proDevice }),
            logger);

        var state = await coordinator.SelectModelAndProbeAsync(DeviceModelId.Headphone1Pro);

        Assert.Equal(1, rfcomm.ConnectAttempts);
        Assert.Equal(1, ble.ConnectAttempts);
        Assert.True(state.IsHardwareConnected);
        Assert.Equal(ConnectionTransport.BluetoothBle, state.Transport);
        Assert.Equal(1, ble.RefreshCount);

        string log = File.ReadAllText(_logPath);
        Assert.Contains("RFCOMM (primary)", log);
        Assert.Contains("BLE (secondary)", log);
        Assert.DoesNotContain("11:22:33:44:55:66", log, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Headphone1_NeverAttemptsBle_PreservesRfcommAndUsbCBehavior()
    {
        var rfcomm = new FakeTransport(ConnectionTransport.BluetoothRfcomm, shouldConnect: false, setBusyOnFail: true);
        var ble = new FakeTransport(ConnectionTransport.BluetoothBle, shouldConnect: true);
        var logger = new DiagnosticLogger(_logPath);

        var hp1 = new DiscoveredNothingDevice(
            DeviceModelId.Headphone1,
            "Nothing Headphone (1)",
            "DE:AD:BE:EF:00:01",
            0xDEADBEEF0001,
            IsConnected: true,
            IsBleCapable: false,
            IsUsbCAudioActive: false);

        await using var coordinator = new HardwareSessionCoordinator(
            rfcomm,
            ble,
            () => new BluetoothDiscoverySnapshot(new[] { hp1.Name }, new[] { hp1 }),
            logger);

        var state = await coordinator.SelectModelAndProbeAsync(DeviceModelId.Headphone1);

        Assert.Equal(1, rfcomm.ConnectAttempts);
        Assert.Equal(0, ble.ConnectAttempts);
        Assert.False(state.IsHardwareConnected);
        Assert.Equal(ConnectionTransport.Preview, state.Transport);
        Assert.True(state.ControlChannelBusy);
        Assert.Equal("—", state.FirmwareVersion);
        Assert.Null(state.Battery.HeadlinePercent);

        // Now verify Headphone (1) USB-C audio-only mode remains untouched
        var hp1Usb = hp1 with { IsConnected = false, IsUsbCAudioActive = true };
        var rfcomm2 = new FakeTransport(ConnectionTransport.BluetoothRfcomm, shouldConnect: true);
        var ble2 = new FakeTransport(ConnectionTransport.BluetoothBle, shouldConnect: true);
        await using var usbCoord = new HardwareSessionCoordinator(
            rfcomm2,
            ble2,
            () => new BluetoothDiscoverySnapshot(new[] { hp1Usb.Name }, new[] { hp1Usb }),
            logger);

        var usbState = await usbCoord.SelectModelAndProbeAsync(DeviceModelId.Headphone1);
        Assert.Equal(0, rfcomm2.ConnectAttempts);
        Assert.Equal(0, ble2.ConnectAttempts);
        Assert.Equal(ConnectionTransport.UsbCDspOnly, usbState.Transport);
        Assert.True(usbState.UsbCAudioActive);
    }

    [Fact]
    public async Task TransportReturningTrueWithoutVerifiedConnection_IsNotReportedConnected()
    {
        // Simulate a buggy or silent socket that returns true from ConnectAsync without IsConnected=true
        var silentRfcomm = new FakeTransport(ConnectionTransport.BluetoothRfcomm, shouldConnect: true, reportIsConnectedFalse: true);
        var silentBle = new FakeTransport(ConnectionTransport.BluetoothBle, shouldConnect: false);
        var logger = new DiagnosticLogger(_logPath);

        var pro = new DiscoveredNothingDevice(
            DeviceModelId.Headphone1Pro,
            "Nothing Headphone (1) Pro",
            "AA:11:BB:22:CC:33",
            0xAA11BB22CC33,
            IsConnected: true,
            IsBleCapable: true,
            IsUsbCAudioActive: false);

        await using var coordinator = new HardwareSessionCoordinator(
            silentRfcomm,
            silentBle,
            () => new BluetoothDiscoverySnapshot(new[] { pro.Name }, new[] { pro }),
            logger);

        var state = await coordinator.SelectModelAndProbeAsync(DeviceModelId.Headphone1Pro);

        Assert.False(state.IsHardwareConnected);
        Assert.Equal(ConnectionTransport.Preview, state.Transport);
        Assert.Equal("—", state.FirmwareVersion);
        Assert.Null(state.Battery.HeadlinePercent);
    }

    [Fact]
    public void Headphone1Pro_FlatEqSwitch_ProbedAndParsedOverRfcomm()
    {
        byte op = 0;
        var proProbes = NothingProtocol.BuildHandshakeProbeFrames(DeviceModelId.Headphone1Pro, () => ++op);
        var decodedProCmds = proProbes
            .Select(raw =>
            {
                Assert.True(NothingProtocol.TryDecodeFrame(raw, out var f, out _));
                return f!.CommandId;
            })
            .ToList();

        Assert.Contains(NothingProtocol.CmdReadBattery, decodedProCmds);
        Assert.Contains(NothingProtocol.CmdReadFirmware, decodedProCmds);
        Assert.Contains(NothingProtocol.CmdReadAnc, decodedProCmds);
        Assert.Contains(NothingProtocol.CmdReadFlatEqSwitch, decodedProCmds);

        // Headphone (1) handshake probes stay standard (no 0xC060)
        byte hp1Op = 0;
        var hp1Probes = NothingProtocol.BuildHandshakeProbeFrames(DeviceModelId.Headphone1, () => ++hp1Op);
        var decodedHp1Cmds = hp1Probes
            .Select(raw =>
            {
                Assert.True(NothingProtocol.TryDecodeFrame(raw, out var f, out _));
                return f!.CommandId;
            })
            .ToList();
        Assert.DoesNotContain(NothingProtocol.CmdReadFlatEqSwitch, decodedHp1Cmds);

        // Verify RFCOMM state applies both 0x4060 reply and 0xE060 push Flat EQ switch frames
        var state = new LiveDeviceState
        {
            ModelId = DeviceModelId.Headphone1Pro,
            Transport = ConnectionTransport.BluetoothRfcomm,
            IsHardwareConnected = true,
            NoiseControl = NoiseControlMode.Transparency,
            PhysicalFlatEqSwitchLocked = false
        };

        byte[] replyLockRaw = NothingBleProtocol.BuildFlatEqSwitchNotification(locked: true, op: 0x40);
        Assert.True(NothingProtocol.TryDecodeFrame(replyLockRaw, out var replyFrame, out _));
        Assert.Equal(replyLockRaw, replyFrame!.RawBytes);

        bool applied = NothingProtocol.ApplyFrameToState(state, replyFrame, out string? summary);
        Assert.True(applied);
        Assert.True(state.PhysicalFlatEqSwitchLocked);
        Assert.Equal(NoiseControlMode.Off, state.NoiseControl); // Transparency disabled when locked
        Assert.Contains("FlatEqSwitchLocked=True", summary);
        Assert.True(ConnectionGuard.IsControlLockedByFlatEqSwitch(state, NoiseControlMode.Transparency));

        // Unsolicited push unlock (0xE060)
        byte[] pushUnlockRaw = NothingProtocol.EncodeFrame(NothingProtocol.PushFlatEqSwitch, new byte[] { 0x00 }, 0x41, isPush: true);
        Assert.True(NothingProtocol.TryDecodeFrame(pushUnlockRaw, out var pushFrame, out _));
        Assert.True(NothingProtocol.ApplyFrameToState(state, pushFrame!, out _));
        Assert.False(state.PhysicalFlatEqSwitchLocked);
    }

    [Theory]
    [InlineData(DeviceModelId.Headphone1Pro)]
    [InlineData(DeviceModelId.Headphone1)]
    [InlineData(DeviceModelId.Ear3)]
    public void PreviewMode_ShowsEmDash_NeverFakeBatteryOrFirmware(DeviceModelId modelId)
    {
        var state = HardwareSessionCoordinator.CreatePreviewState(modelId);

        Assert.False(state.IsHardwareConnected);
        Assert.Equal(ConnectionTransport.Preview, state.Transport);
        Assert.Equal("—", state.FirmwareVersion);
        Assert.Null(state.Battery.HeadlinePercent);
        Assert.Null(state.Battery.SinglePercent);
        Assert.Null(state.Battery.LeftPercent);
        Assert.Null(state.Battery.RightPercent);
        Assert.Null(state.Battery.CasePercent);
        Assert.Equal("—", state.Battery.FormatHeadline());
        Assert.Equal("—", state.Battery.FormatDetail());

        var notice = ConnectionGuard.EvaluateNotice(state);
        if (modelId == DeviceModelId.Headphone1Pro)
        {
            Assert.Equal("Headphone (1) Pro support is in beta.", notice.Message);
            Assert.DoesNotContain("RFCOMM", notice.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("BLE", notice.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("BETA", notice.Title, StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            Assert.Equal("Headphone not connected", notice.Message);
            Assert.DoesNotContain("Nothing X", notice.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void BusyControlChannelClassifier_DistinguishesDisconnectedFromGenuineBusyChannel()
    {
        // Disconnected headphone (IsConnected=false) must NEVER report busy -> shows "Headphone not connected"
        Assert.False(ConnectionGuard.IsRealBusyControlChannel(isDeviceBluetoothConnected: false, isUsbCAudioActive: false, errorCode: 10064));
        Assert.False(ConnectionGuard.IsRealBusyControlChannel(isDeviceBluetoothConnected: false, isUsbCAudioActive: false, errorCode: 10060));
        Assert.False(ConnectionGuard.IsRealBusyControlChannel(isDeviceBluetoothConnected: false, isUsbCAudioActive: false, errorCode: 10061));
        Assert.False(ConnectionGuard.IsRealBusyControlChannel(isDeviceBluetoothConnected: false, isUsbCAudioActive: false, errorCode: 5, isBleTransport: true));

        // Even if OS reports connected, timeout (10060) or host-down (10064) means unreachable/off, NOT busy
        Assert.False(ConnectionGuard.IsRealBusyControlChannel(isDeviceBluetoothConnected: true, isUsbCAudioActive: false, errorCode: 10060));
        Assert.False(ConnectionGuard.IsRealBusyControlChannel(isDeviceBluetoothConnected: true, isUsbCAudioActive: false, errorCode: 10064));

        // USB-C audio active never shows Bluetooth busy
        Assert.False(ConnectionGuard.IsRealBusyControlChannel(isDeviceBluetoothConnected: true, isUsbCAudioActive: true, errorCode: 10061));

        // Genuine busy control channel on a live BT-connected device keeps the Nothing X hint
        Assert.True(ConnectionGuard.IsRealBusyControlChannel(isDeviceBluetoothConnected: true, isUsbCAudioActive: false, errorCode: 10013));
        Assert.True(ConnectionGuard.IsRealBusyControlChannel(isDeviceBluetoothConnected: true, isUsbCAudioActive: false, errorCode: 10048));
        Assert.True(ConnectionGuard.IsRealBusyControlChannel(isDeviceBluetoothConnected: true, isUsbCAudioActive: false, errorCode: 10061));
        Assert.True(ConnectionGuard.IsRealBusyControlChannel(isDeviceBluetoothConnected: true, isUsbCAudioActive: false, errorCode: 5, isBleTransport: true));
        Assert.True(ConnectionGuard.IsRealBusyControlChannel(isDeviceBluetoothConnected: true, isUsbCAudioActive: false, errorCode: 32, isBleTransport: true));
    }

    [Fact]
    public void PaperLightTheme_MeetsWcagAaContrastForSmallTextAndInactiveButtons()
    {
        string? dir = AppContext.BaseDirectory;
        string? paperPath = null;
        for (int i = 0; i < 8 && dir is not null; i++)
        {
            string candidate = Path.Combine(dir, "src", "NothingAudioHub.App", "Themes", "PaperLight.xaml");
            if (File.Exists(candidate))
            {
                paperPath = candidate;
                break;
            }
            dir = Directory.GetParent(dir)?.FullName;
        }

        Assert.NotNull(paperPath);
        var doc = System.Xml.Linq.XDocument.Load(paperPath!);
        var colors = doc.Descendants()
            .Where(e => e.Name.LocalName == "Color")
            .ToDictionary(
                e => e.Attributes().First(a => a.Name.LocalName == "Key").Value,
                e => e.Value.Trim());

        static double RelativeLuminance(string hex)
        {
            hex = hex.TrimStart('#');
            if (hex.Length == 8) hex = hex[2..];
            double[] rgb = Enumerable.Range(0, 3)
                .Select(i => Convert.ToInt32(hex.Substring(i * 2, 2), 16) / 255.0)
                .Select(c => c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4))
                .ToArray();
            return 0.2126 * rgb[0] + 0.7152 * rgb[1] + 0.0722 * rgb[2];
        }

        static double ContrastRatio(string fg, string bg)
        {
            double l1 = RelativeLuminance(fg);
            double l2 = RelativeLuminance(bg);
            return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
        }

        // WCAG AA small text (>= 4.5:1)
        Assert.True(ContrastRatio(colors["SecondaryTextColor"], colors["CardColor"]) >= 4.5);
        Assert.True(ContrastRatio(colors["SecondaryTextColor"], colors["CanvasColor"]) >= 4.5);
        Assert.True(ContrastRatio(colors["SecondaryTextColor"], colors["PillIdleColor"]) >= 4.5);
        Assert.True(ContrastRatio(colors["PillIdleFgColor"], colors["PillIdleColor"]) >= 4.5);
        Assert.True(ContrastRatio(colors["StockCurveColor"], colors["CardColor"]) >= 4.5);
        Assert.True(ContrastRatio(colors["NothingRedColor"], colors["CardColor"]) >= 4.5);
        Assert.True(ContrastRatio(colors["NothingRedColor"], colors["CanvasColor"]) >= 4.5);

        // WCAG AA non-text UI component boundary (>= 3.0:1 for inactive button border on card)
        Assert.True(ContrastRatio(colors["PillBorderColor"], colors["CardColor"]) >= 3.0);
    }

    [Fact]
    public void DiagnosticLogger_WritesRequiredFields_AndNeverLeaksBluetoothMacAddresses()
    {
        var defaultLogger = new DiagnosticLogger();
        Assert.EndsWith(Path.Combine("NothingAudioHub", "log.txt"), defaultLogger.LogFilePath);

        var logger = new DiagnosticLogger(_logPath);
        logger.EnsureLogFileExists("NOTHING AUDIO HUB v1.1.2");

        var device = new DiscoveredNothingDevice(
            DeviceModelId.Headphone1Pro,
            "Nothing Headphone (1) Pro",
            "AB:CD:EF:12:34:56",
            0xABCDEF123456,
            IsConnected: true,
            IsBleCapable: true,
            IsUsbCAudioActive: false);

        logger.LogDiscovery(new[] { "Nothing Headphone (1) Pro", "MX Master 3S" }, new[] { device });
        logger.LogTransportAttempt(DeviceModelId.Headphone1Pro, "RFCOMM", "Attempt with leaked AB:CD:EF:12:34:56 and aa-bb-cc-dd-ee-ff and DEV_ABCDEF123456");
        logger.LogError("RFCOMM", 10061, "Connection refused (WSA 10061)");

        byte[] rawReply = Convert.FromHexString("5560014240090003312E302E312E313031FA36");
        logger.LogRawReplyFrame("RFCOMM", rawReply, "Firmware=1.0.1.101");

        string content = File.ReadAllText(_logPath);

        Assert.Contains("Nothing Headphone (1) Pro", content);
        Assert.Contains("MX Master 3S", content);
        Assert.Contains("RFCOMM", content);
        Assert.Contains("10061", content);
        Assert.Contains("5560014240090003312E302E312E313031FA36", content);
        Assert.Contains("[MAC-REDACTED]", content);

        Assert.DoesNotContain("AB:CD:EF:12:34:56", content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("aa-bb-cc-dd-ee-ff", content, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ABCDEF123456", content, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WorkingSetTrimmer_RunsAndLogsBeforeAndAfterMetrics()
    {
        var logger = new DiagnosticLogger(_logPath);

        // Allocate a transient managed buffer that becomes collectible before trimming
        var transient = new byte[4 * 1024 * 1024];
        transient[0] = 42;
        transient = null;

        var report = WorkingSetTrimmer.TrimWorkingSet(logger, "unit-test");

        Assert.True(report.WorkingSetBeforeBytes > 0);
        Assert.True(report.WorkingSetAfterBytes > 0);

        string content = File.ReadAllText(_logPath);
        Assert.Contains("[MEMORY]", content);
        Assert.Contains("Tray trim (unit-test):", content);
        Assert.Contains("WorkingSet", content);
    }

    private sealed class FakeTransport : INothingTransport
    {
        private readonly bool _shouldConnect;
        private readonly bool _setBusyOnFail;
        private readonly bool _reportIsConnectedFalse;

        public ConnectionTransport TransportType { get; }
        public bool IsConnected { get; private set; }
        public int ConnectAttempts { get; private set; }
        public int RefreshCount { get; private set; }

        public event EventHandler<LiveDeviceState>? StateUpdated;
        public event EventHandler<string>? DiagnosticLog;

        public FakeTransport(
            ConnectionTransport type,
            bool shouldConnect,
            bool setBusyOnFail = false,
            bool reportIsConnectedFalse = false)
        {
            TransportType = type;
            _shouldConnect = shouldConnect;
            _setBusyOnFail = setBusyOnFail;
            _reportIsConnectedFalse = reportIsConnectedFalse;
        }

        public Task<bool> ConnectAsync(DiscoveredNothingDevice device, CancellationToken ct = default)
        {
            ConnectAttempts++;
            DiagnosticLog?.Invoke(this, $"Fake {TransportType} connect attempt for \"{device.Name}\"");

            if (!_shouldConnect)
            {
                IsConnected = false;
                StateUpdated?.Invoke(this, new LiveDeviceState
                {
                    ModelId = device.ModelId,
                    Transport = ConnectionTransport.Preview,
                    IsHardwareConnected = false,
                    ControlChannelBusy = _setBusyOnFail,
                    FirmwareVersion = "—"
                });
                return Task.FromResult(false);
            }

            IsConnected = !_reportIsConnectedFalse;
            if (IsConnected)
            {
                StateUpdated?.Invoke(this, new LiveDeviceState
                {
                    ModelId = device.ModelId,
                    Transport = TransportType,
                    IsHardwareConnected = true,
                    FirmwareVersion = "1.0.2.50",
                    Battery = new BatteryStatus { SinglePercent = 77, HasSeparateBuds = false }
                });
            }
            return Task.FromResult(true);
        }

        public Task DisconnectAsync()
        {
            IsConnected = false;
            return Task.CompletedTask;
        }

        public Task RefreshTelemetryAsync(CancellationToken ct = default)
        {
            RefreshCount++;
            return Task.CompletedTask;
        }

        public Task<bool> SetNoiseControlAsync(NoiseControlMode mode, AncLevel level, CancellationToken ct = default) => Task.FromResult(IsConnected);
        public Task<bool> SetLowLatencyAsync(bool enabled, CancellationToken ct = default) => Task.FromResult(IsConnected);
        public Task<bool> SetInEarDetectionAsync(bool enabled, CancellationToken ct = default) => Task.FromResult(IsConnected);
        public Task<bool> SetOnboardEqSlotAsync(OnboardEqSlot slot, CancellationToken ct = default) => Task.FromResult(IsConnected);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
