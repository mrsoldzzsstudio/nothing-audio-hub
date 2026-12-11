using System.Runtime.InteropServices;
using NothingAudioHub.Core.Models;
using NothingAudioHub.Core.Protocol;

namespace NothingAudioHub.App.Hardware;

/// <summary>
/// Native Windows Winsock AF_BTH RFCOMM transport for Nothing Headphone (1) and Nothing Ear (3).
/// Resolves the Nothing SPP service UUID (aeac4a03-dff5-498f-843a-34487cf133eb) automatically
/// via Winsock SDP, falling back to RFCOMM channel 15 when SDP lookup is unavailable.
/// </summary>
public sealed class NothingRfcommClient : INothingTransport
{
    private const int AF_BTH = 32;
    private const int SOCK_STREAM = 1;
    private const int BTHPROTO_RFCOMM = 3;
    private const int SOL_SOCKET = 0xFFFF;
    private const int SO_RCVTIMEO = 0x1006;
    private const int SO_SNDTIMEO = 0x1005;
    private static readonly IntPtr INVALID_SOCKET = new(-1);

    private readonly SemaphoreSlim _txLock = new(1, 1);
    private readonly NothingFrameStreamParser _parser = new();

    private IntPtr _socket = INVALID_SOCKET;
    private bool _wsaStarted;
    private byte _opCounter = 0x01;
    private CancellationTokenSource? _rxCts;
    private Task? _rxTask;
    private LiveDeviceState _state = new();

    public ConnectionTransport TransportType => ConnectionTransport.BluetoothRfcomm;
    public bool IsConnected => _socket != INVALID_SOCKET && _state.IsHardwareConnected;

    public event EventHandler<LiveDeviceState>? StateUpdated;
    public event EventHandler<string>? DiagnosticLog;

    public async Task<bool> ConnectAsync(DiscoveredNothingDevice device, CancellationToken ct = default)
    {
        await DisconnectAsync().ConfigureAwait(false);

        _state = new LiveDeviceState
        {
            ModelId = device.ModelId,
            DeviceAddress = device.Address,
            Transport = device.IsUsbCAudioActive && device.ModelId == DeviceModelId.Headphone1
                ? ConnectionTransport.UsbCDspOnly
                : ConnectionTransport.Preview,
            UsbCAudioActive = device.IsUsbCAudioActive,
            Battery = new BatteryStatus { HasSeparateBuds = device.ModelId == DeviceModelId.Ear3 }
        };

        if (!OperatingSystem.IsWindows() || device.BluetoothAddressRaw == 0)
        {
            RaiseState();
            return false;
        }

        return await Task.Run(() =>
        {
            if (!EnsureWsaInitialized())
            {
                Log("Winsock WSAStartup failed.");
                RaiseState();
                return false;
            }

            // Attempt 1: Let Windows resolve Nothing SPP service UUID via SDP (port = 0)
            int lastError = TryOpenRfcommSocket(device.BluetoothAddressRaw, NothingProtocol.NothingSppServiceUuid, 0, out var sock);

            // Attempt 2: Fallback to RFCOMM channel 15 directly if SDP record was cached/suppressed
            if (sock == INVALID_SOCKET)
            {
                lastError = TryOpenRfcommSocket(device.BluetoothAddressRaw, Guid.Empty, (uint)NothingProtocol.FallbackRfcommChannel, out sock);
            }

            if (sock == INVALID_SOCKET)
            {
                bool looksBusy = lastError is 10013 or 10048 or 10060 or 10061 or 10064;
                _state.IsHardwareConnected = false;
                _state.ControlChannelBusy = looksBusy && !device.IsUsbCAudioActive;
                _state.Transport = device.IsUsbCAudioActive && device.ModelId == DeviceModelId.Headphone1
                    ? ConnectionTransport.UsbCDspOnly
                    : ConnectionTransport.Preview;

                Log($"RFCOMM connect to {device.Name} ({device.Address}) failed (WSA {lastError}).");
                RaiseState();
                return false;
            }

            _socket = sock;
            _state.IsHardwareConnected = true;
            _state.ControlChannelBusy = false;
            _state.Transport = ConnectionTransport.BluetoothRfcomm;
            _parser.Reset();

            _rxCts = new CancellationTokenSource();
            _rxTask = Task.Run(() => ReadLoopAsync(_rxCts.Token));

            // Immediately query Windows Bluetooth PnP battery so over-ear headsets show % right away
            ApplyWindowsPnpBatteryFallbackIfMissing();

            RaiseState();
            Log($"Connected RFCOMM control channel to {device.Name} ({device.Address}).");
            return true;
        }, ct).ConfigureAwait(false);
    }

