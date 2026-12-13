using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace RePKG.Gui.Views
{
    public partial class UnpackModeView : UserControl
    {
        private double _dragStartHeight;
        private double _dragStartY;
        private bool _dragging;

        public UnpackModeView()
        {
            InitializeComponent();
        }

        // 错误区上沿拖拽：向下拖把日志区拉高，最小 80，最多留 160 给上面的列表。
        // 拖拽期间捕获指针，避免鼠标一快就脱离 8px 的分隔条导致拖不动。
        private void OnIssuesSplitterPressed(object? sender, PointerPressedEventArgs e)
        {
            if (sender is not InputElement handle)
                return;

            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
                return;

            _dragging = true;
            _dragStartY = e.GetPosition(this).Y;
            _dragStartHeight = IssuesHost.Bounds.Height;
            e.Pointer.Capture(handle);
            e.Handled = true;
        }

        private void OnIssuesSplitterMoved(object? sender, PointerEventArgs e)
        {
            if (!_dragging)
                return;

            var delta = e.GetPosition(this).Y - _dragStartY;
            var maxHeight = Math.Max(80, Bounds.Height - 160);

            IssuesHost.Height = Math.Clamp(_dragStartHeight - delta, 80, maxHeight);
            e.Handled = true;
        }

        private void OnIssuesSplitterReleased(object? sender, PointerReleasedEventArgs e)
        {
            EndIssuesDrag(e.Pointer);
            e.Handled = true;
        }

        private void OnIssuesSplitterCaptureLost(object? sender, PointerCaptureLostEventArgs e)
        {
            _dragging = false;
        }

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
            _dragging = false;
            pointer?.Capture(null);
        }
    }
}
