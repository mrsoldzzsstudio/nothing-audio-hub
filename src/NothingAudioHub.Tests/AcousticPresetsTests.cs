using NothingAudioHub.Core.Dsp;
using NothingAudioHub.Core.Models;
using Xunit;

namespace NothingAudioHub.Tests;

public sealed class AcousticPresetsTests
{
    private readonly AcousticDatabase _db;

    public AcousticPresetsTests()
    {
        var repo = new AcousticProfileRepository();
        _db = repo.LoadDatabase();
    }

    [Fact]
    public void Database_ContainsExactlyThreeFlagshipModelsAndV11Schema()
    {
        Assert.Equal("1.1", _db.SchemaVersion);
        Assert.Equal(3, _db.Devices.Count);
        Assert.Contains(_db.Devices, d => d.Id == "headphone-1-pro" && d.ControlChannel == "RFCOMM / BLE (Beta)" && d.HasPhysicalFlatEqSwitch);
        Assert.Contains(_db.Devices, d => d.Id == "headphone-1" && d.ControlChannel == "RFCOMM" && d.UsbCDisablesBluetoothControl);
        Assert.Contains(_db.Devices, d => d.Id == "ear-3" && d.ControlChannel == "RFCOMM" && d.HasCaseBattery);
        Assert.Contains("MRSOLDZ.STUDIO", _db.Disclaimer);
        Assert.Contains("SoundGuys B&K 5128", _db.Disclaimer);
    }

    [Fact]
    public void All16CommunityPresets_MatchExactRosterAndHaveClipFreePreamp()
    {
        var expectedByModel = new Dictionary<string, string[]>
        {
            ["headphone-1"] = new[]
            {
                "SOUNDGUYS HOUSE",
                "DMS / LTT LABS",
                "HARMAN (1)",
                "SEROTONIN (1)",
                "V14 ULTIMATE",
                "GAME"
            },
            ["headphone-1-pro"] = new[]
            {
                "SOUNDGUYS 5128",
                "DUAL-DRIVER FIX",
                "METROPOLIS FLAT",
                "BASSYVERB V4",
                "WARM STUDIO"
            },
            ["ear-3"] = new[]
            {
                "HARMAN (3)",
                "STUDIO DELTA",
                "MICRO (3)",
                "SUPERNOVA",
                "RIOT / ROCK (3)"
            }
        };

        var grid = BiquadCalculator.GenerateLogFrequencyGrid(481);
        int totalPresets = 0;

        foreach (var device in _db.Devices)
        {
            Assert.True(expectedByModel.TryGetValue(device.Id, out var expectedNames));
            Assert.Equal(expectedNames!.Length, device.Presets.Count);
            Assert.True(device.StockFrequencyResponse.Count >= 17, $"{device.Name} missing B&K 5128 points.");

            for (int i = 0; i < expectedNames.Length; i++)
            {
                var preset = device.Presets[i];
                totalPresets++;

                Assert.Equal($"0{i + 1}", preset.Code);
                Assert.Equal(expectedNames[i], preset.Name);
                Assert.False(string.IsNullOrWhiteSpace(preset.AcousticDescription));
                Assert.Equal(8, preset.Bands.Count);

                foreach (var band in preset.Bands)
                {
                    Assert.InRange(band.FrequencyHz, 20.0, 20000.0);
                    Assert.InRange(band.GainDb, -12.0, 12.0);
                    Assert.InRange(band.Q, 0.3, 10.0);
                }

                // Exact preamp headroom math must prevent clipping at every frequency from 20Hz to 20kHz
                double computedPreamp = BiquadCalculator.ComputeRequiredPreampDb(preset.Bands);
                double peakBoost = BiquadCalculator.ComputePeakPositiveGainDb(preset.Bands);
                Assert.Equal(computedPreamp, preset.PreampDb);
                Assert.True(preset.PreampDb <= 0.0, $"{device.Id}/{preset.Id} preamp must never be positive.");
                Assert.True(peakBoost + preset.PreampDb <= -0.15);

                foreach (double hz in grid)
                {
                    double netDb = BiquadCalculator.EvaluateCompositeEqDb(preset.Bands, hz) + preset.PreampDb;
                    Assert.True(netDb <= -0.15,
                        $"Clipping headroom violated on {device.Id}/{preset.Id} at {hz:0.0}Hz: net {netDb:+0.00} dB");
                }
            }
        }

        Assert.Equal(16, totalPresets);
    }

