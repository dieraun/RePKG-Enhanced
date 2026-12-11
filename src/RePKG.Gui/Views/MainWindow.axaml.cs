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
