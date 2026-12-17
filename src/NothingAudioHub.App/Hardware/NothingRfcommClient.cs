using System.Runtime.InteropServices;
using NothingAudioHub.Core.Diagnostics;
using NothingAudioHub.Core.Models;
using NothingAudioHub.Core.Protocol;

namespace NothingAudioHub.App.Hardware;

/// <summary>
/// Native Windows Winsock AF_BTH RFCOMM transport for Nothing Headphone (1), Nothing Ear (3),
/// and Nothing Headphone (1) Pro (primary Beta transport).
/// Resolves the Nothing SPP service UUID (aeac4a03-dff5-498f-843a-34487cf133eb) automatically
/// via Winsock SDP, falling back to RFCOMM channel 15 when SDP lookup is unavailable.
/// Verifies at least one valid protocol reply from the device before reporting connected.
/// </summary>
public sealed class NothingRfcommClient : INothingTransport
{
    private const int AF_BTH = 32;
    private const int SOCK_STREAM = 1;
    private const int BTHPROTO_RFCOMM = 3;
    private const int SOL_SOCKET = 0xFFFF;
    private const int SO_RCVTIMEO = 0x1006;
    private const int SO_SNDTIMEO = 0x1005;
    private const int HandshakeReplyTimeoutMs = 2500;
    private static readonly IntPtr INVALID_SOCKET = new(-1);

    private readonly DiagnosticLogger? _logger;
    private readonly SemaphoreSlim _txLock = new(1, 1);
    private readonly NothingFrameStreamParser _parser = new();

    private IntPtr _socket = INVALID_SOCKET;
    private bool _wsaStarted;
    private byte _opCounter = 0x01;
    private CancellationTokenSource? _rxCts;
    private Task? _rxTask;
    private TaskCompletionSource<bool>? _firstReplyTcs;
    private LiveDeviceState _state = new();

    public ConnectionTransport TransportType => ConnectionTransport.BluetoothRfcomm;
    public bool IsConnected => _socket != INVALID_SOCKET && _state.IsHardwareConnected;

    public event EventHandler<LiveDeviceState>? StateUpdated;
    public event EventHandler<string>? DiagnosticLog;

    public NothingRfcommClient(DiagnosticLogger? logger = null)
    {
        _logger = logger;
    }