    [Fact]
    public void FlagshipCommunityPresets_CorrectMeasuredStockFlawsForEachModel()
    {
        // 1. Ear (3) HARMAN (3): tame 20-80Hz bloat, lift 250-630Hz scoop, smooth 3.15kHz shout, lift 10kHz air
        var ear3 = _db.Devices.Single(d => d.Id == "ear-3");
        var harman3 = ear3.Presets[0].Bands;
        Assert.InRange(BiquadCalculator.EvaluateCompositeEqDb(harman3, 40), -5.6, -4.2);
        Assert.InRange(BiquadCalculator.EvaluateCompositeEqDb(harman3, 500), 3.8, 5.6);
        Assert.InRange(BiquadCalculator.EvaluateCompositeEqDb(harman3, 3150), -3.8, -2.5);
        Assert.InRange(BiquadCalculator.EvaluateCompositeEqDb(harman3, 10000), 2.0, 3.5);

        // 2. Headphone (1) SOUNDGUYS HOUSE: tighten 20Hz sub-bass, warm 200-400Hz, fill 4kHz dip, open 10-16kHz roll-off
        var hp1 = _db.Devices.Single(d => d.Id == "headphone-1");
        var sgHouse = hp1.Presets[0].Bands;
        Assert.InRange(BiquadCalculator.EvaluateCompositeEqDb(sgHouse, 20), -3.2, -1.8);
        Assert.InRange(BiquadCalculator.EvaluateCompositeEqDb(sgHouse, 315), 1.5, 2.8);
        Assert.InRange(BiquadCalculator.EvaluateCompositeEqDb(sgHouse, 4000), 1.8, 3.2);
        Assert.InRange(BiquadCalculator.EvaluateCompositeEqDb(sgHouse, 16000), 3.5, 5.5);

        // 3. Headphone (1) Pro SOUNDGUYS 5128 & DUAL-DRIVER FIX
        var hp1Pro = _db.Devices.Single(d => d.Id == "headphone-1-pro");
        var sg5128 = hp1Pro.Presets[0].Bands;
        Assert.InRange(BiquadCalculator.EvaluateCompositeEqDb(sg5128, 400), 1.6, 3.0);
        Assert.InRange(BiquadCalculator.EvaluateCompositeEqDb(sg5128, 4000), 2.0, 3.8);
        Assert.InRange(BiquadCalculator.EvaluateCompositeEqDb(sg5128, 5000), -5.2, -3.8);
        Assert.InRange(BiquadCalculator.EvaluateCompositeEqDb(sg5128, 8000), -4.8, -3.5);

        var dualDriver = hp1Pro.Presets[1].Bands;
        Assert.Contains(dualDriver, b => b.FrequencyHz == 4000 && b.GainDb > 2.5 && b.Q == 4.0);
        Assert.Contains(dualDriver, b => b.FrequencyHz == 5100 && b.GainDb < -3.0 && b.Q == 2.0);
    }

    [Fact]
    public void BiquadCalculator_SatisfiesCoreFilterInvariants()
    {
        var flat = new PeqBand { FilterType = PeqFilterType.PK, FrequencyHz = 1000, GainDb = 0.0, Q = 1.0 };
        Assert.Equal(0.0, BiquadCalculator.EvaluateBandMagnitudeDb(flat, 1000), precision: 6);

        var pk = new PeqBand { FilterType = PeqFilterType.PK, FrequencyHz = 1000, GainDb = 6.0, Q = 2.0 };
        Assert.Equal(6.0, BiquadCalculator.EvaluateBandMagnitudeDb(pk, 1000), precision: 2);
        Assert.True(Math.Abs(BiquadCalculator.EvaluateBandMagnitudeDb(pk, 20)) < 0.1);

        var ls = new PeqBand { FilterType = PeqFilterType.LS, FrequencyHz = 100, GainDb = -5.0, Q = 0.71 };
        Assert.Equal(-5.0, BiquadCalculator.EvaluateBandMagnitudeDb(ls, 20), precision: 1);
        Assert.True(Math.Abs(BiquadCalculator.EvaluateBandMagnitudeDb(ls, 10000)) < 0.1);

        var hs = new PeqBand { FilterType = PeqFilterType.HS, FrequencyHz = 8000, GainDb = 4.0, Q = 0.71 };
        Assert.True(Math.Abs(BiquadCalculator.EvaluateBandMagnitudeDb(hs, 100)) < 0.1);
        Assert.True(BiquadCalculator.EvaluateBandMagnitudeDb(hs, 18000) > 3.5);

        // Pure cuts require 0.0 dB preamp and 0.0 dB peak boost
        Assert.Equal(0.0, BiquadCalculator.ComputePeakPositiveGainDb(new[] { ls }));
        Assert.Equal(0.0, BiquadCalculator.ComputeRequiredPreampDb(new[] { ls }));

        // Headroom Guard summary must strictly use 1-decimal InvariantCulture F1 formatting (never +51 dB)
        Assert.Equal("PREAMP -5.0 dB · PEAK +4.8 dB · CLIP-FREE", BiquadCalculator.FormatHeadroomGuardSummary(-5.0, 4.79));
        Assert.Equal("PREAMP -5.4 dB · PEAK +5.2 dB · CLIP-FREE", BiquadCalculator.FormatHeadroomGuardSummary(-5.4, 5.19));
    }
}
