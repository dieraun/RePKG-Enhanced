using System;
using System.ComponentModel;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using RePKG.Gui.ViewModels;

namespace RePKG.Gui.Views
{
    public partial class PreviewModeView : UserControl
    {
        private PreviewModeViewModel? _motionVm;
        private Window? _zoomWindow;
        private PreviewModeViewModel? _zoomViewModel;

        /// <summary>O8：当前由本视图打开的放大窗口（同一时刻最多一个，供诊断/测试）。</summary>
        internal bool HasActiveZoomWindow => _zoomWindow != null;

        public PreviewModeView()
        {
            InitializeComponent();
            PageMotion.AttachFlyout(this.FindControl<Button>("PreviewOptionsButton")?.Flyout);
            DataContextChanged += OnDataContextChangedForMotion;
        }

        private void OnDataContextChangedForMotion(object? sender, EventArgs e)
        {
            var vm = DataContext as PreviewModeViewModel;
            if (ReferenceEquals(vm, _motionVm)) return;
            if (_motionVm != null) _motionVm.PropertyChanged -= OnPreviewMotionPropertyChanged;
            _motionVm = vm;
            if (vm != null) vm.PropertyChanged += OnPreviewMotionPropertyChanged;
        }

        private void OnPreviewMotionPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(PreviewModeViewModel.PreviewImage))
            {
                if (_motionVm?.PreviewImage != null)
                    PageMotion.FadeIn(this.FindControl<Control>("PreviewImageElement"), PageMotion.PreviewFadeMilliseconds);
            }
            else if (e.PropertyName == nameof(PreviewModeViewModel.PreviewText))
            {
                if (_motionVm?.PreviewText != null)
                    PageMotion.FadeIn(this.FindControl<Control>("PreviewTextElement"), PageMotion.PreviewFadeMilliseconds);
            }
        }

        /// <summary>预览区尺寸变化时把实际像素尺寸告诉 VM（自适应档位据此挑 mipmap）。</summary>
        private void OnPreviewPanelSizeChanged(object? sender, SizeChangedEventArgs e)
        {
            if (DataContext is not PreviewModeViewModel vm || sender is not Control control)
                return;

            var scaling = TopLevel.GetTopLevel(control)?.RenderScaling ?? 1d;
            vm.UpdatePreviewViewport(
                (int) Math.Round(control.Bounds.Width * scaling),
                (int) Math.Round(control.Bounds.Height * scaling));
        }

        /// <summary>
        /// 预览框里的图片/视频首帧点击后用独立窗口按原始像素显示；
        /// 从 vm.PreviewImageBytes 重新解码，避免与会被下一次预览释放的 Bitmap 共享生命周期。
        /// G3：拖动平移、滚轮缩放、双击在「适应窗口 / 100%」间切换；
        /// 图片区域内的点击与拖动不关闭窗口，只有关闭按钮、Esc 与遮罩空白处可关闭。
        /// </summary>
        private void OnPreviewImageTapped(object? sender, TappedEventArgs e)
        {
            if (DataContext is not PreviewModeViewModel vm || vm.PreviewImageBytes is not { Length: > 0 } bytes)
                return;

            // O8：同一 VM 只允许一个放大镜；重复点击只激活已有窗口，不叠加实例。
            if (_zoomWindow is { } existingZoom)
            {
                if (ReferenceEquals(_zoomViewModel, vm))
                {
                    existingZoom.Activate();
                    return;
                }

                existingZoom.Close();
                _zoomWindow = null;
                _zoomViewModel = null;
            }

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

            var scale = new ScaleTransform(1, 1);
            var translate = new TranslateTransform();
            var zoomBackdrop = ResolveThemeBrush("GgZoomBackdropBrush", Color.FromArgb(0xE6, 0x1E, 0x1E, 0x1E));
            var zoomOverlay = ResolveThemeBrush("GgZoomOverlayBrush", Color.FromArgb(0xB4, 0x10, 0x10, 0x10));
            var zoomInk = ResolveThemeBrush("GgZoomInkBrush", Colors.White);
            var image = new Image
            {
                Source = bitmap,
                Stretch = Stretch.Uniform,
                RenderTransformOrigin = RelativePoint.Center,
                RenderTransform = new TransformGroup { Children = { scale, translate } }
            };

            var hint = new TextBlock
            {
                Text = vm.ZoomControlsHint,
                FontSize = 12,
                Foreground = zoomInk,
                Opacity = 0.75,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 12),
                IsHitTestVisible = false
            };

            // A4：放大窗口的上一张 / 下一张，只在图片类条目之间移动。
            var prevButton = new Button
            {
                Content = vm.Localizer.Get("gui.preview.zoomPrev"),
                FontSize = 12,
                Margin = new Thickness(0, 0, 6, 0)
            };
            var nextButton = new Button
            {
                Content = vm.Localizer.Get("gui.preview.zoomNext"),
                FontSize = 12
            };
            var nav = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 12, 12, 0)
            };
            nav.Children.Add(prevButton);
            nav.Children.Add(nextButton);

            // 第三轮补充：切图时高质量解码要等（贴图大、机器慢更明显），
            // 用一个半透明遮罩盖住整块预览区，避免用户以为按钮没反应或程序挂了。
            var loadingPanel = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Spacing = 10
            };
            loadingPanel.Children.Add(new TextBlock
            {
                Text = vm.Localizer.Get("gui.preview.zoomLoading"),
                Foreground = zoomInk,
                FontSize = 13,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            loadingPanel.Children.Add(new ProgressBar
            {
                IsIndeterminate = true,
                Width = 180,
                Height = 4,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            var loadingOverlay = new Border
            {
                Background = zoomOverlay,
                IsVisible = false,
                Child = loadingPanel
            };

            // 遮罩用半透明底色，图片留白不再是一块突兀纯黑（G2 黑边观感）。
            var root = new Grid
            {
                Background = zoomBackdrop,
                Children = { image, hint, nav, loadingOverlay }
            };

            var window = new Window
            {
                Icon = RePKG.Gui.Services.BrandAssets.Icon,
                Title = vm.ZoomTitle,
                Width = width,
                Height = height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Content = root,
                Background = zoomBackdrop
            };

            var dragging = false;
            var lastPoint = default(Point);

            image.PointerPressed += (_, args) =>
            {
                var point = args.GetCurrentPoint(image);

                if (!point.Properties.IsLeftButtonPressed)
                    return;

                // 双击：适应窗口（scale=1）与 100% 之间切换；拖动不会被当成关闭。
                if (args.ClickCount == 2)
                {
                    var fit = ComputeFitScale(bitmap, image.Bounds);
                    var target = Math.Abs(scale.ScaleX - 1d) < 0.01d ? 1d / fit : 1d;

                    scale.ScaleX = target;
                    scale.ScaleY = target;
                    translate.X = 0;
                    translate.Y = 0;
                    args.Handled = true;

                    return;
                }

                dragging = true;
                lastPoint = args.GetPosition(root);
                args.Pointer.Capture(image);
                args.Handled = true;
            };

            image.PointerMoved += (_, args) =>
            {
                if (!dragging)
                    return;

                var point = args.GetPosition(root);
                translate.X += point.X - lastPoint.X;
                translate.Y += point.Y - lastPoint.Y;
                lastPoint = point;
                args.Handled = true;
            };

            image.PointerReleased += (_, args) =>
            {
                if (!dragging)
                    return;

                dragging = false;
                args.Pointer.Capture(null);
                args.Handled = true;
            };

            image.PointerWheelChanged += (_, args) =>
            {
                var factor = Math.Pow(1.15, args.Delta.Y);
                var target = Math.Clamp(scale.ScaleX * factor, 0.05d, 20d);

                scale.ScaleX = target;
                scale.ScaleY = target;
                args.Handled = true;
            };

            // 只有点在遮罩空白（root 自身）才关闭；图片区域内的点击交给上面的处理器。
            root.PointerPressed += (_, args) =>
            {
                if (ReferenceEquals(args.Source, root))
                    window.Close();
            };

            // 120ms 后再显示，避免小图秒开时闪一下遮罩。
            var loadingDelay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            var loadingWanted = false;

            loadingDelay.Tick += (_, _) =>
            {
                loadingDelay.Stop();

                if (loadingWanted)
                    loadingOverlay.IsVisible = true;
            };

            void SetLoading(bool loading)
            {
                loadingWanted = loading;

                if (!loading)
                {
                    loadingDelay.Stop();
                    loadingOverlay.IsVisible = false;

                    return;
                }

                loadingDelay.Start();
            }

            void SyncNavigation()
            {
                prevButton.IsEnabled = vm.FindNeighbourImage(-1) != null;
                nextButton.IsEnabled = vm.FindNeighbourImage(1) != null;
            }

            // PreviewImageBytes 为空的瞬间既可能是切到文本/其它包，也可能是切图加载的开始。
            // 延后一拍再判断：缓存命中的同步换图此时已有新字节；仍在加载的图片保留窗口并显示遮罩；
            // 最终没有图片（文本、空选区、解码失败）才关闭放大镜，避免留下旧图。
            void CloseIfStillWithoutImage()
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (!ReferenceEquals(_zoomWindow, window))
                        return;

                    if (vm.PreviewImageBytes is not { Length: > 0 } && !vm.IsPreviewLoading)
                        window.Close();
                }, DispatcherPriority.Background);
            }

            // 切换条目后 PreviewImageBytes 会异步变化，窗口内同步换图并复位缩放。
            void OnViewModelPropertyChanged(object? _, System.ComponentModel.PropertyChangedEventArgs args)
            {
                if (args.PropertyName == nameof(PreviewModeViewModel.IsPreviewLoading))
                {
                    SetLoading(vm.IsPreviewLoading && vm.PreviewImageBytes is not { Length: > 0 });

                    if (!vm.IsPreviewLoading && vm.PreviewImageBytes is not { Length: > 0 })
                        window.Close();

                    return;
                }

                if (args.PropertyName == nameof(PreviewModeViewModel.SelectedEntry))
                {
                    SyncNavigation();
                    return;
                }

                if (args.PropertyName != nameof(PreviewModeViewModel.PreviewImageBytes))
                    return;

                if (vm.PreviewImageBytes is not { Length: > 0 } next)
                {
                    SetLoading(vm.IsPreviewLoading);
                    CloseIfStillWithoutImage();
                    return;
                }

                using var nextStream = new MemoryStream(next);
                var fresh = new Bitmap(nextStream);
                var previous = image.Source as Bitmap;

                image.Source = fresh;
                previous?.Dispose();

                scale.ScaleX = 1;
                scale.ScaleY = 1;
                translate.X = 0;
                translate.Y = 0;
                window.Title = vm.ZoomTitle;

                SetLoading(false);
                SyncNavigation();
            }

            prevButton.Click += (_, _) =>
            {
                if (vm.GoToNeighbourImage(-1))
                    SetLoading(vm.IsPreviewLoading);
            };
            nextButton.Click += (_, _) =>
            {
                if (vm.GoToNeighbourImage(1))
                    SetLoading(vm.IsPreviewLoading);
            };

            SyncNavigation();
            vm.PropertyChanged += OnViewModelPropertyChanged;

            window.KeyDown += (_, args) =>
            {
                switch (args.Key)
                {
                    case Key.Escape:
                        args.Handled = true;
                        window.Close();

                        return;
                    // A4：左右方向键在图片之间翻页。
                    case Key.Left:
                        args.Handled = true;

                        if (vm.GoToNeighbourImage(-1))
                            SetLoading(vm.IsPreviewLoading);

                        return;
                    case Key.Right:
                        args.Handled = true;

                        if (vm.GoToNeighbourImage(1))
                            SetLoading(vm.IsPreviewLoading);

                        return;
                }
            };

            window.Closed += (_, _) =>
            {
                loadingDelay.Stop();
                vm.PropertyChanged -= OnViewModelPropertyChanged;

                (image.Source as Bitmap)?.Dispose();

                if (ReferenceEquals(_zoomWindow, window))
                {
                    _zoomWindow = null;
                    _zoomViewModel = null;
                }
            };

            _zoomWindow = window;
            _zoomViewModel = vm;
            window.Show(owner);
            window.Focus();
        }

        /// <summary>适应窗口时的缩放系数：1 表示整图可见，1/fit 表示 100% 原始像素。</summary>
        /// <summary>缩放查看器跟随当前主题：浅色为暖纸底 + 墨色字，深色保持原灯箱底 + 白字。</summary>
        private static IBrush ResolveThemeBrush(string key, Color fallback)
        {
            var app = global::Avalonia.Application.Current;
            if (app != null && app.TryGetResource(key, app.ActualThemeVariant, out var value) && value is IBrush brush)
                return brush;
            return new SolidColorBrush(fallback);
        }

        private static double ComputeFitScale(Bitmap bitmap, Rect bounds)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0)
                return 1d;

            return Math.Min(bounds.Width / bitmap.PixelSize.Width, bounds.Height / bitmap.PixelSize.Height);
        }
    }
}
