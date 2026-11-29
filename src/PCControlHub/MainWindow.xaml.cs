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
        Closed += (_, _) =>
        {
            _hotkeyService.Dispose();
            _viewModel.Dispose();
        };
    }

    private void OnNavChecked(object sender, RoutedEventArgs e)
    {
        if (_viewModel == null) return;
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
}
