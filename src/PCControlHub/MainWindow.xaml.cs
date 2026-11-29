using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PCControlHub.Services;
using PCControlHub.ViewModels;

namespace PCControlHub;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly GlobalHotkeyService _hotkeyService = new();
    private readonly MouseLockService _mouseLockService = new();

    public MainWindow()
    {
        InitializeComponent();
        _viewModel = new MainViewModel();
        DataContext = _viewModel;

        SourceInitialized += (_, _) =>
        {
            _hotkeyService.HotkeyPressed += () => _viewModel.ToggleOverlayCommand.Execute(null);
            _hotkeyService.Register(this);
        };
        Loaded += async (_, _) => await _viewModel.InitializeAsync();
        Deactivated += (_, _) => UnlockMouseIfLocked();
        PreviewKeyDown += OnWindowPreviewKeyDown;
        Closed += (_, _) =>
        {
            UnlockMouseIfLocked();
            _hotkeyService.Dispose();
            _viewModel.Dispose();
        };
    }

    private void OnNavChecked(object sender, RoutedEventArgs e)
    {
        if (_viewModel == null) return;
        UnlockMouseIfLocked();
        if (sender is RadioButton rb && int.TryParse(rb.Tag?.ToString(), out int index))
            _viewModel.SelectedPageIndex = index;
    }

    private void OnOptimizeTabChecked(object sender, RoutedEventArgs e)
    {
        if (_viewModel == null) return;
        if (sender is RadioButton rb && int.TryParse(rb.Tag?.ToString(), out int index))
            _viewModel.SelectedOptimizeTabIndex = index;
    }

    private void OnMouseTestAreaMove(object sender, MouseEventArgs e) => _viewModel.OnTestMouseMove();

    private void OnMouseTestAreaDown(object sender, MouseButtonEventArgs e) => _viewModel.OnTestMouseClick();

    private void OnToggleMouseLockClick(object sender, RoutedEventArgs e)
    {
        if (_mouseLockService.IsLocked)
        {
            UnlockMouseIfLocked();
        }
        else if (_mouseLockService.LockToElement(MouseTestArea))
        {
            _viewModel.IsMouseLocked = true;
        }
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_mouseLockService.IsLocked &&
            (e.Key == Key.Escape || (e.Key == Key.System && e.SystemKey == Key.M)))
        {
            UnlockMouseIfLocked();
            e.Handled = true;
        }
    }

    private void UnlockMouseIfLocked()
    {
        if (!_mouseLockService.IsLocked) return;
        _mouseLockService.Unlock();
        _viewModel.IsMouseLocked = false;
    }

    private void OnPackageSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            _viewModel.SearchWingetCommand.Execute(null);
    }
}
