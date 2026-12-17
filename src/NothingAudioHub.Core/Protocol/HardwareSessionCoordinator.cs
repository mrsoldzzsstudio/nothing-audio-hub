using NothingAudioHub.Core.Diagnostics;
using NothingAudioHub.Core.Models;

namespace NothingAudioHub.Core.Protocol;

public sealed record BluetoothDiscoverySnapshot(
    IReadOnlyList<string> AllBluetoothDeviceNames,
    IReadOnlyList<DiscoveredNothingDevice> SupportedDevices,
    int? DiscoveryWin32ErrorCode = null);

/// <summary>
/// Cross-platform hardware session coordinator handling discovery logging,
/// RFCOMM-first + BLE-secondary fallback for Headphone (1) Pro (Beta),
/// unchanged RFCOMM-only routing for Headphone (1) and Ear (3),
/// USB-C audio-only detection, periodic telemetry polling, and honest Preview state ("—").
/// </summary>
public sealed class HardwareSessionCoordinator : IAsyncDisposable
{
    private readonly INothingTransport _rfcomm;
    private readonly INothingTransport _ble;
    private readonly Func<BluetoothDiscoverySnapshot> _discoverDevices;
    private readonly DiagnosticLogger _logger;
    private readonly TimeSpan _pollInterval;

    private INothingTransport? _activeTransport;
    private CancellationTokenSource? _pollCts;
    private Task? _pollTask;
    private LiveDeviceState _currentState;
    private LiveDeviceState? _lastTransportState;
    private bool _isProbing;

    public LiveDeviceState CurrentState => _currentState;
    public DiagnosticLogger Logger => _logger;

    public event EventHandler<LiveDeviceState>? StateChanged;
    public event EventHandler<string>? LogMessage;

    public HardwareSessionCoordinator(
        INothingTransport rfcomm,
        INothingTransport ble,
        Func<BluetoothDiscoverySnapshot> discoverDevices,
        DiagnosticLogger? logger = null,
        TimeSpan? pollInterval = null)
    {
        _rfcomm = rfcomm ?? throw new ArgumentNullException(nameof(rfcomm));
        _ble = ble ?? throw new ArgumentNullException(nameof(ble));
        _discoverDevices = discoverDevices ?? throw new ArgumentNullException(nameof(discoverDevices));
        _logger = logger ?? new DiagnosticLogger();
        _pollInterval = pollInterval ?? TimeSpan.FromSeconds(30);

        _currentState = CreatePreviewState(DeviceModelId.Headphone1Pro);

        _rfcomm.StateUpdated += OnTransportStateUpdated;
        _rfcomm.DiagnosticLog += (_, m) => ForwardTransportLog("RFCOMM", m);

        _ble.StateUpdated += OnTransportStateUpdated;
        _ble.DiagnosticLog += (_, m) => ForwardTransportLog("BLE", m);
    }

    public BluetoothDiscoverySnapshot DiscoverDevices()
    {
        var snapshot = _discoverDevices();
        _logger.LogDiscovery(snapshot.AllBluetoothDeviceNames, snapshot.SupportedDevices, snapshot.DiscoveryWin32ErrorCode);
        return snapshot;
    }

