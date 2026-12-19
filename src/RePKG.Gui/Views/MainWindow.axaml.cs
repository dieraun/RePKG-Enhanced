using System;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;

namespace RePKG.Gui.Views
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();

            DragDrop.SetAllowDrop(this, true);
            AddHandler(DragDrop.DragOverEvent, OnDragOver);
            AddHandler(DragDrop.DropEvent, OnDrop);
            KeyDown += OnWindowKeyDown;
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

            var paths = new System.Collections.Generic.List<string>();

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
            catch (Exception)
            {
                // 拖放是命令边界；各模式的 LoadAsync 已把可读错误写进状态栏。
            }
        }
    }
}
