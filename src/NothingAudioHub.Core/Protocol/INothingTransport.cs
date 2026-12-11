using NothingAudioHub.Core.Models;

namespace NothingAudioHub.Core.Protocol;

public sealed record DiscoveredNothingDevice(
    DeviceModelId ModelId,
    string Name,
    string Address,
    ulong BluetoothAddressRaw,
    bool IsConnected,
    bool IsBleCapable,
    bool IsUsbCAudioActive);

public interface INothingTransport : IAsyncDisposable
{
    ConnectionTransport TransportType { get; }
    bool IsConnected { get; }

    event EventHandler<LiveDeviceState>? StateUpdated;
    event EventHandler<string>? DiagnosticLog;

    Task<bool> ConnectAsync(DiscoveredNothingDevice device, CancellationToken ct = default);
    Task DisconnectAsync();
    Task RefreshTelemetryAsync(CancellationToken ct = default);
    Task<bool> SetNoiseControlAsync(NoiseControlMode mode, AncLevel level, CancellationToken ct = default);
    Task<bool> SetLowLatencyAsync(bool enabled, CancellationToken ct = default);
    Task<bool> SetInEarDetectionAsync(bool enabled, CancellationToken ct = default);
    Task<bool> SetOnboardEqSlotAsync(OnboardEqSlot slot, CancellationToken ct = default);
}
