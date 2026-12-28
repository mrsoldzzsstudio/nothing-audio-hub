using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using NothingAudioHub.App.Hardware;
using NothingAudioHub.Core.Diagnostics;
using NothingAudioHub.Core.Dsp;
using NothingAudioHub.Core.Models;
using NothingAudioHub.Core.Protocol;

namespace NothingAudioHub.App.ViewModels;

public sealed class PresetCardItem : INotifyPropertyChanged
{
    private bool _isSelected;

    public EqPreset Preset { get; }
    public string Code => Preset.Code;
    public string Name => Preset.Name;
    public string Description => Preset.AcousticDescription;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public PresetCardItem(EqPreset preset)
    {
        Preset = preset;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}

public sealed class MainViewModel : INotifyPropertyChanged, IAsyncDisposable
{
    public const string EqualizerApoDownloadUrl = "https://sourceforge.net/projects/equalizerapo/";
    public const string InstagramUrl = "https://instagram.com/mrsoldz.studio";
    public const string PinterestUrl = "https://www.pinterest.com/mrsoldzstudio/";

    private readonly DiagnosticLogger _logger;
    private readonly AcousticProfileRepository _repository;
    private readonly EqualizerApoBridge _apoBridge;
    private readonly HardwareSessionManager _hardware;
    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _toastTimer;

    private AcousticDatabase _database;
    private DeviceProfile _activeDevice;
    private EqPreset _activePreset;
    private LiveDeviceState _deviceState;
    private bool _isCustomModified;
    private bool _isDarkTheme = true;
    private bool _isPeqDrawerOpen;
    private bool _isAboutOpen;
    private bool _isApoSyncEnabled;
    private bool _startWithWindows;
    private string _toastMessage = string.Empty;
    private bool _showToastApoAction;
    private string _customPresetName = "MY CUSTOM";
    private UserPresetRecord? _selectedUserPreset;
    private IReadOnlyList<FrequencyCurveSample> _curveSamples = Array.Empty<FrequencyCurveSample>();
    private IReadOnlyList<PeqBand> _currentBandModels = Array.Empty<PeqBand>();
    private double _computedPreampDb;
    private double _computedPeakBoostDb;
    private bool _suppressBandNotifications;

    public event EventHandler<bool>? ThemeChanged;
    public event EventHandler<LiveDeviceState>? TrayTelemetryChanged;
    public event EventHandler<DeviceProfile>? ActiveDeviceChanged;
    public event PropertyChangedEventHandler? PropertyChanged;

    public DiagnosticLogger Logger => _logger;

    public ObservableCollection<PresetCardItem> Presets { get; } = new();
    public ObservableCollection<PeqBandViewModel> PeqBands { get; } = new();
    public ObservableCollection<UserPresetRecord> SavedUserPresets { get; } = new();

    public MainViewModel()
    {
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        _logger = new DiagnosticLogger();
        _logger.EnsureLogFileExists("NOTHING AUDIO HUB v1.1.5");
        _logger.LogInfo("APP", "Starting NOTHING AUDIO HUB v1.1.5.");

        _repository = new AcousticProfileRepository();
        _apoBridge = new EqualizerApoBridge();
        _hardware = new HardwareSessionManager(_logger);

        _database = _repository.LoadDatabase();
        _activeDevice = _database.Devices.First(d => d.ModelId == DeviceModelId.Headphone1Pro);
        _activePreset = _activeDevice.Presets[0];
        _deviceState = _hardware.CurrentState;

        _isApoSyncEnabled = _apoBridge.IsBridgeActive();
        _startWithWindows = StartupRegistryService.IsStartWithWindowsEnabled();

        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.2) };
        _toastTimer.Tick += (_, _) =>
        {
            _toastTimer.Stop();
            DismissToast();
        };

        _hardware.StateChanged += (_, state) =>
        {
            _dispatcher.Invoke(() =>
            {
                _deviceState = state;
                NotifyDeviceStateChanged();
                TrayTelemetryChanged?.Invoke(this, state);
            });
        };

