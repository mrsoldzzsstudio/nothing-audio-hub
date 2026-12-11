using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using NothingAudioHub.Core.Models;

namespace NothingAudioHub.App.ViewModels;

public sealed class PeqBandViewModel : INotifyPropertyChanged
{
    private readonly Action _onChanged;
    private PeqFilterType _filterType;
    private double _frequencyHz;
    private double _gainDb;
    private double _q;

    public int BandNumber { get; }

    public PeqBandViewModel(int bandNumber, PeqBand band, Action onChanged)
    {
        BandNumber = bandNumber;
        _filterType = band.FilterType;
        _frequencyHz = band.FrequencyHz;
        _gainDb = band.GainDb;
        _q = band.Q;
        _onChanged = onChanged;
    }

    public PeqFilterType FilterType
    {
        get => _filterType;
        set
        {
            if (_filterType == value) return;
            _filterType = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(FilterTypeShort));
            _onChanged();
        }
    }

    public string FilterTypeShort => _filterType.ToString();

    public double FrequencyHz
    {
        get => _frequencyHz;
        set
        {
            double clamped = Math.Round(Math.Clamp(value, 20.0, 20000.0), 1);
            if (Math.Abs(_frequencyHz - clamped) < 1e-6) return;
            _frequencyHz = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(FrequencyLabel));
            _onChanged();
        }
    }

    public string FrequencyLabel => _frequencyHz >= 1000.0
        ? $"{(_frequencyHz / 1000.0).ToString("0.##", CultureInfo.InvariantCulture)}k"
        : $"{_frequencyHz.ToString("0", CultureInfo.InvariantCulture)}";

    public double GainDb
    {
        get => _gainDb;
        set
        {
            double clamped = Math.Round(Math.Clamp(value, -12.0, 12.0), 1);
            if (Math.Abs(_gainDb - clamped) < 1e-6) return;
            _gainDb = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(GainLabel));
            _onChanged();
        }
    }

    public string GainLabel => (_gainDb >= 0 ? "+" : "") + _gainDb.ToString("0.0", CultureInfo.InvariantCulture);

    public double Q
    {
        get => _q;
        set
        {
            double clamped = Math.Round(Math.Clamp(value, 0.30, 10.0), 2);
            if (Math.Abs(_q - clamped) < 1e-6) return;
            _q = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(QLabel));
            _onChanged();
        }
    }

    public string QLabel => _q.ToString("0.00", CultureInfo.InvariantCulture);

    public void CycleFilterType()
    {
        FilterType = FilterType switch
        {
            PeqFilterType.PK => PeqFilterType.LS,
            PeqFilterType.LS => PeqFilterType.HS,
            _ => PeqFilterType.PK
        };
    }

    public PeqBand ToModel() => new()
    {
        FilterType = FilterType,
        FrequencyHz = FrequencyHz,
        GainDb = GainDb,
        Q = Q
    };

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
