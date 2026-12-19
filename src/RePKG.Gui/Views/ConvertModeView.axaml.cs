using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using RePKG.Gui.ViewModels;

namespace RePKG.Gui.Views
{
    public partial class ConvertModeView : UserControl
    {
        private Point _dragStart;
        private PointerPressedEventArgs? _dragPress;
        private ConvertItemViewModel? _dragItem;

        public ConvertModeView()
        {
            InitializeComponent();
            PageMotion.AttachFlyout(this.FindControl<Button>("AddMediaButton")?.Flyout);
        }

        private void OnItemPointerPressed(object? sender, PointerPressedEventArgs e)
        {
            if (DataContext is not ConvertModeViewModel)
                return;

            if (!e.GetCurrentPoint(ItemsList).Properties.IsLeftButtonPressed)
                return;

            _dragStart = e.GetPosition(ItemsList);
            _dragPress = e;
            _dragItem = FindItem(e.Source as Visual)?.DataContext as ConvertItemViewModel;
        }

        private async void OnItemPointerMoved(object? sender, PointerEventArgs e)
        {
            if (_dragItem == null || _dragPress == null)
                return;

            if (!e.GetCurrentPoint(ItemsList).Properties.IsLeftButtonPressed)
            {
                ResetDrag();
                return;
            }

            var delta = e.GetPosition(ItemsList) - _dragStart;

            if (Math.Abs(delta.X) < 6 && Math.Abs(delta.Y) < 6)
                return;

            var item = _dragItem;
            var press = _dragPress;
            ResetDrag();

            if (DataContext is not ConvertModeViewModel viewModel)
                return;

            viewModel.SelectedItem = item;

            var transfer = new DataTransfer();
            transfer.Add(DataTransferItem.CreateText(item!.Path));

            try
            {
                await DragDrop.DoDragDropAsync(press, transfer, DragDropEffects.Move);
            }
            catch (Exception)
            {
                // 拖拽被系统取消时不改变列表顺序。
            }
        }

        private void OnItemPointerReleased(object? sender, PointerReleasedEventArgs e) => ResetDrag();

        private void OnItemDragOver(object? sender, DragEventArgs e)
        {
            e.DragEffects = e.DataTransfer.Contains(DataFormat.Text)
                ? DragDropEffects.Move
                : DragDropEffects.None;
            e.Handled = true;
        }

        private void OnItemDrop(object? sender, DragEventArgs e)
        {
            if (DataContext is not ConvertModeViewModel viewModel)
                return;

            var path = e.DataTransfer.TryGetText();
            var target = FindItem(e.Source as Visual)?.DataContext as ConvertItemViewModel;

            if (string.IsNullOrEmpty(path) || target == null)
                return;

            viewModel.MoveItem(path, viewModel.Items.IndexOf(target));
            e.Handled = true;
        }

        private void ResetDrag()
        {
            _dragPress = null;
            _dragItem = null;
        }

        private static ListBoxItem? FindItem(Visual? source)
        {
            while (source != null && source is not ListBoxItem)
                source = source.GetVisualParent();

            return source as ListBoxItem;
        }

    }
}
