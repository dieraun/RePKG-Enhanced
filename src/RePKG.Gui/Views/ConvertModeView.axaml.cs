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
        private double _issuesDragStartHeight;
        private double _issuesDragStartY;
        private bool _draggingIssues;
        private PointerPressedEventArgs? _dragPress;
        private ConvertItemViewModel? _dragItem;

        public ConvertModeView()
        {
            InitializeComponent();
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

        private static ListBoxItem? FindItem(Visual? source)
        {
            while (source != null && source is not ListBoxItem)
                source = source.GetVisualParent();

            return source as ListBoxItem;
        }

        // 错误区上沿拖拽：向下拖把日志区拉高，向上拖压到最小 80。
        // 必须把指针捕获到分隔条上，否则鼠标拖快了离开 8px 的条就收不到 Moved，界面像卡死。
        private void OnIssuesSplitterPressed(object? sender, PointerPressedEventArgs e)
        {
            if (sender is not InputElement handle)
                return;

            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;

            _draggingIssues = true;
            _issuesDragStartY = e.GetPosition(this).Y;
            _issuesDragStartHeight = IssuesHost.Bounds.Height;
            e.Pointer.Capture(handle);
            e.Handled = true;
        }

        private void OnIssuesSplitterMoved(object? sender, PointerEventArgs e)
        {
            if (!_draggingIssues)
                return;

            var delta = e.GetPosition(this).Y - _issuesDragStartY;
            var maxHeight = Math.Max(80, Bounds.Height - 160);

            IssuesHost.Height = Math.Clamp(_issuesDragStartHeight - delta, 80, maxHeight);
            e.Handled = true;
        }

        private void OnIssuesSplitterReleased(object? sender, PointerReleasedEventArgs e)
        {
            EndIssuesDrag(e.Pointer);
            e.Handled = true;
        }

        private void OnIssuesSplitterCaptureLost(object? sender, PointerCaptureLostEventArgs e)
        {
            _draggingIssues = false;
        }

        // 窗口被拉小时，用户先前拖大的错误区不能把上面的列表挤没。
        private void OnViewSizeChanged(object? sender, SizeChangedEventArgs e)
        {
            if (IssuesHost == null)
                return;

            var maxHeight = Math.Max(80, Bounds.Height - 160);

            if (IssuesHost.Height > maxHeight)
                IssuesHost.Height = maxHeight;
        }

        private void EndIssuesDrag(IPointer? pointer)
        {
            _draggingIssues = false;
            pointer?.Capture(null);
        }

        private void ResetDrag()
        {
            _dragPress = null;
            _dragItem = null;
        }
    }
}
