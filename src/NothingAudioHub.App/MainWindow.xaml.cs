using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using NothingAudioHub.App.ViewModels;

namespace NothingAudioHub.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;

        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        IsVisibleChanged += OnWindowIsVisibleChanged;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                if (_viewModel.IsAboutOpen)
                    _viewModel.IsAboutOpen = false;
                else
                    Hide();
            }
        };
    }

    private void OnWindowIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is bool visible && !visible)
        {
            // Defer until WPF completes hiding/unrendering the visual tree, then trim working set for tray idle
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                if (!IsVisible)
                {
                    _viewModel.TrimMemoryForTray("minimized to tray");
                }
            });
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.WindowTargetWidth))
        {
            // Keep right edge cleanly anchored above the taskbar when toggling the 8-Band PEQ drawer
            PositionAboveTaskbar();
        }
    }

    public void PositionAboveTaskbar()
    {
        var workArea = SystemParameters.WorkArea;
        double targetW = _viewModel.WindowTargetWidth;
        double targetH = Height;

        Left = Math.Max(workArea.Left + 8, workArea.Right - targetW - 12);
        Top = Math.Max(workArea.Top + 8, workArea.Bottom - targetH - 12);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void HideToTray_Click(object sender, RoutedEventArgs e)
    {
        Hide();
    }

    private async void QuitApp_Click(object sender, RoutedEventArgs e)
    {
        if (Application.Current is App app)
        {
            await app.ExitApplicationAsync();
        }
        else
        {
            Close();
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Hide to tray instead of terminating unless Application.Shutdown() is invoked
        e.Cancel = true;
        Hide();
    }
}