    public async Task<bool> ConnectAsync(DiscoveredNothingDevice device, CancellationToken ct = default)
    {
        await DisconnectAsync().ConfigureAwait(false);

        _state = new LiveDeviceState
        {
            ModelId = device.ModelId,
            DeviceAddress = device.Address,
            FirmwareVersion = "—",
            Transport = device.IsUsbCAudioActive && device.ModelId == DeviceModelId.Headphone1
                ? ConnectionTransport.UsbCDspOnly
                : ConnectionTransport.Preview,
            UsbCAudioActive = device.IsUsbCAudioActive,
            Battery = new BatteryStatus { HasSeparateBuds = device.ModelId == DeviceModelId.Ear3 }
        };

        if (!OperatingSystem.IsWindows() || device.BluetoothAddressRaw == 0)
        {
            Log($"RFCOMM skipped for \"{device.Name}\" (windows={OperatingSystem.IsWindows()}, hasBtAddress={device.BluetoothAddressRaw != 0}).");
            RaiseState();
            return false;
        }

        var openResult = await Task.Run(() =>
        {
            int wsaRc = EnsureWsaInitialized();
            if (wsaRc != 0)
            {
                _logger?.LogError("RFCOMM", wsaRc, $"Winsock WSAStartup failed for \"{device.Name}\".");
                return (Socket: INVALID_SOCKET, LastError: wsaRc, Mode: string.Empty);
            }

            // Attempt 1: Let Windows resolve Nothing SPP service UUID via SDP (port = 0)
            Log($"RFCOMM attempt 1 (SDP UUID {NothingProtocol.NothingSppServiceUuid}) for \"{device.Name}\".");
            int sdpErr = TryOpenRfcommSocket(device.BluetoothAddressRaw, NothingProtocol.NothingSppServiceUuid, 0, out var sock);
            if (sock != INVALID_SOCKET)
            {
                return (Socket: sock, LastError: 0, Mode: "SDP UUID");
            }

            _logger?.LogError("RFCOMM", sdpErr, $"SDP connect failed for \"{device.Name}\" (WSA {sdpErr}); attempting channel {NothingProtocol.FallbackRfcommChannel} fallback.");

            // Attempt 2: Fallback to RFCOMM channel 15 directly if SDP record was cached/suppressed
            int chErr = TryOpenRfcommSocket(device.BluetoothAddressRaw, Guid.Empty, (uint)NothingProtocol.FallbackRfcommChannel, out sock);
            if (sock != INVALID_SOCKET)
            {
                return (Socket: sock, LastError: 0, Mode: $"channel {NothingProtocol.FallbackRfcommChannel}");
            }

            _logger?.LogError("RFCOMM", chErr, $"RFCOMM channel {NothingProtocol.FallbackRfcommChannel} fallback failed for \"{device.Name}\" (WSA {chErr}).");
            return (Socket: INVALID_SOCKET, LastError: chErr, Mode: string.Empty);
        }, ct).ConfigureAwait(false);

        if (openResult.Socket == INVALID_SOCKET)
        {
            _state.IsHardwareConnected = false;
            _state.ControlChannelBusy = ConnectionGuard.IsRealBusyControlChannel(
                device.IsConnected,
                device.IsUsbCAudioActive,
                openResult.LastError,
                isBleTransport: false);
            _state.Transport = device.IsUsbCAudioActive && device.ModelId == DeviceModelId.Headphone1
                ? ConnectionTransport.UsbCDspOnly
                : ConnectionTransport.Preview;

            Log($"RFCOMM connect to \"{device.Name}\" failed (WSA {openResult.LastError}).");
            RaiseState();
            return false;
        }

        // Socket opened — do NOT mark connected until the device actually answers at least one request!
        _socket = openResult.Socket;
        _parser.Reset();
        _firstReplyTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _rxCts = new CancellationTokenSource();
        _rxTask = Task.Run(() => ReadLoopAsync(_rxCts.Token));

        Log($"RFCOMM socket opened to \"{device.Name}\" via {openResult.Mode}; verifying device handshake reply...");

        var probeFrames = NothingProtocol.BuildHandshakeProbeFrames(device.ModelId, NextOp);
        bool anyProbeSent = false;
        foreach (var probe in probeFrames)
        {
            if (_firstReplyTcs.Task.IsCompleted)
                break;

            if (await SendFrameAsync(probe, ct).ConfigureAwait(false))
                anyProbeSent = true;

            try
            {
                await Task.Delay(60, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        bool deviceReplied = false;
        if (anyProbeSent)
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var delayTask = Task.Delay(HandshakeReplyTimeoutMs, timeoutCts.Token);
            var completed = await Task.WhenAny(_firstReplyTcs.Task, delayTask).ConfigureAwait(false);
            timeoutCts.Cancel();
            if (completed == _firstReplyTcs.Task && _firstReplyTcs.Task.IsCompletedSuccessfully)
            {
                deviceReplied = _firstReplyTcs.Task.Result;
            }
        }

        if (!deviceReplied)
        {
            _logger?.LogError("RFCOMM", null, $"RFCOMM socket opened via {openResult.Mode} for \"{device.Name}\", but device answered zero requests within {HandshakeReplyTimeoutMs} ms; closing channel.");
            await DisconnectAsync().ConfigureAwait(false);
            _state.IsHardwareConnected = false;
            _state.Transport = device.IsUsbCAudioActive && device.ModelId == DeviceModelId.Headphone1
                ? ConnectionTransport.UsbCDspOnly
                : ConnectionTransport.Preview;
            RaiseState();
            return false;
        }

        _state.IsHardwareConnected = true;
        _state.ControlChannelBusy = false;
        _state.Transport = ConnectionTransport.BluetoothRfcomm;

        // Immediately query Windows Bluetooth PnP battery so over-ear headsets show % right away if 0x4007 hasn't arrived yet
        ApplyWindowsPnpBatteryFallbackIfMissing();

        RaiseState();
        Log($"Connected and verified RFCOMM control channel ({openResult.Mode}) for \"{device.Name}\".");
        return true;
    }

    public async Task RefreshTelemetryAsync(CancellationToken ct = default)
    {
        if (!IsConnected) return;

        // Query battery (0xC007) immediately first, followed by firmware, ANC, latency, wear-detect, EQ slot,
        // and (for Headphone (1) Pro) the physical Flat EQ switch state (0xC060).
        await SendFrameAsync(NothingProtocol.BuildReadBatteryFrame(NextOp()), ct).ConfigureAwait(false);
        await Task.Delay(75, ct).ConfigureAwait(false);
        await SendFrameAsync(NothingProtocol.BuildReadFirmwareFrame(NextOp()), ct).ConfigureAwait(false);
        await Task.Delay(75, ct).ConfigureAwait(false);
        await SendFrameAsync(NothingProtocol.BuildReadAncFrame(NextOp()), ct).ConfigureAwait(false);
        await Task.Delay(75, ct).ConfigureAwait(false);
        await SendFrameAsync(NothingProtocol.BuildReadLowLatencyFrame(NextOp()), ct).ConfigureAwait(false);
        await Task.Delay(75, ct).ConfigureAwait(false);
        await SendFrameAsync(NothingProtocol.BuildReadInEarFrame(NextOp()), ct).ConfigureAwait(false);
        await Task.Delay(75, ct).ConfigureAwait(false);
        await SendFrameAsync(NothingProtocol.BuildReadEqSlotFrame(NextOp()), ct).ConfigureAwait(false);

        if (_state.ModelId == DeviceModelId.Headphone1Pro)
        {
            await Task.Delay(75, ct).ConfigureAwait(false);
            await SendFrameAsync(NothingProtocol.BuildReadFlatEqSwitchFrame(NextOp()), ct).ConfigureAwait(false);
        }

        // If RFCOMM 0x4007 battery reply hasn't populated yet, retry 0xC007 once and query Windows PnP battery fallback
        if (!_state.Battery.HeadlinePercent.HasValue)
        {
            await Task.Delay(350, ct).ConfigureAwait(false);
            if (IsConnected && !_state.Battery.HeadlinePercent.HasValue)
            {
                await SendFrameAsync(NothingProtocol.BuildReadBatteryFrame(NextOp()), ct).ConfigureAwait(false);
            }
        }

        if (ApplyWindowsPnpBatteryFallbackIfMissing())
        {
            RaiseState();
        }
    }

    private bool ApplyWindowsPnpBatteryFallbackIfMissing()
    {
        if (_state.Battery.HeadlinePercent.HasValue)
            return false;

        int? pnpPct = WindowsBluetoothBatteryReader.TryReadBatteryPercent(_state.ModelId, _state.DeviceAddress);
        if (!pnpPct.HasValue)
            return false;

        _state.Battery = new BatteryStatus
        {
            SinglePercent = pnpPct.Value,
            HasSeparateBuds = false
        };

        Log($"Battery populated via Windows Bluetooth PnP fallback: {pnpPct.Value}%.");
        return true;
    }

    public async Task<bool> SetNoiseControlAsync(NoiseControlMode mode, AncLevel level, CancellationToken ct = default)
    {
        if (!IsConnected) return false;
        if (ConnectionGuard.IsControlLockedByFlatEqSwitch(_state, mode))
        {
            Log("Blocked Transparency request over RFCOMM: Headphone (1) Pro physical Flat EQ switch is active.");
            return false;
        }

        bool sent = await SendFrameAsync(NothingProtocol.BuildSetAncFrame(mode, level, NextOp()), ct).ConfigureAwait(false);
        if (sent)
        {
            _state.NoiseControl = mode;
            if (mode == NoiseControlMode.Anc) _state.AncStrength = level;
            RaiseState();
        }
        return sent;
    }

    public async Task<bool> SetLowLatencyAsync(bool enabled, CancellationToken ct = default)
    {
        if (!IsConnected) return false;
        bool sent = await SendFrameAsync(NothingProtocol.BuildSetLowLatencyFrame(enabled, NextOp()), ct).ConfigureAwait(false);
        if (sent)
        {
            _state.LowLatencyEnabled = enabled;
            RaiseState();
        }
        return sent;
    }

    public async Task<bool> SetInEarDetectionAsync(bool enabled, CancellationToken ct = default)
    {
        if (!IsConnected) return false;
        bool sent = await SendFrameAsync(NothingProtocol.BuildSetInEarFrame(enabled, NextOp()), ct).ConfigureAwait(false);
        if (sent)
        {
            _state.InEarDetectionEnabled = enabled;
            RaiseState();
        }
        return sent;
    }

    public async Task<bool> SetOnboardEqSlotAsync(OnboardEqSlot slot, CancellationToken ct = default)
    {
        if (!IsConnected || _state.PhysicalFlatEqSwitchLocked)
            return false;

        bool sent = await SendFrameAsync(NothingProtocol.BuildSetEqSlotFrame(slot, NextOp()), ct).ConfigureAwait(false);
        if (sent)
        {
            _state.OnboardEq = slot;
            RaiseState();
        }
        return sent;
    }

    public async Task DisconnectAsync()
    {
        _firstReplyTcs?.TrySetResult(false);

        if (_rxCts is not null)
        {
            try { _rxCts.Cancel(); } catch { }
        }

        CloseSocket();

        if (_rxTask is not null)
        {
            try { await Task.WhenAny(_rxTask, Task.Delay(300)).ConfigureAwait(false); } catch { }
            _rxTask = null;
        }

        _rxCts?.Dispose();
        _rxCts = null;
        _firstReplyTcs = null;
        _state.IsHardwareConnected = false;
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync().ConfigureAwait(false);
        if (_wsaStarted)
        {
            try { WSACleanup(); } catch { }
            _wsaStarted = false;
        }
        _txLock.Dispose();
    }

    private async Task<bool> SendFrameAsync(byte[] frame, CancellationToken ct)
    {
        await _txLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_socket == INVALID_SOCKET) return false;
            int sent = send(_socket, frame, frame.Length, 0);
            if (sent == frame.Length) return true;

            int err = WSAGetLastError();
            _logger?.LogError("RFCOMM", err, $"RFCOMM send failed (WSA {err}).");
            if (err is 10053 or 10054 or 10057)
            {
                _firstReplyTcs?.TrySetResult(false);
                CloseSocket();
                if (_state.IsHardwareConnected)
                {
                    _state.IsHardwareConnected = false;
                    RaiseState();
                }
            }
            return false;
        }
        finally
        {
            _txLock.Release();
        }
    }

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        var buffer = new byte[512];
        while (!ct.IsCancellationRequested && _socket != INVALID_SOCKET)
        {
            int received = recv(_socket, buffer, buffer.Length, 0);
            if (received > 0)
            {
                var slice = buffer.AsSpan(0, received);
                var frames = _parser.Feed(slice);
                if (frames.Count == 0)
                {
                    // Log raw unframed/partial bytes (capped to 128 bytes) to aid diagnosing unexpected firmware formats
                    _logger?.LogRawReplyFrame("RFCOMM-RAW", slice[..Math.Min(slice.Length, 128)], "unframed or partial chunk");
                }
                else
                {
                    foreach (var frame in frames)
                    {
                        ApplyIncomingFrame(frame);
                    }
                }
            }
            else if (received == 0)
            {
                Log("RFCOMM remote peer closed connection.");
                _firstReplyTcs?.TrySetResult(false);
                bool wasConnected = _state.IsHardwareConnected;
                _state.IsHardwareConnected = false;
                _state.Transport = _state.UsbCAudioActive && _state.ModelId == DeviceModelId.Headphone1
                    ? ConnectionTransport.UsbCDspOnly
                    : ConnectionTransport.Preview;
                CloseSocket();
                if (wasConnected) RaiseState();
                break;
            }
            else
            {
                int err = WSAGetLastError();
                if (err == 10060) // WSAETIMEDOUT — normal receive poll timeout
                {
                    try { await Task.Delay(25, ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { break; }
                    continue;
                }

                if (!ct.IsCancellationRequested)
                {
                    _logger?.LogError("RFCOMM", err, $"RFCOMM receive terminated (WSA {err}).");
                    _firstReplyTcs?.TrySetResult(false);
                    bool wasConnected = _state.IsHardwareConnected;
                    _state.IsHardwareConnected = false;
                    CloseSocket();
                    if (wasConnected) RaiseState();
                }
                break;
            }
        }
    }

    private void ApplyIncomingFrame(NothingFrame frame)
    {
        bool changed = NothingProtocol.ApplyFrameToState(_state, frame, out string? summary);
        byte[] rawToLog = frame.RawBytes ?? NothingProtocol.EncodeFrame(frame.CommandId, frame.Payload, frame.OperationId, frame.IsPushNotification);
        _logger?.LogRawReplyFrame("RFCOMM", rawToLog, $"cmd=0x{frame.CommandId:X4} op=0x{frame.OperationId:X2} {summary}");

        // Any valid decoded protocol frame from the device proves the channel is genuinely responsive
        _firstReplyTcs?.TrySetResult(true);

        if (changed && _state.IsHardwareConnected)
            RaiseState();
    }

    private int TryOpenRfcommSocket(ulong btAddr, Guid serviceUuid, uint channel, out IntPtr sock)
    {
        sock = socket(AF_BTH, SOCK_STREAM, BTHPROTO_RFCOMM);
        if (sock == INVALID_SOCKET)
            return WSAGetLastError();

        int timeoutMs = 1500;
        setsockopt(sock, SOL_SOCKET, SO_RCVTIMEO, ref timeoutMs, sizeof(int));
        setsockopt(sock, SOL_SOCKET, SO_SNDTIMEO, ref timeoutMs, sizeof(int));

        var addr = new SOCKADDR_BTH
        {
            addressFamily = AF_BTH,
            btAddr = btAddr,
            serviceClassId = serviceUuid,
            port = channel
        };

        int res = connect(sock, ref addr, Marshal.SizeOf<SOCKADDR_BTH>());
        if (res != 0)
        {
            int err = WSAGetLastError();
            closesocket(sock);
            sock = INVALID_SOCKET;
            return err;
        }

        return 0;
    }

    private int EnsureWsaInitialized()
    {
        if (_wsaStarted) return 0;
        var data = new WSADATA();
        int rc = WSAStartup(0x0202, out data);
        _wsaStarted = rc == 0;
        return rc;
    }

    private void CloseSocket()
    {
        var s = Interlocked.Exchange(ref _socket, INVALID_SOCKET);
        if (s != INVALID_SOCKET)
        {
            try { closesocket(s); } catch { }
        }
    }

    private byte NextOp()
    {
        _opCounter = (byte)((_opCounter + 1) & 0xFF);
        if (_opCounter == 0) _opCounter = 1;
        return _opCounter;
    }

    private void RaiseState() => StateUpdated?.Invoke(this, _state);
    private void Log(string msg) => DiagnosticLog?.Invoke(this, msg);

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct SOCKADDR_BTH
    {
        public ushort addressFamily;
        public ulong btAddr;
        public Guid serviceClassId;
        public uint port;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WSADATA
    {
        public ushort wVersion;
        public ushort wHighVersion;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 400)]
        public byte[] reserved;
    }

    [DllImport("ws2_32.dll")]
    private static extern int WSAStartup(ushort wVersionRequested, out WSADATA lpWSAData);

    [DllImport("ws2_32.dll")]
    private static extern int WSACleanup();

    [DllImport("ws2_32.dll")]
    private static extern int WSAGetLastError();

    [DllImport("ws2_32.dll")]
    private static extern IntPtr socket(int af, int type, int protocol);

    [DllImport("ws2_32.dll")]
    private static extern int connect(IntPtr s, ref SOCKADDR_BTH name, int namelen);

    [DllImport("ws2_32.dll")]
    private static extern int send(IntPtr s, byte[] buf, int len, int flags);

    [DllImport("ws2_32.dll")]
    private static extern int recv(IntPtr s, byte[] buf, int len, int flags);

    [DllImport("ws2_32.dll")]
    private static extern int setsockopt(IntPtr s, int level, int optname, ref int optval, int optlen);

    [DllImport("ws2_32.dll")]
    private static extern int closesocket(IntPtr s);
}
