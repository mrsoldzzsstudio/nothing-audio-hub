using System.Text.Json.Serialization;

namespace NothingAudioHub.Core.Models;

public enum DeviceModelId
{
    Headphone1Pro,
    Headphone1,
    Ear3
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PeqFilterType
{
    PK,
    LS,
    HS
}

public sealed record AcousticPoint(
    [property: JsonPropertyName("hz")] double Hz,
    [property: JsonPropertyName("db")] double Db);

public sealed class PeqBand
{
    [JsonPropertyName("filterType")]
    public PeqFilterType FilterType { get; set; } = PeqFilterType.PK;

    [JsonPropertyName("frequencyHz")]
    public double FrequencyHz { get; set; } = 1000.0;

    [JsonPropertyName("gainDb")]
    public double GainDb { get; set; } = 0.0;

    [JsonPropertyName("q")]
    public double Q { get; set; } = 1.0;

    public PeqBand Clone() => new()
    {
        FilterType = FilterType,
        FrequencyHz = FrequencyHz,
        GainDb = GainDb,
        Q = Q
    };
}

public sealed class EqPreset
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("index")]
    public int Index { get; set; }

    [JsonPropertyName("code")]
    public string Code { get; set; } = "01";

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("acousticDescription")]
    public string AcousticDescription { get; set; } = string.Empty;

    [JsonPropertyName("preampDb")]
    public double PreampDb { get; set; }

    [JsonPropertyName("bands")]
    public List<PeqBand> Bands { get; set; } = new();

    [JsonIgnore]
    public string DisplayTitle => $"{Code} {Name}";
}

public sealed class DeviceProfile
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("shortName")]
    public string ShortName { get; set; } = string.Empty;

    [JsonPropertyName("formFactor")]
    public string FormFactor { get; set; } = string.Empty;

    [JsonPropertyName("driverSpec")]
    public string DriverSpec { get; set; } = string.Empty;

    [JsonPropertyName("bluetoothVersion")]
    public string BluetoothVersion { get; set; } = string.Empty;

    [JsonPropertyName("controlChannel")]
    public string ControlChannel { get; set; } = "RFCOMM";

    [JsonPropertyName("wiredSupport")]
    public string WiredSupport { get; set; } = string.Empty;

    [JsonPropertyName("batteryRating")]
    public string BatteryRating { get; set; } = string.Empty;

    [JsonPropertyName("hasPhysicalFlatEqSwitch")]
    public bool HasPhysicalFlatEqSwitch { get; set; }

    [JsonPropertyName("hasCaseBattery")]
    public bool HasCaseBattery { get; set; }

    [JsonPropertyName("usbCDisablesBluetoothControl")]
    public bool UsbCDisablesBluetoothControl { get; set; }

    [JsonPropertyName("bluetoothNamePatterns")]
    public List<string> BluetoothNamePatterns { get; set; } = new();

    [JsonPropertyName("soundGuysScore")]
    public double SoundGuysScore { get; set; }

    [JsonPropertyName("mdaqsScore")]
    public double MdaqsScore { get; set; }

    [JsonPropertyName("ancScore")]
    public double AncScore { get; set; }

    [JsonPropertyName("stockSummary")]
    public string StockSummary { get; set; } = string.Empty;

    [JsonPropertyName("stockFrequencyResponse")]
    public List<AcousticPoint> StockFrequencyResponse { get; set; } = new();

    [JsonPropertyName("presets")]
    public List<EqPreset> Presets { get; set; } = new();

    [JsonIgnore]
    public DeviceModelId ModelId => Id switch
    {
        "headphone-1-pro" => DeviceModelId.Headphone1Pro,
        "headphone-1" => DeviceModelId.Headphone1,
        "ear-3" => DeviceModelId.Ear3,
        _ => throw new InvalidOperationException($"Unsupported device id: {Id}")
    };
}

public sealed class AcousticDatabase
{
    [JsonPropertyName("schemaVersion")]
    public string SchemaVersion { get; set; } = "1.0";

    [JsonPropertyName("project")]
    public string Project { get; set; } = "NOTHING AUDIO HUB";

    [JsonPropertyName("author")]
    public string Author { get; set; } = "MRSOLDZ.STUDIO";

    [JsonPropertyName("measurementSource")]
    public string MeasurementSource { get; set; } = string.Empty;

    [JsonPropertyName("disclaimer")]
    public string Disclaimer { get; set; } = string.Empty;

    [JsonPropertyName("referenceTarget")]
    public List<AcousticPoint> ReferenceTarget { get; set; } = new();

    [JsonPropertyName("devices")]
    public List<DeviceProfile> Devices { get; set; } = new();
}

public sealed class UserPresetRecord
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];

    [JsonPropertyName("deviceId")]
    public string DeviceId { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = "USER CUSTOM";

    [JsonPropertyName("savedAtUtc")]
    public DateTime SavedAtUtc { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("bands")]
    public List<PeqBand> Bands { get; set; } = new();
}
