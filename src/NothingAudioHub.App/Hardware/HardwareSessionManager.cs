using NothingAudioHub.Core.Diagnostics;
using NothingAudioHub.Core.Models;
using NothingAudioHub.Core.Protocol;

namespace NothingAudioHub.App.Hardware;

/// <summary>
/// Windows hardware session manager wiring NothingRfcommClient (primary for all 3 models,
/// including Headphone (1) Pro Beta), NothingBleClient (secondary fallback for Pro),
/// WindowsBluetoothDiscovery, and MAC-free file diagnostics.
/// </summary>
public sealed class HardwareSessionManager : IAsyncDisposable
{
    private readonly HardwareSessionCoordinator _coordinator;

    public LiveDeviceState CurrentState => _coordinator.CurrentState;
    public DiagnosticLogger Logger => _coordinator.Logger;

    public event EventHandler<LiveDeviceState>? StateChanged
    {
        add => _coordinator.StateChanged += value;
        remove => _coordinator.StateChanged -= value;
    }

    public event EventHandler<string>? LogMessage
    {
        add => _coordinator.LogMessage += value;
        remove => _coordinator.LogMessage -= value;
    }

    public HardwareSessionManager(DiagnosticLogger? logger = null)
    {
        var diagLogger = logger ?? new DiagnosticLogger();
        diagLogger.EnsureLogFileExists("NOTHING AUDIO HUB v1.1.4");

        var rfcomm = new NothingRfcommClient(diagLogger);
        var ble = new NothingBleClient(diagLogger);

        _coordinator = new HardwareSessionCoordinator(
            rfcomm,
            ble,
            WindowsBluetoothDiscovery.EnumerateDevicesWithDiagnostics,
            diagLogger);
    }

    public BluetoothDiscoverySnapshot DiscoverDevices() =>
        _coordinator.DiscoverDevices();

    public Task<LiveDeviceState> SelectModelAndProbeAsync(DeviceModelId modelId, CancellationToken ct = default) =>
        _coordinator.SelectModelAndProbeAsync(modelId, ct);

    public Task<bool> SetNoiseControlAsync(NoiseControlMode mode, AncLevel level, CancellationToken ct = default) =>
        _coordinator.SetNoiseControlAsync(mode, level, ct);

    public Task<bool> SetLowLatencyAsync(bool enabled, CancellationToken ct = default) =>
        _coordinator.SetLowLatencyAsync(enabled, ct);

    public Task<bool> SetInEarDetectionAsync(bool enabled, CancellationToken ct = default) =>
        _coordinator.SetInEarDetectionAsync(enabled, ct);

    public Task<bool> SetOnboardEqSlotAsync(OnboardEqSlot slot, CancellationToken ct = default) =>
        _coordinator.SetOnboardEqSlotAsync(slot, ct);

    public void ToggleSimulatedFlatEqSwitch() =>
        _coordinator.ToggleSimulatedFlatEqSwitch();

    public static LiveDeviceState CreatePreviewState(DeviceModelId modelId) =>
        HardwareSessionCoordinator.CreatePreviewState(modelId);

    public ValueTask DisposeAsync() =>
        _coordinator.DisposeAsync();
}
