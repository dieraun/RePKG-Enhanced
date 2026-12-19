// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced v4 透明底棋盘格）
// 预览图片透明区域使用 GgCheckerABrush / GgCheckerBBrush 两阶暖纸或石墨棋盘格；
// 只重写 Render，不引入位图合成缓存，不改变预览解码与缩放业务。

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace RePKG.Gui.Views
{
    public sealed class CheckerImage : Control
    {
        private const double TileSize = 8d;

        public static readonly StyledProperty<IImage?> SourceProperty =
            AvaloniaProperty.Register<CheckerImage, IImage?>(nameof(Source));

        public static readonly StyledProperty<IBrush?> CheckerABrushProperty =
            AvaloniaProperty.Register<CheckerImage, IBrush?>(nameof(CheckerABrush));

        public static readonly StyledProperty<IBrush?> CheckerBBrushProperty =
            AvaloniaProperty.Register<CheckerImage, IBrush?>(nameof(CheckerBBrush));

        static CheckerImage()
        {
            AffectsRender<CheckerImage>(SourceProperty, CheckerABrushProperty, CheckerBBrushProperty);
        }

        public IImage? Source
        {
            get => GetValue(SourceProperty);
            set => SetValue(SourceProperty, value);
        }

        public IBrush? CheckerABrush
        {
            get => GetValue(CheckerABrushProperty);
            set => SetValue(CheckerABrushProperty, value);
        }

        public IBrush? CheckerBBrush
        {
            get => GetValue(CheckerBBrushProperty);
            set => SetValue(CheckerBBrushProperty, value);
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);

            var source = Source;
            if (source == null || Bounds.Width <= 0d || Bounds.Height <= 0d)
                return;

            var sourceSize = source.Size;
            if (sourceSize.Width <= 0d || sourceSize.Height <= 0d)
                return;

            // 与 Avalonia.Image Stretch=Uniform 相同：等比缩放后居中，只把棋盘格画在图片矩形内。
            var scale = Math.Min(Bounds.Width / sourceSize.Width, Bounds.Height / sourceSize.Height);
            var width = sourceSize.Width * scale;
            var height = sourceSize.Height * scale;
            var destination = new Rect((Bounds.Width - width) / 2d, (Bounds.Height - height) / 2d, width, height);

            using (context.PushClip(destination))
            {
                var first = CheckerABrush;
                var second = CheckerBBrush;

                if (first != null)
                    context.DrawRectangle(first, null, destination);

                if (second != null)
                {
                    var columns = (int)Math.Ceiling(destination.Width / TileSize);
                    var rows = (int)Math.Ceiling(destination.Height / TileSize);
                    for (var row = 0; row < rows; row++)
                    {
                        for (var column = (row & 1); column < columns; column += 2)
                        {
                            var x = destination.X + column * TileSize;
                            var y = destination.Y + row * TileSize;
                            var cellWidth = Math.Min(TileSize, destination.Right - x);
                            var cellHeight = Math.Min(TileSize, destination.Bottom - y);
                            if (cellWidth > 0d && cellHeight > 0d)
                                context.DrawRectangle(second, null, new Rect(x, y, cellWidth, cellHeight));
                        }
                    }
                }

                context.DrawImage(source, new Rect(sourceSize), destination);
            }
        }
    }
}
