using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;

namespace RePKG.Gui.Views
{
    public partial class MainWindow : Window
    {
        private ViewModels.MainWindowViewModel? _motionViewModel;
        private int _lastMotionTab = -1;
        private bool _isLoaded;
        private bool _firstEnterPlayed;

        public MainWindow()
        {
            InitializeComponent();

            DragDrop.SetAllowDrop(this, true);
            AddHandler(DragDrop.DragOverEvent, OnDragOver);
            AddHandler(DragDrop.DropEvent, OnDrop);
            KeyDown += OnWindowKeyDown;
            Loaded += OnLoadedForMotion;
            DataContextChanged += OnDataContextChangedForMotion;
        }

        private void OnLoadedForMotion(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
        {
            _isLoaded = true;
            AttachMotion();

            // 首次进主窗口：当前页只播一次 200ms 淡入上浮；之后模块切换统一 170ms。
            if (!_firstEnterPlayed && _motionViewModel != null)
            {
                _firstEnterPlayed = true;
                PlayCurrentPage(PageMotion.FirstEnterMilliseconds);
            }
        }

        private void OnDataContextChangedForMotion(object? sender, EventArgs e)
        {
            AttachMotion();
            if (_isLoaded && !_firstEnterPlayed && _motionViewModel != null)
            {
                _firstEnterPlayed = true;
                PlayCurrentPage(PageMotion.FirstEnterMilliseconds);
            }
        }

        private void AttachMotion()
        {
            var vm = DataContext as ViewModels.MainWindowViewModel;
            if (ReferenceEquals(vm, _motionViewModel))
                return;

            if (_motionViewModel != null)
                _motionViewModel.PropertyChanged -= OnMotionViewModelPropertyChanged;

            _motionViewModel = vm;
            if (vm != null)
            {
                vm.PropertyChanged += OnMotionViewModelPropertyChanged;
                _lastMotionTab = vm.SelectedTabIndex;
                _firstEnterPlayed = false;
            }
        }

        private void OnMotionViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName != nameof(ViewModels.MainWindowViewModel.SelectedTabIndex) || _motionViewModel == null)
                return;

            var index = _motionViewModel.SelectedTabIndex;
            if (index == _lastMotionTab)
                return;

            _lastMotionTab = index;
            if (_isLoaded)
                PlayCurrentPage(PageMotion.ModuleEnterMilliseconds);
        }

        private void PlayCurrentPage(int durationMilliseconds)
        {
            if (!_isLoaded || _motionViewModel == null)
                return;

            var name = _motionViewModel.SelectedTabIndex switch
            {
                0 => "PreviewPage",
                1 => "UnpackPage",
                2 => "ConvertPage",
                3 => "SettingsPage",
                4 => "AboutPageView",
                _ => null
            };

            if (name == null)
                return;

            // 只动画新页；旧页由 IsVisible=false 立即隐藏，不重建页面、不丢滚动与选中状态。
            PageMotion.PlayEnter(this.FindControl<Control>(name), durationMilliseconds, 6d);
        }

        private void OnWindowKeyDown(object? sender, KeyEventArgs e)
        {
            if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) || DataContext is not ViewModels.MainWindowViewModel viewModel)
                return;

            var index = e.Key switch
            {
                Key.D1 or Key.NumPad1 => 0,
                Key.D2 or Key.NumPad2 => 1,
                Key.D3 or Key.NumPad3 => 2,
                Key.D4 or Key.NumPad4 => 3,
                Key.D5 or Key.NumPad5 => 4,
                _ => -1
            };

            if (index >= 0)
            {
                viewModel.SelectedTabIndex = index;
                e.Handled = true;
            }
        }

        private static void OnDragOver(object? sender, DragEventArgs e)
        {
            var items = e.DataTransfer.TryGetFiles();

            e.DragEffects = items is { Length: > 0 }
                ? DragDropEffects.Copy
                : DragDropEffects.None;
        }

        private async void OnDrop(object? sender, DragEventArgs e)
        {
            if (DataContext is not ViewModels.MainWindowViewModel viewModel)
                return;

            var files = e.DataTransfer.TryGetFiles();

            if (files == null)
                return;

            var paths = new List<string>();

            foreach (var item in files)
            {
                var path = item.TryGetLocalPath();

                if (!string.IsNullOrEmpty(path))
                    paths.Add(path);
            }

            if (paths.Count == 0)
                return;

            try
            {
                await viewModel.HandleDroppedAsync(paths);
            }
            catch (Exception ex)
            {
                // B13：拖放是命令边界，路径枚举/权限等异常必须给用户可见反馈，不能静默吞掉。
                viewModel.ReportDropFailure(ex);
            }
        }
    }
}
