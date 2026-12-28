using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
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
    private Forms.ContextMenuStrip? _trayMenu;
    private Forms.ToolStripMenuItem? _ancSubMenu;
    private Forms.ToolStripMenuItem? _presetSubMenu;
    private Font? _trayMenuFont;
    private Icon? _currentTrayIconHandle;
    private int? _lastTrayBatteryPercent = int.MinValue;
    private bool? _lastTrayConnected;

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
        ApplyTrayMenuTheme(_viewModel.IsDarkTheme);
        UpdateTrayIcon(HardwareSessionManager.CreatePreviewState(_viewModel.ActiveDevice.ModelId));

        bool startMinimizedToTray = e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        if (!startMinimizedToTray)
        {
            ShowPopoverWindow();
        }

        await _viewModel.StartInitialDiscoveryAsync();

        if (startMinimizedToTray)
        {
            _viewModel.TrimMemoryForTray("tray startup");
        }
    }

    private void ApplyTheme(bool isDark)
    {
        var uri = new Uri(isDark ? "Themes/CarbonDark.xaml" : "Themes/PaperLight.xaml", UriKind.Relative);
        var nextTheme = new ResourceDictionary { Source = uri };

        if (Resources.MergedDictionaries.Count > 0)
            Resources.MergedDictionaries[0] = nextTheme;
        else
            Resources.MergedDictionaries.Add(nextTheme);

        ApplyTrayMenuTheme(isDark);
    }

    private void SetupTrayIcon()
    {
        _trayMenuFont = new Font("Segoe UI", 9.25f, System.Drawing.FontStyle.Regular);

        _trayIcon = new Forms.NotifyIcon
        {
            Visible = true,
            Text = "NOTHING AUDIO HUB v1.1.5"
        };

        var menu = new Forms.ContextMenuStrip
        {
            DropShadowEnabled = true
        };

        menu.Items.Add("Open NOTHING AUDIO HUB v1.1.5", null, (_, _) => ShowPopoverWindow());
        menu.Items.Add(new Forms.ToolStripSeparator());

        _ancSubMenu = new Forms.ToolStripMenuItem("Noise Control");
        _ancSubMenu.DropDownItems.Add("ANC — High", null, (_, _) => _viewModel?.SetAncLevelCommand.Execute("High"));
        _ancSubMenu.DropDownItems.Add("ANC — Mid", null, (_, _) => _viewModel?.SetAncLevelCommand.Execute("Mid"));
        _ancSubMenu.DropDownItems.Add("ANC — Low", null, (_, _) => _viewModel?.SetAncLevelCommand.Execute("Low"));
        _ancSubMenu.DropDownItems.Add("ANC — Adaptive", null, (_, _) => _viewModel?.SetAncLevelCommand.Execute("Adaptive"));
        _ancSubMenu.DropDownItems.Add(new Forms.ToolStripSeparator());
        _ancSubMenu.DropDownItems.Add("Transparency", null, (_, _) => _viewModel?.SetNoiseControlCommand.Execute("Transparency"));
        _ancSubMenu.DropDownItems.Add("Off", null, (_, _) => _viewModel?.SetNoiseControlCommand.Execute("Off"));
        menu.Items.Add(_ancSubMenu);

        _presetSubMenu = new Forms.ToolStripMenuItem("Community EQ Preset");
        menu.Items.Add(_presetSubMenu);

        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Scan Bluetooth Devices", null, (_, _) => _viewModel?.ScanHardwareCommand.Execute(null));
        menu.Items.Add("Quit NOTHING AUDIO HUB", null, async (_, _) => await ExitApplicationAsync());

        menu.Opening += (_, _) => SyncTrayMenuCheckedState();

        _trayMenu = menu;
        _trayIcon.ContextMenuStrip = menu;
        _trayIcon.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left)
            {
                Dispatcher.Invoke(TogglePopoverWindow);
            }
        };
    }

    private void ApplyTrayMenuTheme(bool isDark)
    {
        if (_trayMenu is null || _trayMenuFont is null)
            return;

        NothingTrayMenuRenderer.ApplyToMenu(_trayMenu, isDark, _trayMenuFont);
    }

    private void SyncTrayMenuCheckedState()
    {
        if (_viewModel is null)
            return;

        if (_ancSubMenu is not null)
        {
            _ancSubMenu.Enabled = _viewModel.IsLiveHardwareConnected;
        }

        if (_presetSubMenu is not null)
        {
            string activeId = _viewModel.ActivePreset.Id;
            for (int i = 0; i < _presetSubMenu.DropDownItems.Count; i++)
            {
                if (_presetSubMenu.DropDownItems[i] is Forms.ToolStripMenuItem item)
                {
                    item.Checked = item.Tag is string id && id == activeId;
                }
            }
        }

        ApplyTrayMenuTheme(_viewModel.IsDarkTheme);
    }

    private void RebuildTrayPresetMenu(DeviceProfile device)
    {
        if (_presetSubMenu is null) return;
        _presetSubMenu.DropDownItems.Clear();

        for (int i = 0; i < device.Presets.Count; i++)
        {
            int capturedIndex = i;
            var preset = device.Presets[i];
            var item = new Forms.ToolStripMenuItem(preset.DisplayTitle, null, (_, _) =>
                Dispatcher.Invoke(() => _viewModel?.SelectPresetCommand.Execute(capturedIndex)))
            {
                Tag = preset.Id
            };
            _presetSubMenu.DropDownItems.Add(item);
        }

        if (_viewModel is not null)
            ApplyTrayMenuTheme(_viewModel.IsDarkTheme);
    }

    private void UpdateTrayIcon(LiveDeviceState state)
    {
        if (_trayIcon is null) return;

        int? pct = state.IsHardwareConnected ? state.Battery.HeadlinePercent : null;
        if (_currentTrayIconHandle is null
            || _lastTrayBatteryPercent != pct
            || _lastTrayConnected != state.IsHardwareConnected)
        {
            var oldIcon = _currentTrayIconHandle;
            _currentTrayIconHandle = TrayIconRenderer.CreateDotMatrixBatteryIcon(
                pct,
                state.IsHardwareConnected);

            _trayIcon.Icon = _currentTrayIconHandle;
            oldIcon?.Dispose();

            _lastTrayBatteryPercent = pct;
            _lastTrayConnected = state.IsHardwareConnected;
        }

        if (_ancSubMenu is not null)
            _ancSubMenu.Enabled = state.IsHardwareConnected;

        string modelShort = _viewModel?.ActiveDevice.ShortName ?? "NOTHING AUDIO";
        string statusDetail = state.IsHardwareConnected ? state.Battery.FormatDetail() : "Not connected";
        string tooltip = $"{modelShort} · {statusDetail}";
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
        _mainWindow.SizeToContent = SizeToContent.Width;
        _mainWindow.PositionAboveTaskbar();
        _mainWindow.Show();
        LogPopoverWindowMetrics("after Show");
        _mainWindow.Activate();
        _mainWindow.Dispatcher.BeginInvoke(
            DispatcherPriority.Render,
            () =>
            {
                if (_mainWindow is not null && _mainWindow.IsVisible)
                    LogPopoverWindowMetrics("after Render");
            });
    }

    private void LogPopoverWindowMetrics(string stage)
    {
        if (_mainWindow is null || _viewModel is null) return;

        var inv = CultureInfo.InvariantCulture;
        var hwnd = new WindowInteropHelper(_mainWindow).Handle;
        var dpi = VisualTreeHelper.GetDpi(_mainWindow);
        var workArea = SystemParameters.WorkArea;

        string rectSummary;
        if (hwnd == IntPtr.Zero)
        {
            rectSummary = "GetWindowRect=unavailable (HWND=0)";
        }
        else if (GetWindowRect(hwnd, out var rect))
        {
            int pxW = rect.Right - rect.Left;
            int pxH = rect.Bottom - rect.Top;
            double dipW = dpi.DpiScaleX > 0 ? pxW / dpi.DpiScaleX : double.NaN;
            double dipH = dpi.DpiScaleY > 0 ? pxH / dpi.DpiScaleY : double.NaN;
            rectSummary = string.Create(
                inv,
                $"GetWindowRect=({rect.Left},{rect.Top},{rect.Right},{rect.Bottom}) pxSize={pxW}x{pxH} dipSize={dipW:F2}x{dipH:F2} dpiScale={dpi.DpiScaleX:F3}x{dpi.DpiScaleY:F3}");
        }
        else
        {
            int err = Marshal.GetLastWin32Error();
            rectSummary = $"GetWindowRect=FAILED(Win32={err})";
        }

        string msg = string.Create(
            inv,
            $"ShowPopoverWindow ({stage}): Width={_mainWindow.Width:F2}, ActualWidth={_mainWindow.ActualWidth:F2}, Height={_mainWindow.Height:F2}, ActualHeight={_mainWindow.ActualHeight:F2}, SizeToContent={_mainWindow.SizeToContent}, TargetWidth={_viewModel.WindowTargetWidth:F2}, PeqOpen={_viewModel.IsPeqDrawerOpen}, Left={_mainWindow.Left:F2}, Top={_mainWindow.Top:F2}, {rectSummary}, WorkArea=({workArea.Left:F0},{workArea.Top:F0},{workArea.Right:F0},{workArea.Bottom:F0})");

        _viewModel.Logger.LogInfo("WINDOW", msg);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect lpRect);

    public async Task ExitApplicationAsync()
    {
        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        _trayMenu?.Dispose();
        _trayMenu = null;

        _trayMenuFont?.Dispose();
        _trayMenuFont = null;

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
