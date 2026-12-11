using NothingAudioHub.Core.Models;
using NothingAudioHub.Core.Protocol;

namespace NothingAudioHub.App.Hardware;

/// <summary>
/// Orchestrates hardware discovery, RFCOMM/BLE transport lifecycle, periodic telemetry polling,
/// USB-C fallback detection, and instant Offline / Preview mode.
/// </summary>
public sealed class HardwareSessionManager : IAsyncDisposable
{
    private readonly NothingRfcommClient _rfcomm = new();
    private readonly NothingBleClient _ble = new();

    private INothingTransport? _activeTransport;
    private CancellationTokenSource? _pollCts;
    private Task? _pollTask;
    private LiveDeviceState _currentState;

    public LiveDeviceState CurrentState => _currentState;

    public event EventHandler<LiveDeviceState>? StateChanged;
    public event EventHandler<string>? LogMessage;

    public HardwareSessionManager()
    {
        _currentState = CreatePreviewState(DeviceModelId.Headphone1Pro);

        _rfcomm.StateUpdated += OnTransportStateUpdated;
        _rfcomm.DiagnosticLog += (_, m) => LogMessage?.Invoke(this, $"[RFCOMM] {m}");

        _ble.StateUpdated += OnTransportStateUpdated;
        _ble.DiagnosticLog += (_, m) => LogMessage?.Invoke(this, $"[BLE] {m}");
    }

    public async Task<LiveDeviceState> SelectModelAndProbeAsync(DeviceModelId modelId, CancellationToken ct = default)
    {
        await StopActiveTransportAsync().ConfigureAwait(false);

        var discovered = WindowsBluetoothDiscovery.EnumerateSupportedDevices();
        var match = discovered.FirstOrDefault(d => d.ModelId == modelId);

        if (match is null)
        {
            _currentState = CreatePreviewState(modelId);
            StateChanged?.Invoke(this, _currentState);
            return _currentState;
        }

        // Headphone (1) in USB-C audio-only mode disables Bluetooth control; Equalizer APO DSP remains active
        if (modelId == DeviceModelId.Headphone1 && match.IsUsbCAudioActive && !match.IsConnected)
        {
            _currentState = new LiveDeviceState
            {
                ModelId = modelId,
                Transport = ConnectionTransport.UsbCDspOnly,
                IsHardwareConnected = false,
                UsbCAudioActive = true,
                DeviceAddress = match.Address,
                FirmwareVersion = "USB-C DAC",
                Battery = new BatteryStatus { SinglePercent = null, HasSeparateBuds = false },
                NoiseControl = NoiseControlMode.Anc,
                AncStrength = AncLevel.High
            };
            StateChanged?.Invoke(this, _currentState);
            return _currentState;
        }

        INothingTransport transport = modelId == DeviceModelId.Headphone1Pro ? _ble : _rfcomm;
        _activeTransport = transport;

        bool connected = await transport.ConnectAsync(match, ct).ConfigureAwait(false);
        if (connected)
        {
            await transport.RefreshTelemetryAsync(ct).ConfigureAwait(false);
            StartPollingLoop(transport);
        }
        else if (_currentState.ModelId != modelId)
        {
            _currentState = CreatePreviewState(modelId);
            StateChanged?.Invoke(this, _currentState);
        }

        return _currentState;
    }

    public async Task<bool> SetNoiseControlAsync(NoiseControlMode mode, AncLevel level, CancellationToken ct = default)
    {
        if (ConnectionGuard.IsControlLockedByFlatEqSwitch(_currentState, mode))
            return false;

        if (_activeTransport is not null && _activeTransport.IsConnected)
        {
            return await _activeTransport.SetNoiseControlAsync(mode, level, ct).ConfigureAwait(false);
        }

        // Preview / Offline interactive state
        _currentState.NoiseControl = mode;
        if (mode == NoiseControlMode.Anc) _currentState.AncStrength = level;
        StateChanged?.Invoke(this, _currentState);
        return true;
    }

    public async Task<bool> SetLowLatencyAsync(bool enabled, CancellationToken ct = default)
    {
        if (_activeTransport is not null && _activeTransport.IsConnected)
        {
            return await _activeTransport.SetLowLatencyAsync(enabled, ct).ConfigureAwait(false);
        }

        _currentState.LowLatencyEnabled = enabled;
        StateChanged?.Invoke(this, _currentState);
        return true;
    }

    public async Task<bool> SetInEarDetectionAsync(bool enabled, CancellationToken ct = default)
    {
        if (_activeTransport is not null && _activeTransport.IsConnected)
        {
            return await _activeTransport.SetInEarDetectionAsync(enabled, ct).ConfigureAwait(false);
        }

        _currentState.InEarDetectionEnabled = enabled;
        StateChanged?.Invoke(this, _currentState);
        return true;
    }

