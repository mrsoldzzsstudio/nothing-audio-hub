namespace NothingAudioHub.Core.Models;

public enum NoiseControlMode
{
    Anc,
    Transparency,
    Off
}

public enum AncLevel
{
    High,
    Mid,
    Low,
    Adaptive
}

public enum ConnectionTransport
{
    Preview,
    BluetoothRfcomm,
    BluetoothBle,
    UsbCDspOnly
}

public enum OnboardEqSlot : byte
{
    Balanced = 0x00,
    Voice = 0x01,
    MoreTreble = 0x02,
    MoreBass = 0x03,
    Custom = 0x05,
    Advanced = 0x06
}

public enum NoticeSeverity
{
    None,
    Info,
    Warning
}

public sealed record DeviceConnectionNotice(
    NoticeSeverity Severity,
    string Code,
    string Title,
    string Message)
{
    public static DeviceConnectionNotice Empty { get; } =
        new(NoticeSeverity.None, string.Empty, string.Empty, string.Empty);

    public bool IsVisible => Severity != NoticeSeverity.None && !string.IsNullOrWhiteSpace(Message);
}

public sealed class BatteryStatus
{
    public int? SinglePercent { get; set; }
    public int? LeftPercent { get; set; }
    public int? RightPercent { get; set; }
    public int? CasePercent { get; set; }
    public bool IsCharging { get; set; }
    public bool HasSeparateBuds { get; set; }

    public int? HeadlinePercent
    {
        get
        {
            if (!HasSeparateBuds)
                return SinglePercent;

            if (LeftPercent.HasValue && RightPercent.HasValue)
                return Math.Min(LeftPercent.Value, RightPercent.Value);

            return LeftPercent ?? RightPercent ?? CasePercent;
        }
    }

    public string FormatHeadline()
    {
        var pct = HeadlinePercent;
        return pct.HasValue ? $"{pct.Value}%" : "--%";
    }

    public string FormatDetail()
    {
        if (!HasSeparateBuds)
        {
            if (!SinglePercent.HasValue) return "BATTERY N/A";
            return IsCharging ? $"{SinglePercent.Value}% CHG" : $"{SinglePercent.Value}%";
        }

        var parts = new List<string>(3);
        if (LeftPercent.HasValue) parts.Add($"L {LeftPercent.Value}%");
        if (RightPercent.HasValue) parts.Add($"R {RightPercent.Value}%");
        if (CasePercent.HasValue) parts.Add($"CASE {CasePercent.Value}%");
        return parts.Count > 0 ? string.Join(" · ", parts) : "BUDS STANDBY";
    }
}

public sealed class LiveDeviceState
{
    public DeviceModelId ModelId { get; set; } = DeviceModelId.Headphone1Pro;
    public ConnectionTransport Transport { get; set; } = ConnectionTransport.Preview;
    public bool IsHardwareConnected { get; set; }
    public string DeviceAddress { get; set; } = string.Empty;
    public string FirmwareVersion { get; set; } = "PREVIEW";
    public string SerialNumber { get; set; } = string.Empty;
    public BatteryStatus Battery { get; set; } = new();
    public NoiseControlMode NoiseControl { get; set; } = NoiseControlMode.Anc;
    public AncLevel AncStrength { get; set; } = AncLevel.Adaptive;
    public bool LowLatencyEnabled { get; set; }
    public bool InEarDetectionEnabled { get; set; } = true;
    public OnboardEqSlot OnboardEq { get; set; } = OnboardEqSlot.Balanced;
    public bool PhysicalFlatEqSwitchLocked { get; set; }
    public bool UsbCAudioActive { get; set; }
    public bool ControlChannelBusy { get; set; }
}
