using NothingAudioHub.Core.Models;

namespace NothingAudioHub.Core.Protocol;

/// <summary>
/// Evaluates hardware connection edge cases and surfaces crisp, non-intrusive guidance banners
/// for Nothing Headphone (1) Pro, Headphone (1), and Ear (3).
/// </summary>
public static class ConnectionGuard
{
    public const string HintControlChannelBusy =
        "Close Nothing X on your phone to allow PC control";

    public const string HintHeadphone1UsbC =
        "USB-C Audio Mode — Bluetooth control inactive, Equalizer APO DSP active";

    public const string HintFlatEqSwitchLocked =
        "Physical Flat EQ switch active — Onboard EQ & Transparency locked on Headphone (1) Pro";

    public const string HintNotConnected =
        "Headphone not connected";

    public const string HintPreviewMode = HintNotConnected;

    public const string HintPreviewModeProBeta =
        "Headphone (1) Pro support is in beta.";

    /// <summary>
    /// Distinguishes a genuine busy Bluetooth control channel (e.g., mobile Nothing X holding
    /// the single SPP/GATT control slot on an actively connected device) from a headphone that
    /// is simply powered off, out of range, or not connected.
    /// </summary>
    public static bool IsRealBusyControlChannel(
        bool isDeviceBluetoothConnected,
        bool isUsbCAudioActive,
        int errorCode,
        bool isBleTransport = false)
    {
        if (!isDeviceBluetoothConnected || isUsbCAudioActive)
            return false;

        if (isBleTransport)
            return errorCode is 5 or 32; // ERROR_ACCESS_DENIED / ERROR_SHARING_VIOLATION

        // Only treat active refusal / in-use / access errors on a connected device as busy.
        // WSAETIMEDOUT (10060) and WSAEHOSTDOWN (10064) indicate a disconnected/powered-off headphone.
        return errorCode is 10013 or 10048 or 10061;
    }

    /// <summary>
    /// Classifies a Bluetooth device display name into one of the 3 supported flagship Nothing models.
    /// </summary>
    public static DeviceModelId? MatchSupportedModel(string? deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName))
            return null;

        string normalized = deviceName.Trim();

        // Check Headphone (1) Pro BEFORE Headphone (1) so prefix match does not collide!
        if (normalized.Contains("Headphone (1) Pro", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("Headphone(1) Pro", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("Headphone 1 Pro", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("HP1 Pro", StringComparison.OrdinalIgnoreCase))
        {
            return DeviceModelId.Headphone1Pro;
        }

        if (normalized.Contains("Headphone (1)", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("Headphone(1)", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("Headphone 1", StringComparison.OrdinalIgnoreCase))
        {
            return DeviceModelId.Headphone1;
        }

        if (normalized.Contains("Ear (3)", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("Ear(3)", StringComparison.OrdinalIgnoreCase)
            || normalized.Contains("Ear 3", StringComparison.OrdinalIgnoreCase))
        {
            return DeviceModelId.Ear3;
        }

        return null;
    }

    /// <summary>
    /// Evaluates the active device state and returns the highest-priority user notice (if any).
    /// </summary>
    public static DeviceConnectionNotice EvaluateNotice(LiveDeviceState state)
    {
        if (state.ModelId == DeviceModelId.Headphone1Pro && state.PhysicalFlatEqSwitchLocked)
        {
            return new DeviceConnectionNotice(
                NoticeSeverity.Warning,
                "FLAT_EQ_LOCK",
                "FLAT EQ SWITCH",
                HintFlatEqSwitchLocked);
        }

        if (state.ModelId == DeviceModelId.Headphone1
            && (state.UsbCAudioActive || state.Transport == ConnectionTransport.UsbCDspOnly))
        {
            return new DeviceConnectionNotice(
                NoticeSeverity.Info,
                "USBC_AUDIO_MODE",
                "USB-C AUDIO",
                HintHeadphone1UsbC);
        }

        if (state.ControlChannelBusy)
        {
            return new DeviceConnectionNotice(
                NoticeSeverity.Warning,
                "CONTROL_BUSY",
                "CHANNEL BUSY",
                HintControlChannelBusy);
        }

        if (!state.IsHardwareConnected && state.Transport == ConnectionTransport.Preview)
        {
            string message = state.ModelId == DeviceModelId.Headphone1Pro
                ? HintPreviewModeProBeta
                : HintNotConnected;

            return new DeviceConnectionNotice(
                NoticeSeverity.Info,
                "PREVIEW",
                state.ModelId == DeviceModelId.Headphone1Pro ? "BETA" : "NOT CONNECTED",
                message);
        }

        return DeviceConnectionNotice.Empty;
    }

    /// <summary>
    /// Formats the compact header connection status pill label.
    /// </summary>
    public static string FormatTransportPill(LiveDeviceState state) => state.Transport switch
    {
        ConnectionTransport.BluetoothBle => "BT BLE",
        ConnectionTransport.BluetoothRfcomm => "BT RFCOMM",
        ConnectionTransport.UsbCDspOnly => "USB-C DSP",
        _ => "PREVIEW"
    };

    /// <summary>
    /// Returns true when the physical Flat EQ switch on Headphone (1) Pro blocks a control action.
    /// </summary>
    public static bool IsControlLockedByFlatEqSwitch(LiveDeviceState state, NoiseControlMode requestedMode) =>
        state.ModelId == DeviceModelId.Headphone1Pro
        && state.PhysicalFlatEqSwitchLocked
        && requestedMode == NoiseControlMode.Transparency;
}
