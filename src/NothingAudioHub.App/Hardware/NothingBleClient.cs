using System.Runtime.InteropServices;
using System.Text;
using NothingAudioHub.Core.Models;
using NothingAudioHub.Core.Protocol;

namespace NothingAudioHub.App.Hardware;

/// <summary>
/// Native Windows BLE GATT transport for Nothing Headphone (1) Pro (Bluetooth 6.1 BLE control channel).
/// Enumerates paired BLE GATT device interfaces via SetupAPI + BluetoothAPIs, reads standard Battery
/// &amp; Firmware characteristics, writes chunked Nothing control frames, and monitors the physical
/// Flat EQ switch state that locks onboard EQ &amp; Transparency.
/// </summary>
public sealed class NothingBleClient : INothingTransport
{
    // GUID_BLUETOOTHLE_DEVICE_INTERFACE {781aee18-7733-4ce4-add0-91f41c67b592}
    private static readonly Guid GuidBluetoothLeDeviceInterface = new("781aee18-7733-4ce4-add0-91f41c67b592");

    private const uint DIGCF_PRESENT = 0x00000002;
    private const uint DIGCF_DEVICEINTERFACE = 0x00000010;
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint OPEN_EXISTING = 3;
    private const uint BLUETOOTH_GATT_FLAG_NONE = 0x00000000;
    private const uint BLUETOOTH_GATT_FLAG_FORCE_READ_FROM_DEVICE = 0x00000004;
    private static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);

    private readonly SemaphoreSlim _ioLock = new(1, 1);
    private readonly NothingFrameStreamParser _parser = new();

    private IntPtr _deviceHandle = INVALID_HANDLE_VALUE;
    private BTH_LE_GATT_CHARACTERISTIC? _writeChar;
    private BTH_LE_GATT_CHARACTERISTIC? _notifyChar;
    private BTH_LE_GATT_CHARACTERISTIC? _batteryChar;
    private BTH_LE_GATT_CHARACTERISTIC? _firmwareChar;
    private byte _opCounter = 0x01;
    private LiveDeviceState _state = new();

    public ConnectionTransport TransportType => ConnectionTransport.BluetoothBle;
    public bool IsConnected => _deviceHandle != INVALID_HANDLE_VALUE && _state.IsHardwareConnected;

    public event EventHandler<LiveDeviceState>? StateUpdated;
    public event EventHandler<string>? DiagnosticLog;

    public async Task<bool> ConnectAsync(DiscoveredNothingDevice device, CancellationToken ct = default)
    {
        await DisconnectAsync().ConfigureAwait(false);

        _state = new LiveDeviceState
        {
            ModelId = DeviceModelId.Headphone1Pro,
            DeviceAddress = device.Address,
            Transport = ConnectionTransport.Preview,
            UsbCAudioActive = device.IsUsbCAudioActive,
            Battery = new BatteryStatus { HasSeparateBuds = false }
        };

        if (!OperatingSystem.IsWindows())
        {
            RaiseState();
            return false;
        }

        return await Task.Run(() =>
        {
            string? path = FindBleDevicePath(device.Address);
            if (string.IsNullOrEmpty(path))
            {
                Log($"BLE GATT interface not present for {device.Name} ({device.Address}).");
                RaiseState();
                return false;
            }

            IntPtr handle = CreateFileW(
                path,
                GENERIC_READ | GENERIC_WRITE,
                FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero,
                OPEN_EXISTING,
                0,
                IntPtr.Zero);

            if (handle == INVALID_HANDLE_VALUE || handle == IntPtr.Zero)
            {
                int err = Marshal.GetLastWin32Error();
                _state.ControlChannelBusy = err is 5 or 32; // Access denied / sharing violation
                Log($"BLE CreateFile failed for {device.Name} (Win32 {err}).");
                RaiseState();
                return false;
            }

            _deviceHandle = handle;
            DiscoverCharacteristics(handle);

            _state.IsHardwareConnected = true;
            _state.ControlChannelBusy = false;
            _state.Transport = ConnectionTransport.BluetoothBle;
            _parser.Reset();

            RaiseState();
            Log($"Connected BLE GATT control channel to {device.Name} ({device.Address}).");
            return true;
        }, ct).ConfigureAwait(false);
    }

    public async Task RefreshTelemetryAsync(CancellationToken ct = default)
    {
        if (!IsConnected) return;

        await Task.Run(() =>
        {
            if (_batteryChar.HasValue && TryReadCharacteristic(_deviceHandle, _batteryChar.Value, out var battBytes) && battBytes.Length > 0)
            {
                int pct = Math.Clamp((int)battBytes[0], 0, 100);
                _state.Battery = new BatteryStatus { SinglePercent = pct, HasSeparateBuds = false };
            }
            else if (!_state.Battery.HeadlinePercent.HasValue)
            {
                int? pnpPct = WindowsBluetoothBatteryReader.TryReadBatteryPercent(_state.ModelId, _state.DeviceAddress);
                if (pnpPct.HasValue)
                    _state.Battery = new BatteryStatus { SinglePercent = pnpPct.Value, HasSeparateBuds = false };
            }

            if (_firmwareChar.HasValue && TryReadCharacteristic(_deviceHandle, _firmwareChar.Value, out var fwBytes) && fwBytes.Length > 0)
            {
                string fw = Encoding.ASCII.GetString(fwBytes).Trim('\0', ' ', '\r', '\n');
                if (!string.IsNullOrEmpty(fw))
                    _state.FirmwareVersion = fw;
            }
        }, ct).ConfigureAwait(false);

        if (_writeChar.HasValue)
        {
            await SendBleFrameAsync(NothingProtocol.BuildReadAncFrame(NextOp()), ct).ConfigureAwait(false);
            await SendBleFrameAsync(NothingProtocol.BuildReadFlatEqSwitchFrame(NextOp()), ct).ConfigureAwait(false);
            await SendBleFrameAsync(NothingProtocol.BuildReadLowLatencyFrame(NextOp()), ct).ConfigureAwait(false);
            await PollNotifyCharacteristicAsync(ct).ConfigureAwait(false);
        }

        RaiseState();
    }

    public async Task<bool> SetNoiseControlAsync(NoiseControlMode mode, AncLevel level, CancellationToken ct = default)
    {
        if (!IsConnected) return false;
        if (ConnectionGuard.IsControlLockedByFlatEqSwitch(_state, mode))
        {
            Log("Blocked Transparency request: Headphone (1) Pro physical Flat EQ switch is active.");
            return false;
        }

        bool ok = await SendBleFrameAsync(NothingProtocol.BuildSetAncFrame(mode, level, NextOp()), ct).ConfigureAwait(false);
        if (ok)
        {
            _state.NoiseControl = mode;
            if (mode == NoiseControlMode.Anc) _state.AncStrength = level;
            RaiseState();
        }
        return ok;
    }

    public async Task<bool> SetLowLatencyAsync(bool enabled, CancellationToken ct = default)
    {
        if (!IsConnected) return false;
        bool ok = await SendBleFrameAsync(NothingProtocol.BuildSetLowLatencyFrame(enabled, NextOp()), ct).ConfigureAwait(false);
        if (ok)
        {
            _state.LowLatencyEnabled = enabled;
            RaiseState();
        }
        return ok;
    }

    public async Task<bool> SetInEarDetectionAsync(bool enabled, CancellationToken ct = default)
    {
        if (!IsConnected) return false;
        bool ok = await SendBleFrameAsync(NothingProtocol.BuildSetInEarFrame(enabled, NextOp()), ct).ConfigureAwait(false);
        if (ok)
        {
            _state.InEarDetectionEnabled = enabled;
            RaiseState();
        }
        return ok;
    }

    public async Task<bool> SetOnboardEqSlotAsync(OnboardEqSlot slot, CancellationToken ct = default)
    {
        if (!IsConnected || _state.PhysicalFlatEqSwitchLocked)
            return false;

        bool ok = await SendBleFrameAsync(NothingProtocol.BuildSetEqSlotFrame(slot, NextOp()), ct).ConfigureAwait(false);
        if (ok)
        {
            _state.OnboardEq = slot;
            RaiseState();
        }
        return ok;
    }

    public Task DisconnectAsync()
    {
        var h = Interlocked.Exchange(ref _deviceHandle, INVALID_HANDLE_VALUE);
        if (h != INVALID_HANDLE_VALUE && h != IntPtr.Zero)
        {
            try { CloseHandle(h); } catch { }
        }

        _writeChar = null;
        _notifyChar = null;
        _batteryChar = null;
        _firmwareChar = null;
        _state.IsHardwareConnected = false;
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync().ConfigureAwait(false);
        _ioLock.Dispose();
    }

    /// <summary>
    /// Feeds an incoming BLE GATT notification packet through the shared Nothing framing parser
    /// and updates Headphone (1) Pro telemetry including physical Flat EQ switch lock status.
    /// </summary>
    public void ProcessIncomingNotification(ReadOnlySpan<byte> payload)
    {
        var frames = _parser.Feed(payload);
        bool changed = false;

        foreach (var frame in frames)
        {
            if (NothingBleProtocol.TryParsePhysicalFlatEqSwitch(frame, out bool flatLocked))
            {
                _state.PhysicalFlatEqSwitchLocked = flatLocked;
                changed = true;
            }
            else if (NothingProtocol.TryParseAnc(frame, out var mode, out var level))
            {
                _state.NoiseControl = mode;
                if (mode == NoiseControlMode.Anc) _state.AncStrength = level;
                changed = true;
            }
            else if (NothingProtocol.TryParseBattery(frame, hasSeparateBuds: false, out var battery))
            {
                _state.Battery = battery;
                changed = true;
            }
            else if (NothingProtocol.TryParseLowLatency(frame, out bool ll))
            {
                _state.LowLatencyEnabled = ll;
                changed = true;
            }
            else if (NothingProtocol.TryParseInEar(frame, out bool inEar))
            {
                _state.InEarDetectionEnabled = inEar;
                changed = true;
            }
            else if (NothingProtocol.TryParseFirmware(frame, out var fw))
            {
                _state.FirmwareVersion = fw;
                changed = true;
            }
        }

        if (changed)
            RaiseState();
    }

    private async Task<bool> SendBleFrameAsync(byte[] frame, CancellationToken ct)
    {
        if (!_writeChar.HasValue || _deviceHandle == INVALID_HANDLE_VALUE)
            return false;

        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var chunks = NothingBleProtocol.ChunkForBleWrite(frame, NothingBleProtocol.DefaultBleAttPayloadSize);
            foreach (var chunk in chunks)
            {
                if (!TryWriteCharacteristic(_deviceHandle, _writeChar.Value, chunk))
                    return false;
            }
            return true;
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private async Task PollNotifyCharacteristicAsync(CancellationToken ct)
    {
        if (!_notifyChar.HasValue || _deviceHandle == INVALID_HANDLE_VALUE)
            return;

        await _ioLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (TryReadCharacteristic(_deviceHandle, _notifyChar.Value, out var data) && data.Length > 0)
            {
                ProcessIncomingNotification(data);
            }
        }
        finally
        {
            _ioLock.Release();
        }
    }

    private void DiscoverCharacteristics(IntPtr handle)
    {
        int hr = BluetoothGATTGetServices(handle, 0, null, out ushort svcCount, BLUETOOTH_GATT_FLAG_NONE);
        if (svcCount == 0) return;

        var services = new BTH_LE_GATT_SERVICE[svcCount];
        hr = BluetoothGATTGetServices(handle, svcCount, services, out _, BLUETOOTH_GATT_FLAG_NONE);
        if (hr != 0) return;

        for (int i = 0; i < services.Length; i++)
        {
            var svc = services[i];
            var svcGuid = ExtractUuid(svc.ServiceUuid);
            BluetoothGATTGetCharacteristics(handle, ref svc, 0, null, out ushort charCount, BLUETOOTH_GATT_FLAG_NONE);
            if (charCount == 0) continue;

            var chars = new BTH_LE_GATT_CHARACTERISTIC[charCount];
            if (BluetoothGATTGetCharacteristics(handle, ref svc, charCount, chars, out _, BLUETOOTH_GATT_FLAG_NONE) != 0)
                continue;

            foreach (var ch in chars)
            {
                var chGuid = ExtractUuid(ch.CharacteristicUuid);

                if (svcGuid == NothingBleProtocol.BatteryServiceUuid && chGuid == NothingBleProtocol.BatteryLevelCharUuid)
                {
                    _batteryChar = ch;
                }
                else if (svcGuid == NothingBleProtocol.DeviceInfoServiceUuid && chGuid == NothingBleProtocol.FirmwareRevisionCharUuid)
                {
                    _firmwareChar = ch;
                }
                else if (svcGuid == NothingBleProtocol.ControlServiceUuid || svcGuid == NothingBleProtocol.AltControlServiceUuid)
                {
                    if (chGuid == NothingBleProtocol.ControlWriteCharUuid || ch.IsWritable || ch.IsWritableWithoutResponse)
                        _writeChar ??= ch;
                    if (chGuid == NothingBleProtocol.ControlNotifyCharUuid || ch.IsNotifiable || ch.IsReadable)
                        _notifyChar ??= ch;
                }
            }
        }
    }

    private static string? FindBleDevicePath(string formattedMac)
    {
        string compactMac = formattedMac.Replace(":", "", StringComparison.Ordinal).ToLowerInvariant();
        if (compactMac.Length != 12) return null;

        Guid g = GuidBluetoothLeDeviceInterface;
        IntPtr devInfoSet = SetupDiGetClassDevsW(ref g, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (devInfoSet == INVALID_HANDLE_VALUE || devInfoSet == IntPtr.Zero)
            return null;

        try
        {
            var ifaceData = new SP_DEVICE_INTERFACE_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
            for (uint index = 0; SetupDiEnumDeviceInterfaces(devInfoSet, IntPtr.Zero, ref g, index, ref ifaceData); index++)
            {
                SetupDiGetDeviceInterfaceDetailW(devInfoSet, ref ifaceData, IntPtr.Zero, 0, out uint requiredSize, IntPtr.Zero);
                if (requiredSize == 0) continue;

                IntPtr detailBuf = Marshal.AllocHGlobal((int)requiredSize);
                try
                {
                    int cbSize = IntPtr.Size == 8 ? 8 : 6;
                    Marshal.WriteInt32(detailBuf, cbSize);

                    if (SetupDiGetDeviceInterfaceDetailW(devInfoSet, ref ifaceData, detailBuf, requiredSize, out _, IntPtr.Zero))
                    {
                        string devPath = Marshal.PtrToStringUni(detailBuf + 4) ?? string.Empty;
                        if (devPath.Contains(compactMac, StringComparison.OrdinalIgnoreCase))
                            return devPath;
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(detailBuf);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(devInfoSet);
        }

        return null;
    }

    private static bool TryReadCharacteristic(IntPtr handle, BTH_LE_GATT_CHARACTERISTIC ch, out byte[] value)
    {
        value = Array.Empty<byte>();
        BluetoothGATTGetCharacteristicValue(handle, ref ch, 0, IntPtr.Zero, out ushort requiredSize, BLUETOOTH_GATT_FLAG_FORCE_READ_FROM_DEVICE);
        if (requiredSize <= 4) return false;

        IntPtr buf = Marshal.AllocHGlobal(requiredSize);
        try
        {
            int hr = BluetoothGATTGetCharacteristicValue(handle, ref ch, requiredSize, buf, out _, BLUETOOTH_GATT_FLAG_FORCE_READ_FROM_DEVICE);
            if (hr != 0) return false;

            int dataLen = Marshal.ReadInt32(buf);
            if (dataLen <= 0 || dataLen > requiredSize - 4) return false;

            value = new byte[dataLen];
            Marshal.Copy(buf + 4, value, 0, dataLen);
            return true;
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    private static bool TryWriteCharacteristic(IntPtr handle, BTH_LE_GATT_CHARACTERISTIC ch, byte[] data)
    {
        int totalSize = 4 + data.Length;
        IntPtr buf = Marshal.AllocHGlobal(totalSize);
        try
        {
            Marshal.WriteInt32(buf, data.Length);
            Marshal.Copy(data, 0, buf + 4, data.Length);
            int hr = BluetoothGATTSetCharacteristicValue(handle, ref ch, buf, 0, BLUETOOTH_GATT_FLAG_NONE);
            return hr == 0;
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    private static Guid ExtractUuid(BTH_LE_UUID uuid)
    {
        if (!uuid.IsShortUuid)
            return uuid.LongUuid;

        return new Guid(uuid.ShortUuid, 0x0000, 0x1000, 0x80, 0x00, 0x00, 0x80, 0x5F, 0x9B, 0x34, 0xFB);
    }

    private byte NextOp()
    {
        _opCounter = (byte)((_opCounter + 1) & 0xFF);
        if (_opCounter == 0) _opCounter = 1;
        return _opCounter;
    }

    private void RaiseState() => StateUpdated?.Invoke(this, _state);
    private void Log(string msg) => DiagnosticLog?.Invoke(this, msg);

    [StructLayout(LayoutKind.Explicit)]
    private struct BTH_LE_UUID
    {
        [FieldOffset(0)] [MarshalAs(UnmanagedType.U1)] public bool IsShortUuid;
        [FieldOffset(4)] public ushort ShortUuid;
        [FieldOffset(4)] public Guid LongUuid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BTH_LE_GATT_SERVICE
    {
        public BTH_LE_UUID ServiceUuid;
        public ushort AttributeHandle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BTH_LE_GATT_CHARACTERISTIC
    {
        public ushort ServiceHandle;
        public BTH_LE_UUID CharacteristicUuid;
        public ushort AttributeHandle;
        public ushort CharacteristicValueHandle;
        [MarshalAs(UnmanagedType.U1)] public bool IsBroadcastable;
        [MarshalAs(UnmanagedType.U1)] public bool IsReadable;
        [MarshalAs(UnmanagedType.U1)] public bool IsWritable;
        [MarshalAs(UnmanagedType.U1)] public bool IsWritableWithoutResponse;
        [MarshalAs(UnmanagedType.U1)] public bool IsSignedWritable;
        [MarshalAs(UnmanagedType.U1)] public bool IsNotifiable;
        [MarshalAs(UnmanagedType.U1)] public bool IsIndicatable;
        [MarshalAs(UnmanagedType.U1)] public bool HasExtendedProperties;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public uint cbSize;
        public Guid InterfaceClassGuid;
        public uint Flags;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, IntPtr enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid, uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiGetDeviceInterfaceDetailW(
        IntPtr deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData, IntPtr deviceInterfaceDetailData,
        uint deviceInterfaceDetailDataSize, out uint requiredSize, IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFileW(
        string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes,
        uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("bluetoothapis.dll")]
    private static extern int BluetoothGATTGetServices(
        IntPtr hDevice, ushort servicesBufferCount, [Out] BTH_LE_GATT_SERVICE[]? servicesBuffer,
        out ushort servicesBufferActual, uint flags);

    [DllImport("bluetoothapis.dll")]
    private static extern int BluetoothGATTGetCharacteristics(
        IntPtr hDevice, ref BTH_LE_GATT_SERVICE service, ushort characteristicsBufferCount,
        [Out] BTH_LE_GATT_CHARACTERISTIC[]? characteristicsBuffer, out ushort characteristicsBufferActual, uint flags);

    [DllImport("bluetoothapis.dll")]
    private static extern int BluetoothGATTGetCharacteristicValue(
        IntPtr hDevice, ref BTH_LE_GATT_CHARACTERISTIC characteristic, ushort characteristicValueDataSize,
        IntPtr characteristicValue, out ushort characteristicValueSizeRequired, uint flags);

    [DllImport("bluetoothapis.dll")]
    private static extern int BluetoothGATTSetCharacteristicValue(
        IntPtr hDevice, ref BTH_LE_GATT_CHARACTERISTIC characteristic, IntPtr characteristicValue,
        ulong reliableWriteContext, uint flags);
}