        InitializeCommands();
        LoadDeviceIntoUi(_activeDevice, probeHardware: false);
    }

    // ---- Commands ----

    public ICommand SelectModelCommand { get; private set; } = null!;
    public ICommand SelectPresetCommand { get; private set; } = null!;
    public ICommand SetNoiseControlCommand { get; private set; } = null!;
    public ICommand SetAncLevelCommand { get; private set; } = null!;
    public ICommand ToggleLowLatencyCommand { get; private set; } = null!;
    public ICommand ToggleInEarCommand { get; private set; } = null!;
    public ICommand ToggleThemeCommand { get; private set; } = null!;
    public ICommand TogglePeqDrawerCommand { get; private set; } = null!;
    public ICommand ToggleAboutCommand { get; private set; } = null!;
    public ICommand ToggleApoSyncCommand { get; private set; } = null!;
    public ICommand ScanHardwareCommand { get; private set; } = null!;
    public ICommand ExportApoCommand { get; private set; } = null!;
    public ICommand CopyNothingXCommand { get; private set; } = null!;
    public ICommand ResetPeqCommand { get; private set; } = null!;
    public ICommand SaveUserPresetCommand { get; private set; } = null!;
    public ICommand LoadUserPresetCommand { get; private set; } = null!;
    public ICommand DeleteUserPresetCommand { get; private set; } = null!;
    public ICommand CycleBandFilterCommand { get; private set; } = null!;
    public ICommand UninstallApoBridgeCommand { get; private set; } = null!;
    public ICommand OpenExternalUrlCommand { get; private set; } = null!;
    public ICommand OpenEqualizerApoDownloadCommand { get; private set; } = null!;
    public ICommand OpenDiagnosticLogCommand { get; private set; } = null!;
    public ICommand DismissToastCommand { get; private set; } = null!;

    private void InitializeCommands()
    {
        SelectModelCommand = new RelayCommand(param =>
        {
            if (param is string id)
            {
                var target = _database.Devices.FirstOrDefault(d => d.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
                if (target is not null)
                    LoadDeviceIntoUi(target, probeHardware: true);
            }
        });

        SelectPresetCommand = new RelayCommand(param =>
        {
            if (param is PresetCardItem card)
                ApplyPreset(card.Preset, userInitiated: true);
            else if (param is int idx && idx >= 0 && idx < _activeDevice.Presets.Count)
                ApplyPreset(_activeDevice.Presets[idx], userInitiated: true);
            else if (param is string presetId)
            {
                var preset = _activeDevice.Presets.FirstOrDefault(p => p.Id == presetId);
                if (preset is not null) ApplyPreset(preset, userInitiated: true);
            }
        });

        SetNoiseControlCommand = new RelayCommand(async param =>
        {
            if (!_deviceState.IsHardwareConnected)
                return;

            if (param is string modeStr && Enum.TryParse<NoiseControlMode>(modeStr, ignoreCase: true, out var mode))
            {
                if (ConnectionGuard.IsControlLockedByFlatEqSwitch(_deviceState, mode))
                {
                    ShowToast("Transparency locked by physical Flat EQ switch.");
                    return;
                }
                await _hardware.SetNoiseControlAsync(mode, _deviceState.AncStrength);
            }
        });

        SetAncLevelCommand = new RelayCommand(async param =>
        {
            if (!_deviceState.IsHardwareConnected)
                return;

            if (param is string lvlStr && Enum.TryParse<AncLevel>(lvlStr, ignoreCase: true, out var lvl))
            {
                await _hardware.SetNoiseControlAsync(NoiseControlMode.Anc, lvl);
            }
        });

        ToggleLowLatencyCommand = new RelayCommand(async () =>
        {
            if (!_deviceState.IsHardwareConnected)
                return;

            await _hardware.SetLowLatencyAsync(!_deviceState.LowLatencyEnabled);
        });

        ToggleInEarCommand = new RelayCommand(async () =>
        {
            if (!_deviceState.IsHardwareConnected)
                return;

            await _hardware.SetInEarDetectionAsync(!_deviceState.InEarDetectionEnabled);
        });

        ToggleThemeCommand = new RelayCommand(() =>
        {
            IsDarkTheme = !IsDarkTheme;
        });

        TogglePeqDrawerCommand = new RelayCommand(() =>
        {
            IsPeqDrawerOpen = !IsPeqDrawerOpen;
        });

        ToggleAboutCommand = new RelayCommand(() =>
        {
            IsAboutOpen = !IsAboutOpen;
        });

        ToggleApoSyncCommand = new RelayCommand(() =>
        {
            if (!_apoBridge.IsEqualizerApoInstalled())
            {
                IsApoSyncEnabled = false;
                OnPropertyChanged(nameof(IsEqualizerApoMissing));
                ShowToast(
                    "Equalizer APO is not installed. Install it for live zero-latency DSP or use APO .TXT export.",
                    includeApoDownloadAction: true);
                return;
            }

            if (IsApoSyncEnabled)
            {
                var res = _apoBridge.WriteBypass();
                IsApoSyncEnabled = false;
                ShowToast(res.StatusMessage);
            }
            else
            {
                SyncCurrentCurveToApo(showFeedback: true);
            }
        });

        ScanHardwareCommand = new RelayCommand(async () =>
        {
            ShowToast($"Scanning Bluetooth for {_activeDevice.ShortName}...");
            await _hardware.SelectModelAndProbeAsync(_activeDevice.ModelId);
        });

        ExportApoCommand = new RelayCommand(ExportApoPresetFile);
        CopyNothingXCommand = new RelayCommand(CopyNothingXSpecToClipboard);

        ResetPeqCommand = new RelayCommand(() =>
        {
            ApplyPreset(_activePreset);
            ShowToast($"Reset 8-band PEQ to {_activePreset.DisplayTitle}.");
        });

        SaveUserPresetCommand = new RelayCommand(SaveCurrentAsUserPreset);
        LoadUserPresetCommand = new RelayCommand(LoadSelectedUserPreset);
        DeleteUserPresetCommand = new RelayCommand(DeleteSelectedUserPreset);

        CycleBandFilterCommand = new RelayCommand(param =>
        {
            if (param is PeqBandViewModel band)
                band.CycleFilterType();
        });

        UninstallApoBridgeCommand = new RelayCommand(() =>
        {
            var res = _apoBridge.UninstallBridge(restoreBackup: false);
            IsApoSyncEnabled = false;
            OnPropertyChanged(nameof(ApoStatusLabel));
            OnPropertyChanged(nameof(IsEqualizerApoMissing));
            ShowToast(res.StatusMessage);
        });

        OpenExternalUrlCommand = new RelayCommand(param =>
        {
            if (param is string url)
                OpenSafeHttpsUrl(url);
        });

        OpenEqualizerApoDownloadCommand = new RelayCommand(() =>
        {
            OpenSafeHttpsUrl(EqualizerApoDownloadUrl);
            DismissToast();
        });

        OpenDiagnosticLogCommand = new RelayCommand(OpenDiagnosticLog);

        DismissToastCommand = new RelayCommand(DismissToast);
    }

    public async Task StartInitialDiscoveryAsync()
    {
        var snapshot = _hardware.DiscoverDevices();
        var connected = snapshot.SupportedDevices
            .OrderByDescending(d => d.IsConnected)
            .ThenByDescending(d => d.BluetoothAddressRaw != 0)
            .FirstOrDefault();

        if (connected is not null)
        {
            var dev = _database.Devices.FirstOrDefault(d => d.ModelId == connected.ModelId);
            if (dev is not null)
            {
                LoadDeviceIntoUi(dev, probeHardware: true);
                return;
            }
        }

        await _hardware.SelectModelAndProbeAsync(_activeDevice.ModelId);
    }

    public void TrimMemoryForTray(string reason = "minimized to tray")
    {
        WorkingSetTrimmer.TrimWorkingSet(_logger, reason);
    }

    // ---- Bound Properties ----

    public DeviceProfile ActiveDevice => _activeDevice;
    public string ActiveDeviceDisplayName => IsHeadphone1ProSelected
        ? $"{_activeDevice.Name} (Beta)"
        : _activeDevice.Name;
    public string DisclaimerText => _database.Disclaimer;
    public string MeasurementSource => _database.MeasurementSource;

    public bool IsHeadphone1ProSelected => _activeDevice.ModelId == DeviceModelId.Headphone1Pro;
    public bool IsHeadphone1Selected => _activeDevice.ModelId == DeviceModelId.Headphone1;
    public bool IsEar3Selected => _activeDevice.ModelId == DeviceModelId.Ear3;

    public string ConnectionPillText => ConnectionGuard.FormatTransportPill(_deviceState);
    public bool IsLiveHardwareConnected => _deviceState.IsHardwareConnected;
    public bool IsPreviewMode => !_deviceState.IsHardwareConnected && _deviceState.Transport == ConnectionTransport.Preview;
    public string BatteryHeadline => IsPreviewMode ? "—" : _deviceState.Battery.FormatHeadline();
    public string BatteryDetail => IsPreviewMode ? "—" : _deviceState.Battery.FormatDetail();
    public string FirmwareLabel => IsPreviewMode
        ? "—"
        : (string.IsNullOrWhiteSpace(_deviceState.FirmwareVersion) ? "—" : _deviceState.FirmwareVersion);

    public string BatteryTooltipText
    {
        get
        {
            if (IsPreviewMode)
                return $"Firmware: {FirmwareLabel}";

            string detail = BatteryDetail;
            return detail != "—" && detail != BatteryHeadline
                ? $"Battery: {detail} · Firmware: {FirmwareLabel}"
                : $"Firmware: {FirmwareLabel}";
        }
    }

    public DeviceConnectionNotice ConnectionNotice => ConnectionGuard.EvaluateNotice(_deviceState);
    public bool HasConnectionNotice => ConnectionNotice.IsVisible;
    public bool IsWarningNotice => ConnectionNotice.Severity == NoticeSeverity.Warning;
    public bool IsFlatEqSwitchLocked => _deviceState.IsHardwareConnected && _deviceState.PhysicalFlatEqSwitchLocked;

    public bool IsAncActive => _deviceState.IsHardwareConnected && _deviceState.NoiseControl == NoiseControlMode.Anc;
    public bool IsTransparencyActive => _deviceState.IsHardwareConnected && _deviceState.NoiseControl == NoiseControlMode.Transparency;
    public bool IsNoiseControlOff => _deviceState.IsHardwareConnected && _deviceState.NoiseControl == NoiseControlMode.Off;
    public bool CanSelectTransparency => _deviceState.IsHardwareConnected
        && !ConnectionGuard.IsControlLockedByFlatEqSwitch(_deviceState, NoiseControlMode.Transparency);

    public bool ShowAncLevelsRow => !_deviceState.IsHardwareConnected || _deviceState.NoiseControl == NoiseControlMode.Anc;

    public bool IsAncHigh => _deviceState.IsHardwareConnected && _deviceState.NoiseControl == NoiseControlMode.Anc && _deviceState.AncStrength == AncLevel.High;
    public bool IsAncMid => _deviceState.IsHardwareConnected && _deviceState.NoiseControl == NoiseControlMode.Anc && _deviceState.AncStrength == AncLevel.Mid;
    public bool IsAncLow => _deviceState.IsHardwareConnected && _deviceState.NoiseControl == NoiseControlMode.Anc && _deviceState.AncStrength == AncLevel.Low;
    public bool IsAncAdaptive => _deviceState.IsHardwareConnected && _deviceState.NoiseControl == NoiseControlMode.Anc && _deviceState.AncStrength == AncLevel.Adaptive;

    public bool LowLatencyEnabled => _deviceState.IsHardwareConnected && _deviceState.LowLatencyEnabled;
    public bool InEarDetectionEnabled => _deviceState.IsHardwareConnected && _deviceState.InEarDetectionEnabled;

    public EqPreset ActivePreset => _activePreset;

    public bool ShowFeaturedPrimaryPreset => Presets.Count % 2 == 1;
    public PresetCardItem? PrimaryPreset => Presets.Count > 0 ? Presets[0] : null;
    public IEnumerable<PresetCardItem> SecondaryPresets => Presets.Skip(1);
    public IEnumerable<PresetCardItem> GridPresets => ShowFeaturedPrimaryPreset ? Presets.Skip(1) : Presets;

    public string ActivePresetTitle => _isCustomModified ? $"CUSTOM ({_activePreset.Name})" : _activePreset.DisplayTitle;
    public string ActiveAcousticDescription => _isCustomModified
        ? $"Custom 8-band PEQ derived from {_activePreset.DisplayTitle} for {_activeDevice.Name}."
        : _activePreset.AcousticDescription;

    public IReadOnlyList<FrequencyCurveSample> CurveSamples
    {
        get => _curveSamples;
        private set { _curveSamples = value; OnPropertyChanged(); }
    }

    public IReadOnlyList<PeqBand> CurrentBandModels
    {
        get => _currentBandModels;
        private set { _currentBandModels = value; OnPropertyChanged(); }
    }

    public string PreampLabel =>
        string.Create(CultureInfo.InvariantCulture, $"PREAMP {_computedPreampDb:F1} dB");

    public string HeadroomGuardSummary =>
        BiquadCalculator.FormatHeadroomGuardSummary(_computedPreampDb, _computedPeakBoostDb);

    public string DeviceSpecsLine =>
        $"{_activeDevice.DriverSpec} · BT {_activeDevice.BluetoothVersion} ({_activeDevice.ControlChannel})";

    public string LabScoresLine =>
        string.Create(CultureInfo.InvariantCulture,
            $"SoundGuys {_activeDevice.SoundGuysScore:0.0}/10 · MDAQS {_activeDevice.MdaqsScore:0.0}/5 · ANC {_activeDevice.AncScore:0.0}/10");

    public bool IsDarkTheme
    {
        get => _isDarkTheme;
        set
        {
            if (_isDarkTheme == value) return;
            _isDarkTheme = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ThemeButtonLabel));
            ThemeChanged?.Invoke(this, value);
        }
    }

    public string ThemeButtonLabel => _isDarkTheme ? "PAPER" : "CARBON";

    public bool IsPeqDrawerOpen
    {
        get => _isPeqDrawerOpen;
        set
        {
            if (_isPeqDrawerOpen == value) return;
            _isPeqDrawerOpen = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(WindowTargetWidth));
        }
    }

    // 450px main shell guarantees "NOTHING AUDIO HUB" never clips; 836px when 8-Band PEQ drawer expands
    public double WindowTargetWidth => _isPeqDrawerOpen ? 836.0 : 450.0;

    public bool IsAboutOpen
    {
        get => _isAboutOpen;
        set
        {
            if (_isAboutOpen == value) return;
            _isAboutOpen = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsEqualizerApoMissing));
        }
    }

    public bool IsApoSyncEnabled
    {
        get => _isApoSyncEnabled;
        set
        {
            if (_isApoSyncEnabled == value) return;
            _isApoSyncEnabled = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ApoStatusLabel));
            OnPropertyChanged(nameof(IsEqualizerApoMissing));
        }
    }

    public bool IsEqualizerApoMissing => !_apoBridge.IsEqualizerApoInstalled();

    public string ApoStatusLabel => !_apoBridge.IsEqualizerApoInstalled()
        ? "APO: OFF"
        : (_isApoSyncEnabled ? "APO: SYNCED" : "APO: READY");

    public bool StartWithWindows
    {
        get => _startWithWindows;
        set
        {
            if (_startWithWindows == value) return;
            if (StartupRegistryService.SetStartWithWindows(value))
            {
                _startWithWindows = value;
                OnPropertyChanged();
                ShowToast(value ? "Start with Windows enabled." : "Start with Windows disabled.");
            }
            else
            {
                ShowToast("Could not update Windows startup entry.");
            }
        }
    }

    public string CustomPresetName
    {
        get => _customPresetName;
        set { _customPresetName = value; OnPropertyChanged(); }
    }

    public UserPresetRecord? SelectedUserPreset
    {
        get => _selectedUserPreset;
        set { _selectedUserPreset = value; OnPropertyChanged(); }
    }

    public string ToastMessage
    {
        get => _toastMessage;
        private set
        {
            _toastMessage = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasToastMessage));
        }
    }

    public bool ShowToastApoAction
    {
        get => _showToastApoAction;
        private set { _showToastApoAction = value; OnPropertyChanged(); }
    }

    public bool HasToastMessage => !string.IsNullOrWhiteSpace(_toastMessage);

    // ---- Logic ----

    private void LoadDeviceIntoUi(DeviceProfile device, bool probeHardware)
    {
        _activeDevice = device;

        Presets.Clear();
        foreach (var preset in device.Presets)
            Presets.Add(new PresetCardItem(preset));

        ReloadUserPresetsForActiveDevice();
        ApplyPreset(device.Presets[0]);

        OnPropertyChanged(nameof(ActiveDevice));
        OnPropertyChanged(nameof(ActiveDeviceDisplayName));
        OnPropertyChanged(nameof(IsHeadphone1ProSelected));
        OnPropertyChanged(nameof(IsHeadphone1Selected));
        OnPropertyChanged(nameof(IsEar3Selected));
        OnPropertyChanged(nameof(ShowFeaturedPrimaryPreset));
        OnPropertyChanged(nameof(PrimaryPreset));
        OnPropertyChanged(nameof(SecondaryPresets));
        OnPropertyChanged(nameof(GridPresets));
        OnPropertyChanged(nameof(DeviceSpecsLine));
        OnPropertyChanged(nameof(LabScoresLine));

        ActiveDeviceChanged?.Invoke(this, device);

        if (probeHardware)
        {
            _ = _hardware.SelectModelAndProbeAsync(device.ModelId);
        }
        else
        {
            _deviceState = HardwareSessionManager.CreatePreviewState(device.ModelId);
            NotifyDeviceStateChanged();
        }
    }

    public void ApplyPreset(EqPreset preset, bool userInitiated = false)
    {
        _activePreset = preset;
        _isCustomModified = false;

        foreach (var card in Presets)
            card.IsSelected = card.Preset.Id == preset.Id;

        _suppressBandNotifications = true;
        PeqBands.Clear();
        for (int i = 0; i < preset.Bands.Count; i++)
        {
            PeqBands.Add(new PeqBandViewModel(i + 1, preset.Bands[i].Clone(), OnBandEditedByUser));
        }
        _suppressBandNotifications = false;

        RecalculateAcousticCurves(autoSyncApo: IsApoSyncEnabled);
        OnPropertyChanged(nameof(ActivePresetTitle));
        OnPropertyChanged(nameof(ActiveAcousticDescription));

        if (userInitiated && !_apoBridge.IsEqualizerApoInstalled())
        {
            ShowToast("APO OFF — Install Equalizer APO in About (i) to hear live EQ", includeApoDownloadAction: false);
        }
    }

    private void OnBandEditedByUser()
    {
        if (_suppressBandNotifications) return;
        _isCustomModified = true;
        OnPropertyChanged(nameof(ActivePresetTitle));
        OnPropertyChanged(nameof(ActiveAcousticDescription));
        RecalculateAcousticCurves(autoSyncApo: IsApoSyncEnabled);
    }

    private void RecalculateAcousticCurves(bool autoSyncApo)
    {
        var bands = PeqBands.Select(b => b.ToModel()).ToList();
        _computedPeakBoostDb = BiquadCalculator.ComputePeakPositiveGainDb(bands);
        _computedPreampDb = BiquadCalculator.ComputeRequiredPreampDb(bands);
        CurrentBandModels = bands;
        CurveSamples = BiquadCalculator.ComputeCurves(_activeDevice.StockFrequencyResponse, bands, gridPoints: 220);

        OnPropertyChanged(nameof(PreampLabel));
        OnPropertyChanged(nameof(HeadroomGuardSummary));

        if (autoSyncApo)
        {
            SyncCurrentCurveToApo(showFeedback: false);
        }
    }

    private void SyncCurrentCurveToApo(bool showFeedback)
    {
        var res = _apoBridge.SyncPreset(_activeDevice, ActivePresetTitle, CurrentBandModels, ActiveAcousticDescription);
        IsApoSyncEnabled = res.Success && res.BridgeActive;
        OnPropertyChanged(nameof(ApoStatusLabel));
        OnPropertyChanged(nameof(IsEqualizerApoMissing));
        if (showFeedback)
            ShowToast(res.StatusMessage, includeApoDownloadAction: !res.ApoInstalled);
    }

    private void ExportApoPresetFile()
    {
        string safePreset = ActivePresetTitle
            .Replace(' ', '_')
            .Replace('/', '_')
            .Replace('&', 'n')
            .Replace('(', '_')
            .Replace(')', '_')
            .Replace("__", "_")
            .ToLowerInvariant();
        string defaultName = $"nothing-{_activeDevice.Id}_{safePreset}.txt";

        var dlg = new SaveFileDialog
        {
            Title = "Export Equalizer APO Parametric EQ Preset",
            Filter = "Equalizer APO Config (*.txt)|*.txt",
            FileName = defaultName
        };

        if (dlg.ShowDialog() == true)
        {
            string content = EqualizerApoBridge.GenerateApoConfigContent(
                _activeDevice, ActivePresetTitle, CurrentBandModels, ActiveAcousticDescription, _computedPreampDb);
            File.WriteAllText(dlg.FileName, content);
            ShowToast($"Exported APO preset to {Path.GetFileName(dlg.FileName)}");
        }
    }

    private void CopyNothingXSpecToClipboard()
    {
        string spec = EqualizerApoBridge.FormatNothingXSpec(
            _activeDevice, ActivePresetTitle, CurrentBandModels, ActiveAcousticDescription);
        try
        {
            Clipboard.SetText(spec);
            ShowToast("Copied Nothing X 8-Band PEQ spec to clipboard.");
        }
        catch
        {
            ShowToast("Clipboard unavailable — please retry.");
        }
    }

    private void SaveCurrentAsUserPreset()
    {
        string name = string.IsNullOrWhiteSpace(CustomPresetName) ? "USER CUSTOM" : CustomPresetName.Trim().ToUpperInvariant();
        var record = new UserPresetRecord
        {
            DeviceId = _activeDevice.Id,
            Name = name,
            SavedAtUtc = DateTime.UtcNow,
            Bands = CurrentBandModels.Select(b => b.Clone()).ToList()
        };

        _repository.SaveUserPreset(record);
        ReloadUserPresetsForActiveDevice();
        SelectedUserPreset = SavedUserPresets.FirstOrDefault(p => p.Name == name);
        ShowToast($"Saved user preset '{name}'.");
    }

    private void LoadSelectedUserPreset()
    {
        if (SelectedUserPreset is null || SelectedUserPreset.Bands.Count == 0)
            return;

        _suppressBandNotifications = true;
        PeqBands.Clear();
        for (int i = 0; i < SelectedUserPreset.Bands.Count; i++)
        {
            PeqBands.Add(new PeqBandViewModel(i + 1, SelectedUserPreset.Bands[i].Clone(), OnBandEditedByUser));
        }
        _suppressBandNotifications = false;

        _isCustomModified = true;
        RecalculateAcousticCurves(autoSyncApo: IsApoSyncEnabled);
        OnPropertyChanged(nameof(ActivePresetTitle));
        OnPropertyChanged(nameof(ActiveAcousticDescription));
        ShowToast($"Loaded custom preset '{SelectedUserPreset.Name}'.");
    }

    private void DeleteSelectedUserPreset()
    {
        if (SelectedUserPreset is null) return;
        string name = SelectedUserPreset.Name;
        if (_repository.DeleteUserPreset(SelectedUserPreset.Id))
        {
            ReloadUserPresetsForActiveDevice();
            ShowToast($"Deleted custom preset '{name}'.");
        }
    }

    private void ReloadUserPresetsForActiveDevice()
    {
        SavedUserPresets.Clear();
        var all = _repository.LoadUserPresets();
        foreach (var rec in all.Where(r => r.DeviceId.Equals(_activeDevice.Id, StringComparison.OrdinalIgnoreCase)))
            SavedUserPresets.Add(rec);
        SelectedUserPreset = SavedUserPresets.FirstOrDefault();
    }

    private void OpenSafeHttpsUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return;

        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch
        {
            ShowToast($"Could not open link: {uri.Host}");
        }
    }

    private void OpenDiagnosticLog()
    {
        try
        {
            _logger.EnsureLogFileExists("NOTHING AUDIO HUB v1.1.5");
            Process.Start(new ProcessStartInfo(_logger.LogFilePath) { UseShellExecute = true });
        }
        catch
        {
            ShowToast("Could not open diagnostic log file.");
        }
    }

    private void NotifyDeviceStateChanged()
    {
        OnPropertyChanged(nameof(ConnectionPillText));
        OnPropertyChanged(nameof(IsLiveHardwareConnected));
        OnPropertyChanged(nameof(IsPreviewMode));
        OnPropertyChanged(nameof(BatteryHeadline));
        OnPropertyChanged(nameof(BatteryDetail));
        OnPropertyChanged(nameof(FirmwareLabel));
        OnPropertyChanged(nameof(BatteryTooltipText));
        OnPropertyChanged(nameof(ConnectionNotice));
        OnPropertyChanged(nameof(HasConnectionNotice));
        OnPropertyChanged(nameof(IsWarningNotice));
        OnPropertyChanged(nameof(IsFlatEqSwitchLocked));
        OnPropertyChanged(nameof(IsAncActive));
        OnPropertyChanged(nameof(IsTransparencyActive));
        OnPropertyChanged(nameof(IsNoiseControlOff));
        OnPropertyChanged(nameof(CanSelectTransparency));
        OnPropertyChanged(nameof(ShowAncLevelsRow));
        OnPropertyChanged(nameof(IsAncHigh));
        OnPropertyChanged(nameof(IsAncMid));
        OnPropertyChanged(nameof(IsAncLow));
        OnPropertyChanged(nameof(IsAncAdaptive));
        OnPropertyChanged(nameof(LowLatencyEnabled));
        OnPropertyChanged(nameof(InEarDetectionEnabled));
    }

    private void ShowToast(string message, bool includeApoDownloadAction = false)
    {
        ShowToastApoAction = includeApoDownloadAction;
        ToastMessage = message;
        _toastTimer.Stop();
        _toastTimer.Interval = includeApoDownloadAction ? TimeSpan.FromSeconds(7.0) : TimeSpan.FromSeconds(3.2);
        _toastTimer.Start();
    }

    private void DismissToast()
    {
        _toastTimer.Stop();
        ShowToastApoAction = false;
        ToastMessage = string.Empty;
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public async ValueTask DisposeAsync()
    {
        _toastTimer.Stop();
        await _hardware.DisposeAsync().ConfigureAwait(false);
    }
}