    public async Task RefreshTelemetryAsync(CancellationToken ct = default)
    {
        if (!IsConnected) return;

        // Query battery (0xC007) immediately first, followed by firmware, ANC, latency, wear-detect, and EQ slot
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

        if (_state.ModelId == DeviceModelId.Ear3)
        {
            _state.Battery = new BatteryStatus
            {
                SinglePercent = pnpPct.Value,
                HasSeparateBuds = false
            };
        }
        else
        {
            _state.Battery = new BatteryStatus
            {
                SinglePercent = pnpPct.Value,
                HasSeparateBuds = false
            };
        }

        Log($"Battery populated via Windows Bluetooth PnP fallback: {pnpPct.Value}%.");
        return true;
    }

    public async Task<bool> SetNoiseControlAsync(NoiseControlMode mode, AncLevel level, CancellationToken ct = default)
    {
        if (!IsConnected) return false;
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
        if (!IsConnected) return false;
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
            Log($"RFCOMM send failed (WSA {err}).");
            if (err is 10053 or 10054 or 10057)
            {
                CloseSocket();
                _state.IsHardwareConnected = false;
                RaiseState();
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
                var frames = _parser.Feed(buffer.AsSpan(0, received));
                foreach (var frame in frames)
                {
                    ApplyIncomingFrame(frame);
                }
            }
            else if (received == 0)
            {
                Log("RFCOMM remote peer closed connection.");
                _state.IsHardwareConnected = false;
                _state.Transport = _state.UsbCAudioActive && _state.ModelId == DeviceModelId.Headphone1
                    ? ConnectionTransport.UsbCDspOnly
                    : ConnectionTransport.Preview;
                CloseSocket();
                RaiseState();
                break;
            }
            else
            {
                int err = WSAGetLastError();
                if (err == 10060) // WSAETIMEDOUT — normal receive poll timeout
                {
                    await Task.Delay(25, ct).ConfigureAwait(false);
                    continue;
                }

                if (!ct.IsCancellationRequested)
                {
                    Log($"RFCOMM receive terminated (WSA {err}).");
                    _state.IsHardwareConnected = false;
                    CloseSocket();
                    RaiseState();
                }
                break;
            }
        }
    }

    private void ApplyIncomingFrame(NothingFrame frame)
    {
        bool changed = false;

        if (NothingProtocol.ParseBatteryResponse(frame, _state.ModelId == DeviceModelId.Ear3, out var battery))
        {
            _state.Battery = battery;
            changed = true;
        }
        else if (NothingProtocol.TryParseFirmware(frame, out var fw))
        {
            _state.FirmwareVersion = fw;
            changed = true;
        }
        else if (NothingProtocol.TryParseAnc(frame, out var mode, out var level))
        {
            _state.NoiseControl = mode;
            if (mode == NoiseControlMode.Anc)
                _state.AncStrength = level;
            changed = true;
        }
        else if (NothingProtocol.TryParseLowLatency(frame, out var ll))
        {
            _state.LowLatencyEnabled = ll;
            changed = true;
        }
        else if (NothingProtocol.TryParseInEar(frame, out var inEar))
        {
            _state.InEarDetectionEnabled = inEar;
            changed = true;
        }
        else if (NothingProtocol.TryParseEqSlot(frame, out var eqSlot))
        {
            _state.OnboardEq = eqSlot;
            changed = true;
        }

        if (changed)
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

    private bool EnsureWsaInitialized()
    {
        if (_wsaStarted) return true;
        var data = new WSADATA();
        int rc = WSAStartup(0x0202, out data);
        _wsaStarted = rc == 0;
        return _wsaStarted;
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
