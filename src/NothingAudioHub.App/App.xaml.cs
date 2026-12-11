using System.Drawing;
using System.Threading;
using System.Windows;
using NothingAudioHub.App.Hardware;
using NothingAudioHub.App.ViewModels;
using NothingAudioHub.Core.Models;
using Forms = System.Windows.Forms;

namespace NothingAudioHub.App;

public partial class App : Application
{
    private const string SingleInstanceMutexName = "MRSOLDZ_NOTHING_AUDIO_HUB_V1_MUTEX";

    private Mutex? _instanceMutex;
    private MainViewModel? _viewModel;
    private MainWindow? _mainWindow;
    private Forms.NotifyIcon? _trayIcon;
    private Forms.ToolStripMenuItem? _presetSubMenu;
    private Icon? _currentTrayIconHandle;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _instanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool isNewInstance);
        if (!isNewInstance)
        {
            Shutdown();
            return;
        }

        _viewModel = new MainViewModel();
        _viewModel.ThemeChanged += (_, isDark) => ApplyTheme(isDark);
        _viewModel.TrayTelemetryChanged += (_, state) => UpdateTrayIcon(state);
        _viewModel.ActiveDeviceChanged += (_, device) => RebuildTrayPresetMenu(device);

        _mainWindow = new MainWindow(_viewModel);
        SetupTrayIcon();
        RebuildTrayPresetMenu(_viewModel.ActiveDevice);
        UpdateTrayIcon(HardwareSessionManager.CreatePreviewState(_viewModel.ActiveDevice.ModelId));

        bool startMinimizedToTray = e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        if (!startMinimizedToTray)
        {
            ShowPopoverWindow();
        }

        await _viewModel.StartInitialDiscoveryAsync();
    }

    private void ApplyTheme(bool isDark)
    {
        var uri = new Uri(isDark ? "Themes/CarbonDark.xaml" : "Themes/PaperLight.xaml", UriKind.Relative);
        var nextTheme = new ResourceDictionary { Source = uri };

        if (Resources.MergedDictionaries.Count > 0)
            Resources.MergedDictionaries[0] = nextTheme;
        else
            Resources.MergedDictionaries.Add(nextTheme);
    }

    private void SetupTrayIcon()
    {
        _trayIcon = new Forms.NotifyIcon
        {
            Visible = true,
            Text = "NOTHING AUDIO HUB v1.1"
        };

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open NOTHING AUDIO HUB v1.1", null, (_, _) => ShowPopoverWindow());
        menu.Items.Add(new Forms.ToolStripSeparator());

        var ancMenu = new Forms.ToolStripMenuItem("Noise Control");
        ancMenu.DropDownItems.Add("ANC — High", null, (_, _) => _viewModel?.SetAncLevelCommand.Execute("High"));
        ancMenu.DropDownItems.Add("ANC — Mid", null, (_, _) => _viewModel?.SetAncLevelCommand.Execute("Mid"));
        ancMenu.DropDownItems.Add("ANC — Low", null, (_, _) => _viewModel?.SetAncLevelCommand.Execute("Low"));
        ancMenu.DropDownItems.Add("ANC — Adaptive", null, (_, _) => _viewModel?.SetAncLevelCommand.Execute("Adaptive"));
        ancMenu.DropDownItems.Add(new Forms.ToolStripSeparator());
        ancMenu.DropDownItems.Add("Transparency", null, (_, _) => _viewModel?.SetNoiseControlCommand.Execute("Transparency"));
        ancMenu.DropDownItems.Add("Off", null, (_, _) => _viewModel?.SetNoiseControlCommand.Execute("Off"));
        menu.Items.Add(ancMenu);

        _presetSubMenu = new Forms.ToolStripMenuItem("Community EQ Preset");
        menu.Items.Add(_presetSubMenu);

        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Scan Bluetooth Devices", null, (_, _) => _viewModel?.ScanHardwareCommand.Execute(null));
        menu.Items.Add("Quit NOTHING AUDIO HUB", null, async (_, _) => await ExitApplicationAsync());

        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left)
            {
                Dispatcher.Invoke(TogglePopoverWindow);
            }
        };
    }

    private void RebuildTrayPresetMenu(DeviceProfile device)
    {
        if (_presetSubMenu is null) return;
        _presetSubMenu.DropDownItems.Clear();

        for (int i = 0; i < device.Presets.Count; i++)
        {
            int capturedIndex = i;
            var preset = device.Presets[i];
            _presetSubMenu.DropDownItems.Add(preset.DisplayTitle, null, (_, _) =>
                Dispatcher.Invoke(() => _viewModel?.SelectPresetCommand.Execute(capturedIndex)));
        }
    }

    private void UpdateTrayIcon(LiveDeviceState state)
    {
        if (_trayIcon is null) return;

        var oldIcon = _currentTrayIconHandle;
        _currentTrayIconHandle = TrayIconRenderer.CreateDotMatrixBatteryIcon(
            state.Battery.HeadlinePercent,
            state.IsHardwareConnected);

        _trayIcon.Icon = _currentTrayIconHandle;
        oldIcon?.Dispose();

        string modelShort = _viewModel?.ActiveDevice.ShortName ?? "NOTHING AUDIO";
        string tooltip = $"{modelShort} · {state.Battery.FormatDetail()}";
        // NotifyIcon.Text has a strict 63-character Win32 limit
        _trayIcon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;
    }

    private void TogglePopoverWindow()
    {
        if (_mainWindow is null) return;
        if (_mainWindow.IsVisible)
            _mainWindow.Hide();
        else
            ShowPopoverWindow();
    }

    private void ShowPopoverWindow()
    {
        if (_mainWindow is null) return;
        _mainWindow.PositionAboveTaskbar();
        _mainWindow.Show();
        _mainWindow.Activate();
    }

    public async Task ExitApplicationAsync()
    {
        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        _currentTrayIconHandle?.Dispose();
        _currentTrayIconHandle = null;

        if (_viewModel is not null)
        {
            await _viewModel.DisposeAsync();
            _viewModel = null;
        }

        _instanceMutex?.ReleaseMutex();
        _instanceMutex?.Dispose();
        _instanceMutex = null;

        Shutdown();
    }
}
