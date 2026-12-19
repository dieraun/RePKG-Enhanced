// 基于 notscuffed/RePKG (MIT) 二次修改 —— 新增文件（RePKG-Enhanced v4 透明底棋盘格）
// 预览图片透明区域使用 GgCheckerABrush / GgCheckerBBrush 两阶暖纸或石墨棋盘格。
// O1：预生成 16×16 的 2×2 格位图，用 ImageBrush(TileMode=Tile) 一次 DrawRectangle 平铺，
// 替代逐个 8px 方格调用 DrawRectangle（大图约 2.2 万次绘制调用 → 1 次）。
// 只重写 Render，不改变预览解码与缩放业务。

using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace RePKG.Gui.Views
{
    public sealed class CheckerImage : Control
    {
        private const double TileSize = 8d;

        /// <summary>2×2 个 8px 格位组成一个 16×16 的可平铺位图，奇数行偏移已烘焙进位图。</summary>
        internal const int PatternPixelSize = 16;

        private WriteableBitmap? _tileBitmap;
        private ImageBrush? _tileBrush;
        private Color _tileColorA;
        private Color _tileColorB;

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

                if (second == null)
                {
                    if (first != null)
                        context.DrawRectangle(first, null, destination);
                }
                else if (first is ISolidColorBrush solidFirst && second is ISolidColorBrush solidSecond)
                {
                    // 主题资源都是纯色画刷：一次填充整个图片矩形，由平铺笔刷画出两阶棋盘格。
                    context.DrawRectangle(GetTileBrush(solidFirst.Color, solidSecond.Color), null, destination);
                }
                else
                {
                    // 非纯色自定义画刷的兼容兜底：保持原绘制结果，不改变可见行为。
                    if (first != null)
                        context.DrawRectangle(first, null, destination);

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

        /// <summary>按两种格色取得（必要时重建）平铺笔刷；同一主题连续重绘不再分配位图。</summary>
        internal IBrush GetTileBrush(Color first, Color second)
        {
            if (_tileBrush == null || _tileBitmap == null || _tileColorA != first || _tileColorB != second)
            {
                var previous = _tileBitmap;
                _tileBitmap = CreateCheckerTile(first, second);
                _tileColorA = first;
                _tileColorB = second;
                _tileBrush = new ImageBrush(_tileBitmap)
                {
                    TileMode = TileMode.Tile,
                    Stretch = Stretch.Fill,
                    // 绝对单位：每个平铺块恰好 16×16 设备无关像素（位图 1:1 映射，不缩放模糊）。
                    DestinationRect = new RelativeRect(0, 0, PatternPixelSize, PatternPixelSize, RelativeUnit.Absolute),
                    AlignmentX = AlignmentX.Left,
                    AlignmentY = AlignmentY.Top
                };
                (previous as IDisposable)?.Dispose();
            }

            return _tileBrush;
        }

        /// <summary>生成 16×16 BGRA 棋盘格位图：上排 A B，下排 B A，每格 8×8。</summary>
        internal static WriteableBitmap CreateCheckerTile(Color first, Color second)
        {
            var bitmap = new WriteableBitmap(new PixelSize(PatternPixelSize, PatternPixelSize), new Vector(96, 96),
                PixelFormat.Bgra8888, AlphaFormat.Premul);
            var stride = PatternPixelSize * 4;
            var row = new byte[stride];
            var rowTop = new[] { first, second };
            var rowBottom = new[] { second, first };

            using (var buffer = bitmap.Lock())
            {
                for (var y = 0; y < PatternPixelSize; y++)
                {
                    var colors = y < TileSize ? rowTop : rowBottom;

                    for (var x = 0; x < PatternPixelSize; x++)
                    {
                        var color = colors[x < TileSize ? 0 : 1];
                        var offset = x * 4;
                        row[offset] = Premultiply(color.B, color.A);
                        row[offset + 1] = Premultiply(color.G, color.A);
                        row[offset + 2] = Premultiply(color.R, color.A);
                        row[offset + 3] = color.A;
                    }

                    System.Runtime.InteropServices.Marshal.Copy(row, 0, buffer.Address + y * buffer.RowBytes, stride);
                }
            }

            return bitmap;
        }

        private static byte Premultiply(byte channel, byte alpha)
            => alpha == 255 ? channel : (byte)((channel * alpha + 127) / 255);
    }
}