    public async Task<LiveDeviceState> SelectModelAndProbeAsync(DeviceModelId modelId, CancellationToken ct = default)
    {
        await StopActiveTransportAsync().ConfigureAwait(false);

        var snapshot = DiscoverDevices();
        var candidates = snapshot.SupportedDevices
            .Where(d => d.ModelId == modelId)
            .OrderByDescending(d => d.IsConnected)
            .ThenByDescending(d => d.BluetoothAddressRaw != 0)
            .ToList();

        var match = candidates.FirstOrDefault();
        if (match is null)
        {
            _logger.LogTransportAttempt(modelId, "NONE", "No paired matching device found; entering Preview mode.");
            _currentState = CreatePreviewState(modelId);
            StateChanged?.Invoke(this, _currentState);
            return _currentState;
        }

        // Headphone (1) in USB-C audio-only mode disables Bluetooth control; Equalizer APO DSP remains active
        if (modelId == DeviceModelId.Headphone1 && match.IsUsbCAudioActive && !match.IsConnected)
        {
            _logger.LogTransportAttempt(modelId, "USB-C", $"Detected USB-C audio-only mode for \"{match.Name}\".");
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

        // Task 1 & Task 8:
        // - Headphone (1) and Ear (3): RFCOMM ONLY (unchanged behavior).
        // - Headphone (1) Pro (Beta): RFCOMM FIRST (SDP by UUID -> channel 15 fallback), BLE ONLY as secondary attempt if RFCOMM fails.
        bool anyControlBusy = false;
        _isProbing = true;
        try
        {
            foreach (var candidate in candidates)
            {
                if (modelId == DeviceModelId.Headphone1Pro)
                {
                    if (await TryConnectTransportAsync(_rfcomm, "RFCOMM (primary)", candidate, ct).ConfigureAwait(false))
                    {
                        return _currentState;
                    }
                    anyControlBusy |= _lastTransportState?.ControlChannelBusy ?? false;

                    _logger.LogTransportAttempt(modelId, "BLE", $"RFCOMM did not establish a verified session for \"{candidate.Name}\"; attempting secondary BLE GATT transport.");

                    if (await TryConnectTransportAsync(_ble, "BLE (secondary)", candidate, ct).ConfigureAwait(false))
                    {
                        return _currentState;
                    }
                    anyControlBusy |= _lastTransportState?.ControlChannelBusy ?? false;
                }
                else
                {
                    if (await TryConnectTransportAsync(_rfcomm, "RFCOMM", candidate, ct).ConfigureAwait(false))
                    {
                        return _currentState;
                    }
                    anyControlBusy |= _lastTransportState?.ControlChannelBusy ?? false;
                }
            }
        }
        finally
        {
            _isProbing = false;
        }

        // No transport obtained a verified reply -> honest Preview fallback (preserving ControlChannelBusy hint if observed)
        _logger.LogTransportAttempt(modelId, "PREVIEW", $"All transport attempts failed for \"{match.Name}\"; falling back to Preview mode (channelBusy={anyControlBusy}).");
        _currentState = CreatePreviewState(modelId);
        _currentState.ControlChannelBusy = anyControlBusy;
        StateChanged?.Invoke(this, _currentState);
        return _currentState;
    }

    private async Task<bool> TryConnectTransportAsync(
        INothingTransport transport,
        string transportLabel,
        DiscoveredNothingDevice device,
        CancellationToken ct)
    {
        _lastTransportState = null;
        _activeTransport = transport;
        _logger.LogTransportAttempt(device.ModelId, transportLabel, $"Probing \"{device.Name}\" (btConnected={device.IsConnected}, usbC={device.IsUsbCAudioActive}).");

        bool connected;
        try
        {
            connected = await transport.ConnectAsync(device, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(transportLabel, ex.HResult, $"ConnectAsync threw {ex.GetType().Name}: {ex.Message}");
            connected = false;
        }

        // Task 3 defense-in-depth: require BOTH ConnectAsync == true AND transport.IsConnected == true
        if (connected && transport.IsConnected)
        {
            if (_lastTransportState is not null && _lastTransportState.IsHardwareConnected)
            {
                _currentState = _lastTransportState;
            }
            else
            {
                _currentState = new LiveDeviceState
                {
                    ModelId = device.ModelId,
                    Transport = transport.TransportType,
                    IsHardwareConnected = true,
                    DeviceAddress = device.Address,
                    FirmwareVersion = "—",
                    Battery = new BatteryStatus { HasSeparateBuds = device.ModelId == DeviceModelId.Ear3 }
                };
            }

            _isProbing = false;
            StateChanged?.Invoke(this, _currentState);
            await transport.RefreshTelemetryAsync(ct).ConfigureAwait(false);
            StartPollingLoop(transport);
            return true;
        }

        // Clean up failed transport before any fallback attempt
        try
        {
            await transport.DisconnectAsync().ConfigureAwait(false);
        }
        catch
        {
            // Ignore cleanup errors on failed transport
        }

        _activeTransport = null;
        return false;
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
                    await Task.Delay(_pollInterval, ct).ConfigureAwait(false);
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
        if (!ReferenceEquals(sender, _activeTransport))
            return;

        _lastTransportState = state;

        // While actively probing/falling back, suppress transient Preview emissions until probing finishes.
        if (_isProbing && !state.IsHardwareConnected)
            return;

        _currentState = state;
        StateChanged?.Invoke(this, state);
    }

    private void ForwardTransportLog(string transportTag, string message)
    {
        _logger.LogInfo(transportTag, message);
        LogMessage?.Invoke(this, $"[{transportTag}] {DiagnosticLogger.SanitizeNoMacAddresses(message)}");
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

    /// <summary>
    /// Creates an honest Preview state with "—" placeholders instead of fake battery percentages or firmware values.
    /// </summary>
    public static LiveDeviceState CreatePreviewState(DeviceModelId modelId) => new()
    {
        ModelId = modelId,
        Transport = ConnectionTransport.Preview,
        IsHardwareConnected = false,
        FirmwareVersion = "—",
        Battery = new BatteryStatus
        {
            SinglePercent = null,
            LeftPercent = null,
            RightPercent = null,
            CasePercent = null,
            HasSeparateBuds = modelId == DeviceModelId.Ear3
        },
        NoiseControl = NoiseControlMode.Anc,
        AncStrength = modelId == DeviceModelId.Headphone1 ? AncLevel.High : AncLevel.Adaptive,
        LowLatencyEnabled = false,
        InEarDetectionEnabled = true,
        PhysicalFlatEqSwitchLocked = false
    };

    public async ValueTask DisposeAsync()
    {
        await StopActiveTransportAsync().ConfigureAwait(false);
        await _rfcomm.DisposeAsync().ConfigureAwait(false);
        await _ble.DisposeAsync().ConfigureAwait(false);
    }
}
