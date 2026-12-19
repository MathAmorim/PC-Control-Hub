using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PCControlHub.Models;
using PCControlHub.Services;
using PCControlHub.ViewModels;

namespace PCControlHub;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly GlobalHotkeyService _hotkeyService = new();
    private readonly MouseLockService _mouseLockService = new();
    private readonly TrayIconService _trayService = new();
    private bool _forceExit;
    private OverlaySectionId? _draggedSection;
    private WindowState _lastNonMinimizedState = WindowState.Normal;

    public MainWindow(bool startMinimized = false)
    {
        InitializeComponent();
        _viewModel = new MainViewModel();
        DataContext = _viewModel;

        _trayService.Initialize();
        _trayService.RestoreRequested += () => Dispatcher.Invoke(RestoreFromTray);
        _trayService.TogglePerformanceMonitorRequested += () => Dispatcher.Invoke(() => _viewModel.ToggleOverlayCommand.Execute(null));
        _trayService.ToggleStartWithWindowsRequested += () => Dispatcher.Invoke(() => _ = _viewModel.ToggleStartWithWindowsFromTrayAsync());
        _trayService.ToggleStartMinimizedRequested += () => Dispatcher.Invoke(() => _ = _viewModel.ToggleStartMinimizedFromTrayAsync());
        _trayService.MenuOpening += () => Dispatcher.Invoke(SyncTrayMenuState);
        _trayService.ExitRequested += () => Dispatcher.Invoke(() =>
        {
            _forceExit = true;
            Close();
        });
        SyncTrayMenuState();

        _viewModel.HotkeyChanged += hotkey => Dispatcher.Invoke(() =>
        {
            if (!_hotkeyService.Register(this, hotkey))
                _viewModel.ReportError(AppErrorCode.GlobalHotkeyRegisterFailed, $"'{hotkey}' já está em uso.");
        });
        _viewModel.OverlayPreviewUpdated += (sections, settings) => Dispatcher.Invoke(() => UpdateLiveOverlayPreview(sections, settings));
        _viewModel.ColorPickerOpened += hex => Dispatcher.Invoke(() => ColorPickerControl.SetHex(hex));
        _viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainViewModel.SelectedPageIndex) && _viewModel.SelectedPageIndex == 3)
                NavAppsBtn.IsChecked = true;
            else if (args.PropertyName == nameof(MainViewModel.SelectedAppsTabIndex))
            {
                if (_viewModel.SelectedAppsTabIndex == 0) AppsCatalogTab.IsChecked = true;
                else if (_viewModel.SelectedAppsTabIndex == 1) AppsInstalledTab.IsChecked = true;
            }
            else if (args.PropertyName == nameof(MainViewModel.UiFontScale))
            {
                ApplyUiScale(_viewModel.UiFontScale);
            }
            else if (args.PropertyName is nameof(MainViewModel.IsOverlayEnabled)
                     or nameof(MainViewModel.StartWithWindows)
                     or nameof(MainViewModel.StartMinimizedToTray))
            {
                SyncTrayMenuState();
            }
        };
        ColorPickerControl.ColorChanged += hex => _viewModel.ApplyPickedColor(hex);

        SourceInitialized += (_, _) =>
        {
            _hotkeyService.HotkeyPressed += () => _viewModel.ToggleOverlayCommand.Execute(null);
            _hotkeyService.Register(this, _viewModel.OverlayHotkeyName);
        };

        Loaded += async (_, _) => await _viewModel.InitializeAsync();
        Deactivated += (_, _) => UnlockMouseIfLocked();
        StateChanged += OnWindowStateChanged;
        PreviewKeyDown += OnWindowPreviewKeyDown;
        Closing += OnWindowClosing;
        Closed += (_, _) =>
        {
            UnlockMouseIfLocked();
            _hotkeyService.Dispose();
            _trayService.Dispose();
            _viewModel.Dispose();
        };

        ApplySavedWindowPlacement();
        ApplyUiScale(_viewModel.UiFontScale);

        _lastNonMinimizedState = _viewModel.IsWindowMaximized ? WindowState.Maximized : WindowState.Normal;

        if (startMinimized)
        {
            ShowInTaskbar = false;
            WindowState = WindowState.Minimized;
            _ = _viewModel.InitializeAsync();
        }
        else if (_viewModel.IsWindowMaximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    private void SyncTrayMenuState()
    {
        _trayService.UpdateState(
            _viewModel.IsOverlayEnabled,
            _viewModel.StartWithWindows,
            _viewModel.StartMinimizedToTray);
    }

    private void ApplySavedWindowPlacement()
    {
        var screens = System.Windows.Forms.Screen.AllScreens
            .Select(s => new ScreenRect(s.WorkingArea.Left, s.WorkingArea.Top, s.WorkingArea.Width, s.WorkingArea.Height))
            .ToList();
        var valid = ThemeAndWindowService.EnsureVisibleOnScreens(_viewModel.GetSavedWindowPlacement(), screens);
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = valid.Left ?? 100;
        Top = valid.Top ?? 100;
        Width = valid.Width;
        Height = valid.Height;
    }

    private void ApplyUiScale(double scale)
    {
        double clamped = Math.Clamp(scale, 0.9, 1.25);
        if (Content is FrameworkElement root)
            root.LayoutTransform = Math.Abs(clamped - 1.0) < 0.01 ? Transform.Identity : new ScaleTransform(clamped, clamped);
    }

    private void UpdateLiveOverlayPreview(IReadOnlyList<OverlaySectionRenderData> sections, OverlaySettings settings)
    {
        byte alpha = (byte)Math.Clamp(Math.Round(settings.BackgroundOpacity * 255.0), 0, 255);
        OverlayPreviewBox.Background = new SolidColorBrush(Color.FromArgb(alpha, 16, 18, 22));
        OverlayPreviewBox.BorderBrush = alpha > 15
            ? new SolidColorBrush(Color.FromArgb(Math.Min((byte)120, alpha), 43, 48, 56))
            : Brushes.Transparent;
        OverlayPreviewBox.BorderThickness = alpha > 15 ? new Thickness(1) : new Thickness(0);
        OverlayPreviewHost.Content = OverlayWindow.BuildVisualContent(sections, settings);
    }

    private void OnWindowClosing(object? sender, CancelEventArgs e)
    {
        var bounds = WindowState == WindowState.Normal
            ? new Rect(Left, Top, Width, Height)
            : RestoreBounds;
        _viewModel.SaveWindowPlacement(new WindowPlacementData
        {
            Left = bounds.Left,
            Top = bounds.Top,
            Width = bounds.Width,
            Height = bounds.Height,
            IsMaximized = WindowState == WindowState.Maximized
        });

        if (!_forceExit && _viewModel.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            ShowInTaskbar = false;
        }
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (WindowState != WindowState.Minimized)
        {
            _lastNonMinimizedState = WindowState;
            _viewModel.IsWindowMaximized = WindowState == WindowState.Maximized;
        }
    }

    public void RestoreFromTray()
    {
        ShowInTaskbar = true;
        Show();
        WindowState = _lastNonMinimizedState;
        Activate();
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

    private void OnSettingsTabChecked(object sender, RoutedEventArgs e)
    {
        if (_viewModel == null) return;
        if (sender is RadioButton rb && int.TryParse(rb.Tag?.ToString(), out int index))
            _viewModel.SelectedSettingsTabIndex = index;
    }

    private void OnAppsTabChecked(object sender, RoutedEventArgs e)
    {
        if (_viewModel == null) return;
        if (sender is RadioButton rb && int.TryParse(rb.Tag?.ToString(), out int index))
            _viewModel.SelectedAppsTabIndex = index;
    }

    private void OnInstalledAppsFilterChecked(object sender, RoutedEventArgs e)
    {
        if (_viewModel == null) return;
        if (sender is RadioButton rb && int.TryParse(rb.Tag?.ToString(), out int filter))
            _viewModel.SelectedInstalledAppsFilter = filter;
    }

    private void OnMouseTestAreaMove(object sender, MouseEventArgs e) => _viewModel.OnTestMouseMove();

    private void OnMouseTestAreaDown(object sender, MouseButtonEventArgs e) => _viewModel.OnTestMouseClick();

    private void OnToggleMouseLockClick(object sender, RoutedEventArgs e)
    {
        if (_mouseLockService.IsLocked || _viewModel.IsMouseLocked)
        {
            UnlockMouseIfLocked();
            return;
        }

        _viewModel.IsMouseLocked = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (!_viewModel.IsMouseLocked) return;
            if (!_mouseLockService.LockToElement(MouseTestExpandedArea))
            {
                _viewModel.IsMouseLocked = false;
                _viewModel.ReportError(AppErrorCode.MouseLockFailed);
            }
        });
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_viewModel.IsRecordingHotkey)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape)
            {
                _viewModel.IsRecordingHotkey = false;
                e.Handled = true;
                return;
            }

            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
                return;

            string formatted = GlobalHotkeyService.FormatHotkey(Keyboard.Modifiers, key);
            _viewModel.ApplyRecordedHotkey(formatted);
            e.Handled = true;
            return;
        }

        if (_mouseLockService.IsLocked &&
            (e.Key == Key.Escape || (e.Key == Key.System && e.SystemKey == Key.M)))
        {
            UnlockMouseIfLocked();
            e.Handled = true;
        }
    }

    private void UnlockMouseIfLocked()
    {
        if (!_mouseLockService.IsLocked && !_viewModel.IsMouseLocked) return;
        if (_mouseLockService.IsLocked)
            _mouseLockService.Unlock();
        _viewModel.IsMouseLocked = false;
    }

    private void OnPackageSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            _viewModel.SearchWingetCommand.Execute(null);
    }

    private void OnOverlaySectionMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is Border border && border.DataContext is OverlaySectionId id)
        {
            _draggedSection = id;
            OverlayOrderList.CaptureMouse();
            e.Handled = true;
        }
    }

    private void OnOverlayOrderListMouseMove(object sender, MouseEventArgs e)
    {
        if (!_draggedSection.HasValue || e.LeftButton != MouseButtonState.Pressed)
            return;

        int count = _viewModel.OverlaySectionOrder.Count;
        if (count <= 1 || OverlayOrderList.ActualHeight <= 0) return;

        Point posInList = e.GetPosition(OverlayOrderList);
        double slotHeight = OverlayOrderList.ActualHeight / count;
        int targetIndex = Math.Clamp((int)(posInList.Y / slotHeight), 0, count - 1);

        var targetId = _viewModel.OverlaySectionOrder[targetIndex];
        if (targetId != _draggedSection.Value)
        {
            _viewModel.MoveOverlaySection(_draggedSection.Value, targetId);
        }
    }

    private void OnOverlayOrderListMouseUp(object sender, MouseEventArgs e)
    {
        if (OverlayOrderList.IsMouseCaptured)
            OverlayOrderList.ReleaseMouseCapture();
        _draggedSection = null;
    }
}