    public async Task<bool> SetOnboardEqSlotAsync(OnboardEqSlot slot, CancellationToken ct = default)
    {
        if (_currentState.PhysicalFlatEqSwitchLocked)
            return false;

        if (_activeTransport is not null && _activeTransport.IsConnected)
        {
            return await _activeTransport.SetOnboardEqSlotAsync(slot, ct).ConfigureAwait(false);
        }

        _currentState.OnboardEq = slot;
        StateChanged?.Invoke(this, _currentState);
        return true;
    }

    /// <summary>
    /// Allows inspecting Headphone (1) Pro Flat EQ hardware switch lock behavior in Preview mode.
    /// </summary>
    public void ToggleSimulatedFlatEqSwitch()
    {
        if (_currentState.IsHardwareConnected || _currentState.ModelId != DeviceModelId.Headphone1Pro)
            return;

        _currentState.PhysicalFlatEqSwitchLocked = !_currentState.PhysicalFlatEqSwitchLocked;
        if (_currentState.PhysicalFlatEqSwitchLocked && _currentState.NoiseControl == NoiseControlMode.Transparency)
        {
            _currentState.NoiseControl = NoiseControlMode.Off;
        }
        StateChanged?.Invoke(this, _currentState);
    }

    private void StartPollingLoop(INothingTransport transport)
    {
        _pollCts?.Cancel();
        _pollCts?.Dispose();
        _pollCts = new CancellationTokenSource();
        var ct = _pollCts.Token;

        _pollTask = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested && transport.IsConnected)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
                    if (transport.IsConnected)
                        await transport.RefreshTelemetryAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    // Continue resiliently
                }
            }
        }, ct);
    }

    private void OnTransportStateUpdated(object? sender, LiveDeviceState state)
    {
        _currentState = state;
        StateChanged?.Invoke(this, state);
    }

    private async Task StopActiveTransportAsync()
    {
        if (_pollCts is not null)
        {
            try { _pollCts.Cancel(); } catch { }
        }
        if (_pollTask is not null)
        {
            try { await Task.WhenAny(_pollTask, Task.Delay(250)).ConfigureAwait(false); } catch { }
            _pollTask = null;
        }
        _pollCts?.Dispose();
        _pollCts = null;

        if (_activeTransport is not null)
        {
            await _activeTransport.DisconnectAsync().ConfigureAwait(false);
            _activeTransport = null;
        }
    }

    public static LiveDeviceState CreatePreviewState(DeviceModelId modelId) => modelId switch
    {
        DeviceModelId.Headphone1Pro => new LiveDeviceState
        {
            ModelId = DeviceModelId.Headphone1Pro,
            Transport = ConnectionTransport.Preview,
            IsHardwareConnected = false,
            FirmwareVersion = "PREVIEW · BT 6.1",
            Battery = new BatteryStatus { SinglePercent = 84, HasSeparateBuds = false },
            NoiseControl = NoiseControlMode.Anc,
            AncStrength = AncLevel.Adaptive,
            LowLatencyEnabled = false,
            InEarDetectionEnabled = true,
            PhysicalFlatEqSwitchLocked = false
        },
        DeviceModelId.Headphone1 => new LiveDeviceState
        {
            ModelId = DeviceModelId.Headphone1,
            Transport = ConnectionTransport.Preview,
            IsHardwareConnected = false,
            FirmwareVersion = "PREVIEW · BT 5.4",
            Battery = new BatteryStatus { SinglePercent = 92, HasSeparateBuds = false },
            NoiseControl = NoiseControlMode.Anc,
            AncStrength = AncLevel.High,
            LowLatencyEnabled = false,
            InEarDetectionEnabled = true
        },
        DeviceModelId.Ear3 => new LiveDeviceState
        {
            ModelId = DeviceModelId.Ear3,
            Transport = ConnectionTransport.Preview,
            IsHardwareConnected = false,
            FirmwareVersion = "PREVIEW · BT 5.4",
            Battery = new BatteryStatus
            {
                LeftPercent = 88,
                RightPercent = 86,
                CasePercent = 74,
                HasSeparateBuds = true
            },
            NoiseControl = NoiseControlMode.Anc,
            AncStrength = AncLevel.Adaptive,
            LowLatencyEnabled = false,
            InEarDetectionEnabled = true
        },
        _ => new LiveDeviceState { ModelId = modelId }
    };

    public async ValueTask DisposeAsync()
    {
        await StopActiveTransportAsync().ConfigureAwait(false);
        await _rfcomm.DisposeAsync().ConfigureAwait(false);
        await _ble.DisposeAsync().ConfigureAwait(false);
    }
}
