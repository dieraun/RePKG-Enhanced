using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using RePKG.Gui.ViewModels;

namespace RePKG.Gui.Views
{
    public partial class PreviewModeView : UserControl
    {
        public PreviewModeView()
        {
            InitializeComponent();
        }

        /// <summary>
        /// 预览框里的图片/视频首帧点击后用独立窗口按原始像素显示；
        /// 从 vm.PreviewImageBytes 重新解码，避免与会被下一次预览释放的 Bitmap 共享生命周期。
        /// </summary>
        private void OnPreviewImageTapped(object? sender, TappedEventArgs e)
        {
            if (DataContext is not PreviewModeViewModel vm || vm.PreviewImageBytes is not {Length: > 0} bytes)
                return;

            var owner = TopLevel.GetTopLevel(this) as Window;

            if (owner == null)
                return;

            var working = owner.Screens.ScreenFromWindow(owner)?.WorkingArea
                ?? owner.Screens.Primary?.WorkingArea;
            var width = 1200d;
            var height = 800d;

            if (working is { } area)
            {
                width = Math.Min(1600d, area.Width * 0.9);
                height = Math.Min(1000d, area.Height * 0.9);
            }

            using var stream = new MemoryStream(bytes);
            var bitmap = new Bitmap(stream);
            var image = new Image
            {
                Source = bitmap,
                Stretch = Stretch.None,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var scroll = new ScrollViewer
            {
                Content = image,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            var window = new Window
            {
                Title = vm.ZoomTitle,
                Width = width,
                Height = height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = scroll
            };

            window.KeyDown += (_, args) =>
            {
                if (args.Key != Key.Escape)
                    return;

                args.Handled = true;
                window.Close();
            };
            scroll.PointerPressed += (_, args) =>
            {
                args.Handled = true;
                window.Close();
            };
            window.Closed += (_, _) => bitmap.Dispose();

            window.Show(owner);
        }
    }
}
